// The picture itself: the world, then the map's effects over it, then the glow, then the screen.
import { Frame } from './gpu.js';
import { evenly, facing, lens, lightOf, mirrored, viewFrom } from './math.js';
import { Painter } from './scene.js';

const flat = body => `#ifdef VERTEX
in vec4 in_POSITION0;
out vec2 vs_TEXCOORD0;
void main() { vs_TEXCOORD0 = in_POSITION0.xy; gl_Position = vec4(in_POSITION0.xy * 2.0 - 1.0, 0.0, 1.0); }
#endif
#ifdef FRAGMENT
in vec2 vs_TEXCOORD0;
layout(location = 0) out vec4 SV_Target0;
${body}
#endif
`;
const LAST = flat(`uniform vec4 _Way;
uniform sampler2D _MainTex;
uniform sampler2D _Glow;
void main() {
  vec2 at = vec2(vs_TEXCOORD0.x, _Way.x > 0.5 ? 1.0 - vs_TEXCOORD0.y : vs_TEXCOORD0.y);
  vec3 glow = max(texture(_Glow, at).rgb, vec3(0.0)) * _Way.y, c = max(texture(_MainTex, at).rgb, vec3(0.0)) + (_Way.z > 0.5 ? vec3(0.0) : glow);
  if (_Way.z > 0.5) {
    // ACES, as films and many games map bright light to a screen. On brightness alone, so colours stay as deep as they are
    float l = max(dot(c, vec3(0.2126, 0.7152, 0.0722)), 1e-5), m = l * 1.1;
    float t = clamp(m * (2.51 * m + 0.03) / (m * (2.43 * m + 0.59) + 0.14), 0.0, 1.0);
    // Glow is light in the lens: it comes on top, or colours that look dark would lose theirs
    c = c * (t / l) + glow / (1.0 + 0.35 * max(glow.r, max(glow.g, glow.b)));
    float most = max(c.r, max(c.g, c.b));
    if (most > 1.0) c = c / most + vec3((most - 1.0) * 0.08);
    c = min(c, vec3(1.0));
  } else {
    float most = max(c.r, max(c.g, c.b));
    if (most > 1.0) c = c / most + vec3((most - 1.0) * 0.12);
    c = min(c, vec3(1.0));
  }
  SV_Target0 = vec4(mix(1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, c * 12.92, vec3(lessThan(c, vec3(0.0031308)))), 1.0);
}`);
// The same, into a rectangle of the screen (_Rect: left, bottom, width, height, as shares of it): the picture in a corner
const CORNER = LAST.replace('void main() { vs_TEXCOORD0 = in_POSITION0.xy; gl_Position = vec4(in_POSITION0.xy * 2.0 - 1.0, 0.0, 1.0); }', 'uniform vec4 _Rect;\nvoid main() { vs_TEXCOORD0 = in_POSITION0.xy; gl_Position = vec4((_Rect.xy + in_POSITION0.xy * _Rect.zw) * 2.0 - 1.0, 0.0, 1.0); }');
// The alpha of what shines says how much
const PICK = flat(`uniform sampler2D _MainTex;
uniform vec4 _Step;
void main() {
  vec4 c = texture(_MainTex, vs_TEXCOORD0);
  float most = max(c.r, max(c.g, c.b)), solid = clamp(c.a, 0.0, 1.0);
  // Realistic: what is brighter than white glows too, as light that is only added says nothing in its alpha
  SV_Target0 = vec4(min(max(c.rgb, vec3(0.0)) * max(solid, _Step.z * clamp((most - 1.0) / max(most, 0.0001), 0.0, 1.0)), vec3(4.0)), 1.0);
}`);
const SOFTEN = flat(`uniform vec4 _Step;
uniform sampler2D _MainTex;
void main() {
  vec2 s = _Step.xy;
  vec3 c = texture(_MainTex, vs_TEXCOORD0).rgb * 0.227 + (texture(_MainTex, vs_TEXCOORD0 + s * 1.385).rgb + texture(_MainTex, vs_TEXCOORD0 - s * 1.385).rgb) * 0.316 + (texture(_MainTex, vs_TEXCOORD0 + s * 3.231).rgb + texture(_MainTex, vs_TEXCOORD0 - s * 3.231).rgb) * 0.0703;
  SV_Target0 = vec4(c, 1.0);
}`);
const COPY = flat(`uniform sampler2D _MainTex;
void main() { SV_Target0 = texture(_MainTex, vs_TEXCOORD0); }`);
// Which way what is seen looks, worked out from its depth, packed with it as Unity packs the two
const SIDES = flat(`uniform vec4 _Lens;
uniform vec4 _Step;
uniform sampler2D _MainTex;
vec3 spot(vec2 at) {
  float r = textureLod(_MainTex, at, 0.0).x, z = r <= 0.0 ? _Lens.w : _Lens.z * _Lens.w / (r * (_Lens.w - _Lens.z) + _Lens.z);
  return vec3((at * 2.0 - 1.0) * _Lens.xy * z, -z);
}
vec3 nearer(vec3 a, vec3 b) { return abs(a.z) < abs(b.z) ? a : b; }
void main() {
  vec2 at = vs_TEXCOORD0, x = vec2(_Step.x, 0.0), y = vec2(0.0, _Step.y);
  vec3 p = spot(at);
  if (p.z <= -_Lens.w * 0.9999) { SV_Target0 = vec4(0.5, 0.5, 1.0, 1.0); return; }
  vec3 n = normalize(cross(nearer(spot(at + x) - p, p - spot(at - x)), nearer(spot(at + y) - p, p - spot(at - y))) + vec3(0.0, 0.0, 1e-12));
  float far = min(-p.z / _Lens.w, 0.9999), low = fract(far * 255.0);
  SV_Target0 = vec4(n.xy / (n.z + 1.0) / 1.7777 * 0.5 + 0.5, far - low / 255.0, low);
}`);
const OVER = { blend: null, mask: 15, test: 8, write: false, cull: 0, offset: [0, 0], stencil: null };

export class Stage {
  near = .05;
  // Far enough for the skies maps put kilometres away
  far = 5000;
  glow = 0;
  /** Film-like colours and a stronger glow */
  realistic = false;
  /** The floor of the game's own scenery mirrors what is above it */
  mirrors = false;
  /** Shows the game's own scenery, not a map's, which decides itself what glows */
  game = true;

  constructor(gpu) {
    this.gpu = gpu;
    this.frame = new Frame(gpu);
    this.painter = new Painter(gpu, this.frame);
    [this.last, this.pick, this.soften, this.same, this.sides, this.corner] = [LAST, PICK, SOFTEN, COPY, SIDES, CORNER].map(s => gpu.program(s));
  }

  /** Makes everything as big as the canvas. Gives true when what was kept in textures is gone with that. */
  fit() {
    const { width, height } = this.gpu.canvas;
    if (this.main?.width === width && this.main.height === height) return false;
    for (const t of [this.main, this.one, this.two, this.small, this.other, ...Object.values(this.inset ?? {}), ...[this.grabs, this.screens, this.more].flatMap(all => [...all?.values() ?? []])]) t?.free();
    this.screens = new Map();
    this.more = new Map();
    this.main = this.gpu.target(width, height, { depth: true, many: true });
    this.one = this.gpu.target(width, height);
    this.two = this.gpu.target(width, height);
    const w = Math.max(1, width >> 2), h = Math.max(1, height >> 2);
    this.small = this.gpu.target(w, h);
    this.other = this.gpu.target(w, h);
    this.grabs = new Map();
    this.inset = null;
    return true;
  }

  /** A target kept for a use. */
  #keep(name, make) { if (!this.more.has(name)) this.more.set(name, make()); return this.more.get(name); }

  /** The textures a map keeps pictures in. They begin empty. */
  #screens(wanted) {
    const { width, height } = this.gpu.canvas, { globals } = this.painter;
    for (const [id, made] of this.screens) if (!wanted.some(s => s.id === id && s === made.of)) { made.free(); this.screens.delete(id); globals.delete(id); }
    for (const s of wanted) if (!this.screens.has(s.id)) {
      const [w, h] = [s.size[0] || width / s.ratio[0], s.size[1] || height / s.ratio[1]].map(v => Math.max(1, Math.round(v))), made = Object.assign(this.gpu.target(w, h, { smooth: s.smooth }), { of: s });
      this.screens.set(s.id, made);
      this.frame.pass(made, [0, 0, 0, 0]);
    }
    for (const [id, { texture, width: w, height: h }] of this.screens) globals.set(id, texture).set(id + '_TexelSize', [1 / w, 1 / h, w, h]);
  }

  /** What the cameras in a map's prefabs see, in the pictures they draw into. */
  #eyes(things, seconds, delta, fill) {
    const { frame, painter } = this, eyes = things.flatMap(t => t.nodes?.filter(n => n.eye?.on && n.seen && n.eye.target) ?? []).sort((a, b) => a.eye.depth - b.eye.depth);
    for (const { eye: { target, mask, angle, high, near, far, clear }, matrix: m } of eyes) {
      const position = [m[12], m[13], m[14]], { width, height } = target;
      painter.camera({ position, view: viewFrom(position, facing([m[8], m[9], m[10]], [m[4], m[5], m[6]])), projection: high ? evenly(high, width / height, near, far) : lens(angle, width / height, near, far), width, height, near, far, high: high ?? 0 });
      painter.time(seconds, delta);
      painter.mask = mask;
      fill(painter);
      painter.paint(() => {}, frame.pass(target, clear, true));
      painter.mask = null;
    }
  }

  /** Copies what is there, for what looks through itself. */
  #grab(from) {
    const { gpu, frame, painter } = this, { width, height } = from;
    return name => {
      const key = `${name} ${width} ${height}`;
      if (!this.grabs.has(key)) this.grabs.set(key, gpu.target(width, height));
      const to = this.grabs.get(key);
      frame.copy(from, to);
      frame.pass(from);
      painter.globals.set(name, to.texture).set(name + '_TexelSize', [1 / width, 1 / height, width, height]);
    };
  }

  /** The world into a target: its depth first, if something looks at that. deep: another name for the depth, and always. */
  #world(target, clear, fill, { sees = null, sky = null, deep = null, materials = [] } = {}) {
    const { gpu, frame, painter } = this, { width, height } = target;
    painter.shows = sees;
    painter.tracks = [];
    fill(painter);
    painter.shows = null;
    const sides = this.deep && painter.reads('_CameraDepthNormalsTexture', materials);
    if (deep) {
      const to = this.#keep(deep, () => gpu.target(width, height, { depth: true, smooth: false }));
      painter.deepen(to, true);
      painter.globals.set(deep, to.texture);
    } else if (sides || this.deep && painter.reads('_CameraDepthTexture', materials)) {
      const to = this.#keep(`depth ${width} ${height}`, () => gpu.target(width, height, { depth: true, smooth: false })), tall = Math.tan(this.angle * Math.PI / 360);
      painter.deepen(to);
      painter.globals.set('_CameraDepthTexture', to.texture).set('_CameraDepthTexture_TexelSize', [1 / width, 1 / height, width, height]);
      if (sides) {
        const both = this.#keep(`sides ${width} ${height}`, () => gpu.target(width, height, { smooth: false }));
        frame.pass(both, [0, 0, 0, 0]);
        this.#sheet(this.sides, { _MainTex: to.texture, _Lens: [tall * width / height, tall, this.near, this.far], _Step: [1 / width, 1 / height, 0, 0] });
        painter.globals.set('_CameraDepthNormalsTexture', both.texture);
      }
    }
    if (sky) painter.sky(sky, this.far);
    painter.paint(this.#grab(target), frame.pass(target, clear));
  }

  /** A realtime reflection probe: the world seen from it, into a cube that shaders read as unity_SpecCube0. A face each picture, as Unity can spread it. */
  #reflect(probe, seconds, delta, clear, fill) {
    const { gpu, frame, painter } = this;
    if (!probe) { painter.globals.delete('unity_SpecCube0'); return; }
    if (probe.texture) { painter.globals.set('unity_SpecCube0', probe.texture).set('unity_SpecCube0_HDR', [1, 1, 0, 0]); return; }
    this.cube ??= gpu.cube(128);
    const fresh = this.probeAt !== probe.id;
    this.probeAt = probe.id;
    for (let n = 0; n < (fresh ? 6 : 1); n++) {
      const face = this.face = ((this.face ?? -1) + 1) % 6;
      // Which way each face looks, and which way is up in it, as Unity lays out a cube
      const [look, up] = [[[1, 0, 0], [0, -1, 0]], [[-1, 0, 0], [0, -1, 0]], [[0, 1, 0], [0, 0, 1]], [[0, -1, 0], [0, 0, -1]], [[0, 0, 1], [0, -1, 0]], [[0, 0, -1], [0, -1, 0]]][face];
      const turn = facing(look, up), near = probe.near ?? .3, far = Math.min(probe.far ?? 1000, this.far);
      painter.camera({ position: probe.position, view: viewFrom(probe.position, turn), projection: lens(90, 1, near, far), width: 128, height: 128, near, far });
      painter.time(seconds, delta);
      frame.pass(this.cube.faces[face], probe.background ?? clear);
      fill(painter);
      painter.paint(() => {});
    }
    painter.globals.set('unity_SpecCube0', this.cube.texture).set('unity_SpecCube0_HDR', [1, 1, 0, 0]).set('unity_SpecCube0_ProbePosition', [...probe.position, 0]);
  }

  /** What the floor mirrors, for the floor to look up (arcviewer/environment.js). Half as fine as the picture. */
  #floor(place, eye, seconds, delta, fill) {
    const { gpu, frame, painter } = this, { width, height } = gpu.canvas, level = place?.floor ?? 0, g = painter.globals;
    if (!place || !this.mirrors || eye.position[1] <= level + .05) { g.set('_MirrorPlace', [0, 0, 0, 0]); return; }
    const w = Math.max(2, width >> 1), h = Math.max(2, height >> 1), to = this.#keep('mirror', () => gpu.target(w, h, { depth: true, many: true }));
    this.dark ??= gpu.texture({ width: 1, height: 1, levels: [new Uint8Array([0, 0, 0, 255])] });
    const camera = mirrored({ position: eye.position, view: viewFrom(eye.position, eye.rotation), projection: lens(eye.angle, width / height, this.near, this.far) }, level), air = g.get('_Bloomfog');
    // The light in the air is mirrored by the floor's own rules already
    g.set('_Bloomfog', this.dark).set('_MirrorPlace', [0, 0, 0, 0]);
    painter.camera({ ...camera, width: w, height: h, near: this.near, far: this.far });
    painter.time(seconds, delta);
    painter.tracks = [];
    fill(painter);
    painter.paint(() => {}, frame.pass(to, [0, 0, 0, 0]));
    g.set('_Bloomfog', air).set('_Mirror', to.texture).set('_MirrorPlace', [1 / w, 1 / h, 1, level]);
  }

  /**
   * eye: { position, rotation, angle }. fill(painter) adds what there is. probe: a reflection probe, or null.
   * place: the environment around, or null.
   * blits: effects in their order, with what they read and write. screens, cameras, look, sky: what Events.update gives.
   * inset: a second eye drawn into a corner, or null: { eye, rect: [left, bottom, width, height] as shares of the screen, before(), after() around its drawing }.
   */
  draw(eye, seconds, delta, clear, fill, { blits = [], probe = null, screens = [], cameras = [], look = {}, sky = null, things = [], place = null, inset = null } = {}) {
    const { gpu, frame, painter } = this, { width, height } = gpu.canvas;
    this.fit();
    this.angle = eye.angle;
    frame.clear();
    this.#screens(screens);
    place?.fog(this, eye);
    this.#eyes(things, seconds, delta, fill);
    this.#reflect(probe, seconds, delta, clear, fill);
    this.#floor(place, eye, seconds, delta, fill);
    painter.camera({ position: eye.position, view: viewFrom(eye.position, eye.rotation), projection: lens(eye.angle, width / height, this.near, this.far), width, height, near: this.near, far: this.far });
    painter.time(seconds, delta);
    const colour = c => c && [...lightOf(c).slice(0, 3), c[3] ?? 0];
    for (const c of cameras) if (c.texture) {
      const to = this.#keep('camera ' + c.texture, () => gpu.target(width, height, { depth: true, many: true }));
      this.#world(to, colour(c.look.background) ?? [0, 0, 0, 0], fill, { sees: c.look.sees, deep: c.depth ?? null });
      painter.globals.set(c.texture, to.texture).set(c.texture + '_TexelSize', [1 / width, 1 / height, width, height]);
    }
    this.#world(this.main, colour(look.background) ?? clear, fill, { sees: look.sees, sky: look.clear === 'Skybox' ? sky : null, materials: blits.map(b => b.material).filter(Boolean) });
    let from = this.main, to = this.one;
    for (const { material, pass, source, to: names } of blits) {
      const given = source === '_Main' ? from : this.screens.get(source) ?? this.more.get('camera ' + source);
      if (!given) continue;
      for (const name of names) {
        const goal = name === '_Main' ? to : this.screens.get(name);
        if (!goal || !material && goal.texture === given.texture) continue;
        // Nothing can be read while it is written
        const same = goal.texture === given.texture, into = same ? this.#keep(`spare ${goal.width} ${goal.height}`, () => gpu.target(goal.width, goal.height)) : goal;
        if (material) { if (!painter.blit(material, given, into, pass)) continue; } else { frame.pass(into, [0, 0, 0, 0]); this.#sheet(this.same, { _MainTex: given.texture }); }
        if (same) frame.copy(into, goal);
        if (name === '_Main') [from, to] = [to, to === this.one ? this.two : this.one];
      }
    }
    painter.globals.set('_Realistic', this.realistic ? 1 : 0);
    if (this.glow > 0) {
      const { small, other } = this, step = (source, target, x, y, program = this.soften) => { frame.pass(target, [0, 0, 0, 1]); this.#sheet(program, { _MainTex: source.texture, _Step: [x, y, this.realistic && this.game ? 1 : 0, 0] }); };
      step(this.main, small, 0, 0, this.pick);
      for (const wide of [1, 2, 4]) { step(small, other, wide / small.width, 0); step(other, small, 0, wide / small.height); }
    }
    const corner = inset ? this.#corner(inset, seconds, delta, colour(look.background) ?? clear, fill, look.sees, look.clear === 'Skybox' ? sky : null) : null;
    frame.pass(null, [0, 0, 0, 1]);
    this.#sheet(this.last, { _MainTex: from.texture, _Glow: this.small.texture, _Way: [gpu.flipped ? 1 : 0, this.glow, this.realistic ? 1 : 0, 0] });
    // WebGPU draws upside down to what WebGL does, as it reads its pictures, so the rectangle is turned with it
    if (corner) this.#sheet(this.corner, { _MainTex: corner.main.texture, _Glow: corner.small.texture, _Way: [gpu.flipped ? 1 : 0, this.glow, this.realistic ? 1 : 0, 0], _Rect: gpu.flipped ? [inset.rect[0], 1 - inset.rect[1] - inset.rect[3], inset.rect[2], inset.rect[3]] : inset.rect });
    gpu.submit(frame);
  }

  /** The world from a second eye, as big as its rectangle of the screen: without the map's effects over the whole picture, with the glow. */
  #corner({ eye, rect, before, after }, seconds, delta, clear, fill, sees, sky) {
    const { gpu, frame, painter } = this, { width, height } = gpu.canvas, w = Math.max(2, Math.round(width * rect[2])), h = Math.max(2, Math.round(height * rect[3]));
    if (this.inset?.main.width !== w || this.inset.main.height !== h) {
      for (const t of Object.values(this.inset ?? {})) t.free();
      this.inset = { main: gpu.target(w, h, { depth: true, many: true }), small: gpu.target(Math.max(1, w >> 2), Math.max(1, h >> 2)), other: gpu.target(Math.max(1, w >> 2), Math.max(1, h >> 2)) };
    }
    const { main, small, other } = this.inset, angle = this.angle;
    before?.();
    this.angle = eye.angle;
    painter.camera({ position: eye.position, view: viewFrom(eye.position, eye.rotation), projection: lens(eye.angle, w / h, this.near, this.far), width: w, height: h, near: this.near, far: this.far });
    painter.time(seconds, delta);
    try { this.#world(main, clear, fill, { sees, sky }); } finally { this.angle = angle; after?.(); }
    if (this.glow > 0) {
      const step = (source, target, x, y, program = this.soften) => { frame.pass(target, [0, 0, 0, 1]); this.#sheet(program, { _MainTex: source.texture, _Step: [x, y, this.realistic && this.game ? 1 : 0, 0] }); };
      step(main, small, 0, 0, this.pick);
      for (const wide of [1, 2, 4]) { step(small, other, wide / small.width, 0); step(other, small, 0, wide / small.height); }
    }
    return this.inset;
  }

  #sheet(program, values) { this.frame.draw(program, OVER, this.painter.sheet, 0, 6, name => values[name]); }
}
