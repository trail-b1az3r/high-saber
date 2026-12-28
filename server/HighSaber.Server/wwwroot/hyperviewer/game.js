// Notes, bombs, walls, chains and arcs on their way to the player, and the sabers that cut them. Everything follows from the time.
import { IDENTITY, facing, inverse, lightOf, place, point, rotate, spin, times } from './math.js';
import { Thing } from './scene.js';
import { slerp, turn } from './values.js';
import { LANE } from './events.js';
import { Recorded, cutsOf, match, mirror } from './play.js';
import { Autoplay, Facing, yawed } from './human.js';
import { Dress, Saber } from './sabers.js';
import { along, curve, strength, strips } from './arcs.js';
import { trickAt } from './replay.js';
import { flown, lifeOf, seenFrom, thrown } from './debris.js';

const SIDES = [[.784, .078, .078], [.157, .557, .824]];
// Degrees around z from a cut straight down. In the game's order: up, down, left, right, and the ones between
const WAYS = [180, 0, -90, 90, -135, 135, -45, 45];
// A note is cut this far in front of the head
export const REACH = 1.05;
// How notes and bombs mirror what is around them, as ArcViewer's materials have it
const METAL = [.65, 5, .1, 0], IRON = [.25, 12, 0, 0];
// Disappearing arrows and ghost notes: arrows start to fade this many metres before the cut, and are gone at the second
const FADE_FROM = 7, FADE_TO = 4.5;
const ARRIVE = .6, ARRIVE_FAR = 60, STILL = [0, 0, 0, 1], ONE = [1, 1, 1], NOWHERE = [0, 0, 0, 0];
const rowOf = y => .25 + LANE * y, topOf = y => .875 * rowOf(y) + .639583;
const laneOf = x => (x - 1.5) * LANE;
const wayOf = o => o.way === 8 || WAYS[o.way] === undefined ? null : (WAYS[o.way] + o.angle) * Math.PI / 180;

/** Splits the chains of a map into their pieces. */
function links(objects) {
  const made = [];
  for (const c of objects) {
    if (c.kind !== 'chain') continue;
    const a = [laneOf(c.x), topOf(c.y)], b = [laneOf(c.tx), topOf(c.ty)], w = wayOf(c), far = Math.hypot(b[0] - a[0], b[1] - a[1]) / 2, m = w === null ? a : [a[0] + Math.sin(w) * far, a[1] - Math.cos(w) * far];
    for (let i = 1; i < c.links; i++) {
      const t = i / (c.links - 1) * c.squeeze, u = 1 - t, at = k => u * u * a[k] + 2 * u * t * m[k] + t * t * b[k], along = k => 2 * u * (m[k] - a[k]) + 2 * t * (b[k] - m[k]);
      const flat = Math.hypot(along(0), along(1)) < 1e-4;
      made.push({ ...c, kind: 'link', time: c.time + (c.end - c.time) * t, spot: [at(0), at(1)], lean: flat ? w ?? 0 : Math.atan2(along(0), -along(1)), cut: { x: Math.round(c.x + (c.tx - c.x) * t), y: Math.round(c.y + (c.ty - c.y) * t), d: 8 } });
    }
  }
  return made;
}

/** How the arrow or dot of a note shines. As in ArcViewer: half as deep a colour as the note's, half as bright again, and a little light from around. */
export function signOf([r, g, b]) {
  const most = Math.max(r, g, b);
  if (most <= 0) return [1.5, 1.5, 1.5, 1];
  const hue = deep => [r, g, b].map(v => 1 - (1 - v / most) * deep), own = hue(.5), body = lightOf(hue(.05).map(v => v * .75));
  return [...own.map((v, i) => v * 1.5 + body[i] * .25), 1];
}

export class Game {
  #dynamic = new Map();
  #followed = {};
  /** The headset the player wears, as a mesh, and whether it is seen. */
  headset = null;
  outside = false;
  /** Whether who looks from the player's eyes sees the player's arms and legs. */
  within = false;
  /** In first person, the avatar's body up to the neck too. */
  torso = false;
  /** The player's own avatar, and whether it is shown. */
  avatar = null;
  dressed = true;
  constructor({ map, replay, shapes, events, assets, sabers, tricks }) {
    this.tricks = tricks ?? null;
    Object.assign(this, { map, replay, shapes, events, assets });
    const mods = new Set((replay?.info.modifiers ?? '').split(',')), { objects } = map;
    this.small = mods.has('SC') ? .5 : 1;
    this.ghost = mods.has('GN');
    this.vanish = this.ghost || mods.has('DA');
    if (replay?.info.leftHanded) mirror(objects);
    this.objects = [...objects.filter(o => o.kind !== 'chain' && !(o.kind === 'wall' && mods.has('NO')) && !(o.kind === 'bomb' && mods.has('NB'))), ...links(objects)].sort((a, b) => a.time - b.time);
    this.lost = replay ? match(this.objects, replay) : 0;
    // Ghost notes still shows the first notes whole
    this.opens = this.objects.find(o => o.kind === 'note' && !o.fake && !o.idle)?.time;
    for (const o of this.objects) {
      // Notes the replay doesn't know about are cut on time, so that nothing piles up
      o.gone = o.fake || o.idle && !replay || o.kind === 'wall' || o.kind === 'arc' ? Infinity : replay ? o.hit ? o.hit.event === 'miss' ? Infinity : o.hit.time : o.kind === 'bomb' ? Infinity : o.time : o.kind === 'bomb' ? Infinity : o.time;
      if (mods.has('NA') && o.kind === 'note') o.way = 8;
      if (o.gone === Infinity) o.last = (o.kind === 'wall' ? o.time + o.lasts : o.end ?? o.time) + o.half;
      o.first = o.time - o.half - ARRIVE;
    }
    // The halves of a note are there until about the next one
    let next = Infinity;
    for (const o of [...this.objects].reverse()) {
      if (o.kind !== 'note' && o.kind !== 'link') { if (o.gone < Infinity) o.last = o.gone; continue; }
      if (o.gone === Infinity) continue;
      o.next = Math.min(2, this.#after(o, next));
      o.lives = lifeOf(o.next);
      o.last = o.gone + o.lives;
      next = o;
    }
    this.starts = [...this.objects].sort((a, b) => a.first - b.first);
    this.longest = this.objects.reduce((most, o) => Math.max(most, o.last - o.first), 1);
    const own = map.lights.colors ?? {};
    this.colors = [own.left ?? SIDES[0], own.right ?? SIDES[1]];
    this.sabers = [sabers?.left, sabers?.right].map((parts, i) => parts?.length ? new Saber(shapes, parts, this.colors[i], sabers.meshes, sabers.pictures) : null);
    // The player's own notes and bombs, for each hand. What their preset leaves out stays the game's
    this.dress = this.colors.map((color, side) => Object.fromEntries(Object.entries((side ? sabers?.rightNotes : null) ?? sabers?.notes ?? {}).map(([name, parts]) => [name, new Dress(shapes, parts, sabers.meshes, color)]).filter(([, dress]) => !dress.empty)));
    // Notes with a dot can have their own, which can also be the game's
    this.dotted = [sabers?.notes, sabers?.rightNotes ?? sabers?.notes].map(notes => Boolean(notes?.dotNote));
    this.wall = own.wall ?? [1, .1, .1];
    this.player = replay?.times.length ? new Recorded(replay) : this.#human();
    this.trails = [0, 1].map(() => shapes.band(18));
  }

  /** Seconds from a note to the one after it, which is not the one beside it. */
  #after(o, later) {
    if (later === Infinity) return 2;
    if (later.time - o.time < .001) return later.next;
    return later.time - o.time;
  }

  /** When the map's notes are to be cut, for the sound of it. The replay only says which sound, and which bombs were hit. */
  get cuts() {
    // A miss sounds like a bad cut. Without a replay, every cut is on time
    const EARLY = .05, kind = o => o.kind === 'bomb' ? 'bomb' : o.hit && o.hit.event !== 'good' ? 'bad'
      : `Hit${o.hit && o.time - o.hit.time > EARLY ? 'Short' : 'Long'}${o.side ? 'Right' : 'Left'}`;
    return this.objects.filter(o => !o.fake && !o.idle && (o.kind === 'note' || o.kind === 'link' || o.kind === 'bomb' && o.hit))
      .map(o => ({ time: o.time, kind: kind(o) })).sort((a, b) => a.time - b.time);
  }

  /** Somebody to play a map that nobody has played here. */
  #human() {
    const { clock } = this.map, { tracks } = this.events, EYES = [0, 1.7, 0], moved = o => o.tracks.length || Object.keys(o.moves).length || o.world;
    // As the player has it, who may have been moved by the map
    const own = (p, beat) => { const m = this.events.player(beat); return m ? point(inverse(m), p) : p; };
    const see = (o, time) => { const beat = clock.beat(time), at = this.where(o, time, beat, EYES); o.looks = undefined; return { at, beat, spot: own(point(at.parent, at.position), beat) }; };
    const alive = (o, beat) => o.tracks.every(t => (tracks.value(t, 'interactable', beat) ?? tracks.path(t, 'interactable', beat, .5) ?? [1])[0] > 0);
    const near = ([x, y, z]) => Math.abs(x) <= 1.6 && y >= .2 && y <= 2.6 && Math.abs(z - REACH) <= .4;
    const real = this.objects.filter(o => !o.fake && !o.idle && alive(o, clock.beat(o.time)));

    // First which way the notes come from, as everything else is seen from there
    const played = real.filter(o => o.kind === 'note').map(o => {
      const lane = [laneOf(o.x), topOf(o.y), REACH];
      if (!moved(o)) return { o, spot: lane, point: lane, angle: 0 };
      const { at, beat, spot } = see(o, o.time), from = own(point(at.parent, [0, 0, 0]), beat), ahead = own(point(at.parent, rotate(at.world ?? STILL, [0, 0, 1])), beat), angle = Math.atan2(ahead[0] - from[0], ahead[2] - from[2]), turned = Number.isFinite(angle) ? rotate(yawed(-angle), spot) : spot;
      // Too far for an arm: then as if it had come the usual way
      return near(turned) ? { o, spot, point: point(at.parent, at.position), angle } : { o, spot: lane, point: lane, angle: 0 };
    });
    const ways = new Facing(played.map(p => ({ time: p.o.time, angle: p.angle }))), before = (p, time) => ways.still ? p : rotate(yawed(-ways.at(time)), p);
    const notes = played.map(({ o, spot, point }) => {
      const w = wayOf(o), seen = [];
      for (const early of [.75, .5, .28]) {
        const { at, spot } = see(o, o.time - early), [x, y, z] = before(spot, o.time - early);
        if (at.shown > .1 && o.time - early > o.first && Number.isFinite(x + y + z) && Math.hypot(x, z) > .5) seen.push([early, Math.atan2(x, z), Math.atan2(EYES[1] - y, Math.hypot(x, z))]);
      }
      return { time: o.time, side: o.side, spot: before(spot, o.time), point, seen, kind: o.chained ? 4 : 1, way: w === null ? null : [Math.sin(w), -Math.cos(w)] };
    });

    const walls = [], bombs = [];
    let looks = 60000;
    for (const o of real) {
      if (o.kind === 'bomb') {
        const lane = [laneOf(o.x), topOf(o.y), REACH];
        if (!moved(o)) { bombs.push({ time: o.time, spot: lane, speed: o.njs }); continue; }
        const now = see(o, o.time), spot = before(now.spot, o.time);
        if (now.at.shown > .1 && Math.abs(spot[0]) < 2 && spot[1] > -.5 && spot[1] < 3 && Math.abs(spot[2] - REACH) < 1) bombs.push({ time: o.time, spot, speed: Math.max(1, (spot[2] - before(see(o, o.time + .04).spot, o.time + .04)[2]) / .04) });
      } else if (o.kind === 'wall' && !(moved(o) || !ways.still)) {
        const left = (o.x - 2) * LANE, low = o.free ? rowOf(o.y) - .15 : Math.max(0, .1 + o.y * LANE), high = low + (o.free ? o.high * LANE : Math.min(o.high * LANE, 3.1 - low));
        if (!(o.wide > 0 && o.lasts >= 0) || high <= 1 || low >= 1.95 || left > 1.3 || left + o.wide * LANE < -1.3) continue;
        const late = REACH / o.njs;
        walls.push({ from: o.time + late * .6, to: o.time + o.lasts + late * 1.2, left, right: left + o.wide * LANE, low, high });
      } else if (o.kind === 'wall') {
        // One that goes its own way: what of it is around the head, moment by moment
        for (let time = o.first; time <= o.last && looks > 0; time += .05, looks--) {
          const { at, beat } = see(o, time), [w, h, l] = at.middle;
          if (at.shown <= .1 || o.tracks.length && !alive(o, beat)) continue;
          const matrix = times(at.parent, place(at.position, at.rotation, at.scale)), corners = [0, 1, 2, 3, 4, 5, 6, 7].map(i => before(own(point(matrix, [i & 1 ? w / 2 : -w / 2, i & 2 ? h : 0, i & 4 ? l : 0]), beat), time)), part = [];
          if (corners.every(c => c[2] > .25) || corners.every(c => c[2] < -.25) || !corners.flat().every(Number.isFinite)) continue;
          for (const c of corners) if (Math.abs(c[2]) <= .25) part.push(c);
          corners.forEach((a, i) => { for (const bit of [1, 2, 4]) if (!(i & bit)) { const b = corners[i | bit]; for (const z of [-.25, .25]) if ((a[2] - z) * (b[2] - z) < 0) { const t = (z - a[2]) / (b[2] - a[2]); part.push(a.map((v, k) => v + (b[k] - v) * t)); } } });
          const range = k => [Math.min(...part.map(p => p[k])), Math.max(...part.map(p => p[k]))], [left, right] = range(0), [low, high] = range(1);
          if (right - left > .02 && high - low > .02 && right > -1.3 && left < 1.3 && high > .9 && low < 1.95) walls.push({ from: time, to: time, left, right, low, high });
        }
      }
    }
    walls.sort((a, b) => a.from - b.from);
    const player = new Autoplay(notes, walls, bombs, ways);
    this.cutsMade = cutsOf(player, notes);
    return player;
  }

  /** A pose where the map has moved the player to. */
  carried(pose, beat) {
    const m = this.events.player(beat);
    if (!m) return pose;
    const way = facing([m[8], m[9], m[10]], [m[4], m[5], m[6]]);
    return { ...pose, position: point(m, pose.position), rotation: spin(way, pose.rotation) };
  }
  #pose(time) {
    const pose = this.#tricked(this.player.at(time), time), beat = this.map.clock.beat(time);
    return this.events.player(beat) ? { head: this.carried(pose.head, beat), left: this.carried(pose.left, beat), right: this.carried(pose.right, beat) } : pose;
  }

  #height(time) {
    if (!this.replay) return 0;
    const tall = this.replay.heights.findLast(h => h.time <= time)?.height ?? this.replay.info.height;
    return tall > 0 ? Math.max(-.2, Math.min(.6, (tall - 1.8) * .5)) : 0;
  }

  /** A track's or an object's own animation, all together. */
  #moves(o, beat, life) {
    const { tracks } = this.events, v = name => {
      const found = [];
      if (o.moves[name]) found.push(o.moves[name].at(life));
      else for (const t of o.tracks) { const p = tracks.path(t, name, beat, life); if (p) found.push(p); }
      for (const t of o.tracks) { const p = name === 'definitePosition' ? null : tracks.value(t, name, beat); if (p) found.push(p); }
      return found;
    };
    const sum = list => list.length ? list.reduce((a, b) => a.map((n, i) => n + b[i])) : null, all = (list, use, none) => list.length ? list.reduce(use) : none, product = (a, b) => a.map((n, i) => n * b[i]);
    let parent = null;
    for (const t of o.tracks) parent ??= this.events.parent(t, beat);
    return { offset: sum(v('offsetPosition')), definite: sum(v('definitePosition')), world: all(v('offsetWorldRotation'), spin, null), local: all(v('localRotation'), spin, null), scale: all(v('scale'), product, null), shown: all(v('dissolve'), product, [1])[0], arrow: all(v('dissolveArrow'), product, [1])[0], color: v('color').at(-1) ?? null, parent };
  }

  /** Where an object is: its matrix, and how much of it shows. */
  where(o, time, beat, head) {
    let life = (time - o.time + o.half) / (2 * o.half + (o.kind === 'wall' ? o.lasts : 0));
    const own = o.tracks.length || Object.keys(o.moves).length;
    if (own) for (const t of o.tracks) { const set = this.events.tracks.value(t, 'time', beat); if (set) life = set[0]; }
    const inside = Math.max(0, Math.min(1, life)), m = own ? this.#moves(o, beat, inside) : null;
    const flight = own ? (life * (2 * o.half + (o.kind === 'wall' ? o.lasts : 0)) - o.half) : time - o.time, plane = REACH + head[2] * Math.max(0, Math.min(1, (flight + o.half) / o.half));
    let z = plane - flight * o.njs;
    if (flight < -o.half) z = plane + o.half * o.njs + (-o.half - flight) / ARRIVE * ARRIVE_FAR;
    const rise = o.jumpY ??= this.#height(o.time), size = m?.scale ? m.scale.map(v => v * (o.kind === 'wall' ? 1 : this.small)) : [this.small, this.small, this.small];
    let position, rotation = STILL, middle = null, lane = null;
    if (o.kind === 'wall') {
      const wide = o.wide * LANE, low = o.free ? rowOf(o.y) - .15 : Math.max(0, .1 + o.y * LANE), high = o.free ? o.high * LANE : Math.min(o.high * LANE, 3.1 - low), long = o.long !== undefined && o.long !== null ? o.long * LANE : Math.max(.05, o.lasts * o.njs);
      position = [(o.x - 2) * LANE + wide / 2, low + rise, z];
      middle = [Math.max(.01, Math.abs(wide)), Math.max(.01, Math.abs(high)), Math.max(.01, Math.abs(long))];
    } else {
      const x = o.spot ? o.spot[0] : laneOf(o.x), top = (o.spot ? o.spot[1] : topOf(o.y)) + rise, bottom = rowOf(o.kind === 'link' ? 0 : o.from ?? o.y) + rise, back = Math.max(-1.6, Math.min(1.6, flight / o.half));
      const y = o.gravity ? flight < -o.half ? bottom : top - (top - bottom) * back * back : rowOf(o.y) + rise;
      position = [x, y, z];
      const w = o.kind === 'link' ? o.lean : o.kind === 'bomb' ? null : wayOf(o), end = w === null ? (o.angle ? turn([0, 0, o.angle]) : STILL) : [0, 0, Math.sin(w / 2), Math.cos(w / 2)], t = Math.max(0, Math.min(1, (flight + o.half) / (2 * o.half)));
      rotation = t < .125 ? slerp(STILL, end, Math.sin(t * 4 * Math.PI)) : end;
      if (!o.still && o.kind !== 'bomb' && t > 0) {
        const up = rotate(rotation, [0, 1, 0]), eye = [head[0], head[1] + (y - head[1]) * .8, head[2]], look = position.map((v, i) => v - eye[i]);
        // Once it is close it keeps the way it looks
        if (t < .5) rotation = slerp(rotation, facing(look, up), t * 2); else if (o.looks) rotation = o.looks;
        if (t < .5 && t > .4) o.looks = rotation;
      }
    }
    lane = position;
    if (m) {
      const shift = m.offset?.map(v => v * LANE) ?? [0, 0, 0];
      if (m.definite) { const [x, y] = o.kind === 'wall' ? position : [position[0], rowOf(o.y)]; position = [x + m.definite[0] * LANE, y + m.definite[1] * LANE, m.definite[2] * LANE]; }
      position = position.map((v, i) => v + shift[i]);
    }
    if (o.turned) rotation = spin(turn(o.turned), rotation);
    if (m?.local) rotation = spin(m.local, rotation);
    let world = o.world ? turn(o.world) : null;
    if (m?.world) world = world ? spin(world, m.world) : m.world;
    if (world) { position = rotate(world, position); rotation = spin(world, rotation); }
    return { position, rotation, scale: size, middle, world, lane, parent: m?.parent ?? IDENTITY, shown: m?.shown ?? 1, arrow: m?.arrow ?? 1, color: m?.color ?? o.color, life };
  }

  #put(painter, material, mesh, matrix, own, order = 0) {
    painter.put({ material, mesh, part: { start: 0, count: mesh.count }, matrix, order, far: matrix[14], own });
  }

  #prefabs(painter, o, kind, at, color, extra, debris) {
    if (!o.tracks.length || !this.assets) return false;
    const paths = this.events.prefabsFor(kind, o.tracks, this.beat, o.way === 8, debris);
    if (!paths) return false;
    for (const path of paths) {
      const nodes = this.assets.prefab(path);
      if (!nodes) continue;
      const key = `${path}\n${debris ?? ''}`, things = o.things ??= new Map();
      if (!things.has(key)) things.set(key, new Thing(nodes));
      const thing = things.get(key);
      // It keeps its own size and place inside the note
      thing.set({ parent: times(at.parent, place(at.position, at.rotation, at.scale)) });
      thing.own = new Map([['_Color', [...lightOf(color).slice(0, 3), 1]], ['_Cutout', 1 - at.shown], ...extra ?? []]);
      thing.update(this.time - o.first);
      painter.add(thing);
    }
    return true;
  }

  add(painter, time, beat, calm) {
    this.time = time;
    this.beat = beat;
    const { shapes, starts } = this, pose = this.#pose(time), head = (this.player.within ?? this.player.at).call(this.player, time).head.position;
    let low = 0, high = starts.length;
    while (low < high) { const m = low + high >> 1; if (starts[m].first < time - this.longest) low = m + 1; else high = m; }
    for (let i = low; i < starts.length && starts[i].first <= time; i++) {
      const o = starts[i];
      painter.tracks = o.tracks;
      if (o.last < time) { o.things = null; continue; }
      if (time > o.gone) { this.#debris(painter, o, time); continue; }
      const at = this.where(o, time, beat, head);
      if (at.shown <= 0 || o.fake && at.life > 1 && o.kind !== 'arc') continue;
      if (this.vanish && (o.kind === 'note' || o.kind === 'link')) at.arrow *= Math.max(0, Math.min(1, ((o.time - time) * o.njs - FADE_TO) / (FADE_FROM - FADE_TO)));
      this.#one(painter, o, at, calm);
    }
    // From inside, the head and chest would be in the way
    if (this.avatar && this.dressed && (this.outside || this.within)) { this.avatar.within = !this.outside; this.avatar.torso = this.torso; this.avatar.add(painter, time, this.player.at(time), this.events.player(beat) ?? IDENTITY); }
    if (this.outside && this.headset) { painter.tracks = []; this.#put(painter, shapes.worn, this.headset, place(pose.head.position, pose.head.rotation, ONE), new Map()); }
    this.#sabers(painter, pose, time, beat);
  }

  #one(painter, o, at) {
    const { shapes } = this, base = at.color ?? this.colors[o.side] ?? [.05, .05, .06], light = lightOf(base), cutout = 1 - at.shown;
    if (o.kind === 'arc') return this.#arc(painter, o, at, base);
    const matrix = times(at.parent, place(at.position, at.rotation, at.scale));
    if (o.kind === 'wall') {
      // Walls stand on their front edge
      const [w, h, l] = at.middle, whole = times(matrix, place([0, h / 2, l / 2], STILL, [w, h, l])), color = lightOf(at.color ?? this.wall);
      if (shapes.arc) {
        const own = new Map([['_Color', color], ['_Cutout', cutout]]);
        this.#put(painter, shapes.arc.edges, shapes.unit, whole, own);
        return this.#put(painter, shapes.arc.glass, shapes.unit, whole, own);
      }
      return this.#put(painter, shapes.glass, shapes.unit, whole, new Map([['_Color', [color[0], color[1], color[2], 0]], ['_Cutout', cutout]]));
    }
    if (o.kind === 'bomb') {
      if (this.#prefabs(painter, o, 'bombNotes', at, base)) return;
      if (this.dress[0].bomb) return this.dress[0].bomb.show((...what) => this.#put(painter, ...what), matrix, this.time, base, cutout);
      const arc = this.shapes.arc;
      return this.#put(painter, arc?.body ?? shapes.body, arc?.bomb ?? shapes.bomb, matrix, new Map([['_Color', at.color ? [...light.slice(0, 3), 0] : [.018, .018, .022, 0]], ['_CutPlane', NOWHERE], ['_Shine', arc ? IRON : [2.5, 1, 0, 0]], ['_Cutout', cutout]]));
    }
    if (this.#prefabs(painter, o, o.kind === 'link' ? 'burstSliderElements' : o.chained ? 'burstSliders' : 'colorNotes', at, base)) return;
    const dress = this.dress[o.side] ?? {}, own = this.#own(o), sign = o.kind === 'link' ? null : dress[o.way === 8 ? 'dot' : 'arrow'], show = (what, hidden) => what.show((...it) => this.#put(painter, ...it), matrix, this.time, base, hidden);
    if (this.ghost && o.time !== this.opens) { /* No body, only the arrow */ }
    else if (own) show(own, cutout);
    else { const arc = this.shapes.arc; this.#put(painter, arc?.body ?? shapes.body, o.kind === 'link' ? arc?.link ?? shapes.link : o.chained ? arc?.head ?? shapes.head : arc?.note ?? shapes.cube, matrix, new Map([['_Color', [light[0], light[1], light[2], 0]], ['_CutPlane', NOWHERE], ['_Shine', arc ? METAL : [1, 1, 0, 0]], ['_Cutout', cutout]])); }
    if (sign) return show(sign, 1 - at.arrow * at.shown);
    // A preset's link has all it needs
    if (own && o.kind === 'link') return;
    const arc = this.shapes.arc;
    this.#put(painter, shapes.flat, o.kind === 'link' ? shapes.spot : o.way === 8 ? arc?.dot ?? shapes.dot : arc?.arrow ?? shapes.arrow, matrix, new Map([['_Color', [1.2, 1.2, 1.2, .3]], ['_Glow', 1], ['_Sign', signOf(base)], ['_Cutout', 1 - at.arrow * at.shown]]));
  }

  /** What the player's preset has for the body of a note. */
  #own(o) { return this.dress[o.side]?.[o.kind === 'link' ? 'link' : o.chained ? 'head' : o.way === 8 && this.dotted[o.side] ? 'dotNote' : 'note']; }

  /** The two halves of a note after its cut. */
  #debris(painter, o, time) {
    if (o.kind === 'bomb' || !(o.gone < Infinity)) return;
    if (!o.cutAt) {
      const pose = this.#pose(o.gone), at = this.where(o, o.gone, this.map.clock.beat(o.gone), pose.head.position), hand = o.side ? 'right' : 'left', before = this.#pose(o.gone - .02), after = this.#pose(o.gone + .02);
      const tip = p => { const f = rotate(p[hand].rotation, [0, 0, .8]); return p[hand].position.map((v, i) => v + f[i]); };
      const blade = rotate(pose[hand].rotation, [0, 0, 1]), swing = tip(after).map((v, i) => v - tip(before)[i]);
      let normal = o.hit?.cut?.normal ?? [blade[1] * swing[2] - blade[2] * swing[1], blade[2] * swing[0] - blade[0] * swing[2], blade[0] * swing[1] - blade[1] * swing[0]];
      const l = Math.hypot(...normal);
      normal = l > 1e-5 ? normal.map(v => v / l) : [1, 0, 0];
      const back = ([x, y, z, w]) => [-x, -y, -z, w], here = rotate(back(at.rotation), normal), through = o.hit?.cut ? rotate(back(at.rotation), o.hit.cut.point.map((v, i) => v - at.position[i])) : [0, 0, 0];
      const reach = Math.max(-.15, Math.min(.15, here[0] * through[0] + here[1] * through[1] + here[2] * through[2])), cut = o.hit?.cut, moves = at.world ? rotate(at.world, [0, 0, -o.njs]) : [0, 0, -o.njs];
      const parts = thrown({ normal, swing: cut?.direction ?? swing, speed: cut?.speed ?? Math.hypot(...swing) / .04, moves, height: at.position[1], next: o.next, seed: o.time * 7 + o.side });
      o.cutAt = { at, normal, here, reach, parts };
    }
    const { at, normal, here, reach, parts } = o.cutAt, t = time - o.gone, base = at.color ?? this.colors[o.side], light = lightOf(base), gone = Math.max(0, t / o.lives * 2 - 1) ** 1.5, arc = this.shapes.arc;
    for (const part of parts) {
      const { half } = part, now = flown(part, { ...at, normal, size: at.scale[0] }, t), plane = [here[0] * half, here[1] * half, here[2] * half, -reach * half], matrix = times(at.parent, place(now.position, now.rotation, at.scale)), where = { ...at, ...now, shown: at.shown * (1 - gone) * (this.eye ? seenFrom(this.eye, [matrix[12], matrix[13], matrix[14]]) : 1) }, hidden = 1 - where.shown;
      if (hidden >= 1) continue;
      if (this.#prefabs(painter, o, o.kind === 'link' ? 'burstSliderElements' : o.chained ? 'burstSliders' : 'colorNotes', where, base, [['_CutPlane', plane]], 'half' + half)) continue;
      const own = this.#own(o);
      if (own) { own.show((...what) => this.#put(painter, ...what), matrix, time, base, hidden, plane); continue; }
      this.#put(painter, arc?.half ?? this.shapes.half, o.kind === 'link' ? arc?.link ?? this.shapes.link : o.chained ? arc?.head ?? this.shapes.head : arc?.note ?? this.shapes.cube, matrix, new Map([['_Color', [light[0], light[1], light[2], 0]], ['_CutPlane', plane], ['_Shine', arc ? METAL : [1, 1, 0, 0]], ['_Cutout', hidden]]));
    }
  }

  /** Finds the notes an arc hangs on. Those it has no note for can be at the end of a chain. */
  #hang(o) {
    const near = (a, time, x, y) => Math.abs(a.time - time) < .002 && a.x === x && a.y === y && !a.fake === !o.fake, notes = this.objects.filter(n => n.kind === 'note' && n.side === o.side), chained = this.map.objects.some(c => c.kind === 'chain' && c.side === o.side && Math.abs(c.end - o.time) < .002 && c.tx === o.x && c.ty === o.y);
    const head = notes.find(n => near(n, o.time, o.x, o.y)), tail = notes.find(n => near(n, o.end, o.tx, o.ty)), long = Math.max(.0001, (o.end - o.time) * o.njs);
    const made = along(curve({ from: [laneOf(o.x), topOf(o.y)], to: [laneOf(o.tx), topOf(o.ty)], long, way: o.way, tway: o.tway, angle: head?.angle ?? 0, tangle: tail?.angle ?? 0, m: o.m, tm: o.tm, mid: o.mid, lane: o.x === o.tx, head: Boolean(head || chained), tail: Boolean(tail) }), long >= 15 ? 160 : long >= 5 ? 90 : 50);
    const seed = Math.sin(o.time * 12.9898 + o.end * 4.1414 + o.x * 78.233 + o.y * 39.425) * 43758.5453;
    return { mesh: strips(this.shapes.gpu, made), long, curve: made.long, rises: o.gravity ? [topOf(o.y) - rowOf(head?.from ?? o.y), topOf(o.ty) - rowOf(tail?.from ?? o.ty)] : [0, 0], ends: [head || chained ? .4 : 1, tail ? .4 : 1], alone: !head && !chained, hit: head?.hit, pulled: Boolean(head) || !chained, shift: seed - Math.floor(seed) };
  }

  /** Where a hand has just been, which arcs follow: 0.7 along the blade, and a little behind it. */
  #follow(side) {
    if (this.#followed.time !== this.time) this.#followed = { time: this.time };
    return this.#followed[side] ??= (() => {
      const step = .02, last = Math.floor(this.time / step), spot = t => { const p = this.#pose(t)[side ? 'right' : 'left']; return rotate(p.rotation, [0, 0, .7]).map((v, i) => v + p.position[i]); };
      let now = spot((last - 16) * step), before = now;
      for (let k = last - 15; k <= last; k++) { const p = spot(k * step); before = now; now = now.map((v, i) => v + (p[i] - v) / 4); }
      return before.map((v, i) => v + (now[i] - v) * (this.time / step - last));
    })();
  }

  #arc(painter, o, at, base) {
    const own = o.ribbon ??= this.#hang(o), { time } = this, lasts = Math.max(.0001, o.end - o.time), missed = own.hit && own.hit.event !== 'good' ? own.hit.time : null;
    const bright = strength({ since: time - o.time, half: o.half, lasts, missed: missed === null ? null : time - missed, alone: own.alone }), clear = (base[3] ?? 1) * bright * at.shown;
    if (clear <= 0) return;
    // Maps can move and turn it as a whole
    const back = at.world ? rotate([-at.world[0], -at.world[1], -at.world[2], at.world[3]], at.position) : at.position, rise = o.jumpY ?? 0;
    const matrix = times(at.parent, times(place([0, 0, 0], at.world ?? STILL, ONE), place([back[0] - at.lane[0], back[1] - at.lane[1] + rise, back[2]], STILL, ONE)));
    const pulled = own.pulled && time < o.end && time >= (missed === null ? own.hit?.time ?? o.time : missed + 1.3), saber = pulled ? point(inverse(matrix), this.#follow(o.side)) : [0, 0, 1000];
    const run = v => v - Math.floor(v);
    this.#put(painter, this.shapes.ribbon, own.mesh, matrix, new Map([['_Color', [...lightOf(base.slice(0, 3).map(v => v * bright)).slice(0, 3), clear]], ['_Saber', [...saber, pulled ? 1 : 0]], ['_Flight', [time - o.time + o.half, o.njs, o.half, own.long]],
      ['_Rise', [...own.rises, own.curve, o.tracks.length || at.world ? 0 : 1]], ['_Ends', [...own.ends, own.shift, 1]], ['_Run', [run(time * 1.8), run(time * .17), 0, 0]]]));
  }

  /** A saber thrown or spun by a trick mod is where the recording saw it, not in the hand */
  #tricked(pose, time) {
    if (!this.tricks) return pose;
    const left = trickAt(this.tricks.left, time), right = trickAt(this.tricks.right, time);
    return left || right ? { ...pose, left: left ?? pose.left, right: right ?? pose.right } : pose;
  }

  #sabers(painter, pose, time, beat) {
    const { shapes } = this;
    ['left', 'right'].forEach((name, side) => {
      painter.tracks = this.events.hand(side, beat);
      const { position, rotation } = pose[name], light = lightOf(this.colors[side]), given = this.assets && this.events.saberFor(side ? 'Right' : 'Left', beat), matrix = place(position, rotation, ONE);
      const nodes = given?.asset ? this.assets.prefab(given.asset) : null;
      if (nodes) {
        const made = this.#dynamic.get(name)?.nodes === nodes ? this.#dynamic.get(name) : { nodes, thing: new Thing(nodes) };
        this.#dynamic.set(name, made);
        made.thing.set({ parent: matrix });
        made.thing.own = new Map([['_Color', light]]);
        made.thing.update(time);
        painter.add(made.thing);
      } else if (this.sabers[side]) {
        // The map's own sabers come first, as they belong to what it shows
        this.sabers[side].show((...what) => this.#put(painter, ...what), matrix, time, t => this.#pose(t)[name], painter.position);
        if (!this.sabers[side].game) return;
      }
      if (!nodes) {
        this.#put(painter, shapes.body, shapes.handle, matrix, new Map([['_Color', [.02, .02, .025, 0]], ['_CutPlane', NOWHERE], ['_Shine', [1, 1, 0, 0]]]));
        this.#put(painter, shapes.flat, shapes.blade, matrix, new Map([['_Color', [light[0] * 1.6 + .35, light[1] * 1.6 + .35, light[2] * 1.6 + .35, .8]]]));
      }
      const band = this.trails[side], steps = band.points.length / 6 - 1, long = given?.trailDuration ?? .1, own = given?.trailAsset ? this.assets.materialAt(given.trailAsset) : null, top = given?.trailTopPos ?? [0, 0, .99], bottom = given?.trailBottomPos ?? [0, 0, .5];
      if (given && 'trailAsset' in given && !own) return;
      for (let i = 0; i <= steps; i++) {
        const p = i ? this.#pose(time - i / steps * long)[name] : pose[name], put = (at, k) => { const r = rotate(p.rotation, at); band.points.set([p.position[0] + r[0], p.position[1] + r[1], p.position[2] + r[2]], (i * 2 + k) * 3); }, fade = (1 - i / steps) ** 1.5;
        put(top, 0);
        put(bottom, 1);
        band.tints.set([light[0], light[1], light[2], .4 * fade], i * 8);
        band.tints.set([light[0], light[1], light[2], .04 * fade], i * 8 + 4);
      }
      band.save();
      this.#put(painter, own ?? shapes.shine, band, IDENTITY, new Map([['_Color', own ? light : [1, 1, 1, 1]]]));
    });
  }
}
