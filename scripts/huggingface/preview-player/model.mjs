import { Autoplay, Facing, follow, learn } from './src/human.js';
import { readWeights } from './src/weights.mjs';

/** The class of the player, with the numbers of model.safetensors (or another file of the same kind). */
export async function load(file = new URL('./model.safetensors', import.meta.url), { network = true } = {}) {
  const { amounts, ...rest } = await readWeights(file), layers = [], habits = {};
  for (const [name, { shape, values }] of Object.entries(rest)) {
    const [, i, part] = /^layers\.(\d+)\.(weight|bias)$/.exec(name) ?? [];
    if (!part) habits[name] = shape.length ? values : values[0];
    else if (part === 'bias') (layers[i] ??= {}).biases = Float32Array.from(values);
    else layers[i] = { ...layers[i], from: shape[1], to: shape[0], weights: Float32Array.from(values) };
  }
  learn(habits);
  // Without the network, the habits play on their own
  follow(network ? { layers, amounts: amounts.values } : null);
  return Autoplay;
}
export { Facing };
