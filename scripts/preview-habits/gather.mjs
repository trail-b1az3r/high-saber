// Gathers BeatLeader replays to learn the habits of the preview player from (README.md).
// Ranked Standard maps without Noodle Extensions or Mapping Extensions, and on each a few plays above an accuracy, without modifiers.
// node gather.mjs [--out=DIR] [--least=0.764] [--maps=80] [--per=4] [--batch=NAME] [--agent=NAME]
// batch: a name for what this run adds, kept with each play in the manifest. agent: what the sites are told is asking.
import { access, mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';

const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('=')));
const out = args.out ?? path.join(process.env.HOME, '.cache/highsaber-habits'), least = Number(args.least ?? .764), wanted = Number(args.maps ?? 80), per = Number(args.per ?? 4);
const API = 'https://api.beatleader.com', NOODLE = 4, MAPPING_EXTENSIONS = 8;
const wait = ms => new Promise(done => setTimeout(done, ms));
const exists = file => access(file).then(() => true, () => false);

async function ask(url) {
  for (let tries = 0; ; tries++) {
    try {
      const response = await fetch(url, { headers: { 'User-Agent': args.agent ?? 'HighSaber preview habits' } });
      if (response.status === 404) return null;
      if (!response.ok) throw new Error(`${response.status} from ${url}`);
      await wait(350);
      return response;
    } catch (e) {
      if (tries >= 4) throw e;
      await wait(3000 * (tries + 1));
    }
  }
}
const json = async url => (await ask(url))?.json();

await mkdir(path.join(out, 'maps'), { recursive: true });
await mkdir(path.join(out, 'replays'), { recursive: true });
const listed = path.join(out, 'manifest.json');
const manifest = await exists(listed) ? JSON.parse(await readFile(listed, 'utf8')) : { least, plays: [] };
const boards = new Set(manifest.plays.map(p => p.leaderboard));
const save = () => writeFile(listed, JSON.stringify(manifest, null, 1));

for (let page = 1; boards.size < wanted && page <= 80; page++) {
  const list = await json(`${API}/leaderboards?type=ranked&sortBy=timestamp&order=desc&page=${page}&count=40`);
  if (!list?.data?.length) break;
  for (const board of list.data) {
    const { difficulty: d, song } = board;
    if (boards.size >= wanted) break;
    if (boards.has(board.id) || d.modeName !== 'Standard' || (d.requirements ?? 0) & (NOODLE | MAPPING_EXTENSIONS) || !song?.hash) continue;
    const hash = song.hash.toLowerCase(), zip = path.join(out, 'maps', hash + '.zip');
    if (!await exists(zip)) {
      const map = await ask(song.downloadUrl ?? `https://cdn.beatsaver.com/${hash}.zip`);
      if (!map) continue;
      await writeFile(zip, new Uint8Array(await map.arrayBuffer()));
    }
    // Players of every level that is good enough, not only the best
    // The list says 0 plays where it doesn't count them
    const found = [], total = board.plays || 1000;
    for (const at of [1, 3, 8, 20, 45, 90]) {
      if (found.length >= per || (at - 1) * 10 >= total) break;
      const scores = (await json(`${API}/leaderboard/${board.id}?page=${at}&count=10`))?.scores ?? [];
      const good = scores.filter(s => s.accuracy > least && !s.modifiers);
      if (!good.length && scores.length && scores.every(s => s.accuracy <= least)) break;
      if (good[0]) found.push(good[0]);
    }
    for (const s of found) {
      const file = path.join(out, 'replays', s.id + '.bsor');
      if (!await exists(file)) {
        const address = (await json(`${API}/score/${s.id}`))?.replay;
        if (!address?.startsWith('https://cdn.replays.beatleader.com/')) continue;
        const replay = await ask(address);
        if (!replay) continue;
        await writeFile(file, new Uint8Array(await replay.arrayBuffer()));
      }
      manifest.plays.push({ score: s.id, leaderboard: board.id, hash, mode: d.modeName, difficulty: d.difficultyName, stars: d.stars, accuracy: s.accuracy, rank: s.rank, njs: d.njs, ...args.batch && { batch: args.batch } });
    }
    if (found.length) boards.add(board.id);
    await save();
    console.log(`${boards.size}/${wanted} ${song.name} ${d.difficultyName}: ${found.length} plays`);
  }
}
await save();
console.log(`${manifest.plays.length} plays on ${boards.size} maps in ${out}`);
