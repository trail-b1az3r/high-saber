// How far the viewer's feet are from real ones, steps included: node check.mjs POSES_FOLDER [other hyperviewer folder, to compare with]
import { readdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const own = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../server/HighSaber.Server/wwwroot/hyperviewer'), [folder, ...others] = process.argv.slice(2), WIDE = 25, RATE = 60;
const near = a => a - 2 * Math.PI * Math.round(a / (2 * Math.PI)), mean = l => l.reduce((a, b) => a + b, 0) / l.length;
const yawOf = ([x, , z]) => Math.atan2(x, z);
const { PLUS } = await import(pathToFileURL(path.join(own, 'plus.js')));
for (const [viewer, plus] of [...others, own].map(v => [v, null]).concat([[own, PLUS]])) {
  const { Motion } = await import(pathToFileURL(path.join(path.resolve(viewer), 'body.js'))), all = {};
  for (const file of (await readdir(folder)).filter(f => f.endsWith('.f64')).sort()) {
    const bytes = await readFile(path.join(folder, file)), rows = new Float64Array(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length)), count = rows.length / WIDE;
    const row = i => rows.subarray(i * WIDE, (i + 1) * WIDE), pose = t => { const r = row(Math.min(count - 1, Math.round(t * RATE))); return { head: { position: [...r.slice(0, 3)], rotation: [...r.slice(3, 7)] }, left: { position: [...r.slice(7, 10)], rotation: [0, 0, 0, 1] }, right: { position: [...r.slice(10, 13)], rotation: [0, 0, 0, 1] } }; };
    const from = performance.now(), motion = new Motion(pose, (count - 1) / RATE, .07, .11, false, plus), took = performance.now() - from, far = [], turned = [];
    let steps = 0, real = 0;
    motion.feet.forEach((f, side) => {
      let up = false;
      for (let i = 0; i < count; i++) {
        const r = row(i), at = r.subarray(13 + side * 3, 16 + side * 3), way = r.subarray(19 + side * 3, 22 + side * 3);
        far.push(Math.hypot(f.x[i] - at[0], f.z[i] - at[2]) * 100); turned.push(Math.abs(near(f.yaw[i] - yawOf(way))) * 180 / Math.PI);
        if (i && f.up[i] > 0 && !(f.up[i - 1] > 0)) steps++;
        // A real foot takes a step when it goes faster than half a metre a second, and has stopped in between
        if (i > 5) { const o = row(i - 6), speed = Math.hypot(at[0] - o[13 + side * 3], at[2] - o[15 + side * 3]) * 10; if (!up && speed > .5) { up = true; real++; } else if (up && speed < .15) up = false; }
      }
    });
    const kind = file.split('-')[0], minutes = count / RATE / 60;
    (all[kind] ??= []).push({ far: mean(far), turned: mean(turned), steps: steps / minutes, real: real / minutes, took: took / minutes });
  }
  console.log(path.relative(process.cwd(), viewer), plus ? 'with plus.js' : '');
  for (const [kind, l] of Object.entries(all)) console.log(' ', kind.padEnd(9), `feet ${mean(l.map(r => r.far)).toFixed(1)} cm, ${mean(l.map(r => r.turned)).toFixed(1)}° away; steps a minute ${mean(l.map(r => r.steps)).toFixed(0)}, real ${mean(l.map(r => r.real)).toFixed(0)}; ${mean(l.map(r => r.took)).toFixed(0)} ms for each minute (${l.length} recordings)`);
}
