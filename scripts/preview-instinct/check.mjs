// What averages of ../preview-habits/train.mjs don't show, on whole maps that weren't trained on: does the player still cut the notes, keep off bombs and move smoothly?
// By habit alone, with the network, and as real players do.   node check.mjs [--data=DIR] [--instinct=FILE] [--maps=24] [--workers=4]
import { Worker, isMainThread, parentPort, workerData } from 'node:worker_threads';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { readPlain } from '../preview-habits/maps.mjs';
import { Autoplay, follow } from '../../server/HighSaber.Server/wwwroot/hyperviewer/human.js';
import { readInstinct } from '../../server/HighSaber.Server/wwwroot/hyperviewer/instinct.js';
import { readReplay, posesAt } from '../../server/HighSaber.Server/wwwroot/hyperviewer/replay.js';
import { cutsOf, pointsOf } from '../../server/HighSaber.Server/wwwroot/hyperviewer/play.js';
import { rotate } from '../../server/HighSaber.Server/wwwroot/hyperviewer/math.js';

const viewer = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../server/HighSaber.Server/wwwroot/hyperviewer');
const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('=')));
const data = args.data ?? path.join(process.env.HOME, '.cache/highsaber-habits'), many = Number(args.workers ?? 4);
const quarter = id => [...String(id)].reduce((sum, c) => sum * 31 + c.charCodeAt(0) >>> 0, 7) % 4 === 3;
/** How close a blade comes to a spot. */
const near = ({ position, rotation }, spot) => { const b = rotate(rotation, [0, 0, 1]), to = spot.map((v, i) => v - position[i]), along = Math.max(0, Math.min(1, to.reduce((s, v, i) => s + v * b[i], 0))); return Math.hypot(...to.map((v, i) => v - b[i] * along)); };

function look(poseAt, notes, from, until, bombs, player) {
  const out = { fastest: 0, jerks: [], still: 0, moments: 0 }, step = 1 / 90;
  const tip = p => { const b = rotate(p.rotation, [0, 0, 1]); return p.position.map((v, i) => v + b[i]); };
  for (const name of ['left', 'right']) {
    const own = notes.filter(n => n.side === (name === 'right' ? 1 : 0)).map(n => n.time);
    let a = null, b = null, c = null, k = 0;
    for (let t = from; t < until; t += step) {
      const pose = poseAt(t);
      if (!pose) continue;
      [a, b, c] = [b, c, tip(pose[name])];
      while (k < own.length - 1 && own[k + 1] < t) k++;
      if (!a) continue;
      const fast = Math.hypot(...c.map((v, i) => v - b[i])) / step;
      out.fastest = Math.max(out.fastest, fast);
      // Between cuts: changes of speed, which is what looks jerky
      if (Math.min(Math.abs(own[k] - t), Math.abs((own[k + 1] ?? 1e9) - t)) > .12) { out.jerks.push(Math.hypot(...c.map((v, i) => v - 2 * b[i] + a[i])) / step ** 2); out.moments++; if (fast < .15) out.still++; }
    }
  }
  if (player) {
    out.missed = notes.filter(n => { const p = player.within(n.time); return near(p[n.side ? 'right' : 'left'], [n.spot[0], n.spot[1], n.spot[2] + p.head.position[2]]) > .25; }).length;
    out.points = cutsOf(player, notes.map(n => ({ ...n, kind: 1 }))).map(n => pointsOf(n).points ?? 0);
    out.bombs = bombs.filter(b => [0, 1].some(side => { for (let i = 0; i <= 6; i++) { const late = Math.min(.25, 1.5 / b.speed) * i / 6, p = player.within(b.time + late); if (near(p[side ? 'right' : 'left'], [b.spot[0], b.spot[1], b.spot[2] + p.head.position[2] - late * b.speed]) < .18) return true; } return false; })).length;
  }
  return out;
}

if (isMainThread) {
  const { plays } = JSON.parse(await readFile(path.join(data, 'manifest.json'), 'utf8')), boards = new Map(plays.filter(p => quarter(p.leaderboard)).map(p => [p.leaderboard, p])), some = [...boards.values()].slice(0, Number(args.maps ?? 24) * 2), found = [];
  await Promise.all(Array.from({ length: many }, (_, n) => new Promise((ok, fail) => { const w = new Worker(fileURLToPath(import.meta.url), { workerData: some.filter((_, k) => k % many === n), argv: process.argv.slice(2) }); w.on('message', m => found.push(m)); w.once('error', fail); w.once('exit', ok); })));
  const at = (list, part) => list.sort((a, b) => a - b)[Math.floor(list.length * part)];
  console.log(`${found.length} maps`);
  for (const who of ['players', 'habits', 'network']) {
    const all = found.map(f => f[who]), sum = k => all.reduce((s, f) => s + (f[k] ?? 0), 0), jerks = all.flatMap(f => f.jerks), points = all.flatMap(f => f.points ?? []);
    console.log(who.padEnd(8), `speed at most ${Math.max(...all.map(f => f.fastest)).toFixed(0)} m/s (middle map ${at(all.map(f => f.fastest), .5).toFixed(0)}), jerkiness ${at(jerks, .5).toFixed(0)} / ${at(jerks, .9).toFixed(0)} / ${at(jerks, .99).toFixed(0)} m/s² (50, 90, 99 %), still ${(100 * sum('still') / sum('moments')).toFixed(1)} %`, points.length ? `not on ${sum('missed')} of ${points.length} notes when they are due (notes too close for one cut each count), ${(points.reduce((a, b) => a + b, 0) / points.length).toFixed(2)} points a note, ${sum('bombs')} of ${found.reduce((s, f) => s + f.bombs, 0)} bombs` : '');
  }
} else {
  const bytes = await readFile(args.instinct ?? path.join(viewer, 'instinct.bin')), net = readInstinct(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length));
  for (const play of workerData) try {
    const raw = await readFile(path.join(data, 'replays', play.score + '.bsor')), replay = readReplay(raw.buffer.slice(raw.byteOffset, raw.byteOffset + raw.length));
    if (replay.pauses.length) continue;
    const map = await readPlain(new Uint8Array(await readFile(path.join(data, 'maps', play.hash + '.zip'))), play.mode, play.difficulty);
    if (!map || map.notes.length < 40) continue;
    const from = map.notes[0].time, until = Math.min(from + 90, map.notes.at(-1).time), keep = l => l.filter(o => (o.time ?? o.from) < until), notes = keep(map.notes), bombs = keep(map.bombs), walls = keep(map.walls);
    const result = { bombs: bombs.length, players: look(t => posesAt(replay, t), notes, from, until, bombs) };
    for (const [who, what] of [['habits', null], ['network', net]]) { follow(what); const player = new Autoplay(notes, walls, bombs); result[who] = look(t => player.within(t), notes, from, until, bombs, player); }
    parentPort.postMessage(result);
  } catch { /* A map that can't be read here is left out */ }
}
