// Reads a .safetensors file of doubles: name → { shape, values }.
import { readFile } from 'node:fs/promises';

export async function readWeights(file) {
  const bytes = await readFile(file), size = Number(bytes.readBigUInt64LE(0)), header = JSON.parse(bytes.subarray(8, 8 + size).toString('utf8')), made = {};
  delete header.__metadata__;
  for (const [name, { dtype, shape, data_offsets: [from, to] }] of Object.entries(header)) {
    if (dtype !== 'F64') throw new Error(`${name} is ${dtype}, not F64`);
    const part = bytes.subarray(8 + size + from, 8 + size + to);
    made[name] = { shape, values: Array.from({ length: part.length / 8 }, (_, i) => part.readDoubleLE(i * 8)) };
  }
  return made;
}
