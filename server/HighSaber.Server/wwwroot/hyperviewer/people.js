// How people move, learnt from recordings of real people: what the rest of a body does while its head and hands are somewhere.
// A network of five layers (legs.js, made by scripts/leg-estimation) learnt it from about 1,800 recordings of 112 people from mocap.cs.cmu.edu, which are free to use,
// and from 66 long ones of people who play Beat Saber, Blade & Sorcery and table tennis in VR: VRMotion (Zhang et al., CC BY 4.0, huggingface.co/datasets/strfysy/VRMotion).
// "The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217."
// The elbows are from CMU and from dances of AIST++ (Google, CC BY 4.0, google.github.io/aistplusplus_dataset; the dances are from the AIST Dance Video Database).
// Only numbers come from them. Lengths are shares of how high the eyes are, seen from the way the player looks.

import { LAYERS } from './legs.js';

/** What is known, for each moment. The hands are where they are from the neck, now (left, right) and on average around that moment (…Slow). */
export const KNOWN = ['low', 'tiltX', 'tiltZ', 'nod', 'look', 'leftX', 'leftY', 'leftZ', 'rightX', 'rightY', 'rightZ', 'leftSlowX', 'leftSlowY', 'leftSlowZ', 'rightSlowX', 'rightSlowY', 'rightSlowZ', 'shiftX', 'shiftZ', 'speedX', 'speedZ', 'lowLow', 'lowTilt', 'lookSlow', 'wayX', 'wayZ'];

/** What the body does: where hips and feet are from the neck, how far hips and chest are turned and tilted, how much the back is bent. */
export const DOES = ['hipsX', 'hipsZ', 'back', 'hipsTurn', 'chestTurn', 'hipsTiltX', 'hipsTiltZ', 'chestTiltX', 'chestTiltZ', 'feetX', 'feetZ', 'apartX', 'apartZ', 'leftTurn', 'rightTurn'];

/** The same person in a mirror: for each name, which one it becomes, and whether it turns around. */
const ODD = ['tiltX', 'look', 'shiftX', 'speedX', 'lookSlow', 'wayX', 'leftX', 'rightX', 'leftSlowX', 'rightSlowX', 'hipsX', 'hipsTurn', 'chestTurn', 'hipsTiltX', 'chestTiltX', 'feetX', 'apartZ', 'leftTurn', 'rightTurn'];
const mirror = names => names.map(name => [names.indexOf(name.replace(/^left|^right/, side => side === 'left' ? 'right' : 'left')), ODD.includes(name) ? -1 : 1]), [INTO, OUT] = [KNOWN, DOES].map(mirror);

// Long replays have tens of thousands of moments, so every layer writes into the same lists again
const ready = list => list.map(({ weight, bias }) => ({ weight: Float64Array.from(weight), bias: Float64Array.from(bias), out: new Float64Array(bias.length) }));
let layers = ready(LAYERS), other = new Float64Array(KNOWN.length);

/** Another network of the same kind: scripts/huggingface/leg-estimation reads its numbers from a file. */
export function setLayers(list) { layers = ready(list); }

function once(now, layers) {
  layers.forEach(({ weight, bias, out }, n) => {
    const from = now.length, to = out.length, last = n === layers.length - 1, on = from === to;
    for (let i = 0, w = 0; i < to; i++) {
      let sum = bias[i];
      for (let k = 0; k < from; k++) sum += weight[w++] * now[k];
      out[i] = last ? sum : Math.tanh(sum) + (on ? now[i] : 0);
    }
    now = out;
  });
  return now;
}

/**
 * The larger network, for players with much PP (plus.js): { layers, seconds, names }. Besides KNOWN it is told the names again, some seconds before and after.
 * Feet go by more than one moment then: see Motion.
 */
export class Plus {
  constructor({ layers, seconds, names }) {
    Object.assign(this, { layers: ready(layers), seconds, names, into: [...INTO] });
    for (const _ of seconds) { const from = this.into.length; this.into.push(...mirror(names).map(([k, sign]) => [from + k, sign])); }
  }
}

/** What a body does (in the order of DOES) when this is known (in the order of KNOWN, and what Plus wants besides). What a person in a mirror does is what the person does, in a mirror. */
export function bodyOf(told, plus = null) {
  const into = plus?.into ?? INTO, net = plus?.layers ?? layers, one = once(told, net).slice();
  if (other.length !== into.length) other = new Float64Array(into.length);
  for (let i = 0; i < other.length; i++) other[i] = told[into[i][0]] * into[i][1];
  const two = once(other, net);
  return one.map((v, i) => (v + two[OUT[i][0]] * OUT[i][1]) / 2);
}

/** Where an elbow points, from where the hand is from the shoulder [outwards, up, ahead] in arm's lengths: 1, x, y, z, xx, yy, zz, xy, xz, yz. */
export const ELBOW = [[.31, -.22, .3, .35, -.17, .05, -.06, .69, .33, -.09], [-.44, -.14, -.07, -.56, -.3, .43, .3, -.28, .24, .43], [-.55, -.13, .47, .34, .36, .07, .36, .12, -.61, .32]];

/** A step of some metres: how long it takes, how high the foot and its heel come. */
export const step = far => ({ lasts: Math.min(.5, .24 + .36 * far), up: .022 + .07 * far, heel: Math.min(.6, .2 + .65 * far), toes: Math.min(.15, .01 + .2 * far) });
