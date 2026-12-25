// Trains the habits of the preview player (human.js) on real plays: changes one number at a time while the made-up player
// comes closer to the players' sabers and hands, and checks the result on maps that weren't used for it (README.md).
// node train.mjs [--data=DIR] [--workers=4] [--seconds=70] [--before=DIR] [--out=habits.json] [--report=report.json]
import { Worker } from 'node:worker_threads';
import { readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url)), viewer = path.resolve(here, '../../server/HighSaber.Server/wwwroot/hyperviewer');
const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('=')));
const folder = args.data ?? path.join(process.env.HOME, '.cache/highsaber-habits'), workers = Number(args.workers ?? 4), seconds = Number(args.seconds ?? 70), step = Number(args.step ?? .05);
const { habits: defaults } = await import(pathToFileURL(path.join(viewer, 'human.js')));
const start = structuredClone(args.from ? { ...defaults, ...JSON.parse(await readFile(args.from, 'utf8')) } : defaults);
const manifest = JSON.parse(await readFile(path.join(folder, 'manifest.json'), 'utf8'));
const least = Number(args.least ?? manifest.least ?? .764), plays = manifest.plays.filter(p => p.accuracy > least);

// Whole maps are kept out for checking, a quarter of them
const boards = [...new Set(plays.map(p => p.leaderboard))].sort(), checked = new Set(boards.filter((_, i) => i % 4 === 3));
const train = plays.filter(p => !checked.has(p.leaderboard)), test = plays.filter(p => checked.has(p.leaderboard));

function team(list, count, human = viewer) {
  const parts = Array.from({ length: count }, (_, i) => list.filter((_, k) => k % count === i));
  return Promise.all(parts.map(part => new Promise((done, fail) => {
    const w = new Worker(path.join(here, 'worker.mjs'), { workerData: { plays: part, folder, human, viewer, seconds, step } });
    w.once('message', ({ ready }) => done({ w, ready }));
    w.once('error', fail);
  })));
}
let asked = 0;
const ask = (crew, habits) => Promise.all(crew.map(({ w }) => new Promise(done => {
  const id = ++asked, on = m => { if (m.id === id) { w.off('message', on); done(m.sums); } };
  w.on('message', on); w.postMessage({ id, habits });
}))).then(all => { const sums = {}; for (const s of all) for (const [k, [a, n]] of Object.entries(s)) { sums[k] = sums[k] ?? [0, 0]; sums[k][0] += a; sums[k][1] += n; } return Object.fromEntries(Object.entries(sums).map(([k, [a, n]]) => [k, n ? a / n : 0])); });
// What is made smaller: how far off the blade points, in radians, and the hand is, in meters, from the first note on
const cost = m => m['play angle'] + m['play place'];
const show = m => `cost ${cost(m).toFixed(4)}, angle ${m['all angle'].toFixed(4)} (start ${m['start angle']?.toFixed(3)}, between ${m['idle angle']?.toFixed(3)}, cutting ${m['cut angle']?.toFixed(3)}) place ${m['all place'].toFixed(4)} middle while waiting ${(100 * (m['idle middle'] ?? 0)).toFixed(1)}% (players ${(100 * (m['idle real middle'] ?? 0)).toFixed(1)}%) up at start ${m['start up']?.toFixed(2)} (players ${m['start real up']?.toFixed(2)})`;

const crew = await team(train, workers), used = crew.flatMap(c => c.ready);
console.log(`${used.length} of ${train.length} plays to train on, ${checked.size} maps kept out`);
let best = structuredClone(start), now = await ask(crew, best), first = now;
console.log('before:', show(now));
const names = Object.keys(best).filter(k => typeof best[k] === 'number');
// --steps=none only measures
for (const change of (args.steps ?? '.25,.1').split(',').map(Number).filter(Boolean)) {
  for (const name of names) {
    for (const by of [1 + change, 1 - change]) {
      const value = Number((best[name] * by).toPrecision(3));
      if (Math.abs(value) > Math.abs(defaults[name]) * 2 || Math.abs(value) < Math.abs(defaults[name]) * .5) continue;
      const tried = { ...best, [name]: value }, got = await ask(crew, tried);
      if (cost(got) < cost(now) - 1e-4) { best = tried; now = got; console.log(`${name} ${value}: ${cost(now).toFixed(4)}`); break; }
    }
  }
}
for (const { w } of crew) w.terminate();

// Maps it hasn't seen: the player as it was, the new one with the old habits, and the new one with the new habits
const report = { least, trainedOn: used.length, maps: boards.length - checked.size, train: { before: first, after: now } };
const check = await team(test, Math.min(workers, 2));
report.checkedOn = check.flatMap(c => c.ready).length;
report.test = { oldHabits: await ask(check, start), newHabits: await ask(check, best) };
for (const { w } of check) w.terminate();
if (args.before) {
  const old = await team(test, Math.min(workers, 2), args.before);
  report.test.oldPlayer = await ask(old, start);
  for (const { w } of old) w.terminate();
}
for (const [k, m] of Object.entries(report.test)) console.log(`unseen, ${k}:`, show(m));
const changed = Object.fromEntries(names.filter(n => best[n] !== start[n]).map(n => [n, best[n]]));
await writeFile(args.out ?? path.join(folder, 'habits.json'), JSON.stringify({ ...best, trained: { at: new Date().toISOString(), least, plays: used.length, changed } }, null, 1));
await writeFile(args.report ?? path.join(folder, 'report.json'), JSON.stringify(report, null, 1));
console.log('changed:', JSON.stringify(changed));
