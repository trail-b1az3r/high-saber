import { Autoplay, Facing, learn } from './src/human.js';
import { readWeights } from './src/weights.mjs';

/** The class of the player, with the numbers of model.safetensors (or another file of the same kind). */
export async function load(file = new URL('./model.safetensors', import.meta.url)) {
  learn(Object.fromEntries(Object.entries(await readWeights(file)).map(([name, { shape, values }]) => [name, shape.length ? values : values[0]])));
  return Autoplay;
}
export { Facing };
