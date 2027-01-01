import { Motion } from './src/body.js';
import { ELBOW, setLayers } from './src/people.js';
import { readWeights } from './src/weights.mjs';

/** The class of the estimate, with the numbers of model.safetensors (or another file of the same kind). */
export async function load(file = new URL('./model.safetensors', import.meta.url)) {
  const { 'elbow.weight': elbow, ...rest } = await readWeights(file), layers = [];
  while (rest[`layers.${layers.length}.weight`]) layers.push({ weight: rest[`layers.${layers.length}.weight`].values, bias: rest[`layers.${layers.length}.bias`].values });
  setLayers(layers);
  ELBOW.forEach((row, i) => row.splice(0, row.length, ...elbow.values.slice(i * row.length, (i + 1) * row.length)));
  return Motion;
}
