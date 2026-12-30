// Where a hand waits: in rests (longer than REST between two cuts) and in resets (the same way cut again, or bombs in between, so the saber goes back first).
// One place per wait can be close to every player on average and still look like a machine, so this looks at how far two waits are from each other.
import { rotate } from '../../server/HighSaber.Server/wwwroot/hyperviewer/math.js';

const REST = .75, TOGETHER = .045, QUICKEST = .2, LONG = 1.2;
const turnOf = r => { const [x, y, z] = rotate(r, [0, 0, 1]), flat = Math.hypot(x, y), angle = Math.atan2(flat, z); return flat < 1e-6 ? [0, 0] : [x / flat * angle, y / flat * angle]; };
const apart = (a, b) => Math.hypot(...a.map((v, i) => v - b[i])), middle = list => list.length ? [...list].sort((a, b) => a - b)[list.length >> 1] : NaN;
export { middle };

/** Each wait of both hands: kind (rest, reset around bombs, or the same way again without any), when it is looked at, and what comes before and after it. Notes as readPlain gives them. */
export function waitsOf(notes, bombs = [], until = Infinity) {
  const waits = [];
  for (const side of [0, 1]) {
    const cuts = [];
    for (const n of notes) if (n.side === side && n.time < until) { const last = cuts.at(-1); if (last && n.time - last.time < TOGETHER) last.way ??= n.way; else cuts.push({ time: n.time, way: n.way, spot: n.spot }); }
    for (let i = 1; i < cuts.length; i++) {
      const a = cuts[i - 1], b = cuts[i], gap = b.time - a.time, again = a.way && b.way && a.way[0] * b.way[0] + a.way[1] * b.way[1] > .3;
      const met = bombs.filter(o => o.time > a.time + .02 && o.time < b.time - .02 && Math.abs(o.spot[0] - a.spot[0]) < .7);
      if (gap <= QUICKEST || gap > 12 || gap <= REST && !again && !met.length) continue;
      const kind = met.length ? 'reset' : gap <= REST ? 'again' : 'rest', same = b.way ? `${Math.round(Math.atan2(b.way[1], b.way[0]) / Math.PI * 4)}` : 'dot';
      // In a rest twice, to see whether the saber keeps moving. A reset is looked at while the bombs go past, or else where it is furthest back
      waits.push({ kind, side, like: `${side} ${same}`, gap, times: kind === 'rest' ? [a.time + gap * .45, a.time + gap * .65] : [met.length ? (met[0].time + met.at(-1).time) / 2 : b.time - Math.min(.14, gap * .45)] });
    }
  }
  return waits;
}

/** The poses of the waits. poseAt: time → { head, left, right }. scale: to a player of 1.7 m. */
export const seenAt = (waits, poseAt, scale = 1) => waits.map(w => w.times.map(t => {
  const pose = poseAt(t), hand = pose?.[w.side ? 'right' : 'left'];
  return hand && { turn: turnOf(hand.rotation), at: hand.position.map((v, k) => (v - pose.head.position[k]) * scale) };
}));

/** How far apart two waits for the same kind of cut are, one after the other: of the blade in radians and of the hand in meters. And how fast both move in the middle of a longer rest. */
export function varied(waits, seen) {
  const out = { rest: { turn: [], at: [] }, reset: { turn: [], at: [] }, again: { turn: [], at: [] }, moving: { turn: [], at: [] } }, last = new Map();
  waits.forEach((w, i) => {
    const now = seen[i];
    if (now.some(p => !p)) return;
    const key = `${w.kind} ${w.like}`, before = last.get(key);
    if (before) for (const what of ['turn', 'at']) out[w.kind][what].push(apart(now[0][what], before[what]));
    last.set(key, now[0]);
    if (w.kind === 'rest' && w.gap > LONG) for (const what of ['turn', 'at']) out.moving[what].push(apart(now[0][what], now[1][what]) / (w.times[1] - w.times[0]));
  });
  return out;
}
