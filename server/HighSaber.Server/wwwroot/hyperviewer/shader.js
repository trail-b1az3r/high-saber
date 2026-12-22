// A shader of a bundle: its passes, their settings, and the version that fits the keywords that are on.
import { lz4 } from './unpack.js';

const GLES3 = 9, PROGRAM = 4, HDR = 16;
const queues = { BACKGROUND: 1000, GEOMETRY: 2000, ALPHATEST: 2450, TRANSPARENT: 3000, OVERLAY: 4000 };
// Passes for light sources and shadows, which the game doesn't draw either
const LEFT_OUT = new Set(['FORWARDADD', 'SHADOWCASTER', 'META', 'DEFERRED', 'PREPASSBASE', 'PREPASSFINAL', 'MOTIONVECTORS']);

const tagged = (tags, name) => tags?.tags?.find(([key]) => key.toUpperCase() === name)?.[1];

export class Shader {
  #pieces;
  #programs = new Map();

  constructor(asset, gpu) {
    this.gpu = gpu;
    this.asset = asset;
    const form = asset.m_ParsedForm;
    this.name = form.m_Name;
    this.keywords = form.m_KeywordNames ?? [];
    this.platform = [...asset.platforms].indexOf(GLES3);
    if (this.platform < 0) throw new Error('This map\'s effects aren\'t made for a browser: its Android bundle has no OpenGL shaders.');

    this.defaults = new Map();
    this.colors = new Set();
    this.pictures = new Map();
    for (const p of form.m_PropInfo.m_Props) {
      // 0 colour, 1 vector, 2 number, 3 number in a range, 4 texture, 5 whole number
      if (p.m_Type === 4) this.pictures.set(p.m_Name, p.m_DefTexture.m_DefaultName);
      else this.defaults.set(p.m_Name, p.m_Type < 2 ? [0, 1, 2, 3].map(i => p[`m_DefValue[${i}]`]) : p['m_DefValue[0]']);
      if (p.m_Type === 0 && !(p.m_Flags & HDR)) this.colors.add(p.m_Name);
    }

    const sub = form.m_SubShaders[0];
    const [, base = 'GEOMETRY', more = '0'] = /^(\w+?)\s*([+-]\s*\d+)?$/.exec((tagged(sub.m_Tags, 'QUEUE') ?? 'Geometry').toUpperCase()) ?? [];
    this.queue = (queues[base] ?? 2000) + +more.replace(/\s/g, '');
    this.passes = sub.m_Passes.filter(p => p.m_Type !== 1).map(p => {
      if (p.m_Type === 2) return { grab: p.m_TextureName || '_GrabTexture' };
      const versions = [p.progVertex.m_PlayerSubPrograms?.[0] ?? [], p.progVertex.m_SubPrograms ?? []].flat().filter(v => v.m_GpuProgramType === PROGRAM)
        .map(v => ({ blob: v.m_BlobIndex, keywords: [...v.m_KeywordIndices].map(i => this.keywords[i]) })).filter(v => !v.keywords.some(k => /STEREO|INSTANCING/.test(k)));
      return { state: p.m_State, versions, mode: tagged(p.m_State.m_Tags, 'LIGHTMODE')?.toUpperCase() };
    }).filter(p => p.grab || p.versions.length && !LEFT_OUT.has(p.mode));
  }

  #source(index) {
    const { asset, platform } = this;
    const list = name => { const all = asset[name][platform]; return typeof all === 'number' ? [all] : [...all]; };
    const packed = list('compressedLengths'), whole = list('decompressedLengths');
    this.#pieces ??= list('offsets').map((at, i) => lz4(asset.compressedBlob.subarray(at, at + packed[i]), whole[i]));
    const table = new DataView(this.#pieces[0].buffer), start = table.getInt32(4 + index * 12, true), piece = this.#pieces[table.getInt32(12 + index * 12, true)], view = new DataView(piece.buffer);
    let at = start + 24;
    const skip = () => { const size = view.getInt32(at, true); at += 4 + Math.ceil(size / 4) * 4; };
    for (let left = view.getInt32((at += 4) - 4, true); left > 0; left--) skip();
    const size = view.getInt32(at, true);
    return new TextDecoder().decode(piece.subarray(at + 4, at + 4 + size));
  }

  /** on: a Set of keywords. The version with the most of them, and with as few others as can be. */
  program(pass, on) {
    const known = pass.known ??= new WeakMap();
    if (known.has(on)) return known.get(on);
    const score = v => v.keywords.reduce((sum, k) => sum + (on.has(k) || k === 'DIRECTIONAL' ? 1 : -100), 0), best = pass.versions.reduce((a, b) => score(b) > score(a) ? b : a);
    if (!this.#programs.has(best.blob)) this.#programs.set(best.blob, this.gpu.program(this.#source(best.blob)));
    known.set(on, this.#programs.get(best.blob));
    return known.get(on);
  }

  /** The pass's settings, some of which a material can choose. number: name → value. */
  static state({ state }, number) {
    const of = v => v.name && v.name !== '<noninit>' ? number(v.name) ?? v.val : v.val, b = state.rtBlend0, stencil = state.stencilOpFront.comp.val === 8 && state.stencilOp.comp.val !== 8 ? state.stencilOp : state.stencilOpFront;
    const blend = [b.srcBlend, b.destBlend, b.srcBlendAlpha, b.destBlendAlpha, b.blendOp, b.blendOpAlpha].map(of);
    const does = [of(stencil.pass), of(stencil.fail), of(stencil.zFail)], test = of(stencil.comp);
    return {
      blend: blend.join() === '1,0,1,0,0,0' ? null : blend, mask: of(b.colMask), test: of(state.zTest), write: of(state.zWrite) > 0, cull: of(state.culling), offset: [of(state.offsetFactor), of(state.offsetUnits)],
      stencil: (test === 0 || test === 8) && does.every(d => d === 0) ? null : { test, pass: does[0], fail: does[1], behind: does[2], value: of(state.stencilRef), reads: of(state.stencilReadMask), writes: of(state.stencilWriteMask) },
    };
  }
}
