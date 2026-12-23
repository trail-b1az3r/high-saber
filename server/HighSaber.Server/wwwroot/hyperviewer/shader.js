// A shader of a bundle: its passes, their settings, and the version that fits the keywords that are on.
import { ATTRIBUTES, deepened, fromFar } from './glsl.js';
import { translate } from './dxbc.js';
import { lz4 } from './unpack.js';

// Programs for OpenGL have both parts in one, those for DirectX are apart
const GLES3 = 9, D3D11 = 4, PROGRAM = [4], VERTEX = [15, 16], FRAGMENT = [17, 18], HDR = 16;
// Unity 2018 to 2020 keep two lists of keywords in front of a program, later ones a single one
const ONE_LIST = 202012090;
const queues = { BACKGROUND: 1000, GEOMETRY: 2000, ALPHATEST: 2450, TRANSPARENT: 3000, OVERLAY: 4000 };
// Passes for light sources and shadows, which the game doesn't draw either
const LEFT_OUT = new Set(['FORWARDADD', 'SHADOWCASTER', 'META', 'DEFERRED', 'PREPASSBASE', 'PREPASSFINAL', 'MOTIONVECTORS']);

// Unity turns these on by itself for things that aren't part of a baked scene
const ALWAYS = new Set(['DIRECTIONAL', 'LIGHTPROBE_SH']);

const tagged = (tags, name) => tags?.tags?.find(([key]) => key.toUpperCase() === name)?.[1];

class Reader {
  at = 0;
  constructor(piece) { this.piece = piece; this.view = new DataView(piece.buffer, piece.byteOffset, piece.byteLength); }
  number() { return this.view.getInt32((this.at += 4) - 4, true); }
  bytes() { const size = this.number(), found = this.piece.subarray(this.at, this.at + size); this.at += Math.ceil(size / 4) * 4; return found; }
  word() { return new TextDecoder().decode(this.bytes()); }
}

export class Shader {
  #pieces;
  #programs = new Map();

  /** depths: the names of the textures that hold depth. */
  constructor(asset, gpu, depths = []) {
    this.gpu = gpu;
    this.depths = depths;
    this.asset = asset;
    const form = asset.m_ParsedForm;
    this.name = form.m_Name;
    this.keywords = form.m_KeywordNames ?? [];
    this.platform = [...asset.platforms].indexOf(GLES3);
    this.direct = this.platform < 0;
    if (this.direct) this.platform = [...asset.platforms].indexOf(D3D11);
    if (this.platform < 0) throw new Error('This map\'s effects are made for neither OpenGL nor DirectX 11, so a browser can\'t show them.');

    this.defaults = new Map();
    this.colors = new Set();
    this.pictures = new Map();
    for (const p of form.m_PropInfo.m_Props) {
      // 0 colour, 1 vector, 2 number, 3 number in a range, 4 texture, 5 whole number
      if (p.m_Type === 4) this.pictures.set(p.m_Name, p.m_DefTexture.m_DefaultName);
      else this.defaults.set(p.m_Name, p.m_Type < 2 ? [0, 1, 2, 3].map(i => p[`m_DefValue[${i}]`]) : p['m_DefValue[0]']);
      if (p.m_Type === 0 && !(p.m_Flags & HDR)) this.colors.add(p.m_Name);
    }

    const sub = form.m_SubShaders[0], casts = p => tagged(p.m_State?.m_Tags, 'LIGHTMODE')?.toUpperCase() === 'SHADOWCASTER';
    // Only what casts shadows is in the depth texture of the camera, as in Unity. The pass for it can come from the shader it falls back to
    this.casts = sub.m_Passes.some(casts) || /VertexLit|Diffuse|Specular|Standard|Bumped|Transparent\/Cutout/i.test(form.m_FallbackName ?? '');
    const [, base = 'GEOMETRY', more = '0'] = /^(\w+?)\s*([+-]\s*\d+)?$/.exec((tagged(sub.m_Tags, 'QUEUE') ?? 'Geometry').toUpperCase()) ?? [];
    this.queue = (queues[base] ?? 2000) + +more.replace(/\s/g, '');
    this.passes = sub.m_Passes.filter(p => p.m_Type !== 1).map(p => {
      if (p.m_Type === 2) return { grab: p.m_TextureName || '_GrabTexture' };
      const names = new Map((p.m_NameIndices ?? []).map(([name, i]) => [i, name]));
      const versions = (part, types) => {
        const { m_PlayerSubPrograms: player = [], m_SubPrograms: plain = [], m_ParameterBlobIndices: apart = [] } = part;
        return [...player.flatMap((list, tier) => list.map((v, i) => [v, apart[tier]?.[i]])), ...plain.map(v => [v])].filter(([v]) => types.includes(v.m_GpuProgramType)).map(([v, values]) => ({
          blob: v.m_BlobIndex, values, common: part.m_CommonParameters, names,
          keywords: v.m_KeywordIndices ? [...v.m_KeywordIndices].map(i => this.keywords[i]) : [...v.m_GlobalKeywordIndices, ...v.m_LocalKeywordIndices].map(i => names.get(i)),
        })).filter(v => !v.keywords.some(k => /STEREO|INSTANCING/.test(k)));
      };
      const parts = this.direct ? [versions(p.progVertex, VERTEX), versions(p.progFragment, FRAGMENT)] : [versions(p.progVertex, PROGRAM)];
      return { state: p.m_State, parts, mode: tagged(p.m_State.m_Tags, 'LIGHTMODE')?.toUpperCase() };
    }).filter(p => p.grab || p.parts.every(v => v.length) && !LEFT_OUT.has(p.mode));
  }

  /** What the bundle holds at a place of its list: a program with what is around it, or only the names of its values. */
  #piece(index) {
    const { asset, platform } = this;
    const list = name => { const all = asset[name][platform]; return typeof all === 'number' ? [all] : [...all]; };
    const packed = list('compressedLengths'), whole = list('decompressedLengths');
    this.#pieces ??= list('offsets').map((at, i) => lz4(asset.compressedBlob.subarray(at, at + packed[i]), whole[i]));
    const table = new DataView(this.#pieces[0].buffer), start = table.getInt32(4 + index * 12, true), piece = this.#pieces[table.getInt32(12 + index * 12, true)];
    return new Reader(piece.subarray(start, start + table.getInt32(8 + index * 12, true)));
  }

  #program(index) {
    const piece = this.#piece(index), version = piece.number();
    piece.at = 24;
    for (let lists = version < ONE_LIST ? 2 : 1; lists > 0; lists--) for (let left = piece.number(); left > 0; left--) piece.bytes();
    return { code: piece.bytes(), rest: piece };
  }

  /** One part of a DirectX program, and the names of what it reads. */
  #direct({ blob, values, common, names }) {
    let { code, rest } = this.#program(blob);
    const start = code.findIndex((_, i) => code[i] === 68 && code[i + 1] === 88 && code[i + 2] === 66 && code[i + 3] === 67);
    if (start < 0) throw new Error('A shader of this map has no DirectX 11 program.');
    code = code.slice(start);
    // Which part of a mesh goes where. The program says that itself
    if (values === undefined) { rest.number(); for (let left = rest.number(); left > 0; left--) { rest.number(); rest.number(); } } else { rest = this.#piece(values); rest.number(); }
    const groups = new Map(), buffers = new Map(), textures = new Map(), group = name => { if (!groups.has(name)) groups.set(name, []); return groups.get(name); };
    const value = () => { const name = rest.word(), type = rest.number(), rows = rest.number(), columns = rest.number(), matrix = rest.number() > 0, count = rest.number(), at = rest.number(); return { name, whole: type === 1 || type === 2 || type > 3, rows, columns, matrix, count, at }; };
    for (let left = rest.number(); left > 0; left--) {
      const list = group(rest.word());
      rest.number();
      for (let n = rest.number(); n > 0; n--) list.push(value());
      // Lists of structures, which only drawing many copies at once uses
      for (let n = rest.number(); n > 0; n--) { rest.word(); rest.number(); rest.number(); rest.number(); for (let m = rest.number(); m > 0; m--) value(); }
    }
    for (let left = rest.number(); left > 0; left--) {
      const name = rest.word(), type = rest.number(), slot = rest.number();
      rest.number();
      if (type === 0) { textures.set(slot, name); rest.number(); } else if (type === 1) buffers.set(slot, group(name));
    }
    // What all versions have in common is kept once
    for (const b of common?.m_ConstantBuffers ?? []) {
      const list = group(names.get(b.m_NameIndex)), read = p => ({ name: names.get(p.m_NameIndex), whole: p.m_Type === 1 || p.m_Type === 2 || p.m_Type > 3, count: p.m_ArraySize, at: p.m_Index });
      list.push(...b.m_VectorParams.map(p => ({ ...read(p), rows: 1, columns: p.m_Dim, matrix: false })), ...b.m_MatrixParams.map(p => ({ ...read(p), rows: p.m_RowCount, columns: 4, matrix: true })));
    }
    for (const b of common?.m_ConstantBufferBindings ?? []) buffers.set(b.m_Index, group(names.get(b.m_NameIndex)));
    for (const t of common?.m_TextureParams ?? []) textures.set(t.m_Index, names.get(t.m_NameIndex));
    return { code, buffers, textures };
  }

  /** on: a Set of keywords. The version with the most of them, and with as few others as can be. */
  program(pass, on, deep = false) {
    const known = deep ? pass.deep ??= new WeakMap() : pass.known ??= new WeakMap();
    if (known.has(on)) return known.get(on);
    const score = v => v.keywords.reduce((sum, k) => sum + (on.has(k) || ALWAYS.has(k) ? 1 : -100), 0), best = pass.parts.map(versions => versions.reduce((a, b) => score(b) > score(a) ? b : a)), key = best.map(v => v.blob).join() + (deep ? ' deep' : '');
    // One that can't be made is left out from then on, and only says so once
    if (!this.#programs.has(key)) {
      try {
        const source = this.direct ? translate(...best.map(v => this.#direct(v)), ATTRIBUTES) : fromFar(new TextDecoder().decode(this.#program(best[0].blob).code), this.depths);
        // Some leave the places to a stage between these two, which isn't there: nothing of theirs can be drawn
        this.#programs.set(key, /\bgl_Position\b/.test(source) ? Object.assign(this.gpu.program(deep ? deepened(source) : source), { direct: this.direct }) : null);
      }
      catch (e) { this.#programs.set(key, null); known.set(on, null); throw e; }
    }
    known.set(on, this.#programs.get(key));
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
