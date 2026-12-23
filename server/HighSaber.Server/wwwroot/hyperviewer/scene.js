// What a map puts into the world out of its bundle: prefabs with their meshes, sprites, materials and animations.
import { Kind } from './unity.js';
import { Clip, crc } from './clip.js';
import { IDENTITY, inverse, lightOf, place, point, times, toLight, volume } from './math.js';
import { readMesh } from './mesh.js';
import { primitive } from './primitives.js';
import { readTexture } from './picture.js';
import { Shader } from './shader.js';
import { turn } from './values.js';
import { Emitter } from './particles.js';
import { isText, layOut } from './text.js';

const xyz = v => [v.x, v.y, v.z], xyzw = v => [v.x, v.y, v.z, v.w];
const ACTIVE = crc('m_IsActive'), ENABLED = crc('m_Enabled');

/** A material as it is now: what the bundle says, and on top what the map changes. */
export class Material {
  changes = new Map();
  #states = new Map();
  #asked = new Map();
  #known = new Map();

  constructor(asset, assets) {
    this.asset = asset;
    this.name = asset.m_Name;
    this.shader = assets.shader(asset.m_Shader);
    this.keywords = new Set(asset.m_ValidKeywords ?? asset.m_ShaderKeywords?.split(' ') ?? []);
    this.on = this.keywords;
    this.queue = asset.m_CustomRenderQueue >= 0 ? asset.m_CustomRenderQueue : this.shader.queue;
    const saved = asset.m_SavedProperties, { colors, defaults, pictures } = this.shader, known = this.#known;
    for (const [name, value] of defaults) known.set(name, colors.has(name) ? lightOf(value) : value);
    for (const [name, value] of [...saved.m_Ints ?? [], ...saved.m_Floats]) if (defaults.has(name)) known.set(name, value);
    for (const [name, c] of saved.m_Colors) if (defaults.has(name)) { const value = [c.r, c.g, c.b, c.a]; known.set(name, colors.has(name) ? lightOf(value) : value); }
    // A picture nobody has set. One of that name for all materials comes before it
    this.unset = name => pictures.has(name) ? assets.plain(pictures.get(name)) : undefined;
    for (const [name, t] of saved.m_TexEnvs) {
      if (!pictures.has(name)) continue;
      known.set(name + '_ST', [t.m_Scale.x, t.m_Scale.y, t.m_Offset.x, t.m_Offset.y]);
      const texture = assets.texture(t.m_Texture);
      if (texture) known.set(name, texture);
    }
  }

  /** value: number, colour as in files, or texture. */
  change(name, value) { this.changes.set(name, Array.isArray(value) && this.shader.colors.has(name) ? lightOf(value) : value); }
  reset() { this.changes.clear(); this.on = this.keywords; }
  switch(name, on) { if (this.on.has(name) === on) return; this.on = new Set(this.on); this.on[on ? 'add' : 'delete'](name); }

  get(name) {
    const value = this.changes.get(name) ?? this.#known.get(name);
    if (value !== undefined || !name.endsWith('_TexelSize')) return value;
    const t = this.get(name.slice(0, -10));
    return t && typeof t === 'object' && 'width' in t ? [1 / t.width, 1 / t.height, t.width, t.height] : undefined;
  }

  state(pass, globals) {
    const number = name => { const v = this.get(name) ?? globals.get(name); return typeof v === 'number' ? Math.round(v) : undefined; };
    if (!this.#asked.has(pass)) {
      const names = new Set();
      Shader.state(pass, name => { names.add(name); return undefined; });
      this.#asked.set(pass, { names: [...names], id: this.#asked.size });
    }
    // Only what the material can choose makes a difference
    const { names, id } = this.#asked.get(pass);
    let key = id + '';
    for (const name of names) key += ',' + number(name);
    if (!this.#states.has(key)) this.#states.set(key, Shader.state(pass, number));
    return this.#states.get(key);
  }
}

/** Everything in a bundle that has been put on the GPU, once each. */
export class Assets {
  #made = new Map();
  problems = new Set();
  /** What cameras in prefabs draw into: the texture's number → target */
  targets = new Map();
  depths = [];

  constructor(bundle, gpu) { this.bundle = bundle; this.gpu = gpu; }

  /** The textures that cameras in the bundle draw into. */
  get #filmed() { return this.filmed ??= new Set(this.bundle.of(Kind.Camera).map(c => this.bundle.at(c.m_TargetTexture)?.id).filter(id => id !== undefined)); }

  #once(id, make) {
    if (!this.#made.has(id)) {
      let made = null;
      // One broken piece doesn't take the rest with it
      try { made = make(); } catch (e) { this.problems.add(e.message); }
      this.#made.set(id, made);
    }
    return this.#made.get(id);
  }

  #from(reference, make) { const asset = this.bundle.at(reference); return asset ? this.#once(asset.id, () => make(asset)) : null; }

  shader(reference) {
    const made = this.#from(reference, asset => new Shader(asset, this.gpu, this.depths));
    if (!made) throw new Error('A material of this map has no shader that can be used here.');
    return made;
  }
  texture(reference) { return this.#from(reference, asset => asset.kind === Kind.Texture2D || asset.kind === Kind.Cubemap ? readTexture(asset, this.bundle, this.gpu) : asset.kind === Kind.RenderTexture ? this.#screen(asset) : null); }
  material(reference) { return this.#from(reference, asset => new Material(asset, this)); }
  materialAt(path) { const asset = this.bundle.asset(path); return asset?.kind === Kind.Material ? this.#once(asset.id, () => new Material(asset, this)) : null; }
  textureAt(path) { const asset = this.bundle.asset(path); return asset?.kind === Kind.Texture2D ? this.#once(asset.id, () => readTexture(asset, this.bundle, this.gpu)) : null; }
  mesh(reference) {
    const upload = read => read && Object.assign(this.gpu.mesh(read), { parts: read.parts, box: read.box, indices: read.indices });
    return this.#from(reference, asset => upload(readMesh(asset, this.bundle))) ?? this.#once('primitive ' + reference?.m_PathID, () => upload(primitive(reference)));
  }

  sprite(reference) {
    return this.#from(reference, asset => {
      const rd = asset.m_RD, texture = this.texture(rd.texture);
      const read = readMesh({ m_VertexData: rd.m_VertexData, m_IndexBuffer: rd.m_IndexBuffer, m_SubMeshes: rd.m_SubMeshes, m_StreamData: {}, m_LocalAABB: { m_Center: { x: 0, y: 0, z: 0 }, m_Extent: { x: 0, y: 0, z: 0 } } }, this.bundle);
      const p = read.attributes.get('in_POSITION0').data, low = [Infinity, Infinity, Infinity], high = low.map(v => -v);
      for (let i = 0; i < p.length; i++) { low[i % 3] = Math.min(low[i % 3], p[i]); high[i % 3] = Math.max(high[i % 3], p[i]); }
      if (!read.attributes.get('in_TEXCOORD0')?.data.some(v => v) && texture) {
        // Where each point is in the picture. Bundles have only zeros there
        const uv = new Float32Array(read.count * 2), t = rd.uvTransform;
        for (let i = 0; i < read.count; i++) { uv[i * 2] = (p[i * 3] * t.x + t.y) / texture.width; uv[i * 2 + 1] = (p[i * 3 + 1] * t.z + t.w) / texture.height; }
        read.attributes.set('in_TEXCOORD0', { size: 2, data: uv });
      }
      return Object.assign(this.gpu.mesh(read), { parts: read.parts, texture, box: { center: low.map((v, i) => (v + high[i]) / 2), extent: low.map((v, i) => (high[i] - v) / 2) } });
    });
  }

  /** Makes a prefab or a material ready, so that it doesn't hold up the picture when it is first seen. */
  warm(path) {
    const ready = m => { try { for (const pass of m.shader.passes) if (!pass.grab) m.shader.program(pass, m.on); } catch (e) { this.problems.add(e.message); } };
    for (const node of this.prefab(path) ?? []) for (const { material } of node.draws?.list ?? []) ready(material);
    const alone = this.materialAt(path);
    if (alone) ready(alone);
  }

  /** The textures that shaders name instead of having one. */
  plain(name) {
    const color = { white: [255, 255, 255, 255], black: [0, 0, 0, 0], gray: [128, 128, 128, 128], grey: [128, 128, 128, 128], bump: [128, 128, 255, 255], red: [255, 0, 0, 0] }[name] ?? [128, 128, 128, 128];
    return this.#once('plain ' + name, () => this.gpu.texture({ width: 1, height: 1, levels: [new Uint8Array(color)] }));
  }

  /** What a video plays into. Black until it does. */
  #screen(target) {
    if (this.#filmed.has(target.id)) {
      const made = this.gpu.target(target.m_Width, target.m_Height, { depth: true, smooth: target.m_TextureSettings?.m_FilterMode !== 0 });
      this.targets.set(target.id, made);
      return made.texture;
    }
    const clip = this.bundle.of(Kind.VideoPlayer).filter(p => this.bundle.at(p.m_TargetTexture)?.id === target.id).map(p => this.bundle.at(p.m_VideoClip)).find(Boolean);
    return this.gpu.texture({ width: clip?.Width || target.m_Width, height: clip?.Height || target.m_Height, srgb: true, target: true, wrap: ['clamp', 'clamp'] });
  }

  #film(player) {
    const clip = player?.m_Enabled ? this.bundle.at(player.m_VideoClip) : null, texture = clip && this.texture(player.m_TargetTexture), { m_Source: path, m_Offset: offset, m_Size: size } = clip?.m_ExternalResources ?? {};
    return texture ? { texture, bytes: () => this.bundle.stream({ path, offset, size: Number(size) }), length: Number(clip.m_FrameCount) / clip.m_FrameRate, speed: player.m_PlaybackSpeed || 1, loops: Boolean(player.m_Looping) } : null;
  }

  /** The objects in a prefab, parents first. */
  prefab(path) {
    const root = this.bundle.asset(path);
    return root?.kind === Kind.GameObject ? this.#once(root.id, () => this.#prefab(root)) : null;
  }

  #prefab(root) {
    const nodes = [], add = (object, parent, path) => {
      const parts = object.m_Component.map(c => this.bundle.at(c.component)).filter(Boolean), find = (...kinds) => parts.find(p => kinds.includes(p.kind));
      const eye = find(Kind.Camera), onto = eye && this.bundle.at(eye.m_TargetTexture);
      const body = find(Kind.Transform, Kind.RectTransform), index = nodes.length, node = { name: object.m_Name, parent, path, active: Boolean(object.m_IsActive), position: xyz(body.m_LocalPosition), rotation: xyzw(body.m_LocalRotation), scale: xyz(body.m_LocalScale), draws: null, enabled: true, layer: object.m_Layer };
      nodes.push(node);
      // Depth alone (a texture without colours) is for shadows, which aren't drawn here
      if (onto?.kind === Kind.RenderTexture && this.texture(eye.m_TargetTexture) && (onto.m_ColorFormat ?? 1)) {
        const back = eye.m_BackGroundColor;
        node.eye = { target: this.targets.get(onto.id), mask: Number(eye.m_CullingMask.m_Bits), angle: eye['field of view'], high: eye.orthographic ? eye['orthographic size'] : null, near: eye['near clip plane'], far: eye['far clip plane'], depth: eye.m_Depth, on: Boolean(eye.m_Enabled), clear: eye.m_ClearFlags <= 2 ? lightOf([back.r, back.g, back.b, back.a]) : null };
      }
      node.film = this.#film(find(Kind.VideoPlayer));
      const flat = find(Kind.MeshRenderer), picture = find(Kind.SpriteRenderer), animator = find(Kind.Animator);
      const text = flat && parts.find(p => p.kind === Kind.MonoBehaviour && isText(p));
      if (text) {
        // TextMeshPro: its letters are laid out here, as the game would
        const font = this.bundle.at(text.m_fontAsset), material = this.material(flat.m_Materials[0] ?? text.m_sharedMaterial);
        node.enabled = Boolean(flat.m_Enabled) && Boolean(text.m_Enabled);
        try {
          const read = font && material ? layOut(text, find(Kind.RectTransform), font) : null, mesh = read && Object.assign(this.gpu.mesh(read), { parts: read.parts, box: read.box, indices: read.indices });
          if (mesh) node.draws = { mesh, box: mesh.box, order: flat.m_SortingLayer * 65536 + flat.m_SortingOrder, list: [{ material, part: mesh.parts[0] }] };
        } catch (e) { this.problems.add('A text of this map can\'t be shown: ' + e.message); }
      } else if (flat) {
        const mesh = this.mesh(find(Kind.MeshFilter)?.m_Mesh);
        node.enabled = Boolean(flat.m_Enabled);
        if (mesh) node.draws = { mesh, box: mesh.box, order: flat.m_SortingLayer * 65536 + flat.m_SortingOrder, list: flat.m_Materials.map((m, i) => ({ material: this.material(m), part: mesh.parts[Math.min(i, mesh.parts.length - 1)] })).filter(d => d.material && d.part?.count) };
      } else if (picture) {
        const mesh = this.sprite(picture.m_Sprite), c = picture.m_Color, material = this.material(picture.m_Materials[0]);
        node.enabled = Boolean(picture.m_Enabled);
        const color = [c.r, c.g, c.b, c.a], light = lightOf(color), flip = [picture.m_FlipX ? -1 : 1, picture.m_FlipY ? -1 : 1, 1, 1];
        if (mesh && material) node.draws = { mesh, box: mesh.box, order: picture.m_SortingLayer * 65536 + picture.m_SortingOrder, list: [{ material, part: mesh.parts[0] }], own: new Map([['_MainTex', mesh.texture], ['_RendererColor', light], ['_Flip', flip], ['unity_SpriteColor', light], ['unity_SpriteProps', flip]]) };
      }
      const system = find(Kind.ParticleSystem), sprayer = find(Kind.ParticleSystemRenderer);
      if (system && sprayer) {
        const list = sprayer.m_Materials.map(m => this.material(m)).filter(Boolean), meshes = [sprayer.m_Mesh].map(m => m?.m_PathID && BigInt(m.m_PathID) !== 0n ? this.mesh(m) : null).filter(Boolean);
        node.enabled = Boolean(sprayer.m_Enabled);
        if (list.length) try { node.particles = { emitter: new Emitter(system, sprayer, meshes, this.gpu), list, order: sprayer.m_SortingLayer * 65536 + sprayer.m_SortingOrder }; } catch (e) { this.problems.add(e.message); }
      }
      const probe = find(Kind.ReflectionProbe);
      // Realtime probes are drawn while playing; custom ones have their own cube
      if (probe?.m_Enabled && (probe.m_Mode === 1 || probe.m_Mode === 2)) {
        const back = probe.m_BackGroundColor, custom = probe.m_Mode === 2 ? this.texture(probe.m_CustomBakedTexture) : null;
        if (probe.m_Mode === 1 || custom?.kind === 'samplerCube') node.probe = { near: probe.m_NearClip, far: probe.m_FarClip, background: probe.m_ClearFlags === 2 ? lightOf([back.r, back.g, back.b, 0]) : null, texture: custom, offset: [probe.m_BoxOffset.x, probe.m_BoxOffset.y, probe.m_BoxOffset.z] };
      }
      if (animator?.m_Enabled) node.animator = this.#animator(animator);
      for (const child of body.m_Children) {
        const next = this.bundle.at(this.bundle.at(child).m_GameObject);
        add(next, index, path === null ? next.m_Name : `${path}/${next.m_Name}`);
      }
    };
    add(root, -1, null);
    for (const node of nodes) if (node.animator) this.#bind(nodes, node);
    return nodes;
  }

  #animator(animator) {
    let controller = this.bundle.at(animator.m_Controller);
    if (controller?.kind === Kind.AnimatorOverrideController) controller = this.bundle.at(controller.m_Controller);
    const clips = controller?.m_AnimationClips?.map(c => this.bundle.at(c)) ?? [], machine = controller?.m_Controller.m_StateMachineArray[0]?.data;
    if (!machine) return null;
    const values = controller.m_Controller.m_Values.data.m_ValueArray, defaults = controller.m_Controller.m_DefaultValues.data;
    const start = Object.fromEntries(values.map(v => [v.m_ID, v.m_Type === 1 ? defaults.m_FloatValues[v.m_Index] : v.m_Type === 3 ? defaults.m_IntValues[v.m_Index] : defaults.m_BoolValues[v.m_Index]]));
    const state = machine.m_StateConstantArray[machine.m_DefaultState]?.data, tree = state?.m_BlendTreeConstantArray[0]?.data.m_NodeArray[0]?.data, asset = tree && clips[tree.m_ClipID];
    return asset ? { clip: this.#once('clip ' + asset.id, () => new Clip(asset)), speed: state.m_Speed, by: state.m_TimeParamID, offset: state.m_CycleOffset, start } : null;
  }

  #bind(nodes, node) {
    const base = nodes.indexOf(node), paths = new Map([[0, base]]), cut = node.path === null ? 0 : node.path.length + 1;
    nodes.forEach((n, i) => { for (let up = n.parent; up >= 0; up = nodes[up].parent) if (up === base) { const key = crc(n.path.slice(cut)); if (!paths.has(key)) paths.set(key, i); break; } });
    node.animator.moves = node.animator.clip?.bindings.map(b => ({ ...b, node: paths.get(b.path) })).filter(b => b.node !== undefined) ?? [];
    for (const move of node.animator.moves) if (move.swaps && move.kind === Kind.SpriteRenderer) move.frame = this.#frames(nodes[move.node].draws, node.animator.clip.swapped);
  }

  /** The sprites an animation shows one after another: number → what is drawn. */
  #frames(draws, sprites) {
    const made = new Map();
    return i => {
      if (!made.has(i)) {
        const mesh = draws && sprites[i] ? this.sprite(sprites[i]) : null;
        made.set(i, mesh && { ...draws, mesh, box: mesh.box, list: draws.list.map(d => ({ ...d, part: mesh.parts[0] })), own: new Map([...draws.own, ['_MainTex', mesh.texture]]) });
      }
      return made.get(i);
    };
  }
}

/** One prefab in the world. */
export class Thing {
  constructor(nodes) {
    this.nodes = nodes.map(n => ({ ...n, position: [...n.position], rotation: [...n.rotation], scale: [...n.scale], matrix: new Float32Array(16), back: null, seen: false, changed: true, moved: true }));
    this.root = this.nodes[0];
    this.parent = IDENTITY;
    this.own = null;
    this.moving = this.nodes.some(n => n.animator);
    this.stale = true;
  }

  /** Puts the whole thing somewhere. What is left out stays as it is. */
  set({ position, rotation, scale, parent }) {
    const r = this.root, same = (a, b) => a === b || a.every((v, i) => v === b[i]);
    if (position && !same(r.position, position)) { r.position = [...position]; this.stale = true; }
    if (rotation && !same(r.rotation, rotation)) { r.rotation = [...rotation]; this.stale = true; }
    if (scale && !same(r.scale, scale)) { r.scale = [...scale]; this.stale = true; }
    if (parent && !same(this.parent, parent)) { this.parent = parent; this.stale = true; }
  }

  /** values: what the map set for the animator, name → number. seconds: since it is there. */
  update(seconds, values) {
    this.age = seconds;
    const { nodes } = this;
    if (!this.moving && !this.stale) return;
    for (const node of nodes) {
      const a = node.animator;
      if (!a?.moves) continue;
      const by = a.by ? values?.get(a.by) ?? a.start[a.by] ?? 0 : null, { clip } = a;
      const time = (by ?? a.offset + seconds * a.speed / (clip.length || 1)) * clip.length;
      a.time = clip.start + (clip.loops ? (time % clip.length + clip.length) % clip.length : Math.min(Math.max(time, 0), clip.length));
      for (const m of a.moves) {
        if (m.kind === 1 && m.what === ACTIVE) nodes[m.node].active = clip.value(m.at, a.time) > .5;
        else if (m.kind !== 4 && m.what === ENABLED) nodes[m.node].enabled = clip.value(m.at, a.time) > .5;
      }
    }
    for (const node of nodes) {
      const seen = node.active && (nodes[node.parent]?.seen ?? true);
      if (seen && !node.seen) node.changed = true;
      node.seen = seen;
    }
    // What nobody sees doesn't have to move. Where it is follows from the time, so it is right when it is back
    for (const node of nodes) {
      const a = node.animator;
      if (!a?.moves) continue;
      for (const m of a.moves) {
        const target = nodes[m.node];
        if (m.frame && target.seen) { target.draws = m.frame(Math.round(a.clip.value(m.at, a.time))); continue; }
        if (m.kind !== 4 || !target.seen) continue;
        const to = m.what === 1 ? target.position : m.what === 2 ? target.rotation : m.what === 3 ? target.scale : angles;
        for (let i = 0; i < m.size; i++) { const v = a.clip.value(m.at + i, a.time); if (to[i] !== v) { to[i] = v; target.changed = true; } }
        if (m.what === 4) { target.rotation = turn(angles); target.changed = true; }
      }
    }
    if (this.stale) this.root.changed = true;
    this.stale = false;
    for (const node of nodes) {
      if (!node.seen) { node.moved = true; continue; }
      const above = nodes[node.parent];
      node.moved = node.changed || (above?.moved ?? false);
      if (!node.moved) continue;
      times(above?.matrix ?? this.parent, place(node.position, node.rotation, node.scale, local), node.matrix);
      node.changed = false;
      node.back = null;
    }
  }
}
const angles = [0, 0, 0];
const local = new Float32Array(16);

/** Unity's table for how a surface shines: from left to right how well the light is mirrored to the eye, from bottom to top how rough it is. Shaders take it times 16. */
function shine(gpu) {
  const width = 256, height = 64, points = new Uint16Array(width * height * 4);
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
    const power = Math.max(2 / Math.max((y + .5) / height, .02) ** 4 - 2, .0001), v = Math.min(1, (power + 2) / 8 * ((x + .5) / width) ** (power / 16) / 16), e = Math.floor(Math.log2(v));
    if (e > -15) points[(y * width + x) * 4] = (e + 15 << 10) + Math.round((v / 2 ** e - 1) * 1024);
  }
  return gpu.texture({ width, height, format: 'rgba16f', wrap: ['clamp', 'clamp'], levels: [new Uint8Array(points.buffer)] });
}

/** A ball around the eye for the sky to be on, seen from inside. Unity's has no normals, and gives shaders this one instead. */
function dome() {
  const across = 32, up = 16, places = [], indices = [];
  for (let y = 0; y <= up; y++) for (let x = 0; x <= across; x++) { const a = x / across * 2 * Math.PI, b = y / up * Math.PI; places.push(Math.sin(a) * Math.sin(b), -Math.cos(b), Math.cos(a) * Math.sin(b)); }
  for (let y = 0; y < up; y++) for (let x = 0; x < across; x++) { const i = y * (across + 1) + x, j = i + across + 1; indices.push(i, j, i + 1, i + 1, j, j + 1); }
  const data = new Float32Array(places);
  return { attributes: new Map([['in_POSITION0', { size: 3, data }], ['in_NORMAL0', { size: 3, data: data.map((_, i) => +(i % 3 === 2)) }], ['in_TEXCOORD0', { size: 3, data }]]), indices: new Uint32Array(indices) };
}

/** Draws lists of things the way Unity orders them. */
export class Painter {
  globals = new Map([['unity_GUIZTestMode', 4], ['unity_StereoEyeIndex', 0], ['unity_FogColor', [0, 0, 0, 0]]]);
  #list = [];
  /** The tracks that what comes next is on, and a test for them and for the layer: what the camera leaves out isn't added. */
  tracks = [];
  problems = new Set();
  shows = null;
  mask = null;
  word = null;
  #words = new WeakMap();
  #deep = new WeakMap();

  constructor(gpu, frame) {
    this.gpu = gpu;
    this.frame = frame;
    const quad = z => new Float32Array([0, 0, z, 1, 0, z, 1, 1, z, 0, 1, z]);
    this.sheet = gpu.mesh({ attributes: new Map([['in_POSITION0', { size: 3, data: quad(0) }], ['in_TEXCOORD0', { size: 2, data: new Float32Array([0, 0, 1, 0, 1, 1, 0, 1]) }]]), indices: new Uint32Array([0, 2, 1, 0, 3, 2]) });
    this.globals.set('unity_NHxRoughness', shine(gpu));
    this.across = new Float32Array([2, 0, 0, 0, 0, 2, 0, 0, 0, 0, 1, 0, -1, -1, 0, 1]);
  }

  /** The kind of fog there is, or null: some shaders have a version for each. */
  fog(word) { if (this.word !== word) { this.word = word; this.#words = new WeakMap(); } }
  #on(material) {
    if (!this.word) return material.on;
    if (!this.#words.has(material.on)) this.#words.set(material.on, new Set([...material.on, this.word]));
    return this.#words.get(material.on);
  }

  camera({ position, rotation, view, projection, width, height, near, far, high = 0 }) {
    const all = times(projection, view), g = this.globals;
    this.all = all;
    this.position = position;
    this.forward = [-view[2], -view[6], -view[10]];
    g.set('unity_MatrixVP', all).set('unity_MatrixV', view).set('glstate_matrix_projection', projection).set('unity_MatrixInvV', inverse(view)).set('_WorldSpaceCameraPos', position)
      .set('_ProjectionParams', [1, near, far, 1 / far]).set('_ScreenParams', [width, height, 1 + 1 / width, 1 + 1 / height]).set('_ZBufferParams', [1 - far / near, far / near, (1 - far / near) / far, 1 / near]).set('unity_OrthoParams', [high * width / height, high, 0, high ? 1 : 0]);
    // The sides of what is seen, for leaving out the rest
    this.sides = [[0, 1], [0, -1], [1, 1], [1, -1], [2, 1]].map(([row, sign]) => { const p = [0, 4, 8, 12].map(c => all[c + 3] + sign * all[c + row]), l = Math.hypot(p[0], p[1], p[2]) || 1; return p.map(v => v / l); });
  }

  time(seconds, delta) { this.globals.set('_Time', [seconds / 20, seconds, seconds * 2, seconds * 3]).set('_SinTime', [8, 4, 2, 1].map(d => Math.sin(seconds / d))).set('_CosTime', [8, 4, 2, 1].map(d => Math.cos(seconds / d))).set('unity_DeltaTime', [delta, 1 / (delta || 1), delta, 1 / (delta || 1)]); }

  sees(center, radius) { return this.sides.every(([a, b, c, d]) => a * center[0] + b * center[1] + c * center[2] + d > -radius); }

  add(thing) {
    for (const node of thing.nodes) {
      if (node.particles && node.seen && node.enabled) this.#spray(thing, node);
      const d = node.draws;
      if (!d || !node.seen || !node.enabled) continue;
      const m = node.matrix, size = Math.max(Math.hypot(m[0], m[1], m[2]), Math.hypot(m[4], m[5], m[6]), Math.hypot(m[8], m[9], m[10])), center = point(m, d.box.center);
      if (size === 0 || !this.sees(center, Math.hypot(...d.box.extent) * size * 1.5 + .01)) continue;
      const far = (center[0] - this.position[0]) * this.forward[0] + (center[1] - this.position[1]) * this.forward[1] + (center[2] - this.position[2]) * this.forward[2];
      for (const { material, part } of d.list) this.put({ material, part, mesh: d.mesh, matrix: m, node, order: d.order, far, own: d.own, more: thing.own });
    }
  }

  /** In the game the picture starts with a stencil value that maps can count on: objects that look for one which nothing here writes get it from the start */
  #stencil(list) {
    const written = new Set(), wanted = new Set();
    for (const { material } of list) for (const pass of material.shader.passes) {
      if (pass.grab) continue;
      const s = material.state(pass, this.globals).stencil;
      if (!s) continue;
      if (s.pass === 2 || s.fail === 2 || s.behind === 2) written.add(s.value);
      if (s.test === 3) wanted.add(s.value);
    }
    const missing = [...wanted].find(v => v !== 0 && !written.has(v));
    return missing ?? 0;
  }

  /** A particle system's particles, already where they are in the world. */
  #spray(thing, node) {
    const { emitter, list, order } = node.particles, built = emitter.build(thing.age ?? 0, node.matrix, this);
    if (!built?.count) return;
    const m = node.matrix, far = (m[12] - this.position[0]) * this.forward[0] + (m[13] - this.position[1]) * this.forward[1] + (m[14] - this.position[2]) * this.forward[2];
    for (const material of list) this.put({ material, part: { start: 0, count: built.count }, mesh: built.mesh, matrix: IDENTITY, node, order, far, more: thing.own });
  }

  /** material has get(name), state(pass, globals), shader, on and queue. */
  put(item) {
    if (this.shows && !this.shows(this.tracks)) return;
    if (this.mask !== null && !(item.node && this.mask >>> (item.node.layer ?? 0) & 1)) return;
    this.#list.push(item);
  }

  /** The sky, behind everything that is solid and before what one can see through. */
  sky(material, far) {
    this.dome ??= this.gpu.mesh(dome());
    const [x, y, z] = this.position, size = far * .7;
    this.#list.push({ material: { queue: 2500, on: material.on, shader: material.shader, get: name => material.get(name), unset: material.unset, state: (pass, globals) => material.state(pass, globals) }, part: { start: 0, count: this.dome.count }, mesh: this.dome, matrix: new Float32Array([size, 0, 0, 0, 0, size, 0, 0, 0, 0, size, 0, x, y, z, 1]), order: 32767 * 65536, far });
  }

  /** Whether something that was added, or one of these materials, looks at a texture of this name. */
  reads(name, materials = []) {
    const reads = material => material.shader.passes.some(pass => { if (pass.grab) return false; const program = this.#program(material, pass); return program ? (program.names ??= new Set(program.samplers.map(s => s.name))).has(name) : false; });
    return this.#list.some(item => reads(item.material)) || materials.some(reads);
  }

  /** Draws how close everything solid is, for the depth texture. all: also what throws no shadow, which Unity leaves out of the one everything reads. */
  deepen(target, all = false) {
    this.frame.pass(target, [0, 0, 0, 0]);
    for (const item of this.#list) {
      const { material } = item, own = this.#look(item);
      if (!all && (material.queue > 2500 || !material.shader.casts)) continue;
      for (const pass of material.shader.passes) {
        const state = pass.grab ? null : material.state(pass, this.globals);
        if (!state?.write) continue;
        if (!this.#deep.has(state)) this.#deep.set(state, { ...state, blend: null, mask: 15, test: 4, stencil: null });
        const program = this.#program(material, pass, true);
        if (program) this.frame.draw(program, this.#deep.get(state), item.mesh, item.part.start, item.part.count, own, volume(item.matrix) < 0);
        break;
      }
    }
  }

  #look(item) {
    const { material, node } = item, back = () => node ? node.back ??= inverse(item.matrix) : inverse(item.matrix);
    return name => name === 'unity_ObjectToWorld' ? item.matrix : name === 'unity_WorldToObject' ? back() : item.more?.get(name) ?? item.own?.get(name) ?? material.get(name) ?? this.globals.get(name) ?? material.unset?.(name);
  }

  /** Sends everything that was added. grab(name) copies the picture so far into a texture of that name. */
  paint(grab, step = {}) {
    const late = q => q > 2500, list = this.#list;
    step.stencil = this.#stencil(list);
    list.sort((a, b) => late(a.material.queue) - late(b.material.queue) || a.order - b.order || a.material.queue - b.material.queue || (late(a.material.queue) ? b.far - a.far : a.far - b.far));
    const grabbed = new Set();
    for (const item of list) {
      const { material } = item, look = this.#look(item);
      const mirrored = volume(item.matrix) < 0;
      for (const pass of material.shader.passes) {
        if (pass.grab) { if (!grabbed.has(pass.grab)) { grabbed.add(pass.grab); grab(pass.grab); } continue; }
        const program = this.#program(material, pass);
        if (program) this.frame.draw(program, material.state(pass, this.globals), item.mesh, item.part.start, item.part.count, look, mirrored);
      }
    }
    list.length = 0;
  }

  /** A material's program for a pass, or null when its shader can't be read: then that material isn't drawn, and the rest is */
  #program(material, pass, deep = false) {
    try { return material.shader.program(pass, this.#on(material), deep); } catch (e) { this.problems.add(e.message); return null; }
  }

  /** One picture through a material into another. */
  blit(material, source, target, which = null) {
    const all = material.shader.passes.map((pass, i) => [pass, !pass.grab && (which === null || which === i) ? this.#program(material, pass) : null]).filter(([, program]) => program);
    // One that can't be drawn leaves the picture as it was
    if (!all.length) return false;
    const saved = this.globals.get('unity_MatrixVP'), own = new Map([['_MainTex', source.texture], ['_MainTex_TexelSize', [1 / source.width, 1 / source.height, source.width, source.height]], ['unity_ObjectToWorld', IDENTITY], ['unity_WorldToObject', IDENTITY], ['unity_MatrixVP', this.across]]);
    const look = name => own.get(name) ?? material.get(name) ?? this.globals.get(name) ?? material.unset?.(name);
    this.frame.pass(target, [0, 0, 0, 0]);
    for (const [pass, program] of all) this.frame.draw(program, material.state(pass, this.globals), this.sheet, 0, 6, look);
    this.globals.set('unity_MatrixVP', saved);
    return true;
  }
}
export { toLight };
