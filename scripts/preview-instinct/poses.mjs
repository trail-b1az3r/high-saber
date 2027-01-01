// Writes how each player of top.mjs held the sabers, for limits.py: node poses.mjs [--top=DIR] [--workers=4]
// A row, every .06 s: where the hand is from the eyes (right, up, forward; of a player with eyes at 1.7 m), which way the blade points, and the time. Left hands as if in a mirror.
import { Worker, isMainThread, parentPort, workerData } from 'node:worker_threads';
import { readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { readReplay, posesAt } from '../../server/HighSaber.Server/wwwroot/hyperviewer/replay.js';
import { rotate } from '../../server/HighSaber.Server/wwwroot/hyperviewer/math.js';

const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('='))), top = args.top ?? path.join(process.env.HOME, '.cache/highsaber-habits/top'), many = Number(args.workers ?? 4), STEP = .06;
if (isMainThread) {
  const players = JSON.parse(await readFile(path.join(top, 'players.json'), 'utf8')).filter(p => p.score), done = [];
  await Promise.all(Array.from({ length: many }, (_, n) => new Promise((ok, fail) => {
    const w = new Worker(fileURLToPath(import.meta.url), { workerData: players.filter((_, k) => k % many === n), argv: process.argv.slice(2) });
    w.on('message', m => done.push(m)); w.once('error', fail); w.once('exit', ok);
  })));
  await writeFile(path.join(top, 'poses.json'), JSON.stringify(done));
  console.log(`${done.length} of ${players.length} plays`);
} else for (const player of workerData) try {
  const bytes = await readFile(path.join(top, player.id + '.bsor')), replay = readReplay(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length));
  const notes = replay.notes.filter(n => n.time > 0).map(n => n.time), from = Math.min(...notes), until = Math.min(Math.max(...notes), from + 180), heads = [], rows = [];
  for (let t = from; t < until; t += .25) { const p = posesAt(replay, t); if (p) heads.push(p.head.position[1]); }
  const tall = heads.sort((a, b) => a - b)[heads.length >> 1];
  if (!(tall > .9 && tall < 2.3) || until - from < 30) continue;
  for (const [name, side] of [['left', -1], ['right', 1]]) for (let t = from; t < until; t += STEP) {
    const pose = posesAt(replay, t);
    if (!pose) continue;
    const at = pose[name].position.map((v, k) => (v - pose.head.position[k]) * 1.7 / tall), way = rotate(pose[name].rotation, [0, 0, 1]);
    rows.push(at[0] * side, at[1], at[2], way[0] * side, way[1], way[2], t + (side > 0 ? 1e4 : 0));
  }
  if (!rows.every(Number.isFinite)) continue;
  await writeFile(path.join(top, player.id + '.f32'), Float32Array.from(rows));
  parentPort.postMessage({ id: player.id, beatleader: player.beatleader, scoresaber: player.scoresaber, rows: rows.length / 7 });
} catch { /* A play that can't be read here is left out */ }
