// Plays what a map does besides its notes: prefabs that come and go, materials that change, effects over the whole picture.
// All of it is worked out from the beat alone, so any time can be shown at once.
import { crc } from './clip.js';
import { IDENTITY, place, times } from './math.js';
import { Thing } from './scene.js';
import { Points, Tracks, eased, turn } from './values.js';

export const LANE = .6;
const EVERY = 'Both';

/** Beats and seconds, with the tempo changes of a map. */
export class Clock {
  constructor(bpm, changes = []) {
    this.parts = [{ beat: 0, time: 0, bpm }];
    for (const { b = 0, m } of [...changes].sort((x, y) => (x.b ?? 0) - (y.b ?? 0))) {
      const last = this.parts.at(-1);
      if (!(m > 0)) continue;
      if (b <= last.beat) last.bpm = m;
      else this.parts.push({ beat: b, time: last.time + (b - last.beat) * 60 / last.bpm, bpm: m });
    }
  }
  seconds(beat) { const p = this.parts.findLast(p => p.beat <= beat) ?? this.parts[0]; return p.time + (beat - p.beat) * 60 / p.bpm; }
  beat(time) { const p = this.parts.findLast(p => p.time <= time) ?? this.parts[0]; return p.beat + (time - p.time) * p.bpm / 60; }
}

/** One changing value: { start, duration, easing, points or fixed }. */
function changing(start, duration, easing, type, value, definitions) {
  if (typeof value === 'string' && type !== 'Texture') value = definitions[value] ?? value;
  if (type === 'Texture' || typeof value === 'boolean' || typeof value === 'number') return { start, duration, easing, fixed: value };
  const size = { Color: 4, Vector: 4 }[type] ?? 1;
  if (Array.isArray(value) && !value.some(Array.isArray) && value.length < size) value = [...value, ...Array(size - value.length).fill(1)];
  return { start, duration, easing, points: new Points(value, size), single: size === 1 };
}
function now(change, beat) {
  if (!change.points) return change.fixed;
  const t = change.duration > 0 ? Math.min(1, (beat - change.start) / change.duration) : 1, value = change.points.at(eased(change.easing, t));
  return change.single ? value[0] : value;
}
/** The last of a sorted list that has begun. */
const latest = (list, beat) => list.findLast(e => e.start <= beat);

export class Events {
  problems = new Set();
  #materials = new Map();
  #globals = new Map();
  #animators = new Map();
  #prefabs = [];
  #blits = [];
  #assigned = [];
  #parents = new Map();
  #players = [];
  #placed = new Map();

  constructor(custom, clock, assets) {
    this.clock = clock;
    this.assets = assets;
    const definitions = custom.pointDefinitions ?? {}, events = [...custom.customEvents ?? []].filter(e => e?.d).sort((a, b) => a.b - b.b);
    this.definitions = definitions;
    this.tracks = new Tracks(events, definitions);
    const open = new Map(), add = (map, key, value) => { if (!map.has(key)) map.set(key, []); map.get(key).push(value); };
    for (const { b, t, d } of events) {
      try {
        const values = (map, prefix) => { for (const p of d.properties ?? []) add(map, prefix + p.id, changing(b, d.duration ?? 0, d.easing, p.type, p.value, definitions)); };
        const material = () => { const all = this.#of(d.asset); for (const p of d.properties ?? []) add(all, `${p.type}\n${p.id}`, changing(b, d.duration ?? 0, d.easing, p.type, p.value, definitions)); };
        if (t === 'SetMaterialProperty') material();
        else if (t === 'SetGlobalProperty') for (const p of d.properties ?? []) add(this.#globals, `${p.type}\n${p.id}`, changing(b, d.duration ?? 0, d.easing, p.type, p.value, definitions));
        else if (t === 'SetAnimatorProperty') values(this.#animators, d.id + '\n');
        else if (t === 'InstantiatePrefab') {
          const made = { start: b, end: Infinity, asset: d.asset, id: d.id, tracks: [d.track ?? []].flat(), position: d.position ?? d.localPosition, rotation: d.rotation ?? d.localRotation, scale: d.scale, thing: null };
          this.#prefabs.push(made);
          if (d.id) add(open, d.id, made);
        } else if (t === 'DestroyObject') for (const id of [d.id].flat()) { for (const made of open.get(id) ?? []) made.end = Math.min(made.end, b); open.delete(id); }
        else if (t === 'Blit') {
          // No time at all is one picture, which is about a sixtieth of a second
          if (d.asset) { material(); this.#blits.push({ start: b, end: b + Math.max(d.duration ?? 0, .05), asset: d.asset, priority: d.priority ?? 0, pass: d.pass ?? null, whole: (d.source ?? '_Main') === '_Main' && [d.destination ?? '_Main'].flat().includes('_Main') }); }
        } else if (t === 'AssignObjectPrefab') this.#assigned.push({ start: b, more: d.loadMode === 'Additive', d });
        else if (t === 'AssignPlayerToTrack') { if (!d.target || d.target === 'Root') this.#players.push({ start: b, track: d.track }); }
        else if (t === 'AssignTrackParent') for (const child of d.childrenTracks ?? []) add(this.#parents, child, { start: b, track: d.parentTrack });
      } catch (e) { this.problems.add(e.message); }
    }
    this.#blits.sort((a, b) => b.priority - a.priority);
  }

  #of(asset) { const key = String(asset).toLowerCase(); if (!this.#materials.has(key)) this.#materials.set(key, new Map()); return this.#materials.get(key); }

  get empty() { return !this.#prefabs.length && !this.#blits.length && !this.#assigned.length; }

  /** The names of everything this map takes out of its bundle, in the order it is needed. */
  get wanted() {
    const own = this.#assigned.flatMap(({ d }) => Object.values(d).flatMap(o => o && typeof o === 'object' ? [o.asset, o.anyDirectionAsset, o.debrisAsset, o.trailAsset] : []));
    return [...new Set([...own, ...this.#prefabs.map(p => p.asset), ...this.#blits.map(b => b.asset)].filter(a => typeof a === 'string'))];
  }

  /** Where a track's parent has got to, or nothing. */
  parent(track, beat) {
    const entry = this.#parents.has(track) && latest(this.#parents.get(track), beat);
    return entry ? this.#place(entry, beat) : null;
  }

  /** Where the map has moved the whole player to: a matrix, or nothing. */
  player(beat) {
    const entry = this.#players.length && latest(this.#players, beat);
    return entry ? this.#place(entry, beat) : null;
  }

  /** Where shapes and other things on tracks are, whose own place counts until a track moves them. Null: switched off. */
  placed(tracks, beat, { position, rotation, scale }) {
    const v = name => { for (const track of tracks) { const value = this.tracks.value(track, name, beat); if (value) return value; } return null; };
    let parent = null;
    for (const track of tracks) parent ??= this.parent(track, beat);
    // Older maps call it by the same name as for notes, and count in lanes
    const old = v('offsetPosition')?.map(n => n * LANE), own = place(v('position') ?? v('localPosition') ?? old ?? position, v('rotation') ?? v('localRotation') ?? v('offsetWorldRotation') ?? rotation, v('scale') ?? scale);
    return parent ? times(parent, own) : own;
  }

  #place(entry, beat) {
    if (this.#placed.beat !== beat) { this.#placed.clear(); this.#placed.beat = beat; }
    if (!this.#placed.has(entry.track)) {
      this.#placed.set(entry.track, IDENTITY);
      const v = name => this.tracks.value(entry.track, name, beat), shift = v('offsetPosition')?.map(n => n * LANE), above = this.parent(entry.track, beat);
      const own = place(v('position') ?? v('localPosition') ?? shift ?? [0, 0, 0], v('rotation') ?? v('localRotation') ?? v('offsetWorldRotation') ?? [0, 0, 0, 1], v('scale') ?? [1, 1, 1]);
      this.#placed.set(entry.track, above ? times(above, own) : own);
    }
    return this.#placed.get(entry.track);
  }

  /** The prefabs a kind of note has now: paths, or null for the game's own. kind: colorNotes, bombNotes … */
  prefabsFor(kind, tracks, beat, dot = false, debris = false) {
    let found = null;
    for (const { start, more, d } of this.#assigned) {
      if (start > beat) break;
      const one = d[kind];
      if (!one || ![one.track].flat().some(t => tracks.includes(t))) continue;
      const path = debris ? one.debrisAsset : dot && one.anyDirectionAsset !== undefined ? one.anyDirectionAsset : one.asset;
      if (path === undefined) continue;
      found = path === null ? null : more ? [...found ?? [], path] : [path];
    }
    return found;
  }

  /** The same for a saber: { asset, trailAsset } or null. type: Left or Right. */
  saberFor(type, beat) {
    let found = null;
    for (const { start, d } of this.#assigned) if (start <= beat && d.saber && [type, EVERY].includes(d.saber.type)) found = { ...found, ...d.saber };
    return found;
  }

  /** Puts everything of a beat in place. Gives the things there are, and the effects over the picture. */
  update(beat, painter) {
    for (const [asset, changes] of this.#materials) {
      const material = this.assets.materialAt(asset);
      if (!material) continue;
      material.reset();
      this.#apply(changes, beat, (type, id, value) => type === 'Keyword' ? material.switch(id, typeof value === 'number' ? value >= 1 : Boolean(value)) : material.change(id, value));
    }
    this.#apply(this.#globals, beat, (type, id, value) => { if (type !== 'Keyword') painter.globals.set(id, value); });

    const things = [];
    for (const made of this.#prefabs) {
      if (beat < made.start || beat >= made.end) { made.thing = null; continue; }
      if (!made.thing) {
        const nodes = this.assets.prefab(made.asset);
        if (!nodes) continue;
        made.thing = new Thing(nodes);
        made.thing.set({ position: made.position, rotation: made.rotation && turn(made.rotation), scale: made.scale });
        made.first = { ...made.thing.root };
      }
      if (made.tracks.length) {
        const v = name => { for (const track of made.tracks) { const value = this.tracks.value(track, name, beat); if (value) return value; } return null; };
        let parent = null;
        for (const track of made.tracks) parent ??= this.parent(track, beat);
        made.thing.set({ position: v('position') ?? v('localPosition') ?? made.first.position, rotation: v('rotation') ?? v('localRotation') ?? made.first.rotation, scale: v('scale') ?? made.first.scale, parent: parent ?? IDENTITY });
      }
      let values = null;
      if (made.thing.moving && made.id) {
        values = new Map();
        for (const [key, list] of this.#animators) if (key.startsWith(made.id + '\n')) { const change = latest(list, beat); if (change) values.set(crc(key.slice(made.id.length + 1)), +now(change, beat)); }
      }
      made.thing.update(this.clock.seconds(beat) - this.clock.seconds(made.start), values);
      things.push(made.thing);
    }
    return { things, blits: this.#blits.filter(b => b.start <= beat && beat < b.end && b.whole) };
  }

  #apply(changes, beat, use) {
    for (const [key, list] of changes) {
      const change = latest(list, beat);
      if (!change) continue;
      const cut = key.indexOf('\n'), type = key.slice(0, cut);
      let value = now(change, beat);
      if (type === 'Texture') value = this.assets.textureAt(value) ?? undefined;
      if (value !== undefined && value !== null) use(type, key.slice(cut + 1), value);
    }
  }
}
