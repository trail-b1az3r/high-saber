// Plays what a map does besides its notes: prefabs that come and go, materials that change, effects over the whole picture.
// All of it is worked out from the beat alone, so any time can be shown at once.
import { crc } from './clip.js';
import { IDENTITY, lightOf, place, times, toLight } from './math.js';
import { Thing } from './scene.js';
import { Points, Tracks, eased, turn } from './values.js';

export const LANE = .6;
const EVERY = 'Both', MAIN = '_Main';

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
  if (type === 'Trigger') return { start, duration, easing, fixed: value !== false };
  if (type === 'Texture' || typeof value === 'boolean' || typeof value === 'number') return { start, duration, easing, fixed: value };
  const size = { Color: 4, Vector: 4 }[type] ?? 1;
  if (Array.isArray(value) && value.every(v => typeof v === 'number') && value.length < size) value = [...value, ...Array(size - value.length).fill(1)];
  return { start, duration, easing, points: new Points(value, size), single: size === 1 };
}
function now(change, beat) {
  if (!change.points) return change.fixed;
  const value = change.duration > 0 ? change.points.at(eased(change.easing, Math.min(1, (beat - change.start) / change.duration))) : change.points.kept(change.start);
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
  #screens = [];
  #cameras = [];
  #looks = new Map();
  #rendering = new Map();
  #hands = [[], []];
  #taken = new Map();

  constructor(custom, clock, assets) {
    this.clock = clock;
    this.assets = assets;
    const definitions = custom.pointDefinitions ?? {}, events = [...custom.customEvents ?? []].filter(e => e?.d).sort((a, b) => a.b - b.b);
    this.definitions = definitions;
    this.tracks = new Tracks(events, definitions, this.problems);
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
        else if (t === 'DestroyTexture') for (const id of [d.id ?? d.name].flat()) { for (const made of open.get(id) ?? []) made.end = Math.min(made.end, b); open.delete(id); }
        // Pictures as big as the screen, or a part of that, which effects keep something in
        else if (t === 'CreateScreenTexture' || t === 'DeclareRenderTexture') { const made = { start: b, end: Infinity, id: d.id ?? d.name, ratio: [d.xRatio || 1, d.yRatio || 1], size: [d.width, d.height], smooth: d.filterMode !== 'Point' }; this.#screens.push(made); add(open, made.id, made); }
        // A second look at the world from the player's eyes, into a picture. It can be of the things on some tracks alone
        else if (t === 'CreateCamera' || t === 'DeclareCullingTexture') {
          const old = t !== 'CreateCamera', made = { start: b, end: Infinity, id: d.id ?? d.name, texture: old ? d.id ?? d.name : d.texture, depth: old ? d.depthTexture && `${d.id ?? d.name}_Depth` : d.depthTexture };
          this.#cameras.push(made);
          add(open, made.id, made);
          for (const [name, value] of Object.entries(old ? { culling: { track: d.track, whitelist: d.whitelist } } : d.properties ?? {})) add(this.#looks, `${made.id}\n${name}`, { start: b, value });
        } else if (t === 'SetCameraProperty') for (const [name, value] of Object.entries(d.properties ?? {})) add(this.#looks, `${d.id ?? MAIN}\n${name}`, { start: b, value });
        else if (t === 'SetRenderingSettings') for (const [name, value] of Object.entries(d.renderSettings ?? {})) add(this.#rendering, name, changing(b, d.duration ?? 0, d.easing, /Color$|^ambientLight$/.test(name) ? 'Color' : name === 'skybox' || name === 'sun' ? 'Texture' : 'Float', value, definitions));
        else if (t === 'Blit') {
          const source = d.source ?? MAIN, to = [d.destination ?? MAIN].flat(), once = !d.duration && !to.includes(MAIN);
          if (d.asset) material();
          // No time at all is one picture, which is about a sixtieth of a second. What such a picture leaves in a texture stays there
          if (d.asset || to.some(name => name !== source)) this.#blits.push({ start: b, end: b + Math.max(d.duration ?? 0, .05), once, asset: d.asset ?? null, source, to, priority: d.priority ?? 0, early: d.order === 'BeforeMainEffect', pass: d.pass === undefined || d.pass === null || d.pass < 0 ? null : d.pass });
        } else if (t === 'AssignObjectPrefab') this.#assigned.push({ start: b, more: d.loadMode === 'Additive', d });
        else if (t === 'AssignPlayerToTrack') { if (!d.target || d.target === 'Root') this.#players.push({ start: b, track: d.track }); else if (/^(?:Left|Right)Hand$/.test(d.target)) this.#hands[+(d.target === 'RightHand')].push({ start: b, track: d.track }); }
        else if (t === 'AssignTrackParent') for (const child of d.childrenTracks ?? []) add(this.#parents, child, { start: b, track: d.parentTrack });
      } catch (e) { this.problems.add(e.message); }
    }
    this.#blits.sort((a, b) => b.early - a.early || b.priority - a.priority);
  }

  #of(asset) { const key = String(asset).toLowerCase(); if (!this.#materials.has(key)) this.#materials.set(key, new Map()); return this.#materials.get(key); }

  get empty() { return !this.#prefabs.length && !this.#blits.length && !this.#assigned.length; }

  /** The names of everything this map takes out of its bundle, in the order it is needed. */
  get wanted() {
    const own = this.#assigned.flatMap(({ d }) => Object.values(d).flatMap(o => o && typeof o === 'object' ? [o.asset, o.anyDirectionAsset, o.debrisAsset, o.trailAsset] : []));
    return [...new Set([...own, ...this.#prefabs.map(p => p.asset), ...this.#blits.map(b => b.asset), ...(this.#rendering.get('skybox') ?? []).map(s => s.fixed)].filter(a => typeof a === 'string'))];
  }

  /** The names of the textures that hold depth. */
  /** Whether the map asks for the depth of the camera. The game only makes it for those. */
  get deep() { return [...this.#looks].some(([key, list]) => key.endsWith('\ndepthTextureMode') && list.some(l => [l.value ?? []].flat().some(m => m !== 'None'))); }

  get depths() { return ['_CameraDepthTexture', ...this.#cameras.map(c => c.depth).filter(Boolean)]; }

  /** The tracks a hand is on. */
  hand(side, beat) { const entry = latest(this.#hands[side], beat); return entry ? [entry.track].flat() : []; }

  /** What a camera shows and how: culling, clearFlags, backgroundColor. */
  #look(id, beat) {
    const v = name => { const list = this.#looks.get(`${id}\n${name}`); return list ? latest(list, beat)?.value ?? null : null; }, culling = v('culling');
    const names = culling && new Set([culling.track ?? []].flat()), known = new Map();
    // Things below others belong to them
    const listed = track => { if (!known.has(track)) { known.set(track, names.has(track)); const above = latest(this.#parents.get(track) ?? [], beat); if (!known.get(track) && above) known.set(track, listed(above.track)); } return known.get(track); };
    return { sees: names ? tracks => tracks.some(listed) === Boolean(culling.whitelist) : null, clear: v('clearFlags'), background: v('backgroundColor') };
  }

  /** The beats at which a picture has to be drawn first, because something at this beat still shows it. */
  missed(beat) {
    const beats = new Set();
    for (const { id, start, end } of this.#screens) {
      if (beat < start || beat >= end) continue;
      let last = null;
      for (const b of this.#blits) if (b.once && b.to.includes(id) && b.start >= start && b.start <= beat && (!last || b.start >= last.start)) last = b;
      if (last && this.#taken.get(id) !== last) { this.#taken.set(id, last); beats.add(last.start); }
    }
    return [...beats].sort((a, b) => a - b);
  }
  forget() { this.#taken.clear(); }

  /** Light from everywhere and fog, where the map sets them. Gives the sky's material. */
  #surround(beat, painter) {
    if (!this.#rendering.size) return null;
    const v = name => { const change = latest(this.#rendering.get(name) ?? [], beat); return change ? now(change, beat) : undefined; }, { globals } = painter;
    const sky = v('ambientSkyColor') ?? v('ambientLight'), flat = v('ambientMode') === 3, light = c => c.slice(0, 3).map(toLight);
    if (sky) {
      const up = light(sky), side = flat ? up : light(v('ambientEquatorColor') ?? sky), down = flat ? up : light(v('ambientGroundColor') ?? sky);
      // As the few numbers shaders take: a middle, how much more there is from above, and how much less from the sides
      const bend = up.map((c, i) => (c + down[i]) / 2 - side[i]);
      ['r', 'g', 'b'].forEach((name, i) => globals.set('unity_SHA' + name, [0, (up[i] - down[i]) / 2, 0, side[i] + bend[i] / 2]).set('unity_SHB' + name, [0, 0, -bend[i] / 2, 0]));
      globals.set('unity_SHC', [...bend.map(c => -c / 2), 0]).set('unity_AmbientSky', [...up, 1]).set('unity_AmbientEquator', [...side, 1]).set('unity_AmbientGround', [...down, 1]);
    } else for (const name of ['unity_SHAr', 'unity_SHAg', 'unity_SHAb', 'unity_SHBr', 'unity_SHBg', 'unity_SHBb', 'unity_SHC', 'unity_AmbientSky', 'unity_AmbientEquator', 'unity_AmbientGround']) globals.delete(name);
    const start = v('fogStartDistance') ?? 0, end = v('fogEndDistance') ?? 300, density = v('fogDensity') ?? .01, way = v('fogMode') ?? (this.#rendering.has('fogEndDistance') || this.#rendering.has('fogStartDistance') ? 1 : 3);
    painter.fog(+(v('fog') ?? 0) > 0 ? { 1: 'FOG_LINEAR', 2: 'FOG_EXP', 3: 'FOG_EXP2' }[Math.round(way)] ?? null : null);
    globals.set('unity_FogColor', painter.word ? lightOf(v('fogColor') ?? [.5, .5, .5, 1]) : [0, 0, 0, 0]).set('unity_FogParams', [density / Math.sqrt(Math.LN2), density / Math.LN2, -1 / (end - start || 1), end / (end - start || 1)]);
    const path = v('skybox');
    return typeof path === 'string' ? this.assets.materialAt(path) : null;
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
        made.thing.tracks = made.tracks;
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
    const there = o => o.start <= beat && beat < o.end;
    return {
      things, blits: this.#blits.filter(b => b.once ? b.start === beat : there(b)), screens: this.#screens.filter(there), sky: this.#surround(beat, painter),
      look: this.#look(MAIN, beat), cameras: this.#cameras.filter(there).map(c => ({ ...c, look: this.#look(c.id, beat) })),
    };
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
