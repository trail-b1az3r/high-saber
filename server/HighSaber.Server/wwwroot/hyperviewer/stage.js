// The picture itself: the world, then the map's effects over it, then the glow, then the screen.
import { Frame } from './gpu.js';
import { lens, viewFrom } from './math.js';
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
  float most = max(c.r, max(c.g, c.b));
  if (most > 1.0) c = c / most + vec3((most - 1.0) * 0.12);
  c = min(c, vec3(1.0));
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
  far = 1500;
  glow = 0;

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

  /** eye: { position, rotation, angle }. fill(painter) adds what there is. blits: effects by priority. */
  draw(eye, seconds, delta, clear, fill, blits = []) {
    const { gpu, frame, painter } = this, { width, height } = gpu.canvas;
    this.#targets(width, height);
    frame.clear();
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
    if (this.glow > 0) {
      const { small, other } = this, step = (source, target, x, y, program = this.soften) => { frame.pass(target, [0, 0, 0, 1]); this.#sheet(program, { _MainTex: source.texture, _Step: [x, y, 0, 0] }); };
      step(this.main, small, 0, 0, this.pick);
      for (const wide of [1, 2, 4]) { step(small, other, wide / small.width, 0); step(other, small, 0, wide / small.height); }
    }
    frame.pass(null, [0, 0, 0, 1]);
    this.#sheet(this.last, { _MainTex: from.texture, _Glow: this.small.texture, _Way: [gpu.flipped ? 1 : 0, this.glow, 0, 0] });
    gpu.submit(frame);
  }

  #sheet(program, values) { this.frame.draw(program, OVER, this.painter.sheet, 0, 6, name => values[name]); }
}
