// node example.mjs
import { load } from './model.mjs';

const Motion = await load(), still = [0, 0, 0, 1];
// Somebody of 1.7 m who goes half a metre to the right after 2 seconds
const poseAt = t => { const x = Math.min(.5, Math.max(0, t - 2)); return { head: { position: [x, 1.7, 0], rotation: still }, left: { position: [x - .25, 1.2, .35], rotation: still }, right: { position: [x + .25, 1.2, .35], rotation: still } }; };
const motion = new Motion(poseAt, 5);
for (let t = 0; t <= 5; t += .5) {
  const { x, feet } = motion.at(t);
  console.log(t.toFixed(1), 'hips', x.toFixed(3), ...feet.map((f, i) => `${i ? ' right' : ' left'} foot x ${f.x.toFixed(3)} z ${f.z.toFixed(3)} up ${f.up.toFixed(3)}`));
}
