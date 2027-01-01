// What a small neural network learnt from real players: how far from the ways of human.js blade and hand are, and how much players differ there.
// Three layers, 56,000 numbers (instinct.bin, made by scripts/preview-instinct), or for those with much pp four layers, 154,000 numbers, that play in the style of one person (instinct-plus.bin). Without them human.js plays on its own.

/** What the network is told about a moment, and what it says: how much further blade (right, up) and hand (x, y, z) are, and for each how much that differs. */
export const INPUTS = 71, OUTPUTS = 5, AMOUNTS = 5;
/** The furthest it can move a blade, in radians, and a hand, in meters. */
export const MOST = [1.3, 1.3, .35, .35, .35];
/** How often it is asked, in seconds: in between, its answers go over into each other. */
const STEP = .04;
/** It has no say when a note is cut, and all of it this many seconds before and after. */
const FULL = .16;

/** The numbers: how much of what players differ by one player does (amounts), how many go in and out of each layer, then weights and biases as halves (16 bits). A network with more than INPUTS is also told a style; the rest of the file are styles of real players. */
export function readInstinct(buffer) {
  const view = new DataView(buffer), layers = [];
  const half = at => { const v = view.getUint16(at, true), e = v >> 10 & 31, f = v & 1023; return (v & 0x8000 ? -1 : 1) * (e ? 2 ** (e - 15) * (1 + f / 1024) : 2 ** -14 * f / 1024); };
  let at = 0;
  const some = count => { const list = new Float32Array(count); for (let i = 0; i < count; i++, at += 2) list[i] = half(at); return list; };
  const count = view.getUint32(0, true), amounts = Array.from({ length: AMOUNTS }, (_, i) => view.getFloat32(4 + 4 * i, true));
  const sizes = Array.from({ length: count + 1 }, (_, i) => view.getUint32(24 + 4 * i, true));
  at = 24 + 4 * sizes.length;
  if (sizes[0] < INPUTS || sizes.at(-1) !== 2 * OUTPUTS) throw new Error('These numbers are for another player.');
  for (let i = 0; i < count; i++) layers.push({ from: sizes[i], to: sizes[i + 1], weights: some(sizes[i] * sizes[i + 1]), biases: some(sizes[i + 1]) });
  const wide = sizes[0] - INPUTS, styles = wide ? Array.from({ length: (buffer.byteLength - at) / 2 / wide }, () => some(wide)) : [];
  return { layers, amounts, styles };
}

/** The answer of the network, for a list of INPUTS numbers. */
export function think({ layers }, told) {
  let now = told;
  layers.forEach(({ from, to, weights, biases }, n) => {
    const next = new Float32Array(to);
    for (let i = 0, w = 0; i < to; i++) {
      let sum = biases[i];
      for (let k = 0; k < from; k++) sum += weights[w++] * now[k];
      next[i] = n === layers.length - 1 ? sum : sum > 0 ? sum : sum * .01;
    }
    now = next;
  });
  return now;
}

const ease = t => t <= 0 ? 0 : t >= 1 ? 1 : t * t * t * (t * (6 * t - 15) + 10);
/** How much say the network has at a time between two cuts. */
export const say = (time, before, after) => ease(Math.min(time - before, after - time) / FULL);

/** The last of these swings before a time, as its place in the list. */
export const lastOf = (swings, time) => { let low = 0, high = swings.length; while (low < high) { const m = low + high >> 1; if (swings[m].time <= time) low = m + 1; else high = m; } return low - 1; };

const swingAt = (told, at, swing, time, out) => {
  const far = swing ? Math.min(4, Math.abs(swing.time - time)) : 4;
  told[at] = far / 2; told[at + 1] = Math.exp(-far / .25);
  if (!swing) return;
  const { spots, wanted, free } = swing;
  told[at + 2] = spots.reduce((sum, s) => sum + s[0], 0) / spots.length * out; told[at + 3] = spots.reduce((sum, s) => sum + s[1], 0) / spots.length - 1.25;
  told[at + 4] = wanted[0] * out; told[at + 5] = wanted[1]; told[at + 6] = free ? 1 : 0;
};

/**
 * What the network is told. own, other: the swings of this hand and of the other one. A left hand is told everything as if it were a right one.
 * turn, soon and arm: where human.js has blade, blade a moment later and hand. head: where the head is.
 */
export function tell(time, own, other, out, { turn, soon, arm, head }) {
  const told = new Float32Array(INPUTS), i = lastOf(own, time), j = lastOf(other, time);
  [i, i - 1, i + 1, i + 2, i + 3].forEach((k, n) => swingAt(told, 7 * n, own[k], time, out));
  [j, j + 1, j + 2].forEach((k, n) => swingAt(told, 35 + 7 * n, other[k], time, out));
  const before = own[i]?.time ?? time - 4, after = own[i + 1]?.time ?? time + 4, gap = Math.max(.02, after - before), part = (time - before) / gap;
  const near = list => lastOf(list, time + 1) - lastOf(list, time - 1);
  told.set([turn[0] * out, turn[1], (soon[0] - turn[0]) * out / .2, (soon[1] - turn[1]) / .2, arm[0] * out, arm[1] - 1.2, arm[2], head[0] * out, head[1] - 1.7,
    Math.log2(gap), part, Math.sin(Math.PI * part), Math.sin(2 * Math.PI * part), own[i] && own[i + 1] && own[i].wanted[0] * own[i + 1].wanted[0] + own[i].wanted[1] * own[i + 1].wanted[1] > .3 ? 1 : 0, (near(own) + near(other)) / 20], 56);
  return told;
}

/** The say of the network for one hand, through a whole map. chance(a, b): between -1 and 1, always the same for the same numbers. */
export class Instinct {
  constructor(net, own, other, out, chance, poseAt) {
    Object.assign(this, { net, own, other, out, chance, poseAt, known: new Map(), told: null });
    // One player for the whole map, and both hands
    const { styles = [] } = net;
    if (styles.length) { this.told = new Float32Array(net.layers[0].from); this.told.set(styles[Math.min(styles.length - 1, Math.floor((chance(3.3, 91.7) + 1) / 2 * styles.length))], INPUTS); }
  }

  /** What to add at a time: right and up for the blade, x, y and z for the hand. */
  at(time, i = lastOf(this.own, time)) {
    const { own } = this;
    if (i < 0 || i >= own.length - 1) return null;
    const much = say(time, own[i].time, own[i + 1].time);
    if (!much) return null;
    // A curve without a kink through its answers
    const at = time / STEP, k = Math.floor(at), t = at - k, a = this.#asked(k - 1), b = this.#asked(k), c = this.#asked(k + 1), d = this.#asked(k + 2);
    const p = (1 - t) ** 3 / 6, q = (3 * t ** 3 - 6 * t * t + 4) / 6, r = (-3 * t ** 3 + 3 * t * t + 3 * t + 1) / 6, s = t ** 3 / 6;
    return Array.from({ length: OUTPUTS }, (_, n) => {
      const mean = p * a[n] + q * b[n] + r * c[n] + s * d[n], wide = p * a[n + 5] + q * b[n + 5] + r * c[n + 5] + s * d[n + 5];
      return much * (n === 0 || n === 2 ? this.out : 1) * (mean + wide * this.#mood(time, i, n));
    });
  }

  /** Nobody does the same thing twice: how this moment differs, partly from one swing to the next and partly on the way. Amounts: of blade and hand per swing, of both on the way, and how much more the blade does per swing before the same cut again. */
  #mood(time, i, n) {
    const { net: { amounts }, chance, out } = this, hand = n > 1 ? 1 : 0, again = !hand && this.own[i + 1]?.again ? amounts[4] : 0, even = (a, b) => (chance(a, b) + chance(a + 7.7, b + 3.1)) * 1.22;
    const at = time / .9 + n * .37, k = Math.floor(at), t = at - k, wave = [-1, 0, 1, 2].map(m => even(k + m + n * 31, out + 41));
    // As smooth as its answers; that takes away some of how far it goes
    const moment = ((1 - t) ** 3 * wave[0] + (3 * t ** 3 - 6 * t * t + 4) * wave[1] + (-3 * t ** 3 + 3 * t * t + 3 * t + 1) * wave[2] + t ** 3 * wave[3]) / 6 * 1.45;
    return (amounts[hand] + again) * even(i + .5, out + 45 + n) + amounts[2 + hand] * moment;
  }

  #asked(k) {
    let known = this.known.get(k);
    if (known) return known;
    let told = tell(k * STEP, this.own, this.other, this.out, this.poseAt(k * STEP));
    if (this.told) { this.told.set(told); told = this.told; }
    const said = think(this.net, told);
    known = Array.from({ length: 2 * OUTPUTS }, (_, n) => n < OUTPUTS ? MOST[n] * Math.tanh(said[n] / MOST[n]) : Math.min(MOST[n - OUTPUTS] / 2, Math.exp(Math.max(-6, Math.min(1, said[n])))));
    this.known.set(k, known);
    return known;
  }
}
