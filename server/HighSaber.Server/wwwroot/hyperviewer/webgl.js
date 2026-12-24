import { ATTRIBUTES, forWebGL } from './glsl.js';
import { describe, stateKey } from './gpu.js';

const filled = [1, 1, 1, 1], empty = [0, 0, 0, 1];

export class WebGl {
  static open(canvas) {
    const gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, powerPreference: 'high-performance' });
    if (!gl) throw new Error('This browser can\'t show 3D. It needs WebGPU or WebGL 2.');
    return new WebGl(canvas, gl);
  }

  name = 'WebGL 2';
  flipped = false;
  #state = {};
  #blank = new Map();

  constructor(canvas, gl) {
    this.canvas = canvas;
    this.gl = gl;
    this.deep = Boolean(gl.getExtension('EXT_color_buffer_float') || gl.getExtension('EXT_color_buffer_half_float'));
    this.packed = { etc2: gl.getExtension('WEBGL_compressed_texture_etc'), bc: gl.getExtension('WEBGL_compressed_texture_s3tc'), bcs: gl.getExtension('WEBGL_compressed_texture_s3tc_srgb'), astc: gl.getExtension('WEBGL_compressed_texture_astc') };
    this.soft = gl.getExtension('EXT_texture_filter_anisotropic');
    // Which corner of a triangle speaks for all of it, for flat colours: DirectX takes the first, OpenGL the last
    this.corner = gl.getExtension('WEBGL_provoking_vertex');
    this.samples = Math.min(4, gl.getParameter(gl.MAX_SAMPLES));
    this.uniforms = gl.createBuffer();
    this.room = 0;
    this.block = Math.min(65536, gl.getParameter(gl.MAX_UNIFORM_BLOCK_SIZE));
    canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); this.problem = 'The graphics card was taken away.'; });
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
  }

  can(kind) { return kind === 'etc2' ? !!this.packed.etc2 : kind === 'bc' ? !!(this.packed.bc && this.packed.bcs) : kind.startsWith('astc') ? !!this.packed.astc : false; }

  program(source) {
    const { gl } = this, made = describe(source), program = gl.createProgram();
    forWebGL(made).forEach((text, i) => {
      const shader = gl.createShader(i ? gl.FRAGMENT_SHADER : gl.VERTEX_SHADER);
      gl.shaderSource(shader, text);
      gl.compileShader(shader);
      gl.attachShader(program, shader);
    });
    for (const name of made.attributes) gl.bindAttribLocation(program, ATTRIBUTES.indexOf(name), name);
    gl.linkProgram(program);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS) && !gl.isContextLost())
      throw new Error('A shader of this map doesn\'t run here: ' + (gl.getAttachedShaders(program).map(s => gl.getShaderInfoLog(s)).find(Boolean) || gl.getProgramInfoLog(program)));
    const block = gl.getUniformBlockIndex(program, 'Hyper');
    if (block !== gl.INVALID_INDEX) gl.uniformBlockBinding(program, block, 0);
    gl.useProgram(this.#state.program = program);
    made.samplers.forEach((s, i) => gl.uniform1i(gl.getUniformLocation(program, s.name), i));
    return Object.assign(made, { program, size: made.words * 4 });
  }

  /** levels: bytes for each size, the largest first. For a cube, six lists. */
  texture({ width, height, format = 'rgba8', srgb = false, levels = null, kind = 'sampler2D', smooth = true, wrap = ['repeat', 'repeat'], layers = 1 }) {
    const { gl } = this, texture = gl.createTexture(), deep = kind === 'sampler3D' || kind === 'sampler2DArray', at = kind === 'samplerCube' ? gl.TEXTURE_CUBE_MAP : kind === 'sampler3D' ? gl.TEXTURE_3D : deep ? gl.TEXTURE_2D_ARRAY : gl.TEXTURE_2D;
    const [inside, outside, type] = {
      rgba8: [srgb ? gl.SRGB8_ALPHA8 : gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE], r8: [gl.R8, gl.RED, gl.UNSIGNED_BYTE], rgba16f: [gl.RGBA16F, gl.RGBA, gl.HALF_FLOAT],
      etc2: [srgb ? 0x9279 : 0x9278], bc1: [srgb ? 0x8C4D : 0x83F1], bc3: [srgb ? 0x8C4F : 0x83F3],
    }[format] ?? [({ astc4: 0x93B0, astc5: 0x93B2, astc6: 0x93B4, astc8: 0x93B7, astc10: 0x93BB, astc12: 0x93BD })[format] + (srgb ? 32 : 0)];
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(at, texture);
    const faces = kind === 'samplerCube' ? levels ?? Array(6).fill([null]) : [levels ?? [null]];
    faces.forEach((list, face) => list.forEach((bytes, level) => {
      if (bytes && format === 'rgba16f') bytes = new Uint16Array(bytes.slice().buffer);
      const w = Math.max(1, width >> level), h = Math.max(1, height >> level), to = kind === 'samplerCube' ? gl.TEXTURE_CUBE_MAP_POSITIVE_X + face : at;
      if (deep && !outside) gl.compressedTexImage3D(to, level, inside, w, h, layers, 0, bytes);
      else if (deep) gl.texImage3D(to, level, inside, w, h, kind === 'sampler3D' ? Math.max(1, layers >> level) : layers, 0, outside, type, bytes);
      else if (outside) gl.texImage2D(to, level, inside, w, h, 0, outside, type, bytes);
      else gl.compressedTexImage2D(to, level, inside, w, h, 0, bytes);
    }));
    const mips = faces[0].length, side = way => ({ repeat: gl.REPEAT, clamp: gl.CLAMP_TO_EDGE, mirror: gl.MIRRORED_REPEAT })[way];
    gl.texParameteri(at, gl.TEXTURE_MAX_LEVEL, mips - 1);
    gl.texParameteri(at, gl.TEXTURE_MAG_FILTER, smooth ? gl.LINEAR : gl.NEAREST);
    gl.texParameteri(at, gl.TEXTURE_MIN_FILTER, mips > 1 ? smooth ? gl.LINEAR_MIPMAP_LINEAR : gl.NEAREST_MIPMAP_NEAREST : smooth ? gl.LINEAR : gl.NEAREST);
    gl.texParameteri(at, gl.TEXTURE_WRAP_S, side(wrap[0]));
    gl.texParameteri(at, gl.TEXTURE_WRAP_T, side(wrap[1]));
    return { texture, at, kind, width, height, free: () => gl.deleteTexture(texture) };
  }

  /** A picture from canvases, one for each size. Their dots are never read, as browsers that guard against tracking give white or noise then. */
  drawn(canvases, { srgb = false, wrap } = {}) {
    const { gl } = this, made = this.texture({ width: canvases[0].width, height: canvases[0].height, srgb, wrap, levels: canvases.map(() => null) });
    gl.bindTexture(gl.TEXTURE_2D, made.texture);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    canvases.forEach((canvas, level) => gl.texImage2D(gl.TEXTURE_2D, level, srgb ? gl.SRGB8_ALPHA8 : gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, canvas));
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    // Sharp from the side too, as a trail or a blade mostly is
    if (this.soft) gl.texParameterf(gl.TEXTURE_2D, this.soft.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(8, gl.getParameter(this.soft.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
    return made;
  }

  /** Puts the picture a video has now into a texture. */
  film({ texture }, video) {
    const { gl } = this;
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, texture);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.SRGB8_ALPHA8, gl.RGBA, gl.UNSIGNED_BYTE, video);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
  }

  blank(kind) {
    if (!this.#blank.has(kind)) this.#blank.set(kind, this.texture({ width: 1, height: 1, kind, levels: kind === 'samplerCube' ? Array(6).fill([new Uint8Array(4)]) : [new Uint8Array([255, 255, 255, 255])] }));
    return this.#blank.get(kind);
  }

  /** Something to draw into, whose picture can then be used as a texture. */
  target(width, height, { depth = false, many = false, smooth = true } = {}) {
    const { gl } = this, texture = this.texture({ width, height, smooth, format: this.deep ? 'rgba16f' : 'rgba8', srgb: !this.deep, wrap: ['clamp', 'clamp'] });
    const flat = gl.createFramebuffer(), samples = many ? this.samples : 0, owned = [];
    gl.bindFramebuffer(gl.FRAMEBUFFER, flat);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture.texture, 0);
    const store = (format, as) => {
      const buffer = gl.createRenderbuffer();
      gl.bindRenderbuffer(gl.RENDERBUFFER, buffer);
      gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples, format, width, height);
      gl.framebufferRenderbuffer(gl.FRAMEBUFFER, as, gl.RENDERBUFFER, buffer);
      owned.push(buffer);
    };
    let frame = flat;
    if (samples) {
      gl.bindFramebuffer(gl.FRAMEBUFFER, frame = gl.createFramebuffer());
      store(this.deep ? gl.RGBA16F : gl.SRGB8_ALPHA8, gl.COLOR_ATTACHMENT0);
    }
    if (depth) store(gl.DEPTH24_STENCIL8, gl.DEPTH_STENCIL_ATTACHMENT);
    return { width, height, texture, frame, flat, depth, samples, free: () => { texture.free(); owned.forEach(b => gl.deleteRenderbuffer(b)); gl.deleteFramebuffer(flat); if (frame !== flat) gl.deleteFramebuffer(frame); } };
  }

  /** A cube to draw into, one face at a time, for reflections. faces: a target for each. */
  cube(size) {
    const { gl } = this, texture = this.texture({ width: size, height: size, kind: 'samplerCube', format: this.deep ? 'rgba16f' : 'rgba8', srgb: !this.deep, wrap: ['clamp', 'clamp'] });
    const depth = gl.createRenderbuffer();
    gl.bindRenderbuffer(gl.RENDERBUFFER, depth);
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH24_STENCIL8, size, size);
    const faces = Array.from({ length: 6 }, (_, i) => {
      const frame = gl.createFramebuffer();
      gl.bindFramebuffer(gl.FRAMEBUFFER, frame);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_POSITIVE_X + i, texture.texture, 0);
      gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_STENCIL_ATTACHMENT, gl.RENDERBUFFER, depth);
      return { width: size, height: size, texture, frame, flat: frame, depth: true, samples: 0 };
    });
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    return { texture, faces, free: () => { texture.free(); gl.deleteRenderbuffer(depth); faces.forEach(f => gl.deleteFramebuffer(f.frame)); } };
  }

  mesh({ attributes, indices }) {
    const { gl } = this, array = gl.createVertexArray(), buffers = [];
    gl.bindVertexArray(array);
    ATTRIBUTES.forEach((name, i) => {
      const given = attributes.get(name);
      if (!given) return;
      const buffer = gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
      gl.bufferData(gl.ARRAY_BUFFER, given.data, gl.STATIC_DRAW);
      gl.enableVertexAttribArray(i);
      gl.vertexAttribPointer(i, given.size, gl.FLOAT, false, 0, 0);
      buffers.push(buffer);
    });
    const buffer = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, buffer);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW);
    gl.bindVertexArray(null);
    buffers.push(buffer);
    return { array, attributes, count: indices.length, free: () => { gl.deleteVertexArray(array); buffers.forEach(b => gl.deleteBuffer(b)); } };
  }

  /** New places for the points of a mesh that moves by itself. */
  move(mesh, attributes, indices = null) {
    const { gl } = this;
    gl.bindVertexArray(mesh.array);
    if (indices) gl.bufferSubData(gl.ELEMENT_ARRAY_BUFFER, 0, indices);
    ATTRIBUTES.forEach((name, i) => {
      const given = attributes.get(name);
      if (!given) return;
      gl.bindBuffer(gl.ARRAY_BUFFER, gl.getVertexAttrib(i, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING));
      gl.bufferSubData(gl.ARRAY_BUFFER, 0, given.data);
    });
    gl.bindVertexArray(null);
  }

  #set(state, mirrored) {
    const { gl } = this, now = this.#state, key = stateKey(state);
    if (now.key === key && now.mirrored === mirrored) return;
    now.key = key;
    now.mirrored = mirrored;
    const factor = [gl.ZERO, gl.ONE, gl.DST_COLOR, gl.SRC_COLOR, gl.ONE_MINUS_DST_COLOR, gl.SRC_ALPHA, gl.ONE_MINUS_SRC_COLOR, gl.DST_ALPHA, gl.ONE_MINUS_DST_ALPHA, gl.SRC_ALPHA_SATURATE, gl.ONE_MINUS_SRC_ALPHA], how = [gl.FUNC_ADD, gl.FUNC_SUBTRACT, gl.FUNC_REVERSE_SUBTRACT, gl.MIN, gl.MAX];
    const compare = [gl.ALWAYS, gl.NEVER, gl.LESS, gl.EQUAL, gl.LEQUAL, gl.GREATER, gl.NOTEQUAL, gl.GEQUAL, gl.ALWAYS];
    const on = (what, wanted) => wanted ? gl.enable(what) : gl.disable(what);
    on(gl.BLEND, state.blend);
    if (state.blend) { const [a, b, c, d, e, f] = state.blend; gl.blendFuncSeparate(factor[a], factor[b], factor[c], factor[d]); gl.blendEquationSeparate(how[e] ?? gl.FUNC_ADD, how[f] ?? gl.FUNC_ADD); }
    // Unity: 8 is red, 1 is alpha
    gl.colorMask(!!(state.mask & 8), !!(state.mask & 4), !!(state.mask & 2), !!(state.mask & 1));
    on(gl.DEPTH_TEST, state.test !== 0 || state.write);
    gl.depthFunc(compare[state.test] ?? gl.ALWAYS);
    gl.depthMask(state.write);
    on(gl.CULL_FACE, state.cull);
    // Unity's front is clockwise
    gl.frontFace(mirrored ? gl.CCW : gl.CW);
    gl.cullFace(state.cull === 1 ? gl.FRONT : gl.BACK);
    on(gl.POLYGON_OFFSET_FILL, state.offset[0] || state.offset[1]);
    gl.polygonOffset(...state.offset);
    on(gl.STENCIL_TEST, state.stencil);
    if (state.stencil) {
      const s = state.stencil, does = [gl.KEEP, gl.ZERO, gl.REPLACE, gl.INCR, gl.DECR, gl.INVERT, gl.INCR_WRAP, gl.DECR_WRAP];
      gl.stencilMask(s.writes);
      gl.stencilFunc(compare[s.test] ?? gl.ALWAYS, s.value, s.reads);
      gl.stencilOp(does[s.fail], does[s.behind], does[s.pass]);
    }
  }

  submit(frame) {
    const { gl } = this;
    if (gl.isContextLost()) return;
    if (this.canvas.lostSize) this.canvas.lostSize = false;
    gl.bindBuffer(gl.UNIFORM_BUFFER, this.uniforms);
    if (frame.used > this.room) gl.bufferData(gl.UNIFORM_BUFFER, this.room = frame.bytes.byteLength, gl.STREAM_DRAW);
    if (frame.used) gl.bufferSubData(gl.UNIFORM_BUFFER, 0, new Uint8Array(frame.bytes, 0, frame.used));
    this.#state = {};
    let target = null, open = false;
    const finish = () => {
      if (open && target?.samples) {
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, target.frame);
        gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, target.flat);
        gl.blitFramebuffer(0, 0, target.width, target.height, 0, 0, target.width, target.height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
      }
      open = false;
    };
    for (const step of frame.steps) {
      if (step.from) {
        finish();
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, step.from.flat);
        gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, step.to.flat);
        gl.blitFramebuffer(0, 0, step.from.width, step.from.height, 0, 0, step.to.width, step.to.height, gl.COLOR_BUFFER_BIT, gl.LINEAR);
        target = null;
        continue;
      }
      if (!step.program) {
        finish();
        target = step.target;
        open = true;
        gl.bindFramebuffer(gl.FRAMEBUFFER, target?.frame ?? null);
        gl.viewport(0, 0, target?.width ?? this.canvas.width, target?.height ?? this.canvas.height);
        let what = 0;
        if (step.clear) { gl.colorMask(true, true, true, true); gl.clearColor(...step.clear); what |= gl.COLOR_BUFFER_BIT; }
        if (step.clearDepth && target?.depth) { gl.depthMask(true); gl.stencilMask(255); gl.clearDepth(1); gl.clearStencil(step.stencil ?? 0); what |= gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT; }
        if (what) gl.clear(what);
        this.#state = {};
        continue;
      }
      const { program, mesh } = step;
      if (this.#state.program !== program.program) gl.useProgram(this.#state.program = program.program);
      if (program.flat && this.corner) this.corner.provokingVertexWEBGL(program.direct ? this.corner.FIRST_VERTEX_CONVENTION_WEBGL : this.corner.LAST_VERTEX_CONVENTION_WEBGL);
      this.#set(step.state, step.mirrored);
      gl.bindBufferRange(gl.UNIFORM_BUFFER, 0, this.uniforms, step.at, program.size);
      step.textures.forEach((t, i) => { gl.activeTexture(gl.TEXTURE0 + i); gl.bindTexture(t.at, t.texture); });
      if (this.#state.mesh !== mesh) {
        gl.bindVertexArray(mesh.array);
        this.#state.mesh = mesh;
        ATTRIBUTES.forEach((name, i) => { if (!mesh.attributes.has(name)) gl.vertexAttrib4fv(i, name === 'in_COLOR0' ? filled : empty); });
      }
      gl.drawElements(gl.TRIANGLES, step.count, gl.UNSIGNED_INT, step.start * 4);
    }
    finish();
    gl.bindVertexArray(null);
  }
}
