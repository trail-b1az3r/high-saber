// Downloads the best play of each of the top players, to measure what a person's joints do (limits.mjs): node top.mjs [--out=DIR] [--beatleader=875] [--scoresaber=175] [--agent=NAME]
// ScoreSaber has no replays to download, so its players are looked up on BeatLeader, where they have the same number.
import { access, mkdir, readFile, rename, writeFile } from 'node:fs/promises';
import path from 'node:path';

const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('='))), out = args.out ?? path.join(process.env.HOME, '.cache/highsaber-habits/top');
const exists = file => access(file).then(() => true, () => false), wait = ms => new Promise(done => setTimeout(done, ms));
async function ask(url) {
  for (let tries = 0; ; tries++) {
    try {
      const r = await fetch(url, { headers: { 'User-Agent': args.agent ?? 'preview-instinct' }, signal: AbortSignal.timeout(60000) });
      if (r.status === 404) return null;
      if (!r.ok) throw new Error(`${r.status} from ${url}`);
      await wait(250);
      return r;
    } catch (e) { if (tries >= 4) throw e; await wait(4000 * (tries + 1)); }
  }
}
const json = async url => (await ask(url))?.json();
await mkdir(out, { recursive: true });
const listed = path.join(out, 'players.json');
let players = await exists(listed) ? JSON.parse(await readFile(listed, 'utf8')) : null;
const save = async () => { await writeFile(listed + '.new', JSON.stringify(players, null, 1)); await rename(listed + '.new', listed); };
if (!players) {
  const found = new Map(), take = async (site, many, address, read) => {
    for (let page = 1, n = 0; n < many; page++) {
      const list = read(await json(address(page)));
      if (!list?.length) break;
      for (const p of list.slice(0, many - n)) { n++; found.set(p.id, { ...found.get(p.id), id: p.id, [site]: n }); }
    }
  };
  await take('beatleader', Number(args.beatleader ?? 875), page => `https://api.beatleader.com/players?sortBy=pp&count=100&page=${page}`, r => r?.data);
  await take('scoresaber', Number(args.scoresaber ?? 175), page => `https://scoresaber.com/api/players?page=${page}`, r => r?.players);
  players = [...found.values()];
  await save();
}
console.log(players.length, 'players,', players.filter(p => p.beatleader && p.scoresaber).length, 'of them on both lists');
let n = 0;
for (const p of players) {
  n++;
  if (p.score !== undefined) continue;
  try {
    // Their best play with a whole replay, without changes of speed
    const list = (await json(`https://api.beatleader.com/player/${p.id}/scores?sortBy=pp&page=1&count=10`))?.data ?? [], best = list.find(s => s.replay?.startsWith('https://cdn.replays.beatleader.com/') && !/FS|SF|SS/.test(s.modifiers ?? ''));
    const replay = best && await ask(best.replay);
    if (replay) await writeFile(path.join(out, p.id + '.bsor'), new Uint8Array(await replay.arrayBuffer()));
    p.score = replay ? best.id : null;
  } catch (e) { console.warn(p.id, e.message); }
  if (n % 20 === 0) { await save(); console.log(n, 'of', players.length); }
}
await save();
console.log(players.filter(p => p.score).length, 'plays');
