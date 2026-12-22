// Plays a map the way a person would: arms that wind up, whip through the note and follow through, and a body that leans, ducks and never stands quite still.
// The speeds and angles are those of real replays: a tip passes a note at about 38 m/s, after 100 to 140 degrees of swing and with 90 to 120 to follow.
import { spin } from './math.js';

const clamp = (v, low = 0, high = 1) => Math.max(low, Math.min(high, v));
const add = (a, b, k = 1) => a.map((v, i) => v + b[i] * k), mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t), dot = (a, b) => a.reduce((sum, v, i) => sum + v * b[i], 0);
/** Between -1 and 1, and always the same for the same numbers: the same map is played the same way every time. */
const chance = (a, b) => { const v = Math.sin(a * 127.1 + b * 311.7) * 43758.5453; return (v - Math.floor(v)) * 2 - 1; };

// Seconds and radians of a swing with all the time it wants
const QUICK = .115, BEFORE = 2.05, AFTER = 1.7, FASTEST = 34, WIDEST = 2.75;
// From one swing straight into the next below this. Above the other, there is time to let go a little, but never to go back to the middle
const FLOW = .36, REST = .75, LEAD = .012;
const EYES = 1.7, STEP = .05, ROOM = .24, FAR = .95;

// What an arm does with each way to cut, measured in real replays. For a right hand, every 45 degrees from a cut to the right, over up:
// how far the cut leans to the left of where the arrow points, and how the wrist is rolled
const LEANS = [.24, .06, -.24, -.2, .3, .06, -.1, -.24], ROLLS = [-.3, -.8, -1.25, -1.15, -.25, -.65, -1.3, -1.7];
const ofWay = (list, [x, y], out) => { const at = (Math.atan2(y, x * out) / (Math.PI / 4) + 8) % 8, i = Math.floor(at); return out * (list[i % 8] + (list[(i + 1) % 8] - list[i % 8]) * (at - i)); };

/** How much an arm lets go in a break of this many seconds, as real players do: a tenth in one second, a third in five. */
const letGo = gap => clamp(.11 * Math.log2(gap / .5), 0, .38);

/** A line through keys { time, at, speed, pull } without a kink: place, speed and acceleration all go on smoothly. */
class Line {
  constructor(keys) {
    this.keys = keys;
  }
  at(time) {
    const { keys } = this;
    let low = 0, high = keys.length;
    while (low < high) { const m = low + high >> 1; if (keys[m].time <= time) low = m + 1; else high = m; }
    if (low === 0) return keys[0].at;
    if (low === keys.length) return keys.at(-1).at;
    const a = keys[low - 1], b = keys[low], T = b.time - a.time, t = (time - a.time) / T, t2 = t * t, t3 = t2 * t, t4 = t3 * t, t5 = t4 * t;
    const h = 10 * t3 - 15 * t4 + 6 * t5, va = t - 6 * t3 + 8 * t4 - 3 * t5, vb = -4 * t3 + 7 * t4 - 3 * t5, pa = (t2 - 3 * t3 + 3 * t4 - t5) / 2, pb = (t3 - 2 * t4 + t5) / 2;
    return a.at.map((p, i) => p + (b.at[i] - p) * h + (a.speed[i] * va + b.speed[i] * vb) * T + (a.pull[i] * pa + b.pull[i] * pb) * T * T);
  }
}

/** Where a saber points, as a turn away from straight ahead: [right, up] in radians. Unlike yaw and pitch it has no pole to flip at. */
const turnTo = ([x, y, z]) => { const flat = Math.hypot(x, y), angle = Math.atan2(flat, z); return flat < 1e-6 ? [0, 0] : [x / flat * angle, y / flat * angle]; };
const turned = ([a, b]) => { const angle = Math.hypot(a, b), s = angle < 1e-6 ? .5 : Math.sin(angle / 2) / angle; return [-b * s, a * s, 0, Math.cos(angle / 2)]; };

/** The body: where the head is at every moment. Leans to the notes to come, and out of the way of walls. */
class Body {
  constructor(notes, walls, end) {
    const count = Math.ceil(end / STEP) + 80, x = new Float32Array(count), y = new Float32Array(count), look = new Float32Array(count), blocked = new Map();
    this.start = -2;
    const slot = time => clamp(Math.round((time - this.start) / STEP), 0, count - 1);
    for (const w of walls) for (let i = slot(w.from - .3), last = slot(w.to + .25); i <= last; i++) { if (!blocked.has(i)) blocked.set(i, []); blocked.get(i).push(w); }
    let from = 0, to = 0, sumX = 0, sumY = 0;
    for (let i = 0; i < count; i++) {
      const time = this.start + i * STEP;
      while (to < notes.length && notes[to].time < time + .7) { sumX += notes[to].spot[0]; sumY += notes[to].spot[1]; to++; }
      while (from < to && notes[from].time < time - .1) { sumX -= notes[from].spot[0]; sumY -= notes[from].spot[1]; from++; }
      const n = to - from, busy = Math.min(1, n / 3);
      look[i] = n ? sumX / n : 0;
      x[i] = look[i] * .16 * busy;
      y[i] = (n ? clamp((sumY / n - 1.3) * .08, -.05, .03) : 0) - .025 * busy;
      if (blocked.has(i)) {
        // Standing up: the nearest place between the walls. When there is none, or one hangs low over all of it, down it is
        const near = blocked.get(i), tall = near.filter(w => w.low < 1.05), free = p => Math.abs(p) <= FAR && !tall.some(w => p > w.left - ROOM + .001 && p < w.right + ROOM - .001);
        const place = [x[i], ...tall.flatMap(w => [w.left - ROOM, w.right + ROOM])].filter(free).sort((a, b) => Math.abs(a - x[i]) - Math.abs(b - x[i]))[0];
        if (place !== undefined) x[i] = place;
        const above = near.filter(w => w.low >= 1.05 && x[i] > w.left - ROOM && x[i] < w.right + ROOM);
        if (above.length) y[i] = Math.min(y[i], Math.max(-.65, Math.min(...above.map(w => w.low)) - ROOM - EYES));
      }
    }
    // Nobody jumps from one place to the other: twice an average over the moments around
    const smooth = (list, wide) => { for (let pass = 0; pass < 2; pass++) { const old = list.slice(); let sum = 0; for (let i = -wide; i <= wide; i++) sum += old[clamp(i, 0, count - 1)]; for (let i = 0; i < count; i++) { list[i] = sum / (2 * wide + 1); sum += old[clamp(i + wide + 1, 0, count - 1)] - old[clamp(i - wide, 0, count - 1)]; } } };
    smooth(x, 2); smooth(y, 2); smooth(look, 4);
    Object.assign(this, { x, y, look, count });
  }
  #read(list, time) {
    const at = (time - this.start) / STEP, i = Math.floor(at), t = clamp(at - i), p = k => list[clamp(i + k, 0, this.count - 1)];
    return ((1 - t) ** 3 * p(-1) + (3 * t ** 3 - 6 * t * t + 4) * p(0) + (-3 * t ** 3 + 3 * t * t + 3 * t + 1) * p(1) + t ** 3 * p(2)) / 6;
  }
  at(time) {
    const x = this.#read(this.x, time), y = this.#read(this.y, time), look = this.#read(this.look, time), wave = (speed, late) => Math.sin(time * speed + late);
    const position = [x + .012 * wave(1.31, 0) + .007 * wave(2.93, 1), EYES + y + .006 * wave(1.77, 2) + .004 * wave(4.1, 0), -.45 * Math.max(0, -y - .1) + .01 * wave(.97, 4)];
    const yaw = clamp(look * .1, -.12, .12) + .012 * wave(1.13, 3), pitch = .05 + clamp(y, -.65, 0) * .12 + .01 * wave(1.61, 1), roll = -clamp(x, -.9, .9) * .16 + .006 * wave(1.03, 5);
    return { position, rotation: spin(spin([0, Math.sin(yaw / 2), 0, Math.cos(yaw / 2)], [Math.sin(pitch / 2), 0, 0, Math.cos(pitch / 2)]), [0, 0, Math.sin(roll / 2), Math.cos(roll / 2)]) };
  }
}

/** Everything one hand cuts, notes that come together as one swing. */
function swingsOf(notes) {
  const swings = [];
  for (const { time, spot, way: wanted } of notes) {
    const last = swings.at(-1);
    if (last && time - last.time < .045) { last.spots.push(spot); if (last.free && wanted) { last.way = wanted; last.free = false; } continue; }
    // Dots are cut against the swing before
    swings.push({ time, spots: [spot], free: !wanted, way: wanted ?? (last ? last.way.map(v => -v) : [0, -1]) });
  }
  // One cut takes several notes only along the line they are on
  for (const s of swings) {
    const from = s.spots.reduce((a, b) => dot(b, [...s.way, 0]) < dot(a, [...s.way, 0]) ? b : a), to = s.spots.reduce((a, b) => dot(b, [...s.way, 0]) > dot(a, [...s.way, 0]) ? b : a), line = [to[0] - from[0], to[1] - from[1]], far = Math.hypot(...line);
    if (far > .3 && dot(line, s.way) / far > .35) s.way = line.map(v => v / far);
  }
  return swings;
}

class Hand {
  constructor(notes, side, body) {
    const out = side ? 1 : -1, swings = swingsOf(notes), arm = [], turns = [], still2 = [0, 0], still3 = [0, 0, 0];
    this.out = out;
    this.body = body;
    const rest = i => ({ arm: [out * (.27 + .03 * chance(i, side + 9)), .98 + .05 * chance(i, side + 5), .27 + .04 * chance(i, side + 6)], turn: [-out * (.12 + .12 * chance(i, side + 7)), .3 + .2 * chance(i, side + 8)] });
    const key = (list, time, at, speed, pull) => { if (!list.length || time > list.at(-1).time + 1e-4) list.push({ time, at, speed, pull }); };
    const hold = (list, time, i, shift) => { const r = rest(i); if (list === arm) key(arm, time + shift, r.arm, still3, still3); else key(turns, time, r.turn, still2, still2); };

    // First how far and how fast each swing can go with the time there is
    swings.forEach((s, i) => { s.again = i > 0 && dot(swings[i - 1].way, s.way) > .3; });
    swings.forEach((s, i) => {
      const before = swings[i - 1], after = swings[i + 1], gapIn = before ? s.time - before.time : 9, gapOut = after ? after.time - s.time : 9;
      s.roll = ofWay(ROLLS, s.way, out) + .2 * chance(i, side + 10);
      const tilt = s.spots.length > 1 ? 0 : ofWay(LEANS, s.way, out) + .16 * chance(i, side + 1), [x, y] = s.way;
      s.way = [x * Math.cos(tilt) - y * Math.sin(tilt), x * Math.sin(tilt) + y * Math.cos(tilt)];
      const room = (gap, again) => Math.min(QUICK * (1 + .12 * chance(i, side + 2)), gap * (again ? .3 : .5));
      s.in = room(gapIn, s.again);
      s.out = room(gapOut, after?.again);
      // A quarter of a wave each way, never faster than an arm can
      s.back = Math.min(BEFORE * (1 + .1 * chance(i, side + 3)), FASTEST * s.in / (Math.PI / 2));
      s.on = Math.min(AFTER * (1 + .12 * chance(i, side + 4)), FASTEST * s.out / (Math.PI / 2));
      s.fast = Math.min((s.back / s.in + s.on / s.out) / 2 * Math.PI / 2, 2 * s.back / s.in, 2 * s.on / s.out);
      // No arm swings in a plane: the path bows to one side, and there and back make a loop
      s.across = [-s.way[1], s.way[0]];
      s.bow = (out * .34 + .8 * chance(i, side + 11)) * Math.min(1, s.in / QUICK, s.out / QUICK);
      s.spot = [0, 1, 2].map(k => s.spots.reduce((sum, p) => sum + p[k], 0) / s.spots.length);
      const reach = [clamp(s.spot[0], -1.2, 1.2), clamp(s.spot[1], .4, 2.2)];
      s.grip = [out * .2 + (reach[0] - out * .3) * .5, 1.02 + (reach[1] - 1.25) * .5, .33];
      s.arm = .27 * Math.min(1, (s.back + s.on) / 3);
    });

    // Then the arm, which goes first, and the saber after it, which has to meet the note from wherever the arm is
    const armBack = s => [s.grip[0] - s.way[0] * s.arm, s.grip[1] - s.way[1] * s.arm, s.grip[2] - .13], armOn = s => [s.grip[0] + s.way[0] * s.arm, s.grip[1] + s.way[1] * s.arm, s.grip[2] - .05];
    const each = (list, atHit, atBack, atOn, speedAt, still, swerve, pullAt, driftAt) => swings.forEach((s, i) => {
      const next = swings[i + 1], hit = atHit(s), shift = list === arm ? -LEAD : 0, wave = (from, to, T) => add(to, from, -1).map(v => v * (Math.PI / 2 / T) ** 2 * .8);
      const put = (time, at, speed, pull) => key(list, time + shift, at, speed, pull);
      if (i === 0) { hold(list, s.time - .6, i, shift); put(s.time - s.in, atBack(s), still, wave(atBack(s), hit, s.in)); }
      put(s.time, hit, speedAt(s), pullAt(s));
      if (!next) { put(s.time + s.out, atOn(s), still, wave(atOn(s), hit, s.out)); hold(list, s.time + .65, i + 1, shift); return; }
      const gap = next.time - s.time, end = atOn(s), start = atBack(next), ahead = atHit(next);
      if (gap <= FLOW && !next.again) {
        // One movement turns into the next
        const turn = mix(end, start, .5), T = gap / 2;
        put(s.time + T, turn, add(start, end, -1).map(v => v / gap * 1.5), mix(wave(turn, hit, T), wave(turn, ahead, T), .5));
        return;
      }
      const open = gap - s.out - next.in, begin = s.time + s.out;
      put(begin, end, driftAt(s, -1), wave(end, hit, s.out));
      const over = part => swerve(end, start, part, gap, i);
      if (gap > REST) {
        // Coming to a stop takes no longer in a long break
        const edge = Math.min(.25, .2 / open), places = [end, over(edge), over(.5), over(1 - edge), start], parts = [0, edge, .5, 1 - edge, 1];
        for (let k = 1; k < 4; k++) put(begin + open * parts[k], places[k], add(places[k + 1], places[k - 1], -1).map(v => v / open / (parts[k + 1] - parts[k - 1])), still);
      } else put(begin + open / 2, over(.5), add(start, end, -1).map(v => v / open * 1.2), still);
      put(next.time - next.in, start, driftAt(next, 1), wave(start, ahead, next.in));
    });

    each(arm, s => s.grip, armBack, armOn, s => [...s.way.map(v => v * s.arm * 15), 0], still3, (from, to, part, gap, i) => { const at = mix(from, to, part), much = Math.sin(part * Math.PI); return [at[0] + out * .06 * much, at[1] - .05 * much * letGo(gap), at[2] + (.03 * chance(i, side) - .04) * much]; }, () => still3, () => still3);
    this.arm = new Line(arm.length ? arm : [{ time: 0, at: rest(0).arm }]);
    for (const s of swings) {
      const grip = this.#grip(s.time), z = body.at(s.time).position[2], off = s.spots.length > 1 ? 0 : .05 * chance(s.time, side);
      s.turn = turnTo([s.spot[0] - s.way[1] * off - grip[0], s.spot[1] + s.way[0] * off - grip[1], s.spot[2] + z - grip[2]]);
    }
    const within = at => { const far = Math.hypot(...at); return far > WIDEST ? at.map(v => v * WIDEST / far) : at; };
    each(turns, s => s.turn, s => within(add(add(s.turn, s.way, -s.back), s.across, s.bow)), s => within(add(add(s.turn, s.way, s.on), s.across, s.bow)), s => s.way.map(v => v * s.fast), still2, (from, to, part, gap, i) => {
      // Around the outside from where the last swing ended to where the next one begins, not through the middle
      const a = Math.atan2(from[1], from[0]), far = mix([Math.hypot(...from)], [Math.hypot(...to)], part)[0], loose = 1 - letGo(gap) * (.9 + .3 * chance(i, side + 12)) * Math.sin(part * Math.PI) ** .5;
      let by = Math.atan2(to[1], to[0]) - a;
      by -= Math.round(by / (2 * Math.PI)) * 2 * Math.PI;
      if (Math.abs(by) > 2.2 && Math.cos(a + by / 2) * out + .3 * Math.sin(a + by / 2) < 0) by -= Math.sign(by) * 2 * Math.PI;
      const angle = a + by * part + .16 * chance(i, side + 13) * Math.sin(part * Math.PI), round = [Math.cos(angle) * far * loose, Math.sin(angle) * far * loose];
      // Close to straight ahead there is no outside
      return mix(mix(from, to, part), round, clamp((Math.min(Math.hypot(...from), Math.hypot(...to)) - .3) / .5));
    }, s => s.across.map(v => v * s.bow * 1.4 / (s.in * s.out)), (s, way) => add(s.across.map(v => v * -way * s.bow * 5), s.way, way * -1.2));
    const rolls = [];
    for (const s of swings) key(rolls, s.time, [s.roll], [0], [0]);
    this.rolls = new Line(rolls.length ? rolls : [{ time: 0, at: [-out] }]);
    this.turns = new Line(turns.length ? turns : [{ time: 0, at: rest(0).turn }]);
  }

  #grip(time) {
    const { position } = this.body.at(time), at = this.arm.at(time);
    return [at[0] + position[0] * .8, at[1] + (position[1] - EYES) * .7, at[2] + position[2]];
  }

  at(time) {
    const { out } = this, turn = this.turns.at(time), position = this.#grip(time);
    // Hands are never quite still
    position[0] += .004 * Math.sin(time * 2.3 + out); position[1] += .005 * Math.sin(time * 3.1 + out * 2);
    const roll = this.rolls.at(time)[0] / 2;
    return { position, rotation: spin(turned([turn[0] + .015 * Math.sin(time * 2.7 + out), turn[1] + .015 * Math.sin(time * 1.9 - out)]), [0, 0, Math.sin(roll), Math.cos(roll)]) };
  }
}

/** Notes: { time, side, spot: [x, y, z], way: [x, y] or null for a dot }. Walls: { from, to, left, right, low }. All in order of time. */
export class Autoplay {
  constructor(notes, walls = []) {
    const end = Math.max(notes.at(-1)?.time ?? 0, ...walls.slice(-50).map(w => w.to));
    this.body = new Body(notes, walls, end);
    this.hands = [0, 1].map(side => new Hand(notes.filter(n => n.side === side), side, this.body));
  }
  at(time) { return { head: this.body.at(time), left: this.hands[0].at(time), right: this.hands[1].at(time) }; }
}
