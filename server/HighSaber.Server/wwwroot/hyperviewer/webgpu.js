import { ATTRIBUTES, WGSL_HEAD, forWebGPU } from './glsl.js';
import { COMPARE, describe, stateKey } from './gpu.js';
import load, { parseGlsl, validate, writeWgsl } from './naga/naga.js';

const COLOR = 'rgba16float', DEPTH = 'depth24plus-stencil8';
const factors = ['zero', 'one', 'dst', 'src', 'one-minus-dst', 'src-alpha', 'one-minus-src', 'dst-alpha', 'one-minus-dst-alpha', 'src-alpha-saturated', 'one-minus-src-alpha'];
// What alpha takes where a colour is asked for
const alphas = ['zero', 'one', 'dst-alpha', 'src-alpha', 'one-minus-dst-alpha', 'src-alpha', 'one-minus-src-alpha', 'dst-alpha', 'one-minus-dst-alpha', 'one', 'one-minus-src-alpha'];
const hows = ['add', 'subtract', 'reverse-subtract', 'min', 'max'];
const does = ['keep', 'zero', 'replace', 'increment-clamp', 'decrement-clamp', 'invert', 'increment-wrap', 'decrement-wrap'];

let ids = 0;

export class WebGpu {
  static async open(canvas) {
    const adapter = await navigator.gpu.requestAdapter({ powerPreference: 'high-performance' });
    if (!adapter) return null;
    const features = ['texture-compression-etc2', 'texture-compression-bc', 'texture-compression-astc'].filter(f => adapter.features.has(f));
    const device = await adapter.requestDevice({ requiredFeatures: features, requiredLimits: { maxTextureDimension2D: adapter.limits.maxTextureDimension2D, maxVertexBuffers: Math.min(12, adapter.limits.maxVertexBuffers) } });
    await load({ module_or_path: new URL('./naga/naga_bg.wasm', import.meta.url) });
    const context = canvas.getContext('webgpu');
    return context ? new WebGpu(canvas, device, context) : null;
  }

  name = 'WebGPU';
  /** The canvas begins at its top, everything else at the bottom. */
  flipped = true;
  deep = true;
  samples = 4;
  #byHand = null;
  #blank = new Map();
  #pipelines = new Map();
  #groups = new Map();
  #samplers = new Map();

  constructor(canvas, device, context) {
    Object.assign(this, { canvas, device, context });
    this.screen = navigator.gpu.getPreferredCanvasFormat();
    context.configure({ device, format: this.screen, alphaMode: 'opaque' });
    device.lost.then(({ message }) => { this.problem ??= message || 'The device was lost.'; });
    device.addEventListener('uncapturederror', e => { this.problem ??= e.error.message; console.error(e.error.message); });
    this.#grow(1 << 20);
    const constant = device.createBuffer({ size: 32, usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST });
    device.queue.writeBuffer(constant, 0, new Float32Array([1, 1, 1, 1, 0, 0, 0, 1]));
    this.constant = constant;
  }

  #grow(size) {
    this.uniforms?.destroy();
    this.room = size;
    this.uniforms = this.device.createBuffer({ size, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    this.#groups.clear();
  }

  can(kind, width, height) {
    const side = +/^astc(\d+)$/.exec(kind)?.[1];
    // Here the largest size has to be made of whole blocks
    return side ? this.device.features.has('texture-compression-astc') && width % side === 0 && height % side === 0 : this.device.features.has('texture-compression-' + kind);
  }

  program(source) {
    const made = describe(source), { device } = this;
    const modules = forWebGPU(made).map((text, i) => {
      let code;
      try { const module = parseGlsl(text, { stage: i ? 'fragment' : 'vertex' }); code = WGSL_HEAD + writeWgsl(module, validate(module)); }
      catch (e) { throw new Error('A shader of this map doesn\'t run here: ' + (e.message ?? e)); }
      return device.createShaderModule({ code });
    });
    const both = GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, view = { sampler2D: '2d', samplerCube: 'cube', sampler3D: '3d', sampler2DArray: '2d-array' };
    const layout = device.createBindGroupLayout({ entries: [
      { binding: 0, visibility: both, buffer: { hasDynamicOffset: true } },
      ...made.samplers.flatMap((s, i) => [{ binding: 1 + i * 2, visibility: both, texture: { viewDimension: view[s.type] } }, { binding: 2 + i * 2, visibility: both, sampler: {} }]),
    ] });
    return Object.assign(made, { id: ++ids, modules, layout, size: made.words * 4, whole: device.createPipelineLayout({ bindGroupLayouts: [layout] }) });
  }

  #sampler(smooth, wrap, fine = false) {
    const key = smooth + wrap.join() + fine;
    if (!this.#samplers.has(key)) {
      const side = { repeat: 'repeat', clamp: 'clamp-to-edge', mirror: 'mirror-repeat' }, filter = smooth ? 'linear' : 'nearest';
      this.#samplers.set(key, this.device.createSampler({ addressModeU: side[wrap[0]], addressModeV: side[wrap[1]], addressModeW: side[wrap[0]], magFilter: filter, minFilter: filter, mipmapFilter: filter, maxAnisotropy: fine ? 8 : 1 }));
    }
    return this.#samplers.get(key);
  }

  texture({ width, height, format = 'rgba8', srgb = false, levels = null, kind = 'sampler2D', smooth = true, wrap = ['repeat', 'repeat'], target = false, layers = 1, fine = false }) {
    const { device } = this, end = srgb ? '-srgb' : '', side = +(/^astc(\d+)$/.exec(format)?.[1] ?? 4);
    const name = { rgba8: 'rgba8unorm' + end, r8: 'r8unorm', rgba16f: COLOR, etc2: 'etc2-rgba8unorm' + end, bc1: 'bc1-rgba-unorm' + end, bc3: 'bc3-rgba-unorm' + end }[format] ?? `astc-${side}x${side}-unorm${end}`;
    const packed = { etc2: 16, bc1: 8, bc3: 16 }[format] ?? (format.startsWith('astc') ? 16 : 0), each = { rgba8: 4, r8: 1, rgba16f: 8 }[format], cube = kind === 'samplerCube';
    const faces = cube ? levels ?? Array(6).fill([null]) : [levels ?? [null]];
    const texture = device.createTexture({ size: [width, height, cube ? 6 : layers], dimension: kind === 'sampler3D' ? '3d' : '2d', format: name, mipLevelCount: faces[0].length,
      usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST | (target ? GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC : 0) });
    faces.forEach((list, face) => list.forEach((bytes, mipLevel) => {
      if (!bytes) return;
      const w = Math.max(1, width >> mipLevel), h = Math.max(1, height >> mipLevel), across = packed ? Math.ceil(w / side) : w, down = packed ? Math.ceil(h / side) : h;
      const many = kind === 'sampler3D' ? Math.max(1, layers >> mipLevel) : layers;
      device.queue.writeTexture({ texture, mipLevel, origin: [0, 0, face] }, bytes, { bytesPerRow: across * (packed || each), rowsPerImage: down }, packed ? [across * side, down * side, many] : [w, h, many]);
    }));
    return { id: ++ids, texture, kind, width, height, sampler: this.#sampler(smooth, wrap, fine), view: texture.createView(cube ? { dimension: 'cube' } : kind === 'sampler2DArray' ? { dimension: '2d-array' } : {}), free: () => texture.destroy() };
  }

  /** A picture from canvases, one for each size. Their dots are never read, as browsers that guard against tracking give white or noise then. */
  drawn(canvases, { srgb = false, wrap } = {}) {
    const made = this.texture({ width: canvases[0].width, height: canvases[0].height, srgb, wrap, target: true, fine: true, levels: canvases.map(() => null) });
    canvases.forEach((source, mipLevel) => this.device.queue.copyExternalImageToTexture({ source, flipY: true }, { texture: made.texture, mipLevel }, [source.width, source.height]));
    return made;
  }

  /** Puts the picture a video has now into a texture. */
  film({ texture, width, height }, video) {
    const size = [Math.min(width, video.videoWidth), Math.min(height, video.videoHeight)], copy = source => this.device.queue.copyExternalImageToTexture({ source, flipY: true }, { texture }, size);
    if (!this.#byHand) try { return copy(video); } catch { this.#byHand = document.createElement('canvas').getContext('2d'); }
    // Some browsers can't copy from a video, but draw it
    const { canvas } = this.#byHand;
    if (canvas.width !== video.videoWidth || canvas.height !== video.videoHeight) Object.assign(canvas, { width: video.videoWidth, height: video.videoHeight });
    else this.#byHand.clearRect(0, 0, canvas.width, canvas.height);
    this.#byHand.drawImage(video, 0, 0);
    copy(canvas);
  }

  blank(kind) {
    if (!this.#blank.has(kind)) this.#blank.set(kind, this.texture({ width: 1, height: 1, kind, levels: kind === 'samplerCube' ? Array(6).fill([new Uint8Array(4)]) : [new Uint8Array([255, 255, 255, 255])] }));
    return this.#blank.get(kind);
  }

  target(width, height, { depth = false, many = false, smooth = true } = {}) {
    const texture = this.texture({ width, height, smooth, format: 'rgba16f', wrap: ['clamp', 'clamp'], target: true }), sampleCount = many ? this.samples : 1, owned = [];
    const store = format => { const made = this.device.createTexture({ size: [width, height], format, sampleCount, usage: GPUTextureUsage.RENDER_ATTACHMENT }); owned.push(made); return made.createView(); };
    return { width, height, texture, samples: sampleCount, color: many ? store(COLOR) : texture.view, resolve: many ? texture.view : undefined, depth: depth ? store(DEPTH) : null, free: () => { texture.free(); owned.forEach(t => t.destroy()); } };
  }

  /** A cube to draw into, one face at a time, for reflections. faces: a target for each. */
  cube(size) {
    const texture = this.texture({ width: size, height: size, kind: 'samplerCube', format: 'rgba16f', wrap: ['clamp', 'clamp'], target: true });
    const depth = this.device.createTexture({ size: [size, size], format: DEPTH, usage: GPUTextureUsage.RENDER_ATTACHMENT }), view = depth.createView();
    const faces = Array.from({ length: 6 }, (_, i) => ({ width: size, height: size, texture, samples: 1, color: texture.texture.createView({ dimension: '2d', baseArrayLayer: i, arrayLayerCount: 1 }), depth: view }));
    return { texture, faces, free: () => { texture.free(); depth.destroy(); } };
  }

  mesh({ attributes, indices }) {
    const { device } = this, store = (data, usage) => { const made = device.createBuffer({ size: Math.max(16, data.byteLength), usage: usage | GPUBufferUsage.COPY_DST }); device.queue.writeBuffer(made, 0, data); return made; };
    const buffers = new Map([...attributes].filter(([name]) => ATTRIBUTES.includes(name)).map(([name, a]) => [name, store(a.data, GPUBufferUsage.VERTEX)])), index = store(indices, GPUBufferUsage.INDEX);
    return { attributes, buffers, index, indices, count: indices.length, key: [...attributes].map(([name, a]) => ATTRIBUTES.indexOf(name) + ':' + a.size).sort().join(), free() { index.destroy(); this.turned?.destroy(); buffers.forEach(b => b.destroy()); } };
  }

  move(mesh, attributes, indices = null) { for (const [name, a] of attributes) if (mesh.buffers.has(name)) this.device.queue.writeBuffer(mesh.buffers.get(name), 0, a.data); if (indices) { this.device.queue.writeBuffer(mesh.index, 0, indices); mesh.indices = indices; mesh.turned?.destroy(); mesh.turned = null; } }

  /** Triangles that begin with their last corner. A flat colour is the first corner's here, and shaders made for OpenGL mean the last one's. */
  #turned(mesh) {
    if (!mesh.turned) {
      const list = new Uint32Array(mesh.indices.length);
      for (let i = 0; i + 2 < list.length; i += 3) { list[i] = mesh.indices[i + 2]; list[i + 1] = mesh.indices[i]; list[i + 2] = mesh.indices[i + 1]; }
      mesh.turned = this.device.createBuffer({ size: Math.max(16, list.byteLength), usage: GPUBufferUsage.INDEX | GPUBufferUsage.COPY_DST });
      this.device.queue.writeBuffer(mesh.turned, 0, list);
    }
    return mesh.turned;
  }

  #pipeline(program, state, mesh, mirrored, target) {
    const key = `${program.id}|${stateKey(state)}|${mesh.key}|${mirrored}|${target ? target.samples + '' + !!target.depth : 'screen'}`;
    let made = this.#pipelines.get(key);
    if (made) return made;
    const blend = state.blend && (([a, b, c, d, e, f]) => {
      const part = (names, from, to, how) => { const operation = hows[how] ?? 'add', all = operation === 'min' || operation === 'max'; return { srcFactor: all ? 'one' : names[from], dstFactor: all ? 'one' : names[to], operation }; };
      return { color: part(factors, a, b, e), alpha: part(alphas, c, d, f) };
    })(state.blend);
    const s = state.stencil, stencil = s ? { compare: COMPARE[s.test], failOp: does[s.fail], depthFailOp: does[s.behind], passOp: does[s.pass] } : undefined;
    made = this.device.createRenderPipeline({
      layout: program.whole,
      vertex: { module: program.modules[0], buffers: program.attributes.map(name => {
        const given = mesh.attributes.get(name);
        return { arrayStride: given ? given.size * 4 : 0, attributes: [{ shaderLocation: ATTRIBUTES.indexOf(name), offset: 0, format: given && given.size < 4 ? given.size === 1 ? 'float32' : `float32x${given.size}` : 'float32x4' }] };
      }) },
      fragment: { module: program.modules[1], targets: [{ format: target ? COLOR : this.screen, blend: blend || undefined, writeMask: (state.mask & 8 ? 1 : 0) | (state.mask & 4 ? 2 : 0) | (state.mask & 2 ? 4 : 0) | (state.mask & 1 ? 8 : 0) }] },
      // Unity's front is clockwise, and pictures are drawn upside down here
      primitive: { topology: 'triangle-list', frontFace: mirrored ? 'cw' : 'ccw', cullMode: ['none', 'front', 'back'][state.cull] },
      depthStencil: target?.depth ? { format: DEPTH, depthWriteEnabled: state.write, depthCompare: COMPARE[state.test] ?? 'always', depthBias: state.offset[1], depthBiasSlopeScale: state.offset[0], stencilFront: stencil, stencilBack: stencil, stencilReadMask: s?.reads ?? 255, stencilWriteMask: s?.writes ?? 0 } : undefined,
      multisample: { count: target?.samples ?? 1 },
    });
    this.#pipelines.set(key, made);
    return made;
  }

  #group(program, textures) {
    const key = program.id + ':' + textures.map(t => t.id).join();
    let made = this.#groups.get(key);
    if (!made) {
      if (this.#groups.size > 2000) this.#groups.clear();
      made = this.device.createBindGroup({ layout: program.layout, entries: [{ binding: 0, resource: { buffer: this.uniforms, size: program.size } }, ...textures.flatMap((t, i) => [{ binding: 1 + i * 2, resource: t.view }, { binding: 2 + i * 2, resource: t.sampler }])] });
      this.#groups.set(key, made);
    }
    return made;
  }

  #still = null;
  /** For videos: draws on a texture of its own from now on instead of on the canvas, whose picture browsers may only renew when they show it. */
  still(on) { this.#still?.texture.destroy(); this.#still?.buffer.destroy(); this.#still = null; this.kept = on; }

  /** What is drawn on: the canvas, or for a video the texture of the canvas's size. */
  #page() {
    if (!this.kept) return this.context.getCurrentTexture();
    const { width, height } = this.canvas;
    if (this.#still?.width !== width || this.#still.height !== height) {
      this.#still?.texture.destroy(); this.#still?.buffer.destroy();
      const row = Math.ceil(width * 4 / 256) * 256, canvas = document.createElement('canvas');
      canvas.width = width; canvas.height = height;
      this.#still = { width, height, row, canvas, pen: canvas.getContext('2d', { alpha: false, willReadFrequently: true }), image: new ImageData(width, height),
        texture: this.device.createTexture({ size: [width, height], format: this.screen, usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC }),
        buffer: this.device.createBuffer({ size: row * height, usage: GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ }) };
    }
    return this.#still.texture;
  }

  /** The picture that was drawn last after still(true), once the GPU is done with it, on a canvas. */
  async read() {
    const { width, height, row, canvas, pen, image, texture, buffer } = this.#still, encoder = this.device.createCommandEncoder();
    encoder.copyTextureToBuffer({ texture }, { buffer, bytesPerRow: row }, [width, height]);
    this.device.queue.submit([encoder.finish()]);
    await buffer.mapAsync(GPUMapMode.READ);
    const from = new Uint32Array(buffer.getMappedRange()), to = new Uint32Array(image.data.buffer), turned = this.screen.startsWith('bgra');
    for (let y = 0, i = 0; y < height; y++) for (let x = 0, at = y * row / 4; x < width; x++) { const p = from[at++]; to[i++] = turned ? 0xff000000 | p & 0xff00 | (p & 0xff) << 16 | p >>> 16 & 0xff : p | 0xff000000; }
    buffer.unmap();
    pen.putImageData(image, 0, 0);
    return canvas;
  }

  submit(frame) {
    const { device } = this;
    if (frame.used > this.room) this.#grow(frame.bytes.byteLength);
    if (frame.used) device.queue.writeBuffer(this.uniforms, 0, frame.bytes, 0, frame.used);
    const encoder = device.createCommandEncoder();
    let pass = null, target = null, last = {};
    for (const step of frame.steps) {
      if (step.from) {
        pass?.end();
        pass = null;
        encoder.copyTextureToTexture({ texture: step.from.texture.texture }, { texture: step.to.texture.texture }, [step.to.width, step.to.height]);
        continue;
      }
      if (!step.program) {
        pass?.end();
        target = step.target;
        last = {};
        const [r, g, b, a] = step.clear ?? [0, 0, 0, 0], kept = step.clearDepth ? 'clear' : 'load';
        pass = encoder.beginRenderPass({
          colorAttachments: [{ view: target ? target.color : this.#page().createView(), resolveTarget: target?.resolve, clearValue: { r, g, b, a }, loadOp: step.clear ? 'clear' : 'load', storeOp: 'store' }],
          depthStencilAttachment: target?.depth ? { view: target.depth, depthClearValue: 1, depthLoadOp: kept, depthStoreOp: 'store', stencilClearValue: step.stencil ?? 0, stencilLoadOp: kept, stencilStoreOp: 'store' } : undefined,
        });
        continue;
      }
      const { program, mesh } = step, pipeline = this.#pipeline(program, step.state, mesh, step.mirrored, target);
      if (last.pipeline !== pipeline) pass.setPipeline(pipeline);
      if (step.state.stencil) pass.setStencilReference(step.state.stencil.value);
      pass.setBindGroup(0, this.#group(program, step.textures), [step.at]);
      if (last.mesh !== mesh || last.program !== program) {
        program.attributes.forEach((name, i) => { const own = mesh.buffers.get(name); own ? pass.setVertexBuffer(i, own) : pass.setVertexBuffer(i, this.constant, name === 'in_COLOR0' ? 0 : 16, 16); });
        pass.setIndexBuffer(program.flat && !program.direct ? this.#turned(mesh) : mesh.index, 'uint32');
      }
      last = { pipeline, mesh, program };
      pass.drawIndexed(step.count, 1, step.start);
    }
    pass?.end();
    device.queue.submit([encoder.finish()]);
  }
}
