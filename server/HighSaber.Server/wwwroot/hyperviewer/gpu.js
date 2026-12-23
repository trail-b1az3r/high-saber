// One way to draw, with WebGPU or WebGL 2 behind it. A frame is written down first and sent off at once at its end.
// Pictures lie in memory from the bottom row up, in both.
import { prepare } from './glsl.js';

const states = new WeakMap();

/** A state in short. Not kept on the state itself, as a changed copy of it would have it too. */
export function stateKey(state) {
  let key = states.get(state);
  if (!key) states.set(state, key = JSON.stringify(state));
  return key;
}

/** How a pass draws. Numbers as Unity has them. */
export const SOLID = { blend: null, mask: 15, test: 4, write: true, cull: 2, offset: [0, 0], stencil: null };
/** Unity's numbers: 0 is not set. */
export const COMPARE = ['always', 'never', 'less', 'equal', 'less-equal', 'greater', 'not-equal', 'greater-equal', 'always'];

const ALIGN = 256;
const hidden = 'hlslcc_mtx4x4';

/** DirectX has the picture upside down, and depth from 1 close by to 0 far away. Unity gives its shaders other values for that. */
const flip = m => Float32Array.from(m, (v, i) => i % 4 === 1 ? -v : i % 4 === 2 ? (m[i + 1] - v) / 2 : v);
const other = new Map([['unity_MatrixVP', flip], ['glstate_matrix_projection', flip], ['_ProjectionParams', ([, ...rest]) => [-1, ...rest]],
  ['_ZBufferParams', ([, y, , w]) => [y - 1, 1, (y - 1) * w / y, w / y]]]);

/** Even light from everywhere for shaders that want some. The game's own light isn't known here, and without any they are black. */
const plain = { unity_SHAr: [0, .1, 0, .5], unity_SHAg: [0, .1, 0, .5], unity_SHAb: [0, .1, 0, .5], _WorldSpaceLightPos0: [0, 1, 0, 0] };

export class Frame {
  constructor(gpu) { this.gpu = gpu; this.steps = []; this.bytes = new ArrayBuffer(1 << 20); this.#views(); this.used = 0; this.draws = 0; }
  #views() { this.floats = new Float32Array(this.bytes); this.ints = new Int32Array(this.bytes); }

  clear() { this.steps.length = 0; this.used = 0; this.draws = 0; }

  /** From here on, draws go to this target. Without a colour to clear with, it keeps what it has. */
  pass(target, clear = null, clearDepth = clear !== null) { const step = { target, clear, clearDepth, stencil: 0 }; this.target = target; this.steps.push(step); return step; }

  /** Copies the picture so far, for what looks through itself. */
  copy(from, to) { this.steps.push({ from, to }); }

  /** look: name → number, list of numbers, or texture. parts: how many of the mesh's triangles, and from where. */
  draw(program, state, mesh, start, count, look, mirrored = false) {
    const size = Math.ceil(program.words * 4 / ALIGN) * ALIGN;
    if (this.used + size > this.bytes.byteLength) {
      const more = new ArrayBuffer(this.bytes.byteLength * 2);
      new Uint8Array(more).set(new Uint8Array(this.bytes));
      this.bytes = more;
      this.#views();
    }
    const base = this.used / 4;
    this.floats.fill(0, base, base + size / 4);
    for (const u of program.values) {
      let value = look(u.key);
      if (value == null && program.direct) value = plain[u.key];
      if (value == null) continue;
      if (program.direct && other.has(u.key)) value = other.get(u.key)(value);
      const to = u.whole ? this.ints : this.floats, at = base + u.at;
      if (typeof value === 'number') to[at] = value;
      else for (let i = 0, count = u.count ? u.count * 4 : u.words; i < count && i < value.length; i++) to[at + i] = value[i];
    }
    // Nothing can be read while it is drawn into, like a mirror inside of its own reflection
    const textures = program.samplers.map(s => { const t = look(s.name); return t && typeof t === 'object' && t.kind === s.type && t !== this.target?.texture ? t : this.gpu.blank(s.type); });
    this.steps.push({ program, state, mesh, start, count, textures, mirrored, at: this.used });
    this.used += size;
    this.draws++;
  }
}

/** What both kinds share: the parts of a program that don't depend on who draws. */
export function describe(source) {
  const made = prepare(source);
  return { ...made, source, flat: /^[ \t]*flat\s+(?:in|out)\b/m.test(made.parts[1]), values: [...made.uniforms].map(([name, u]) => ({ ...u, key: name.startsWith(hidden) ? name.slice(hidden.length) : name })) };
}

/** Picks the newest the browser has. */
export async function openGpu(canvas, wanted) {
  if (wanted !== 'webgl' && navigator.gpu) {
    try {
      const { WebGpu } = await import('./webgpu.js'), gpu = await WebGpu.open(canvas);
      if (gpu) return gpu;
    } catch (e) { console.warn('WebGPU isn\'t usable here:', e); }
    // A canvas that was given to one kind can't be used by the other
    const fresh = canvas.cloneNode();
    canvas.replaceWith(fresh);
    canvas = fresh;
  }
  const { WebGl } = await import('./webgl.js');
  return WebGl.open(canvas);
}
