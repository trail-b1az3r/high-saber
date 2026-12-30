// One of the trainer's helpers: holds some of the plays, and says how far the preview player is from them with the habits it is sent.
import { parentPort, workerData } from 'node:worker_threads';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { readPlain } from './maps.mjs';
import { seenAt, varied, waitsOf } from './waits.mjs';

// human: the folder of the human.js to play with. viewer: HyperViewer's, for reading replays
// instinct: the numbers of the network that plays along (instinct.bin), if any
const { plays, folder, human, viewer, seconds, step, instinct } = workerData;
const { Autoplay, habits, learn, follow } = await import(pathToFileURL(path.join(human, 'human.js')));
let net = null;
if (instinct) { const { readInstinct } = await import(pathToFileURL(path.join(human, 'instinct.js'))), bytes = await readFile(instinct); follow(net = readInstinct(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length))); }
const { rotate } = await import(pathToFileURL(path.join(viewer, 'math.js')));
const { readReplay, posesAt } = await import(pathToFileURL(path.join(viewer, 'replay.js')));
const first = structuredClone(habits);
const blade = r => rotate(r, [0, 0, 1]), angle = (a, b) => Math.acos(Math.max(-1, Math.min(1, a[0] * b[0] + a[1] * b[1] + a[2] * b[2])));
// Straight ahead, within this: the middle
const MIDDLE = .6, IDLE = .75;

const ready = [];
for (const play of plays) {
  try {
    const bytes = await readFile(path.join(folder, 'replays', play.score + '.bsor')), replay = readReplay(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length));
    if (replay.info.leftHanded || Number(replay.info.speed ?? 1) !== 1 && Number(replay.info.speed) !== 0 || replay.pauses.length) continue;
    const map = await readPlain(new Uint8Array(await readFile(path.join(folder, 'maps', play.hash + '.zip'))), play.mode, play.difficulty);
    if (!map || map.notes.length < 40) continue;
    // The replay has to be of this map as read here
    const times = map.notes.map(n => n.time), cut = replay.notes.filter(n => n.event !== 'bomb' && n.spawn > 0);
    const near = t => { let low = 0, high = times.length; while (low < high) { const m = low + high >> 1; if (times[m] < t) low = m + 1; else high = m; } return Math.min(...[low - 1, low].filter(i => i >= 0 && i < times.length).map(i => Math.abs(times[i] - t))); };
    if (cut.filter(n => near(n.spawn) < .02).length < cut.length * .85) continue;
    const from = map.notes[0].time, until = from + seconds, keep = list => list.filter(o => (o.time ?? o.from) < until);
    const notes = keep(map.notes), bombs = keep(map.bombs), walls = map.walls.filter(w => w.from < until);
    const heads = [], samples = [];
    for (let t = Math.max(.1, from - 2.5); t < Math.min(until, notes.at(-1).time + .3); t += step) {
      const pose = posesAt(replay, t);
      if (!pose) continue;
      heads.push(pose.head.position[1]);
      for (const [side, name] of [[0, 'left'], [1, 'right']]) {
        const own = notes.filter(n => n.side === side);
        if (!own.length) continue;
        const gap = Math.min(...own.map(n => Math.abs(n.time - t))), phase = t < own[0].time - .3 ? 'start' : gap > IDLE ? 'idle' : 'cut';
        samples.push({ t, name, phase, blade: blade(pose[name].rotation), at: pose[name].position.map((v, k) => v - pose.head.position[k]) });
      }
    }
    const tall = heads.sort((a, b) => a - b)[heads.length >> 1] || 1.7;
    for (const s of samples) s.at = s.at.map(v => v * 1.7 / tall);
    const waits = waitsOf(notes, bombs), real = varied(waits, seenAt(waits, t => posesAt(replay, t), 1.7 / tall));
    ready.push({ ...play, notes, bombs, walls, samples, waits, real });
  } catch (e) { /* A play that can't be read here is left out */ }
}

function measure(newer) {
  for (const key of Object.keys(habits)) habits[key] = structuredClone(first[key]);
  learn(newer);
  if (net && newer.amounts) net.amounts = newer.amounts;
  const sums = {}, waited = {};
  const keep = (name, who, list) => { (waited[name] ??= { real: [], made: [] })[who].push(...list); };
  const add = (phase, name, v) => { const k = `${phase} ${name}`; sums[k] = sums[k] ?? [0, 0]; sums[k][0] += v; sums[k][1]++; };
  for (const play of ready) {
    const player = new Autoplay(play.notes, play.walls, play.bombs);
    const made = varied(play.waits, seenAt(play.waits, t => player.within(t)));
    for (const kind of Object.keys(made)) for (const what of ['turn', 'at']) { keep(`${kind} ${what}`, 'real', play.real[kind][what]); keep(`${kind} ${what}`, 'made', made[kind][what]); }
    for (const s of play.samples) {
      const pose = player.within(s.t), mine = blade(pose[s.name].rotation), at = pose[s.name].position.map((v, k) => v - pose.head.position[k]);
      const off = angle(mine, s.blade), far = Math.hypot(...at.map((v, k) => v - s.at[k]));
      add(s.phase, 'angle', off); add('all', 'angle', off); add(s.phase, 'place', far); add('all', 'place', far);
      // How a map starts is set by hand (human.js), not learnt
      if (s.phase !== 'start') { add('play', 'angle', off); add('play', 'place', far); }
      add(s.phase, 'middle', angle(mine, [0, 0, 1]) < MIDDLE ? 1 : 0); add(s.phase, 'real middle', angle(s.blade, [0, 0, 1]) < MIDDLE ? 1 : 0);
      add(s.phase, 'up', mine[1]); add(s.phase, 'real up', s.blade[1]); add(s.phase, 'ahead', mine[2]); add(s.phase, 'real ahead', s.blade[2]);
      add(s.phase, 'out', mine[0] * (s.name === 'right' ? 1 : -1)); add(s.phase, 'real out', s.blade[0] * (s.name === 'right' ? 1 : -1));
      add(s.phase, 'high', at[1]); add(s.phase, 'real high', s.at[1]);
    }
  }
  return { sums, waited };
}

parentPort.postMessage({ ready: ready.map(p => p.score) });
parentPort.on('message', ({ id, habits: newer }) => parentPort.postMessage({ id, ...measure(newer) }));
