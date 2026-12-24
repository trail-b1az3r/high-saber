// The counters beside the notes, as Qounters++ has them in the game.
// The site's grades, and below them the game's. More than there is to get can't be real
const RANKS = [[.98, 'SSS'], [.95, 'SS+'], [.9, 'SS'], [.85, 'S+'], [.8, 'S'], [.65, 'A'], [.5, 'B'], [.35, 'C'], [.2, 'D'], [0, 'E']];
export const rankOf = share => share > 1 ? 'SSS+' : RANKS.find(([least]) => share >= least)[1];
/** pp for an accuracy, from the server's list of evenly spaced ones. */
export const ppAt = (curve, share) => { const at = Math.max(0, Math.min(1, share)) * (curve.length - 1), i = Math.min(curve.length - 2, Math.floor(at)); return curve[i] + (curve[i + 1] - curve[i]) * (at - i); };
export const clock = s => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;
const NOTHING = { time: 0, score: 0, most: 0, combo: 0, misses: 0, level: 1, step: 0, broken: false, sum: [0, 0], cuts: [0, 0] };
const round = 2 * Math.PI * 20;

export class Qounters {
  #last = null;
  #second = -1;
  /** `accuracy` is what the score says: over 1, it counts up to that instead of what the cuts are worth. `find` gives the element with an id. `curve` is empty for a map without pp. */
  constructor(find, board, curve, length, accuracy = 0) {
    Object.assign(this, { find, board, over: Math.max(1, accuracy), curve: curve?.length > 1 ? curve : null, length });
    find('q-pp').hidden = !this.curve;
  }

  at(time) {
    const { board } = this;
    let low = 0, high = board.length;
    while (low < high) { const m = low + high >> 1; if (board[m].time <= time) low = m + 1; else high = m; }
    return board[low - 1] ?? NOTHING;
  }

  show(time) {
    const { find, curve, length, over } = this, now = this.at(time), set = (id, text) => { find(id).textContent = text; }, second = Math.floor(time);
    if (second !== this.#second) {
      this.#second = second;
      set('q-time', clock(Math.min(time, length)));
      set('q-length', clock(length));
      find('q-song').style.strokeDashoffset = round * (1 - Math.min(1, time / length));
    }
    if (now === this.#last) return;
    this.#last = now;
    const share = now.most ? now.score / now.most * over : 1, average = side => now.cuts[side] ? (now.sum[side] / now.cuts[side]).toFixed(1) : '–';
    set('q-combo', now.combo);
    set('q-misses', now.misses ? `${now.misses} missed` : now.broken ? 'Combo broken' : 'Full combo');
    find('q-misses').classList.toggle('good', !now.broken);
    set('q-left', average(0));
    set('q-right', average(1));
    set('q-level', '×' + now.level);
    find('q-step').style.strokeDashoffset = round * (1 - (now.level === 8 ? 1 : now.step / (now.level * 2)));
    set('q-score', Math.round(now.score * over).toLocaleString('en-US').replaceAll(',', ' '));
    set('q-percent', (Math.floor(share * 1e4) / 100).toFixed(2) + '%');
    set('q-rank', rankOf(share));
    if (curve) set('q-pp', (now.most ? ppAt(curve, share) : 0).toFixed(1) + 'pp');
  }
}
