// The picture itself: the world, then the map's effects over it, then the glow, then the screen.
import { Frame } from './gpu.js';
import { facing, lens, viewFrom } from './math.js';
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
  vec3 c = max(texture(_MainTex, at).rgb + texture(_Glow, at).rgb * _Way.y, vec3(0.0));
  if (_Way.z > 0.5) {
    // ACES, as films and many games map bright light to a screen. On brightness alone, so colours stay as deep as they are
    float l = max(dot(c, vec3(0.2126, 0.7152, 0.0722)), 1e-5), m = l * 1.1;
    float t = clamp(m * (2.51 * m + 0.03) / (m * (2.43 * m + 0.59) + 0.14), 0.0, 1.0);
    c = c * (t / l);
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
// The alpha of what shines says how much
const PICK = flat(`uniform sampler2D _MainTex;
void main() { vec4 c = texture(_MainTex, vs_TEXCOORD0); SV_Target0 = vec4(min(c.rgb * clamp(c.a, 0.0, 1.0), vec3(4.0)), 1.0); }`);
const SOFTEN = flat(`uniform vec4 _Step;
uniform sampler2D _MainTex;
void main() {
  vec2 s = _Step.xy;
  vec3 c = texture(_MainTex, vs_TEXCOORD0).rgb * 0.227 + (texture(_MainTex, vs_TEXCOORD0 + s * 1.385).rgb + texture(_MainTex, vs_TEXCOORD0 - s * 1.385).rgb) * 0.316 + (texture(_MainTex, vs_TEXCOORD0 + s * 3.231).rgb + texture(_MainTex, vs_TEXCOORD0 - s * 3.231).rgb) * 0.0703;
  SV_Target0 = vec4(c, 1.0);
}`);
const OVER = { blend: null, mask: 15, test: 8, write: false, cull: 0, offset: [0, 0], stencil: null };

export class Stage {
  near = .05;
  // Far enough for the skies maps put kilometres away
  far = 5000;
  glow = 0;
  /** Film-like colours and a stronger glow */
  realistic = false;

  constructor(gpu) {
    this.gpu = gpu;
    this.frame = new Frame(gpu);
    this.painter = new Painter(gpu, this.frame);
    [this.last, this.pick, this.soften] = [LAST, PICK, SOFTEN].map(s => gpu.program(s));
  }

  #targets(width, height) {
    if (this.main?.width === width && this.main.height === height) return;
    for (const t of [this.main, this.one, this.two, this.small, this.other, ...this.grabs?.values() ?? []]) t?.free();
    this.main = this.gpu.target(width, height, { depth: true, many: true });
    this.one = this.gpu.target(width, height);
    this.two = this.gpu.target(width, height);
    const w = Math.max(1, width >> 2), h = Math.max(1, height >> 2);
    this.small = this.gpu.target(w, h);
    this.other = this.gpu.target(w, h);
    this.grabs = new Map();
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

  /** eye: { position, rotation, angle }. fill(painter) adds what there is. blits: effects by priority. probe: a reflection probe, or null. */
  draw(eye, seconds, delta, clear, fill, blits = [], probe = null) {
    const { gpu, frame, painter } = this, { width, height } = gpu.canvas;
    this.#targets(width, height);
    frame.clear();
    this.#reflect(probe, seconds, delta, clear, fill);
    painter.camera({ position: eye.position, view: viewFrom(eye.position, eye.rotation), projection: lens(eye.angle, width / height, this.near, this.far), width, height, near: this.near, far: this.far });
    painter.time(seconds, delta);
    frame.pass(this.main, clear);
    fill(painter);
    painter.paint(name => {
      if (!this.grabs.has(name)) this.grabs.set(name, gpu.target(width, height));
      const to = this.grabs.get(name);
      frame.copy(this.main, to);
      frame.pass(this.main);
      painter.globals.set(name, to.texture);
    });
    let from = this.main, to = this.one;
    for (const { material, pass } of blits) {
      painter.blit(material, { texture: from.texture, width, height }, to, pass);
      [from, to] = [to, to === this.one ? this.two : this.one];
    }
    painter.globals.set('_Realistic', this.realistic ? 1 : 0);
    if (this.glow > 0) {
      const { small, other } = this, step = (source, target, x, y, program = this.soften) => { frame.pass(target, [0, 0, 0, 1]); this.#sheet(program, { _MainTex: source.texture, _Step: [x, y, 0, 0] }); };
      step(this.main, small, 0, 0, this.pick);
      for (const wide of [1, 2, 4]) { step(small, other, wide / small.width, 0); step(other, small, 0, wide / small.height); }
    }
    frame.pass(null, [0, 0, 0, 1]);
    this.#sheet(this.last, { _MainTex: from.texture, _Glow: this.small.texture, _Way: [gpu.flipped ? 1 : 0, this.glow, this.realistic ? 1 : 0, 0] });
    gpu.submit(frame);
  }

  #sheet(program, values) { this.frame.draw(program, OVER, this.painter.sheet, 0, 6, name => values[name]); }
}
