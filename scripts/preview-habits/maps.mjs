// The notes, bombs and walls of a plain map as the preview player is given them in game.js: no Noodle, no Mapping Extensions.
import { unzip } from '../../server/HighSaber.Server/wwwroot/hyperviewer/unpack.js';

const LANE = .6, REACH = 1.05, WAYS = [180, 0, -90, 90, -135, 135, -45, 45];
const rowOf = y => .25 + LANE * y, topOf = y => .875 * rowOf(y) + .639583, laneOf = x => (x - 1.5) * LANE;
const json = async (files, name) => { const file = name && files.get(name.split(/[\\/]/).at(-1).toLowerCase()); return file ? JSON.parse(new TextDecoder().decode(await file()).replace(/^\uFEFF/, '')) : null; };

/** Null when the map changes its tempo, or isn't there: then its seconds can't be trusted here. */
export async function readPlain(bytes, mode, difficulty) {
  const files = unzip(bytes), info = await json(files, 'info.dat');
  if (!info) return null;
  const old = info._difficultyBeatmapSets?.find(s => s._beatmapCharacteristicName === mode)?._difficultyBeatmaps.find(d => d._difficulty === difficulty);
  const entry = old ?? info.difficultyBeatmaps?.find(d => d.characteristic === mode && d.difficulty === difficulty);
  if (!entry) return null;
  const bpm = info._beatsPerMinute ?? info.audio?.bpm, njs = entry._noteJumpMovementSpeed ?? entry.noteJumpMovementSpeed ?? 16;
  if (!(bpm > 0)) return null;
  if (!old && info.audio?.audioDataFilename) { const audio = await json(files, info.audio.audioDataFilename).catch(() => null); if ((audio?.bpmData?.length ?? 0) > 1) return null; }
  const raw = await json(files, entry._beatmapFilename ?? entry.beatmapDataFilename).catch(() => null);
  if (!raw) return null;
  const seconds = beat => beat * 60 / bpm;
  let notes = [], bombs = [], walls = [], heads = [];
  if (raw._notes) {
    if (raw._BPMChanges?.length || raw._events?.some(e => e._type === 100)) return null;
    for (const n of raw._notes) {
      if (n._type === 3) bombs.push({ t: seconds(n._time), x: n._lineIndex, y: n._lineLayer });
      else if (n._type === 0 || n._type === 1) notes.push({ t: seconds(n._time), x: n._lineIndex, y: n._lineLayer, c: n._type, d: n._cutDirection, a: 0 });
    }
    for (const o of raw._obstacles ?? []) walls.push({ t: seconds(o._time), dur: seconds(o._time + o._duration) - seconds(o._time), x: o._lineIndex, y: o._type === 1 ? 2 : 0, w: o._width, h: o._type === 1 ? 3 : 5 });
  } else {
    if ((raw.bpmEvents ?? []).some(e => Math.abs((e.m ?? bpm) - bpm) > .01) || raw.bpmEvents?.length > 1) return null;
    const list = (items, data) => (items ?? []).map(o => data ? { b: o.b, ...data[o.i ?? 0] } : o);
    for (const n of list(raw.colorNotes, raw.colorNotesData)) notes.push({ t: seconds(n.b ?? 0), x: n.x ?? 0, y: n.y ?? 0, c: n.c ?? 0, d: n.d ?? 0, a: n.a ?? 0 });
    for (const n of list(raw.bombNotes, raw.bombNotesData)) bombs.push({ t: seconds(n.b ?? 0), x: n.x ?? 0, y: n.y ?? 0 });
    for (const o of list(raw.obstacles, raw.obstaclesData)) walls.push({ t: seconds(o.b ?? 0), dur: seconds((o.b ?? 0) + (o.d ?? 0)) - seconds(o.b ?? 0), x: o.x ?? 0, y: o.y ?? 0, w: o.w ?? 1, h: o.h ?? 5 });
    heads = list(raw.burstSliders, raw.chainsData && raw.burstSliders?.map(c => raw.chainsData[c.i ?? 0])).map(c => `${seconds(c.b ?? 0).toFixed(3)} ${c.x ?? 0} ${c.y ?? 0} ${c.c ?? 0}`);
  }
  const chained = new Set(heads);
  notes.sort((a, b) => a.t - b.t); bombs.sort((a, b) => a.t - b.t);
  const out = notes.map(n => {
    const w = n.d === 8 || WAYS[n.d] === undefined ? null : (WAYS[n.d] + (n.a ?? 0)) * Math.PI / 180, spot = [laneOf(n.x), topOf(n.y), REACH];
    return { time: n.t, side: n.c, spot, point: spot, seen: [], kind: chained.has(`${n.t.toFixed(3)} ${n.x} ${n.y} ${n.c}`) ? 4 : 1, way: w === null ? null : [Math.sin(w), -Math.cos(w)], x: n.x, y: n.y, d: n.d };
  });
  const late = REACH / njs, made = [];
  for (const o of walls) {
    const left = (o.x - 2) * LANE, low = Math.max(0, .1 + o.y * LANE), high = low + Math.min(o.h * LANE, 3.1 - low);
    if (!(o.w > 0 && o.dur >= 0) || high <= 1 || low >= 1.95 || left > 1.3 || left + o.w * LANE < -1.3) continue;
    made.push({ from: o.t + late * .6, to: o.t + o.dur + late * 1.2, left, right: left + o.w * LANE, low, high });
  }
  made.sort((a, b) => a.from - b.from);
  return { notes: out, bombs: bombs.map(b => ({ time: b.t, spot: [laneOf(b.x), topOf(b.y), REACH], speed: njs })), walls: made, njs };
}
