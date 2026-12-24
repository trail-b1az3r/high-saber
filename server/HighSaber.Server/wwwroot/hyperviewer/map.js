// One difficulty of a map as the viewer needs it. Notes come from the server, which knows every format.
// Maps that move things themselves (Noodle Extensions, Chroma, Vivify) are read here from their own file, with everything they say.
import { Clock, LANE } from './events.js';
import { json } from './load.js';
import { hiddenKinds, isBare } from './scenery.js';
import { Points, SIZES } from './values.js';

const TURNS = new Set(['localRotation', 'offsetWorldRotation']);
const row = l => l + 0;

/** Older maps write the same things with other names. */
const oldNames = { _track: 'track', _color: 'color', _position: 'coordinates', _scale: 'size', _rotation: 'worldRotation', _localRotation: 'localRotation', _noteJumpMovementSpeed: 'noteJumpMovementSpeed', _noteJumpStartBeatOffset: 'noteJumpStartBeatOffset',
  _disableNoteGravity: 'disableNoteGravity', _disableNoteLook: 'disableNoteLook', _fake: 'fake', _interactable: 'interactable', _flip: 'flip', _disableSpawnEffect: 'disableSpawnEffect', _cutDirection: 'cutDirection' };
const oldMoves = { _position: 'offsetPosition', _localPosition: 'offsetPosition', _rotation: 'offsetWorldRotation', _scale: 'scale', _localRotation: 'localRotation', _definitePosition: 'definitePosition', _dissolve: 'dissolve', _dissolveArrow: 'dissolveArrow', _interactable: 'interactable', _time: 'time', _color: 'color' };
const oldScenery = { _id: 'id', _lookupMethod: 'lookupMethod', _duplicate: 'duplicate', _active: 'active', _track: 'track', _scale: 'scale', _rotation: 'rotation', _localRotation: 'localRotation', _position: 'position', _localPosition: 'localPosition', _lightID: 'lightID', _geometry: 'geometry' };
const oldShapes = { _type: 'type', _material: 'material', _shader: 'shader', _color: 'color', _track: 'track' };
const rename = (given, names) => Object.fromEntries(Object.entries(given ?? {}).map(([k, v]) => [names[k] ?? k, v]));

function fromOld(map) {
  const data = map._customData ?? {}, own = o => { const c = rename(o._customData, oldNames); if (c.animation ?? c._animation) c.animation = rename(c.animation ?? c._animation, oldMoves); return c; };
  const events = (data._customEvents ?? []).map(({ _time: b, _type: t, _data: d }) => {
    const { _duration: duration, _easing: easing, _childrenTracks: childrenTracks, _parentTrack: parentTrack, ...rest } = d ?? {};
    return { b, t, d: { ...rename(rest, { ...oldMoves, _track: 'track' }), duration, easing, childrenTracks, parentTrack } };
  });
  const notes = map._notes ?? [], material = m => m && typeof m === 'object' ? rename(m, oldShapes) : m;
  const environment = (Array.isArray(data._environment) ? data._environment : []).map(given => {
    const e = rename(given, oldScenery);
    // Places were counted in lanes
    for (const name of ['position', 'localPosition']) if (Array.isArray(e[name])) e[name] = e[name].map(v => v * LANE);
    if (e.geometry) { e.geometry = rename(e.geometry, oldShapes); e.geometry.material = material(e.geometry.material); }
    return e;
  });
  return {
    colorNotes: notes.filter(n => n._type < 2).map(n => ({ b: n._time, x: n._lineIndex, y: n._lineLayer, c: n._type, d: n._cutDirection, a: 0, customData: own(n) })),
    bombNotes: notes.filter(n => n._type === 3).map(n => ({ b: n._time, x: n._lineIndex, y: n._lineLayer, customData: own(n) })),
    obstacles: (map._obstacles ?? []).map(o => ({ b: o._time, d: o._duration, x: o._lineIndex, y: o._type === 1 ? 2 : 0, w: o._width, h: o._type === 1 ? 3 : 5, customData: own(o) })),
    bpmEvents: (map._events ?? []).filter(e => e._type === 100).map(e => ({ b: e._time, m: e._floatValue })),
    customData: { customEvents: events, pointDefinitions: Object.fromEntries((data._pointDefinitions ?? []).map(p => [p._name, p._points])), environment, materials: Object.fromEntries(Object.entries(data._materials ?? {}).map(([name, m]) => [name, material(m)])) },
  };
}

export function jump(njs, offset, bpm) {
  const beat = 60 / bpm;
  let half = 4;
  while (njs * beat * half > 17.999) half /= 2;
  return Math.max(half + offset, .25) * beat;
}

function look(custom, definitions, problems) {
  const moves = {};
  for (const [name, size] of Object.entries(SIZES)) {
    let value = custom.animation?.[name];
    if (typeof value === 'string') value = definitions[value];
    if (value == null) continue;
    try { moves[name] = new Points(value, size, TURNS.has(name)); } catch (e) { problems.add(e.message); }
  }
  return moves;
}

/**
 * files: of the map. scene: from the server. replay: or null.
 * Objects: { kind, beat, time, x, y (lanes, rows), side (0 left, 1 right), way, angle, half (seconds of flight before it arrives), njs, tracks, moves … }
 */
export async function readMap(files, scene, { mode, difficulty }, replay) {
  const info = await json(files, 'info.dat'), problems = new Set();
  if (!info) throw new Error('This map has no Info.dat.');
  const entry = info._difficultyBeatmapSets?.find(s => s._beatmapCharacteristicName === mode)?._difficultyBeatmaps.find(d => d._difficulty === difficulty) ?? info.difficultyBeatmaps?.find(d => d.characteristic === mode && d.difficulty === difficulty) ?? {};
  let raw = await json(files, entry._beatmapFilename).catch(() => null);
  if (raw?._notes) raw = fromOld(raw);
  const { objects, lights } = scene, bpm = objects.bpm || info._beatsPerMinute || 120, custom = raw?.customData ?? {}, lists = [];
  const special = raw?.colorNotes && (custom.customEvents?.length || custom.fakeColorNotes?.length || [raw.colorNotes, raw.obstacles, raw.bombNotes].some(l => l?.some(o => o.customData && ['coordinates', 'animation', 'track', 'size', 'noteJumpMovementSpeed', 'localRotation', 'worldRotation'].some(k => k in o.customData))));
  const clock = new Clock(bpm, special ? raw.bpmEvents : []);
  const usual = { njs: objects.njs || 10, offset: objects.jumpOffset };
  const half = replay?.info.jumpDistance > 1 ? replay.info.jumpDistance / 2 / usual.njs : jump(usual.njs, usual.offset, bpm);

  const add = (kind, o) => { const time = o.time ?? clock.seconds(o.beat); lists.push({ kind, half, njs: usual.njs, tracks: [], moves: {}, fake: false, gravity: true, ...o, time, beat: o.beat ?? clock.beat(time) }); };
  if (special) {
    const definitions = custom.pointDefinitions ?? {};
    // Files may leave out whatever is 0
    const own = (o, fake) => {
      const c = o.customData ?? {}, njs = c.noteJumpMovementSpeed ?? usual.njs, has = c.noteJumpMovementSpeed !== undefined || c.noteJumpStartBeatOffset !== undefined, [x, y] = c.coordinates ?? [];
      return { beat: o.b ?? 0, x: x === undefined || x === null ? o.x ?? 0 : x + 2, y: y ?? row(o.y ?? 0), color: c.color ?? null, njs, half: has ? jump(njs, c.noteJumpStartBeatOffset ?? usual.offset, bpm) : half, tracks: [c.track ?? []].flat(), moves: look(c, definitions, problems), fake: fake || Boolean(c.fake), idle: Boolean(c.uninteractable) || c.interactable === false,
        gravity: !c.disableNoteGravity, still: Boolean(c.disableNoteLook), world: typeof c.worldRotation === 'number' ? [0, c.worldRotation, 0] : c.worldRotation, turned: c.localRotation, cut: { x: o.x ?? 0, y: o.y ?? 0, c: o.c ?? 0, d: o.d ?? 0 } };
    };
    const read = (kind, list, fake, more) => { for (const o of list ?? []) add(kind, { ...own(o, fake), ...more(o) }); };
    for (const fake of [false, true]) {
      const from = name => fake ? custom['fake' + name[0].toUpperCase() + name.slice(1)] : raw[name];
      read('note', from('colorNotes'), fake, o => ({ side: o.c ?? 0, way: o.d ?? 0, angle: (o.a ?? 0) + (typeof o.customData?.cutDirection === 'number' ? o.customData.cutDirection : 0) }));
      read('bomb', from('bombNotes'), fake, () => ({}));
      read('wall', from('obstacles'), fake, o => { const [w, h, l] = o.customData?.size ?? []; return { wide: w ?? o.w ?? 1, high: h ?? o.h ?? 5, long: l, lasts: clock.seconds((o.b ?? 0) + (o.d ?? 0)) - clock.seconds(o.b ?? 0), free: Boolean(o.customData?.coordinates || o.customData?.size) }; });
      const chain = o => ({ side: o.c ?? 0, way: o.d ?? 0, angle: 0, links: o.sc ?? 3, squeeze: o.s ?? 1, end: clock.seconds(o.tb ?? 0), tx: o.customData?.tailCoordinates ? o.customData.tailCoordinates[0] + 2 : o.tx ?? 0, ty: o.customData?.tailCoordinates?.[1] ?? o.ty ?? 0 });
      read('chain', from('burstSliders'), fake, chain);
      read('arc', from('sliders'), fake, o => ({ ...chain(o), tway: o.tc ?? 0, m: o.mu ?? 1, tm: o.tmu ?? 1, mid: o.m ?? 0 }));
    }
  } else {
    for (const n of objects.notes) add('note', { time: n.t, x: n.x, y: n.y, side: n.c, way: n.d, angle: n.a, color: n.color, cut: n });
    for (const n of objects.bombs) add('bomb', { time: n.t, x: n.x, y: n.y, color: n.color, cut: n });
    for (const w of objects.walls) add('wall', { time: w.t, lasts: w.dur, x: w.x, y: w.y, wide: w.w, high: w.h, color: w.color });
    for (const c of objects.chains) add('chain', { time: c.t, end: c.tt, x: c.x, y: c.y, tx: c.tx, ty: c.ty, side: c.c, way: c.d, angle: 0, links: c.n, squeeze: c.s, color: c.color });
    for (const a of objects.arcs) add('arc', { time: a.t, end: a.tt, x: a.x, y: a.y, tx: a.tx, ty: a.ty, side: a.c, way: a.d, tway: a.td, m: a.m, tm: a.tm, mid: a.mid, color: a.color });
  }
  lists.sort((a, b) => a.time - b.time);

  // The first note of a chain is the note that is there already
  const heads = new Map(lists.filter(o => o.kind === 'note' && !o.fake).map(o => [`${o.time.toFixed(3)} ${o.x} ${o.y} ${o.side}`, o]));
  for (const chain of lists.filter(o => o.kind === 'chain')) { const head = heads.get(`${chain.time.toFixed(3)} ${chain.x} ${chain.y} ${chain.side}`); if (head) { head.chained = true; chain.angle = head.angle; } }
  // Notes above others in the same lane begin above them
  const lanes = new Map();
  for (const o of lists) if (o.kind === 'note' || o.kind === 'bomb') { const key = `${o.time.toFixed(3)} ${o.x}`; if (!lanes.has(key)) lanes.set(key, []); lanes.get(key).push(o); }
  for (const lane of lanes.values()) lane.sort((a, b) => a.y - b.y).forEach((o, i) => { o.from = Math.min(i, o.y); });

  const bundle = [...files.keys()].filter(f => f.endsWith('.vivify')).sort((a, b) => b.includes('2021') - a.includes('2021'))[0];
  const environment = info.environmentNames?.[entry.environmentNameIdx ?? 0] ?? info._environmentNames?.[entry._environmentNameIdx ?? 0] ?? info._environmentName;
  const changed = (Array.isArray(custom.environment) ? custom.environment : []).filter(Boolean);
  return { info, entry, environment, bpm, clock, custom, objects: lists, lights, special: Boolean(special), problems, bundle: bundle ? files.get(bundle) : null, bare: isBare(changed), hidden: hiddenKinds(changed, environment), song: files.get((info._songFilename ?? info.audio?.songFilename ?? '').toLowerCase()) };
}
