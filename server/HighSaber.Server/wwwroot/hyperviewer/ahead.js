// The notes that are coming, flat, as on a small screen in a corner: the 4 × 3 grid seen from the player, and every note, bomb and wall on its way to it.
import { LANE } from './events.js';

// Degrees around z from a cut straight down, in the game's order (as in game.js)
const WAYS = [180, 0, -90, 90, -135, 135, -45, 45];
/** How far away, as a share of the way to the vanishing point, a note is when it comes into sight. */
const DEEP = 3;
/** Missed and badly cut notes stay marked this long. */
const MARKED = .35;
const rgb = (c, a = 1) => `rgb(${c.slice(0, 3).map(v => Math.round(Math.min(1, Math.max(0, v)) * 255)).join(' ')} / ${a})`;

/** Lane and row of what the game has in metres: the pieces of a chain. */
const cellOf = o => o.kind === 'link' ? [o.spot[0] / LANE + 1.5, ((o.spot[1] - .639583) / .875 - .25) / LANE] : [o.x, o.y];

export class Ahead {
  #drawn = false;
  /** game: what game.js made, with its objects in order of time and their colours. */
  constructor(canvas, game) {
    this.canvas = canvas;
    this.brush = canvas.getContext('2d');
    this.list = game.objects.filter(o => !o.fake && !o.idle && ['note', 'bomb', 'wall', 'link'].includes(o.kind));
    this.colors = game.colors;
    this.wall = game.wall;
    // Walls can last long, so they are looked for from as far back as the longest
    this.back = Math.max(0, ...this.list.filter(o => o.kind === 'wall').map(o => o.lasts));
  }

  /** Empties it, for when it isn't shown. */
  clear() { if (this.#drawn) { this.brush.clearRect(0, 0, this.canvas.width, this.canvas.height); this.#drawn = false; } }

  draw(time) {
    const { canvas, brush: c, list } = this, sharp = Math.min(globalThis.devicePixelRatio || 1, 2), width = Math.max(2, Math.round(canvas.clientWidth * sharp)), height = Math.max(2, Math.round(canvas.clientHeight * sharp));
    if (canvas.width !== width || canvas.height !== height) { canvas.width = width; canvas.height = height; } else c.clearRect(0, 0, width, height);
    this.#drawn = true;
    // The grid fills most of the screen, with room around it for notes outside of it
    const cell = Math.min(width / 5.2, height / 4.2), mid = [width / 2, height * .54], spot = (x, y, s) => [mid[0] + (x - 1.5) * cell * s, mid[1] - (y - 1) * cell * s];
    c.fillStyle = '#0b0612d8';
    c.fillRect(0, 0, width, height);
    // Where the lanes meet, far away, and the grid where notes are cut
    c.strokeStyle = '#ffffff1c';
    c.lineWidth = Math.max(1, sharp);
    c.beginPath();
    for (const [x, y] of [[-.5, -.5], [3.5, -.5], [-.5, 2.5], [3.5, 2.5]]) { c.moveTo(...spot(x, y, 1)); c.lineTo(...spot(x, y, 1 / (1 + DEEP))); }
    c.stroke();
    c.strokeStyle = '#ffffff30';
    c.beginPath();
    for (let x = 0; x <= 4; x++) { c.moveTo(...spot(x - .5, -.5, 1)); c.lineTo(...spot(x - .5, 2.5, 1)); }
    for (let y = 0; y <= 3; y++) { c.moveTo(...spot(-.5, y - .5, 1)); c.lineTo(...spot(3.5, y - .5, 1)); }
    c.stroke();

    // Everything from what is about to pass to what has just come into sight
    let i = 0, high = list.length;
    while (i < high) { const m = i + high >> 1; if (list[m].time < time - this.back - MARKED) i = m + 1; else high = m; }
    const seen = [];
    for (; i < list.length; i++) {
      const o = list[i], span = Math.max(.5, o.half * 1.25);
      if (o.time - span > time + 2) break;
      if (o.time - span > time) continue;
      if (o.kind === 'wall') { if (time <= o.time + o.lasts) seen.push(o); continue; }
      const marked = o.hit && o.hit.event !== 'good' && time >= o.time && time < o.time + MARKED;
      // Cut notes go when they are cut, the rest as they reach the player
      if (marked || time < Math.min(o.time, o.gone)) seen.push(o);
    }
    // Far ones first, so that near ones are over them
    for (const o of seen.reverse()) {
      const span = Math.max(.5, o.half * 1.25), far = Math.max(0, Math.min(1, (o.time - time) / span)), s = 1 / (1 + far * DEEP), [x, y] = cellOf(o);
      c.globalAlpha = Math.min(1, (1 - far) / .15);
      if (o.kind === 'wall') { this.#wall(o, time, spot); continue; }
      const at = spot(x, y, s), size = cell * s * (o.kind === 'link' ? .42 : .8);
      if (time >= o.time && o.hit && o.hit.event !== 'good') { this.#mark(o, at, cell); continue; }
      if (o.kind === 'bomb') { this.#bomb(at, size); continue; }
      this.#note(o, at, size);
    }
    c.globalAlpha = 1;
  }

  #note(o, [x, y], size) {
    const c = this.brush, color = o.color ?? this.colors[o.side] ?? [.5, .5, .5], h = size / 2, r = size * .18;
    c.fillStyle = rgb(color);
    c.beginPath();
    c.roundRect(x - h, y - h, size, size, r);
    c.fill();
    c.strokeStyle = '#ffffff40';
    c.lineWidth = Math.max(1, size * .04);
    c.stroke();
    c.fillStyle = '#fff';
    const way = o.kind === 'link' || o.way === 8 || WAYS[o.way] === undefined ? null : (WAYS[o.way] + (o.angle ?? 0)) * Math.PI / 180;
    if (way === null) { c.beginPath(); c.arc(x, y, size * .15, 0, Math.PI * 2); c.fill(); return; }
    // The arrow points the way to cut, near the edge it is cut towards
    const dx = Math.sin(way), dy = Math.cos(way), side = [-dy, dx], tip = [x + dx * h * .72, y + dy * h * .72], base = [x + dx * h * .2, y + dy * h * .2];
    c.beginPath();
    c.moveTo(...tip);
    c.lineTo(base[0] + side[0] * h * .55, base[1] + side[1] * h * .55);
    c.lineTo(base[0] - side[0] * h * .55, base[1] - side[1] * h * .55);
    c.closePath();
    c.fill();
  }

  #bomb([x, y], size) {
    const c = this.brush, r = size * .4;
    c.fillStyle = '#2a2a30';
    c.strokeStyle = '#9a9aa8';
    c.lineWidth = Math.max(1, size * .06);
    c.beginPath();
    for (let k = 0; k < 16; k++) { const a = k * Math.PI / 8, l = k % 2 ? r : r * 1.25; c.lineTo(x + Math.cos(a) * l, y + Math.sin(a) * l); }
    c.closePath();
    c.fill();
    c.stroke();
  }

  #wall(o, time, spot) {
    const c = this.brush, span = Math.max(.5, o.half * 1.25), front = Math.max(0, Math.min(1, (o.time - time) / span)), s = 1 / (1 + front * DEEP);
    const x = o.x - .5, y = o.y - .5, w = o.wide ?? 1, h = Math.min(o.high ?? 5, 5 - o.y);
    const [left, top] = spot(x, Math.min(2.5, y + h), s), [right, bottom] = spot(x + w, y, s);
    c.fillStyle = rgb(o.color ?? this.wall, .28);
    c.strokeStyle = rgb(o.color ?? this.wall, .9);
    c.lineWidth = Math.max(1, (right - left) * .03);
    c.fillRect(left, top, right - left, bottom - top);
    c.strokeRect(left, top, right - left, bottom - top);
  }

  /** A missed or badly cut note, where it was. */
  #mark(o, [x, y], cell) {
    const c = this.brush, r = cell * .25;
    c.strokeStyle = o.hit?.event === 'bomb' ? '#8fc7ff' : o.hit?.event === 'bad' ? '#ffd76a' : '#ff6b6b';
    c.lineWidth = Math.max(2, cell * .07);
    c.beginPath();
    c.moveTo(x - r, y - r); c.lineTo(x + r, y + r);
    c.moveTo(x + r, y - r); c.lineTo(x - r, y + r);
    c.stroke();
  }
}
