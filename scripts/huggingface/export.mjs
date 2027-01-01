// Makes two folders that can be put on Hugging Face as they are: the player of previews, and the estimate of hips, legs and steps (README.md).
// node export.mjs [--out=models] [--report=FILE of train.mjs] [--moments=index.json of extract.mjs]
import { copyFile, mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { habits } from '../../server/HighSaber.Server/wwwroot/hyperviewer/human.js';
import { AMOUNTS, readInstinct } from '../../server/HighSaber.Server/wwwroot/hyperviewer/instinct.js';
import { LAYERS } from '../../server/HighSaber.Server/wwwroot/hyperviewer/legs.js';
import { DOES, ELBOW, KNOWN } from '../../server/HighSaber.Server/wwwroot/hyperviewer/people.js';

const here = path.dirname(fileURLToPath(import.meta.url)), root = path.resolve(here, '../..'), viewer = path.join(root, 'server/HighSaber.Server/wwwroot/hyperviewer');
const args = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('='))), out = path.resolve(args.out ?? path.join(root, 'models'));

/** tensors: name → { shape, values }. In doubles, so that every number is the one the website uses. */
function safetensors(tensors, metadata) {
  const header = { __metadata__: { format: 'np', ...metadata } }, data = [];
  let at = 0;
  for (const [name, { shape, values }] of Object.entries(tensors)) {
    const bytes = Buffer.from(Float64Array.from(values).buffer);
    header[name] = { dtype: 'F64', shape, data_offsets: [at, at += bytes.length] };
    data.push(bytes);
  }
  const text = Buffer.from(JSON.stringify(header)), padded = Buffer.concat([text, Buffer.alloc(-text.length & 7, 32)]), size = Buffer.alloc(8);
  size.writeBigUInt64LE(BigInt(padded.length));
  return Buffer.concat([size, padded, ...data]);
}

async function make(name, { sources, tensors, config }) {
  const folder = path.join(out, name), own = path.join(here, name);
  await mkdir(path.join(folder, 'src'), { recursive: true });
  for (const file of sources) await copyFile(path.join(viewer, file), path.join(folder, 'src', file));
  await copyFile(path.join(viewer, 'LICENSE'), path.join(folder, 'LICENSE'));
  await copyFile(path.join(here, 'weights.mjs'), path.join(folder, 'src/weights.mjs'));
  for (const file of config.files) await copyFile(path.join(own, file), path.join(folder, file));
  const { files, ...rest } = config;
  await writeFile(path.join(folder, 'model.safetensors'), safetensors(tensors, { model: name }));
  await writeFile(path.join(folder, 'config.json'), JSON.stringify(rest, null, 2) + '\n');
  await writeFile(path.join(folder, 'package.json'), JSON.stringify({ name, version: '1.0.0', private: true, type: 'module', main: 'model.mjs', license: 'GPL-3.0-only' }, null, 2) + '\n');
  console.log(folder);
}

const parameters = tensors => Object.values(tensors).reduce((sum, t) => sum + t.values.length, 0);
const player = Object.fromEntries(Object.entries(habits).map(([name, v]) => [name, Array.isArray(v) ? { shape: [v.length], values: v } : { shape: [], values: [v] }]));
// The network: PyTorch's order, [out, in]
const bytes = await readFile(path.join(viewer, 'instinct.bin')), net = readInstinct(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length));
net.layers.forEach(({ from, to, weights, biases }, i) => Object.assign(player, { [`layers.${i}.weight`]: { shape: [to, from], values: weights }, [`layers.${i}.bias`]: { shape: [to], values: biases } }));
player.amounts = { shape: [AMOUNTS], values: net.amounts };
const network = net.layers.reduce((sum, l) => sum + l.weights.length + l.biases.length, 0), moments = args.moments ? JSON.parse(await readFile(args.moments, 'utf8')).plays : [];
const report = args.report ? JSON.parse(await readFile(args.report, 'utf8')) : null;
await make('preview-player', {
  sources: ['human.js', 'instinct.js', 'math.js'], tensors: player,
  config: {
    model_type: 'beat-saber-preview-player', parameters: parameters(player), network: { parameters: network, layers: net.layers.length, sizes: [net.layers[0].from, ...net.layers.map(l => l.to)], activation: 'leaky_relu', slope: .01 }, files: ['README.md', 'model.mjs', 'example.mjs'],
    space: { x: 'right', y: 'up', z: 'forward', unit: 'metre', eyes: 1.7, quaternion: 'xyzw' },
    ...report && { training: { plays: report.trainedOn, plays_added: report.added, plays_checked: report.checkedOn, least_accuracy: report.least, variety_weight: report.variety } },
    ...moments.length && { network_training: { plays: moments.filter(p => !p.checked).length, maps: new Set(moments.filter(p => !p.checked).map(p => p.leaderboard)).size, plays_checked: moments.filter(p => p.checked).length, maps_checked: new Set(moments.filter(p => p.checked).map(p => p.leaderboard)).size, moments: moments.filter(p => !p.checked).reduce((n, p) => n + p.rows, 0) } },
  },
});
const wide = LAYERS.map(l => l.bias.length), legs = { ...Object.fromEntries(LAYERS.flatMap(({ weight, bias }, i) => [[`layers.${i}.weight`, { shape: [bias.length, weight.length / bias.length], values: weight }], [`layers.${i}.bias`, { shape: [bias.length], values: bias }]])), 'elbow.weight': { shape: [ELBOW.length, ELBOW[0].length], values: ELBOW.flat() } };
await make('leg-estimation', {
  sources: ['body.js', 'math.js', 'values.js', 'cloth.js', 'people.js', 'legs.js'], tensors: legs,
  config: {
    model_type: 'head-and-hands-leg-estimation', parameters: parameters(legs), files: ['README.md', 'model.mjs', 'example.mjs', 'legs.py', 'example.py'], rate: 60,
    inputs: KNOWN, outputs: DOES, layers: LAYERS.length, sizes: [KNOWN.length, ...wide], activation: 'tanh', residual: 'when a layer has as many outputs as inputs', mirrored: true, elbow_inputs: ['one', 'x', 'y', 'z', 'xx', 'yy', 'zz', 'xy', 'xz', 'yz'], elbow_outputs: ['x', 'y', 'z'],
    space: { x: 'right', y: 'up', z: 'forward', unit: 'metre', quaternion: 'xyzw' },
  },
});
