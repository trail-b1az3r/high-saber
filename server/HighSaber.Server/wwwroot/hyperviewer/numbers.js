// The points of every cut, which fly up from where the note was.
import { pointsOf } from './play.js';

const LASTS = .75, FLIES = .28, AHEAD = 6.5;
/** From the best cut to the worst, by the share of the points it got. */
const COLORS = [[1, '#ffffff'], [110 / 115, '#8cffff'], [105 / 115, '#7dff9a'], [100 / 115, '#ffe36e'], [90 / 115, '#ffa64d'], [0, '#ff6b6b']];
export const colorOf = share => COLORS.find(([least]) => share >= least)[1];

/** { time, text, color, small, from } for everything in a replay, in order of time. */
export function numbersOf(notes) {
  return notes.map(n => {
    const { points, most } = pointsOf(n), x = Math.floor(n.id / 1000) % 10, y = Math.floor(n.id / 100) % 10, lane = [(Math.min(3, x) - 1.5) * .6, .85 + Math.min(2, y) * .5, 1.05];
    const from = n.cut?.point.every(v => Math.abs(v) < 6) ? n.cut.point : lane;
    if (n.event === 'good') return { time: n.time, text: String(points), color: colorOf(points / most), small: most === 20, from };
    return { time: n.time, text: { miss: 'Miss', bad: 'Bad cut', bomb: 'Bomb' }[n.event], color: '#ff4d6d', small: false, from };
  }).sort((a, b) => a.time - b.time);
}

export class Numbers {
  #drawn = false;
  constructor(canvas, list) { Object.assign(this, { canvas, list, brush: canvas.getContext('2d') }); }

  /** `see`: the matrix from the world to the picture. */
  draw(time, see) {
    const { canvas, list, brush: c } = this, sharp = Math.min(devicePixelRatio || 1, 2), width = Math.round(canvas.clientWidth * sharp), height = Math.round(canvas.clientHeight * sharp);
    let i = 0, high = list.length;
    while (i < high) { const m = i + high >> 1; if (list[m].time <= time - LASTS) i = m + 1; else high = m; }
    const any = see && i < list.length && list[i].time <= time;
    if (!any && !this.#drawn) return;
    if (canvas.width !== width || canvas.height !== height) { canvas.width = width; canvas.height = height; } else c.clearRect(0, 0, width, height);
    this.#drawn = any;
    if (!any) return;
    c.textAlign = 'center';
    c.textBaseline = 'middle';
    c.lineJoin = 'round';
    for (; i < list.length && list[i].time <= time; i++) {
      const n = list[i], t = time - n.time, out = 1 - (1 - Math.min(1, t / FLIES)) ** 3, [x, y, z] = n.from;
      // Out to the side of the lane and away, so that it is never in front of the next notes
      const p = [x * (1 + .5 * out), y + (.35 + (1.35 - y) * .4) * out + t * .15, z + AHEAD * out], w = see[3] * p[0] + see[7] * p[1] + see[11] * p[2] + see[15];
      if (w < .2) continue;
      const left = (see[0] * p[0] + see[4] * p[1] + see[8] * p[2] + see[12]) / w, top = (see[1] * p[0] + see[5] * p[1] + see[9] * p[2] + see[13]) / w;
      const size = Math.min(height * .11, Math.max(10 * sharp, height * see.tall * (n.small ? .24 : .4) / w)) * (n.text.length > 3 ? .75 : 1);
      c.globalAlpha = Math.min(1, t / .04, (LASTS - t) / .25);
      c.font = `700 ${size}px Saira, system-ui, sans-serif`;
      c.lineWidth = size * .16;
      c.strokeStyle = '#0b0612c0';
      const at = [(left * .5 + .5) * width, (.5 - top * .5) * height];
      c.strokeText(n.text, ...at);
      c.fillStyle = n.color;
      c.fillText(n.text, ...at);
    }
    c.globalAlpha = 1;
  }
}
