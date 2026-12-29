// Makes two folders that can be put on Hugging Face as they are: the player of previews, and the estimate of hips, legs and steps (README.md).
// node export.mjs [--out=models] [--report=FILE of train.mjs]
import { copyFile, mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { habits } from '../../server/HighSaber.Server/wwwroot/hyperviewer/human.js';
import { BODY, ELBOW, KNOWN } from '../../server/HighSaber.Server/wwwroot/hyperviewer/people.js';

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
const report = args.report ? JSON.parse(await readFile(args.report, 'utf8')) : null;
await make('preview-player', {
  sources: ['human.js', 'math.js'], tensors: player,
  config: {
    model_type: 'beat-saber-preview-player', parameters: parameters(player), files: ['README.md', 'model.mjs', 'example.mjs'],
    space: { x: 'right', y: 'up', z: 'forward', unit: 'metre', eyes: 1.7, quaternion: 'xyzw' },
    ...report && { training: { plays: report.trainedOn, plays_added: report.added, maps: report.maps, plays_checked: report.checkedOn, least_accuracy: report.least, variety_weight: report.variety } },
  },
});
const legs = { 'body.weight': { shape: [Object.keys(BODY).length, KNOWN.length], values: Object.values(BODY).flat() }, 'elbow.weight': { shape: [ELBOW.length, ELBOW[0].length], values: ELBOW.flat() } };
await make('leg-estimation', {
  sources: ['body.js', 'math.js', 'values.js', 'cloth.js', 'people.js'], tensors: legs,
  config: {
    model_type: 'head-and-hands-leg-estimation', parameters: parameters(legs), files: ['README.md', 'model.mjs', 'example.mjs', 'legs.py', 'example.py'], rate: 60,
    inputs: KNOWN, outputs: Object.keys(BODY), elbow_inputs: ['one', 'x', 'y', 'z', 'xx', 'yy', 'zz', 'xy', 'xz', 'yz'], elbow_outputs: ['x', 'y', 'z'],
    space: { x: 'right', y: 'up', z: 'forward', unit: 'metre', quaternion: 'xyzw' },
  },
});
