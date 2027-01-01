// Turns the plays that ../preview-habits/gather.mjs downloaded into moments to learn from: what the network is told, and how far the player was from human.js there.
// node extract.mjs [--data=DIR] [--out=DIR] [--seconds=240] [--step=.06] [--workers=4]
import { Worker, isMainThread, parentPort, workerData } from 'node:worker_threads';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { readPlain } from '../preview-habits/maps.mjs';
import { Autoplay, follow } from '../../server/HighSaber.Server/wwwroot/hyperviewer/human.js';
import { INPUTS, OUTPUTS, lastOf, say, tell } from '../../server/HighSaber.Server/wwwroot/hyperviewer/instinct.js';
import { readReplay, posesAt } from '../../server/HighSaber.Server/wwwroot/hyperviewer/replay.js';
import { rotate } from '../../server/HighSaber.Server/wwwroot/hyperviewer/math.js';

const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('=')));
const data = args.data ?? path.join(process.env.HOME, '.cache/highsaber-habits'), out = args.out ?? path.join(data, 'moments'), seconds = Number(args.seconds ?? 240), step = Number(args.step ?? .06);
const turnOf = r => { const [x, y, z] = rotate(r, [0, 0, 1]), flat = Math.hypot(x, y), angle = Math.atan2(flat, z); return flat < 1e-6 ? [0, 0] : [x / flat * angle, y / flat * angle]; };
/** The same maps as for the habits are kept out for checking. */
const quarter = id => [...String(id)].reduce((sum, c) => sum * 31 + c.charCodeAt(0) >>> 0, 7) % 4 === 3;

// A row: inputs, how far off (right, up, x, y, z), how much say, swing, time
async function momentsOf(play) {
  const bytes = await readFile(path.join(data, 'replays', play.score + '.bsor')), replay = readReplay(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length));
  if (replay.info.leftHanded || Number(replay.info.speed ?? 1) !== 1 && Number(replay.info.speed) !== 0 || replay.pauses.length) return null;
  const map = await readPlain(new Uint8Array(await readFile(path.join(data, 'maps', play.hash + '.zip'))), play.mode, play.difficulty);
  if (!map || map.notes.length < 40) return null;
  const times = map.notes.map(n => n.time), cut = replay.notes.filter(n => n.event !== 'bomb' && n.spawn > 0);
  const near = t => { let low = 0, high = times.length; while (low < high) { const m = low + high >> 1; if (times[m] < t) low = m + 1; else high = m; } return Math.min(...[low - 1, low].filter(i => i >= 0 && i < times.length).map(i => Math.abs(times[i] - t))); };
  if (cut.filter(n => near(n.spawn) < .02).length < cut.length * .85) return null;
  const from = map.notes[0].time, until = from + seconds, keep = list => list.filter(o => (o.time ?? o.from) < until);
  const notes = keep(map.notes), player = new Autoplay(notes, map.walls.filter(w => w.from < until), keep(map.bombs)), end = Math.min(until, notes.at(-1).time), rows = [];
  const heads = [];
  for (let t = from; t < end; t += .25) { const p = posesAt(replay, t); if (p) heads.push(p.head.position[1]); }
  const tall = heads.sort((a, b) => a - b)[heads.length >> 1] || 1.7;
  player.hands.forEach((hand, side) => {
    const flip = side ? 1 : -1, name = side ? 'right' : 'left';
    for (let t = from + side * step / 2; t < end; t += step) {
      const i = lastOf(hand.swings, t);
      if (i < 0 || i >= hand.swings.length - 1 || hand.paths.has(i)) continue;
      const much = say(t, hand.swings[i].time, hand.swings[i + 1].time);
      if (much < .02) continue;
      const pose = posesAt(replay, t);
      if (!pose) continue;
      const usual = hand.usual(t), mine = hand.at(t), head = player.body.at(t).position, turn = turnOf(pose[name].rotation);
      const at = pose[name].position.map((v, k) => (v - pose.head.position[k]) * 1.7 / tall - (mine.position[k] - head[k]));
      rows.push(...tell(t, hand.swings, hand.others, flip, usual), (turn[0] - usual.turn[0]) * flip, turn[1] - usual.turn[1], at[0] * flip, at[1], at[2], much, i * 2 + side, t);
    }
  });
  return Float32Array.from(rows);
}

if (isMainThread) {
  await mkdir(out, { recursive: true });
  const { plays } = JSON.parse(await readFile(path.join(data, 'manifest.json'), 'utf8')), many = Number(args.workers ?? 4), done = [];
  await Promise.all(Array.from({ length: many }, (_, n) => new Promise((ok, fail) => {
    const w = new Worker(fileURLToPath(import.meta.url), { workerData: plays.filter((_, k) => k % many === n), argv: process.argv.slice(2) });
    w.on('message', m => done.push(m)); w.once('error', fail); w.once('exit', ok);
  })));
  await writeFile(path.join(out, 'index.json'), JSON.stringify({ inputs: INPUTS, outputs: OUTPUTS, plays: done }));
  console.log(`${done.length} of ${plays.length} plays, ${done.reduce((n, p) => n + p.rows, 0)} moments`);
} else {
  follow(null);
  for (const play of workerData) {
    let rows = null;
    try { rows = await momentsOf(play); } catch { /* A play that can't be read here is left out */ }
    if (!rows?.length) continue;
    await writeFile(path.join(out, play.score + '.f32'), rows);
    parentPort.postMessage({ score: play.score, leaderboard: play.leaderboard, checked: quarter(play.leaderboard), accuracy: play.accuracy, rank: play.rank, rows: rows.length / (INPUTS + OUTPUTS + 3) });
  }
}
