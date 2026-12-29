import { Motion } from './src/body.js';
import { BODY, ELBOW, KNOWN } from './src/people.js';
import { readWeights } from './src/weights.mjs';

/** The class of the estimate, with the numbers of model.safetensors (or another file of the same kind). */
export async function load(file = new URL('./model.safetensors', import.meta.url)) {
  const { 'body.weight': body, 'elbow.weight': elbow } = await readWeights(file), wide = KNOWN.length;
  Object.keys(BODY).forEach((name, i) => { BODY[name] = body.values.slice(i * wide, (i + 1) * wide); });
  ELBOW.forEach((row, i) => row.splice(0, row.length, ...elbow.values.slice(i * row.length, (i + 1) * row.length)));
  return Motion;
}
