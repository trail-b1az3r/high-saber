// Trains the habits of the preview player (human.js) on real plays: changes one number at a time while the made-up player
// comes closer to the players' sabers and hands and waits in as many different places as they do, and checks the result on maps that weren't used for it (README.md).
// node train.mjs [--data=DIR] [--workers=4] [--seconds=70] [--before=DIR] [--variety=.2] [--out=habits.json] [--report=report.json] [--instinct=instinct.bin [--amounts=yes]]
import { Worker } from 'node:worker_threads';
import { readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url)), viewer = path.resolve(here, '../../server/HighSaber.Server/wwwroot/hyperviewer');
const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('=')));
const folder = args.data ?? path.join(process.env.HOME, '.cache/highsaber-habits'), workers = Number(args.workers ?? 4), seconds = Number(args.seconds ?? 70), step = Number(args.step ?? .05);
const made = await import(pathToFileURL(path.join(viewer, 'human.js'))), { rotate } = await import(pathToFileURL(path.join(viewer, 'math.js')));
const defaults = structuredClone(made.habits);
// As the tests ask (hyperviewer.test.mjs): the tip of a saber never faster than 75 m/s, nor 25 m/s faster or slower from one 5 ms to the next
const sample = Array.from({ length: 80 }, (_, i) => [0, 1].map(side => ({ time: 2 + i * (i < 40 ? .4 : .2) + (i < 40 ? 0 : 8), side, spot: [(side ? .3 : -.3) + (i % 3 ? 0 : side ? .6 : -.6), 1.2 + i % 3 * .3, 1.05], way: i % 7 === 0 ? null : [0, i % 2 ? 1 : -1] }))).flat().sort((a, b) => a.time - b.time);
function steady(habits) {
  made.learn(habits);
  const player = new made.Autoplay(sample, [{ from: 40, to: 41, left: -.6, right: .6, low: .1 }, { from: 45, to: 46, left: -1.2, right: 1.2, low: 1.3 }]);
  for (const key of Object.keys(defaults)) made.habits[key] = structuredClone(defaults[key]);
  const tip = (t, name) => { const p = player.at(t)[name], r = rotate(p.rotation, [0, 0, 1]); return p.position.map((v, i) => v + r[i]); };
  const speed = (t, name) => Math.hypot(...tip(t + .002, name).map((v, i) => v - tip(t - .002, name)[i])) / .004;
  for (let t = 0; t < 47; t += .005) for (const name of ['left', 'right']) { const s = speed(t, name); if (s > 70 || Math.abs(speed(t + .005, name) - s) > 22) return false; }
  return true;
}
const start = structuredClone(args.from ? { ...defaults, ...JSON.parse(await readFile(args.from, 'utf8')) } : defaults);
const manifest = JSON.parse(await readFile(path.join(folder, 'manifest.json'), 'utf8'));
const least = Number(args.least ?? manifest.least ?? .764), plays = manifest.plays.filter(p => p.accuracy > least);

// Whole maps are kept out for checking, a quarter of them: always the same ones, also when more are gathered
const quarter = id => [...String(id)].reduce((sum, c) => sum * 31 + c.charCodeAt(0) >>> 0, 7) % 4 === 3;
const boards = [...new Set(plays.map(p => p.leaderboard))].sort(), checked = new Set(boards.filter(quarter));
const train = plays.filter(p => !checked.has(p.leaderboard)), test = plays.filter(p => checked.has(p.leaderboard));

function team(list, count, human = viewer, instinct = null, long = seconds) {
  const parts = Array.from({ length: count }, (_, i) => list.filter((_, k) => k % count === i));
  return Promise.all(parts.map(part => new Promise((done, fail) => {
    const w = new Worker(path.join(here, 'worker.mjs'), { workerData: { plays: part, folder, human, viewer, seconds: long, step, instinct } });
    w.once('message', ({ ready }) => done({ w, ready }));
    w.once('error', fail);
  })));
}
// A quarter, half and three quarters of the waits differ less than this, for players and for the made-up one (waits.mjs)
const PARTS = [.25, .5, .75], FEW = 30;
function compared(crews) {
  const out = {};
  for (const name of new Set(crews.flatMap(c => Object.keys(c)))) {
    const [real, made] = ['real', 'made'].map(who => crews.flatMap(c => c[name]?.[who] ?? []).sort((a, b) => a - b));
    if (real.length >= FEW) out[name] = { n: real.length, real: PARTS.map(p => real[Math.floor(real.length * p)]), made: PARTS.map(p => made[Math.floor(made.length * p)]) };
  }
  return out;
}
/** 0 when the waits differ and move as much as the players' do; 1 when they are off by a factor of e. */
const sameness = ({ waits }) => { const off = Object.values(waits).flatMap(({ real, made }) => real.map((v, i) => Math.abs(Math.log(Math.max(1e-3, made[i]) / Math.max(1e-3, v))))); return off.length ? off.reduce((a, b) => a + b, 0) / off.length : 0; };
let asked = 0;
const ask = (crew, habits) => Promise.all(crew.map(({ w }) => new Promise(done => {
  const id = ++asked, on = m => { if (m.id === id) { w.off('message', on); done(m); } };
  w.on('message', on); w.postMessage({ id, habits });
}))).then(all => { const sums = {}; for (const { sums: s } of all) for (const [k, [a, n]] of Object.entries(s)) { sums[k] = sums[k] ?? [0, 0]; sums[k][0] += a; sums[k][1] += n; } return { ...Object.fromEntries(Object.entries(sums).map(([k, [a, n]]) => [k, n ? a / n : 0])), waits: compared(all.map(m => m.waited)) }; });
// What is made smaller: how far off the blade points, in radians, and the hand is, in meters, from the first note on
// Only that would make it wait in one spot, the middle of where everybody waits. So its waits also have to differ, and move, as much as theirs
const variety = Number(args.variety ?? .2), cost = m => m['play angle'] + m['play place'] + variety * sameness(m);
const show = m => `cost ${cost(m).toFixed(4)}, waits off by ${sameness(m).toFixed(3)}, angle ${m['all angle'].toFixed(4)} (start ${m['start angle']?.toFixed(3)}, between ${m['idle angle']?.toFixed(3)}, cutting ${m['cut angle']?.toFixed(3)}) place ${m['all place'].toFixed(4)} middle while waiting ${(100 * (m['idle middle'] ?? 0)).toFixed(1)}% (players ${(100 * (m['idle real middle'] ?? 0)).toFixed(1)}%) up at start ${m['start up']?.toFixed(2)} (players ${m['start real up']?.toFixed(2)})`;

// How much one player varies, for the network. It sees where the habits put a wait and undoes what is random about that, so this is set apart from
// the training: until its waits, over whole maps, differ and move as much as the players' do. Being close counts for little here, or nothing would vary. Goes into the file
if (args.amounts) {
  const file = path.resolve(args.instinct), bytes = await readFile(file), part = await team(train.filter((_, i) => i % Math.ceil(train.length / (args.on ?? 80)) === 0), workers, viewer, file, 600);
  const off = async amounts => { const m = await ask(part, { ...start, amounts }); return sameness(m) + .3 * (m['play angle'] + m['play place']); };
  let amounts = [4, 8, 12, 16, 20].map(o => Number(bytes.readFloatLE(o).toFixed(3))), least = await off(amounts);
  console.log('amounts', amounts.join(' '), least.toFixed(4));
  for (const by of [.2, .1, .05]) for (let n = 0; n < amounts.length; n++) for (const way of [by, -by]) for (let more = true; more;) {
    const tried = amounts.map((v, i) => i === n ? Number(Math.max(0, v + way).toFixed(3)) : v), got = tried[n] === amounts[n] ? least : await off(tried);
    more = got < least - 5e-4;
    if (more) { amounts = tried; least = got; console.log('amounts', amounts.join(' '), least.toFixed(4)); }
  }
  amounts.forEach((v, i) => bytes.writeFloatLE(v, 4 + 4 * i));
  await writeFile(file, bytes);
  for (const { w } of part) w.terminate();
}
// --train=no: only the check on maps it hasn't seen
const crew = await team(args.train === 'no' ? train.slice(0, 1) : train, workers), used = crew.flatMap(c => c.ready);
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
      if (cost(got) < cost(now) - 1e-4 && steady(tried)) { best = tried; now = got; console.log(`${name} ${value}: ${cost(now).toFixed(4)}`); break; }
    }
  }
}
for (const { w } of crew) w.terminate();

// Maps it hasn't seen: the player as it was, the new one with the old habits, and the new one with the new habits
const report = { least, trainedOn: used.length, added: train.filter(p => p.batch === 'added' && used.includes(p.score)).length, variety, maps: boards.length - checked.size, plays: used, train: { before: first, after: now } };
const check = await team(test, Math.min(workers, 2));
report.checkedOn = check.flatMap(c => c.ready).length;
report.test = { oldHabits: await ask(check, start), newHabits: await ask(check, best) };
for (const { w } of check) w.terminate();
if (args.instinct) {
  const both = await team(test, Math.min(workers, 2), viewer, path.resolve(args.instinct));
  report.test.withInstinct = await ask(both, best);
  for (const { w } of both) w.terminate();
}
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
