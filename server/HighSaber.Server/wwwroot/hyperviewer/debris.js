// The halves of a cut note: thrown apart, carried on by the note's own speed and the swing, and turning around the cut, as in the game.
import { rotate, spin } from './math.js';

const GRAVITY = 9.81;
// How strongly the halves leave each other, take on the swing, keep the note's speed, and turn
const APART = 2, SWING = .06, ALONG = .3, TURN = 6;
// How far the middle of a half is from the cut
const MIDDLE = .1;

const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const unit = (v, none) => { const l = Math.hypot(...v); return l > 1e-5 ? v.map(n => n / l) : none; };

/** Seconds that halves are there: until the next note, with a longer maximum so cut notes remain visible. */
export const lifeOf = next => Math.max(.3, Math.min(3, (next + .05) * 1.5));

/** How much of a half is seen from `eye`: right before the eyes it would hide everything else, so it is gone there. */
export const seenFrom = (eye, at) => { const near = Math.max(0, Math.min(1, (Math.hypot(at[0] - eye[0], at[1] - eye[1], at[2] - eye[2]) - .8) / .5)); return near * near * (3 - 2 * near); };

/**
 * What throws the halves. `normal` is away from the cut, `swing` which way the saber went, `speed` how fast in metres a second,
 * `moves` how the note moves, `next` the seconds until the next note, `seed` makes no two alike but every replay the same.
 */
export function thrown({ normal, swing, speed, moves, height, next, seed = 0 }) {
  const way = unit(swing, [0, -1, 0]), ahead = unit(moves, [0, 0, -1]), along = dot(way, ahead), push = way.map((v, i) => (v - ahead[i] * along) * Math.min(speed, 60) * SWING + moves[i] * ALONG);
  // Low ones never fly up, high ones never down
  push[1] = height < 1.3 ? Math.min(push[1], 0) : Math.max(push[1], 0);
  const axis = unit(cross(normal, way), [1, 0, 0]), fast = TURN / Math.max(1, next * 2);
  return [1, -1].map(half => {
    const odd = [0, 1, 2].map(i => ((Math.sin((seed + 1) * (12.9898 + i * 41.7) + half) * 43758.5453) % 1) * .1);
    return { half, axis: axis.map(v => v * half), fast, speed: push.map((v, i) => v + (normal[i] + odd[i]) * half * APART) };
  });
}

/** Where a half is `t` seconds after the cut, for a note that was at `position` and turned as `rotation`. */
export function flown({ half, axis, fast, speed }, { position, rotation, normal, size = 1 }, t) {
  const a = axis, s = Math.sin(fast * t / 2), turned = [a[0] * s, a[1] * s, a[2] * s, Math.cos(fast * t / 2)], middle = normal.map(v => v * half * MIDDLE * size), now = rotate(turned, middle);
  return { position: position.map((v, i) => v + middle[i] - now[i] + speed[i] * t - (i === 1 ? GRAVITY * t * t / 2 : 0)), rotation: spin(turned, rotation) };
}
