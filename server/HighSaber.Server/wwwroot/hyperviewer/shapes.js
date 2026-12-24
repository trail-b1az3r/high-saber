// The game's own things, made here: notes, bombs, walls, sabers and lights. The colour's alpha says how much something glows.

export const SOLID = { blend: null, mask: 15, test: 4, write: true, cull: 2, offset: [0, 0], stencil: null };
const SHINE = { ...SOLID, blend: [5, 1, 1, 1, 0, 0], write: false, cull: 0 };
const GLASS = { ...SOLID, blend: [5, 10, 1, 10, 0, 0], write: false, cull: 0 };

import { deepened } from './glsl.js';
import { ribbon } from './arcs.js';

export const program = (varyings, vertex, fragment) => `#ifdef VERTEX
uniform vec4 hlslcc_mtx4x4unity_ObjectToWorld[4];
uniform vec4 hlslcc_mtx4x4unity_MatrixVP[4];
in vec4 in_POSITION0;
in vec3 in_NORMAL0;
in vec4 in_COLOR0;
in vec2 in_TEXCOORD0;
${varyings.map(v => `out ${v};`).join('\n')}
vec4 world(vec3 p) { return hlslcc_mtx4x4unity_ObjectToWorld[0] * p.x + hlslcc_mtx4x4unity_ObjectToWorld[1] * p.y + hlslcc_mtx4x4unity_ObjectToWorld[2] * p.z + hlslcc_mtx4x4unity_ObjectToWorld[3]; }
vec4 seen(vec4 p) { return hlslcc_mtx4x4unity_MatrixVP[0] * p.x + hlslcc_mtx4x4unity_MatrixVP[1] * p.y + hlslcc_mtx4x4unity_MatrixVP[2] * p.z + hlslcc_mtx4x4unity_MatrixVP[3] * p.w; }
void main() { ${vertex} }
#endif
#ifdef FRAGMENT
${varyings.map(v => `in ${v};`).join('\n')}
layout(location = 0) out vec4 SV_Target0;
${fragment}
#endif
`;

// Realistic pictures are mapped to the screen as a film would be (stage.js), which makes white grey and colours pale. This is the way back,
// so that a preset's light has its own colours in the end, and glows the more the brighter it is
export const KEPT = `vec3 kept(vec3 c) {
  float l = dot(c, vec3(0.2126, 0.7152, 0.0722));
  if (_Realistic < 0.5 || l < 0.00001) return c;
  float t = min(l, 0.93), a = 2.51 - 2.43 * t, b = 0.03 - 0.59 * t;
  return c * (max(l / 0.93, 1.0) * (sqrt(b * b + 0.56 * a * t) - b) / (2.2 * a) / l);
}`;

const BODY = program(['vec3 vs_NORMAL0', 'vec3 vs_TEXCOORD1', 'vec3 vs_TEXCOORD2'], `vec4 w = world(in_POSITION0.xyz);
  vec3 n = hlslcc_mtx4x4unity_ObjectToWorld[0].xyz * in_NORMAL0.x + hlslcc_mtx4x4unity_ObjectToWorld[1].xyz * in_NORMAL0.y + hlslcc_mtx4x4unity_ObjectToWorld[2].xyz * in_NORMAL0.z;
  vs_NORMAL0 = n; vs_TEXCOORD1 = w.xyz; vs_TEXCOORD2 = in_POSITION0.xyz; gl_Position = seen(w);`, `uniform vec4 _Color;
uniform vec4 _CutPlane;
uniform vec4 _Shine;
uniform vec3 _WorldSpaceCameraPos;
uniform float _Cutout;
uniform float _Realistic;
${KEPT}
float grain(vec3 p) { return fract(sin(dot(floor(p * 28.0), vec3(12.99, 78.23, 37.72))) * 43758.5453); }
void main() {
  float side = dot(vs_TEXCOORD2, _CutPlane.xyz) + _CutPlane.w;
  if (side < 0.0 || _Cutout > 0.0 && grain(vs_TEXCOORD2) < _Cutout) discard;
  vec3 n = normalize(vs_NORMAL0), v = normalize(_WorldSpaceCameraPos - vs_TEXCOORD1), r = reflect(-v, n);
  float light = 0.5 + 0.35 * max(n.y, 0.0) + 0.25 * max(-n.z, 0.0), edge = pow(1.0 - max(dot(n, v), 0.0), 3.0);
  float gleam = pow(max(dot(r, normalize(vec3(0.3, 0.8, -0.5))), 0.0), 24.0) * 0.7;
  vec3 c = _Color.rgb * light + (_Color.rgb * 0.6 + vec3(0.08)) * edge * _Shine.x + vec3(gleam) * _Shine.y;
  float glow = _Color.a;
  if (_Realistic > 0.5) {
    // As in the game: a lacquered block lit from above, its colour glowing at the rim and along its bevelled edges
    vec3 sun = normalize(vec3(0.25, 0.9, -0.35)), q = abs(vs_TEXCOORD2) / 0.225;
    float lit = 0.3 + 0.7 * max(dot(n, sun), 0.0), rim = pow(1.0 - max(dot(n, v), 0.0), 2.5);
    float rims = max(max(min(q.x, q.y), min(q.y, q.z)), min(q.x, q.z)), bevel = _Shine.z > 0.5 ? 0.0 : smoothstep(0.78, 0.97, rims);
    float gloss = pow(max(dot(r, sun), 0.0), 80.0) + 0.25 * pow(max(dot(r, sun), 0.0), 8.0);
    c = _Color.rgb * lit * 0.8 + _Color.rgb * (rim * 0.55 + bevel * 0.45) * _Shine.x + vec3(gloss) * 0.55 * _Shine.y;
    glow = _Color.a + (rim * 0.1 + bevel * 0.15) * _Shine.x;
    // Parts of a preset that shine by themselves
    if (_Shine.z > 0.5 && _Shine.x == 0.0) c = kept(_Color.rgb);
  }
  if (dot(_CutPlane.xyz, _CutPlane.xyz) > 0.0 && side < 0.025) { c = _Color.rgb * 2.5 + vec3(0.4); glow = 1.0; }
  SV_Target0 = vec4(c, glow);
}`);
// ArcViewer's note shader (GPL 3.0, see arcviewer/LICENSE) with the values of its materials: the colour times five times a picture
// of bright spots mirrored all around, less a fresnel edge, which makes polished metal of it. Lit by its one light and its three
// colours of air. _Shine: how strong the edge is, how strong the mirroring, and how much light it gives by itself
const ARC = BODY.replace(/uniform vec4 _Color;[\s\S]*$/, `uniform vec4 _Color;
uniform vec4 _CutPlane;
uniform vec4 _Shine;
uniform vec3 _WorldSpaceCameraPos;
uniform float _Cutout;
uniform sampler2D _Reflection;
float grain(vec3 p) { return fract(sin(dot(floor(p * 28.0), vec3(12.99, 78.23, 37.72))) * 43758.5453); }
void main() {
  float side = dot(vs_TEXCOORD2, _CutPlane.xyz) + _CutPlane.w;
  if (side < 0.0 || _Cutout > 0.0 && grain(vs_TEXCOORD2) < _Cutout) discard;
  vec3 n = normalize(vs_NORMAL0), v = normalize(_WorldSpaceCameraPos - vs_TEXCOORD1), r = reflect(-v, n), sun = vec3(-0.171, 0.174, -0.970);
  vec2 around = vec2(atan(r.z, r.x) / 6.28318 + 0.5, acos(clamp(r.y, -1.0, 1.0)) / 3.14159);
  float edge = pow(1.0 - clamp(dot(n, v), 0.0, 1.0), _Shine.x), mirrored = textureLod(_Reflection, around, 0.0).r * _Shine.y;
  vec3 air = mix(vec3(0.033, 0.015, 0.028), n.y > 0.0 ? vec3(0.003, 0.017, 0.033) : vec3(0.033, 0.002, 0.002), abs(n.y));
  vec3 light = vec3(0.246, 0.287, 0.298) * max(dot(n, sun), 0.0) + air + vec3(0.06);
  // The bevels catch the light from above, which is what the eye reads as metal
  float gleam = pow(max(dot(r, normalize(vec3(-0.2, 0.75, -0.63))), 0.0), 60.0);
  vec3 c = max(_Color.rgb * (mirrored - edge * _Shine.x), vec3(0.0)) * light * 3.2 + _Color.rgb * _Shine.z + (_Color.rgb * 0.7 + vec3(0.3)) * gleam * 0.35;
  float glow = _Color.a;
  if (dot(_CutPlane.xyz, _CutPlane.xyz) > 0.0 && side < 0.025) { c = _Color.rgb * 2.5 + vec3(0.4); glow = 1.0; }
  SV_Target0 = vec4(c, glow);
}
#endif
`);
/**
 * The halves of a cut note, closed where they were cut. What is seen of the inside there is the back of its other sides,
 * so those are drawn as the face of the cut. Around it, the edge of the cut glows.
 */
const halved = source => source
  .replace('out vec3 vs_TEXCOORD2;', 'out vec3 vs_TEXCOORD2;\nout vec3 vs_TEXCOORD3;\nuniform vec4 _CutPlane;')
  .replace('vs_TEXCOORD1 = w.xyz;', 'vs_TEXCOORD1 = w.xyz; vs_TEXCOORD3 = -(hlslcc_mtx4x4unity_ObjectToWorld[0].xyz * _CutPlane.x + hlslcc_mtx4x4unity_ObjectToWorld[1].xyz * _CutPlane.y + hlslcc_mtx4x4unity_ObjectToWorld[2].xyz * _CutPlane.z);')
  .replace('in vec3 vs_TEXCOORD2;', 'in vec3 vs_TEXCOORD2;\nin vec3 vs_TEXCOORD3;')
  .replace(/float grain\(vec3 p\) \{.*\}/, `float speck(vec3 p) { return fract(sin(dot(p, vec3(12.99, 78.23, 37.72))) * 43758.5453); }
float grain(vec3 at) {
  vec3 p = at * 32.0, i = floor(p), f = fract(p);
  f = f * f * (3.0 - 2.0 * f);
  vec2 o = vec2(0.0, 1.0);
  return mix(mix(mix(speck(i), speck(i + o.yxx), f.x), mix(speck(i + o.xyx), speck(i + o.yyx), f.x), f.y), mix(mix(speck(i + o.xxy), speck(i + o.yxy), f.x), mix(speck(i + o.xyy), speck(i + o.yyy), f.x), f.y), f.z);
}`)
  .replace(/if \(side < 0\.0 .*discard;/, `vec3 n = normalize(vs_NORMAL0), v = normalize(_WorldSpaceCameraPos - vs_TEXCOORD1);
  bool inside = dot(n, v) < 0.0;
  float left = grain(inside ? vs_TEXCOORD2 - _CutPlane.xyz * side : vs_TEXCOORD2) * 0.8 + 0.1 - _Cutout;
  if (side < 0.0 || left < 0.0) discard;
  if (inside) n = normalize(vs_TEXCOORD3);`)
  .replace('vec3 n = normalize(vs_NORMAL0), v = normalize(_WorldSpaceCameraPos - vs_TEXCOORD1), r =', 'vec3 r =')
  .replace(/if \(dot\(_CutPlane.*\n/, `float edge_ = inside ? 0.0 : 1.0 - smoothstep(0.004, 0.012, side), burnt = _Cutout > 0.0 ? 1.0 - smoothstep(0.0, 0.05, left) : 0.0, hot = max(edge_, burnt);
  c = mix(inside ? c + _Color.rgb * 0.25 : c, _Color.rgb * 2.5 + vec3(0.4), hot); glow = max(glow, hot);
`);
const PLAIN = program(['vec4 vs_COLOR0', 'vec3 vs_TEXCOORD2'], 'vs_COLOR0 = in_COLOR0; vs_TEXCOORD2 = in_POSITION0.xyz; gl_Position = seen(world(in_POSITION0.xyz));', `uniform vec4 _Color;
uniform float _Cutout;
uniform float _Realistic;
uniform float _Glow;
uniform vec4 _Sign;
float grain(vec3 p) { return fract(sin(dot(floor(p * 28.0), vec3(12.99, 78.23, 37.72))) * 43758.5453); }
void main() {
  if (_Cutout > 0.0 && grain(vs_TEXCOORD2) < _Cutout) discard;
  SV_Target0 = _Color * vs_COLOR0;
  // Arrows and dots glow in the game, in a pale colour of their hand
  if (_Realistic > 0.5 && _Glow > 0.0) SV_Target0 = vec4(_Sign.rgb, 1.0);
}`);
// The same with a cut through it, and colours that are already mixed with how solid they are
const CUT = PLAIN.replace('uniform float _Cutout;', 'uniform float _Cutout;\nuniform vec4 _CutPlane;').replace(/void main\(\) \{\s*if \(_Cutout/, KEPT + '\nvoid main() {\n  if (dot(vs_TEXCOORD2, _CutPlane.xyz) + _CutPlane.w < 0.0 || _Cutout').replace('_Color * vs_COLOR0;', '_Color * vs_COLOR0;\n  SV_Target0.rgb = kept(SV_Target0.rgb);');
// A ReeSabers trail. Its colours come already mixed with how solid they are; its pictures can be repeated, move, and hold several pictures
const TRAIL = program(['vec4 vs_COLOR0', 'vec2 vs_TEXCOORD0'], 'vs_COLOR0 = in_COLOR0; vs_TEXCOORD0 = in_TEXCOORD0; gl_Position = seen(world(in_POSITION0.xyz));', `uniform vec4 _Place;
uniform vec4 _Sheet;
uniform vec4 _VeilPlace;
uniform vec4 _Moves;
uniform sampler2D _Picture;
uniform sampler2D _Veil;
uniform float _Realistic;
${KEPT}
void main() {
  vec2 cell = vec2(1.0) / _Sheet.xy, at = _Sheet.zw + vs_TEXCOORD0 * cell;
  vec4 picture = texture(_Picture, (at + _Moves.xy) * _Place.xy + _Place.zw);
  SV_Target0 = vs_COLOR0 * picture * texture(_Veil, (vs_TEXCOORD0 + _Moves.zw) * _VeilPlace.xy + _VeilPlace.zw).r;
  SV_Target0.rgb = kept(SV_Target0.rgb);
}`);
// How a trail is mixed with what is behind it: adds its light, takes it away, covers it
const MIXES = [[1, 1, 1, 1, 0, 0], [1, 1, 0, 1, 2, 0], [5, 10, 1, 10, 0, 0]];
// A wall is mostly its edges
const WALL = program(['vec2 vs_TEXCOORD0', 'vec2 vs_TEXCOORD1'], `vec3 a = abs(in_NORMAL0), size = vec3(length(hlslcc_mtx4x4unity_ObjectToWorld[0].xyz), length(hlslcc_mtx4x4unity_ObjectToWorld[1].xyz), length(hlslcc_mtx4x4unity_ObjectToWorld[2].xyz));
  vec2 s = a.x > 0.5 ? size.zy : a.y > 0.5 ? size.xz : size.xy; vs_TEXCOORD0 = in_TEXCOORD0 * s; vs_TEXCOORD1 = s; gl_Position = seen(world(in_POSITION0.xyz));`, `uniform vec4 _Color;
uniform float _Cutout;
uniform float _Realistic;
void main() {
  if (_Cutout >= 1.0) discard;
  vec2 e = min(vs_TEXCOORD0, vs_TEXCOORD1 - vs_TEXCOORD0);
  float d = min(e.x, e.y), line = 1.0 - smoothstep(0.012, 0.03, d), soft = exp(-d * 9.0) * 0.25;
  if (_Realistic > 0.5) {
    // The game's wall: dark tinted glass, a bright frame in its colour that glows, and light spreading in from the frame
    float frame = 1.0 - smoothstep(0.02, 0.045, d), haze = exp(-d * 5.0) * 0.45;
    SV_Target0 = vec4(_Color.rgb * (0.35 + frame * 2.2 + haze) + vec3(frame * 0.35), clamp(0.2 + frame + haze * 0.6, 0.0, 1.0) * (1.0 - _Cutout));
    return;
  }
  SV_Target0 = vec4(mix(_Color.rgb, vec3(1.0), line * 0.6) * (0.5 + line), clamp(0.13 + line + soft, 0.0, 1.0) * (1.0 - _Cutout));
}`);

// Realistic walls: glass that bends what is behind it, as the game's own do, with a breath of the wall's colour
const GLASSY = program(['vec4 vs_TEXCOORD0', 'vec3 vs_TEXCOORD1', 'vec3 vs_TEXCOORD2'], `vec3 size = vec3(length(hlslcc_mtx4x4unity_ObjectToWorld[0].xyz), length(hlslcc_mtx4x4unity_ObjectToWorld[1].xyz), length(hlslcc_mtx4x4unity_ObjectToWorld[2].xyz));
  vs_TEXCOORD1 = in_POSITION0.xyz * size; vs_TEXCOORD2 = size * 0.5 + abs(in_NORMAL0) * 1000.0;
  vec4 p = seen(world(in_POSITION0.xyz)); gl_Position = p; vs_TEXCOORD0 = vec4(p.x * 0.5 + p.w * 0.5, p.y * _ProjectionParams.x * 0.5 + p.w * 0.5, p.zw);`, `uniform vec4 _Color;
uniform float _Cutout;
uniform sampler2D _Behind;
uniform vec4 _Behind_TexelSize;
float speck(vec3 p) { return fract(sin(dot(p, vec3(12.99, 78.23, 37.72))) * 43758.5453); }
float bumps(vec3 at) {
  vec3 i = floor(at), f = fract(at);
  f = f * f * (3.0 - 2.0 * f);
  vec2 o = vec2(0.0, 1.0);
  return mix(mix(mix(speck(i), speck(i + o.yxx), f.x), mix(speck(i + o.xyx), speck(i + o.yyx), f.x), f.y), mix(mix(speck(i + o.xxy), speck(i + o.yxy), f.x), mix(speck(i + o.xyy), speck(i + o.yyy), f.x), f.y), f.z) - 0.5;
}
void main() {
  if (_Cutout >= 1.0) discard;
  vec2 at = vs_TEXCOORD0.xy / vs_TEXCOORD0.w;
  vec3 p = vs_TEXCOORD1;
  vec2 bend = vec2(bumps(p * 3.0) + bumps(p * 8.0 + 5.0) * 0.5, bumps(p * 3.0 + 31.0) + bumps(p * 8.0 + 47.0) * 0.5);
  // As far on the wall itself, however far away it is
  bend *= 0.2 / max(vs_TEXCOORD0.w, 1.5) * vec2(_Behind_TexelSize.x / _Behind_TexelSize.y, 1.0);
  vec4 straight = textureLod(_Behind, at, 0.0), bent = textureLod(_Behind, clamp(at + bend, vec2(0.001), vec2(0.999)), 0.0);
  vec3 e = vs_TEXCOORD2 - abs(p);
  float haze = exp(-min(e.x, min(e.y, e.z)) * 7.0);
  bent.rgb = bent.rgb * (vec3(0.72) + _Color.rgb * 0.2) + _Color.rgb * (0.025 + 0.16 * haze);
  SV_Target0 = mix(bent, straight, _Cutout);
}`).replace('in vec4 in_POSITION0;', 'uniform vec4 _ProjectionParams;\nin vec4 in_POSITION0;');
// ArcViewer's edges of a wall (Shaders/Objects/WallEdgeShader): of the same width everywhere, and shining
const EDGES = program(['vec3 vs_TEXCOORD0', 'vec3 vs_TEXCOORD1', 'vec3 vs_TEXCOORD2'], `vs_TEXCOORD1 = vec3(length(hlslcc_mtx4x4unity_ObjectToWorld[0].xyz), length(hlslcc_mtx4x4unity_ObjectToWorld[1].xyz), length(hlslcc_mtx4x4unity_ObjectToWorld[2].xyz));
  vs_TEXCOORD0 = abs(in_NORMAL0); vs_TEXCOORD2 = in_POSITION0.xyz; gl_Position = seen(world(in_POSITION0.xyz));`, `uniform vec4 _Color;
uniform float _Cutout;
float grain(vec3 p) { return fract(sin(dot(floor(p * 28.0), vec3(12.99, 78.23, 37.72))) * 43758.5453); }
void main() {
  // How far beyond the inside this is, along each side but the one it lies on
  vec3 out_ = abs(vs_TEXCOORD2) * vs_TEXCOORD1 - (vs_TEXCOORD1 * 0.5 - 0.04) - step(0.5, vs_TEXCOORD0) * 1000.0;
  if (max(out_.x, max(out_.y, out_.z)) < 0.0 || _Cutout > 0.0 && grain(vs_TEXCOORD2) < _Cutout) discard;
  float most = max(max(_Color.r, max(_Color.g, _Color.b)), 0.0001);
  SV_Target0 = vec4((1.0 - (1.0 - _Color.rgb / most) * 0.9) * 3.0, 0.6);
}`);

// A headset: cloth, plastic or glass, by how rough each corner is
const WORN = program(['vec4 vs_COLOR0', 'vec3 vs_NORMAL0', 'vec3 vs_TEXCOORD1', 'float vs_TEXCOORD2'], `vec4 w = world(in_POSITION0.xyz);
  vs_NORMAL0 = hlslcc_mtx4x4unity_ObjectToWorld[0].xyz * in_NORMAL0.x + hlslcc_mtx4x4unity_ObjectToWorld[1].xyz * in_NORMAL0.y + hlslcc_mtx4x4unity_ObjectToWorld[2].xyz * in_NORMAL0.z;
  vs_COLOR0 = in_COLOR0; vs_TEXCOORD1 = w.xyz; vs_TEXCOORD2 = in_TEXCOORD0.x; gl_Position = seen(w);`, `uniform vec3 _WorldSpaceCameraPos;
void main() {
  vec3 n = normalize(vs_NORMAL0), v = normalize(_WorldSpaceCameraPos - vs_TEXCOORD1), sun = normalize(vec3(0.35, 0.8, -0.5)), other = normalize(vec3(-0.6, 0.3, 0.7));
  if (dot(n, v) < 0.0) n = -n;
  float rough = clamp(vs_COLOR0.a, 0.08, 1.0), tight = 2.0 / (rough * rough * rough * rough) - 1.0, sharp = min(tight, 600.0);
  float light = 0.28 + 0.14 * n.y + 0.5 * max(dot(n, sun), 0.0) + 0.22 * max(dot(n, other), 0.0), edge = pow(1.0 - max(dot(n, v), 0.0), 5.0);
  float gleam = pow(max(dot(n, normalize(sun + v)), 0.0), sharp) * (1.0 - rough * 0.85) + 0.5 * pow(max(dot(n, normalize(other + v)), 0.0), sharp) * (1.0 - rough * 0.85);
  // What is above is lighter than what is below, also in the mirror of a smooth side
  float mirrored = smoothstep(-0.3, 0.9, reflect(-v, n).y) * (1.0 - rough);
  vec3 shine = mix(vec3(0.05), vs_COLOR0.rgb, vs_TEXCOORD2);
  SV_Target0 = vec4(vs_COLOR0.rgb * (light * (1.0 - 0.6 * vs_TEXCOORD2)) + (shine + vec3(edge * 0.3)) * (gleam * 3.0 + mirrored * 0.9), 0.0);
}`);

// An avatar. _Look: below how much alpha it has holes, how much of it shines by itself, whether it can be seen through
const SKIN = program(['vec3 vs_NORMAL0', 'vec2 vs_TEXCOORD0', 'vec3 vs_TEXCOORD1'], `vec4 w = world(in_POSITION0.xyz);
  vs_NORMAL0 = hlslcc_mtx4x4unity_ObjectToWorld[0].xyz * in_NORMAL0.x + hlslcc_mtx4x4unity_ObjectToWorld[1].xyz * in_NORMAL0.y + hlslcc_mtx4x4unity_ObjectToWorld[2].xyz * in_NORMAL0.z;
  vs_TEXCOORD0 = in_TEXCOORD0; vs_TEXCOORD1 = w.xyz; gl_Position = seen(w);`, `uniform vec3 _WorldSpaceCameraPos;
uniform vec4 _Color;
uniform vec4 _Place;
uniform vec4 _Look;
uniform sampler2D _Picture;
uniform float _Realistic;
${KEPT}
void main() {
  vec4 c = texture(_Picture, vs_TEXCOORD0 * _Place.xy + _Place.zw) * _Color;
  if (c.a < _Look.x) discard;
  vec3 n = normalize(vs_NORMAL0 + vec3(0.0, 0.00001, 0.0)), v = normalize(_WorldSpaceCameraPos - vs_TEXCOORD1);
  if (dot(n, v) < 0.0) n = -n;
  float light = 0.5 + 0.12 * n.y + 0.42 * max(dot(n, normalize(vec3(0.35, 0.8, -0.5))), 0.0) + 0.15 * max(dot(n, normalize(vec3(-0.6, 0.3, 0.7))), 0.0);
  SV_Target0 = vec4(kept(c.rgb * mix(light, 0.95, _Look.y)), _Look.z > 0.5 ? c.a : 0.0);
}`);

class Shape {
  points = []; normals = []; colors = []; spots = []; indices = [];
  /** Corners clockwise as seen from the front. */
  face(corners, { normal, color = [1, 1, 1, 1], colors, spots = [[0, 0], [0, 1], [1, 1], [1, 0]] } = {}) {
    const at = this.points.length / 3, [a, b, c] = corners, u = b.map((v, i) => v - a[i]), w = c.map((v, i) => v - a[i]);
    const n = normal ?? [u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0]], l = Math.hypot(...n) || 1;
    corners.forEach((p, i) => { this.points.push(...p); this.normals.push(...n.map(v => v / l)); this.colors.push(...colors?.[i] ?? color); this.spots.push(...spots[i] ?? [0, 0]); });
    for (let i = 2; i < corners.length; i++) this.indices.push(at, at + i - 1, at + i);
    return this;
  }
  mesh(gpu) {
    const f = a => new Float32Array(a);
    return gpu.mesh({ attributes: new Map([['in_POSITION0', { size: 3, data: f(this.points) }], ['in_NORMAL0', { size: 3, data: f(this.normals) }], ['in_COLOR0', { size: 4, data: f(this.colors) }], ['in_TEXCOORD0', { size: 2, data: f(this.spots) }]]), indices: new Uint32Array(this.indices) });
  }
}

/** A box with its edges cut off. Half sizes. */
export function box(x, y, z, bevel = 0) {
  const s = new Shape(), h = [x, y, z];
  // Turns corners around where they would be seen from behind
  const out = corners => { const mid = [0, 1, 2].map(i => corners.reduce((sum, c) => sum + c[i], 0)), [a, b, c] = corners, u = b.map((v, i) => v - a[i]), w = c.map((v, i) => v - a[i]); return (u[1] * w[2] - u[2] * w[1]) * mid[0] + (u[2] * w[0] - u[0] * w[2]) * mid[1] + (u[0] * w[1] - u[1] * w[0]) * mid[2] >= 0 ? corners : corners.reverse(); };
  const at = (signs, full) => signs.map((v, i) => v * (h[i] - (i === full || full < 0 ? 0 : bevel)));
  for (let a = 0; a < 3; a++) for (const one of [-1, 1]) {
    const b = (a + 1) % 3, c = (a + 2) % 3, make = (p, q, full = a) => { const v = [0, 0, 0]; v[a] = one; v[b] = p; v[c] = q; return at(v, bevel ? full : -1); };
    s.face(out([make(-1, -1), make(-1, 1), make(1, 1), make(1, -1)]));
    if (!bevel) continue;
    for (const p of [-1, 1]) s.face(out([make(p, -1, a), make(p, 1, a), make(p, 1, b), make(p, -1, b)]));
  }
  if (bevel) for (const a of [-1, 1]) for (const b of [-1, 1]) for (const c of [-1, 1]) s.face(out([at([a, b, c], 0), at([a, b, c], 1), at([a, b, c], 2)]));
  return s;
}

/** A picture in every size down to a single point, or its fine lines would flicker from afar. */
function sizesOf(seen, most) {
  const small = Math.min(1, most / Math.max(seen.width, seen.height)), levels = [];
  let from = seen;
  for (let w = Math.max(1, Math.round(seen.width * small)), h = Math.max(1, Math.round(seen.height * small)); ; w = Math.max(1, w >> 1), h = Math.max(1, h >> 1)) {
    const canvas = new OffscreenCanvas(w, h), c = canvas.getContext('2d');
    c.drawImage(from, 0, 0, w, h);
    levels.push(canvas);
    from = canvas;
    if (w === 1 && h === 1) return levels;
  }
}

const SIZE = .225;

export class Shapes {
  /** ArcViewer's notes, arrows, chains and bomb. Null until loaded, or if they can't be. */
  arc = null;

  async arcviewer() {
    const [models, picture] = await Promise.all([fetch('arcviewer/notes.json').then(r => r.json()), fetch('arcviewer/reflection.png').then(r => r.blob()).then(b => createImageBitmap(b))]);
    const canvas = new OffscreenCanvas(picture.width, picture.height), c = canvas.getContext('2d');
    c.drawImage(picture, 0, 0);
    const reflection = this.gpu.drawn([canvas], { srgb: true, wrap: ['repeat', 'clamp'] });
    const mesh = m => this.gpu.mesh({ attributes: new Map([['in_POSITION0', { size: 3, data: new Float32Array(m.points) }], ['in_NORMAL0', { size: 3, data: new Float32Array(m.normals) }]]), indices: new Uint32Array(m.indices) });
    const program = this.gpu.program(ARC), body = { ...this.paint(program, SOLID, 2000), get: name => name === '_Reflection' ? reflection : undefined };
    this.arc = { body, half: { ...this.paint(this.gpu.program(halved(ARC)), { ...SOLID, cull: 0 }, 2000), get: body.get }, glass: this.behind(this.paint(this.gpu.program(GLASSY), { ...SOLID, write: false, cull: 0 }, 3010)), edges: this.paint(this.gpu.program(EDGES), SOLID, 3011), ...Object.fromEntries(Object.entries(models).map(([name, m]) => [name, mesh(m)])) };
  }

  /** What arcs are drawn with. */
  get ribbon() { return this.ribbonNow ??= ribbon(this); }

  /** What the headset is drawn with. */
  get worn() { return this.wornNow ??= this.paint(this.gpu.program(WORN), { ...SOLID, cull: 0 }, 2000); }

  /** What a part of an avatar is drawn with. look: { picture, color, place, cut, own, clear, both } */
  skin({ picture, color = [1, 1, 1, 1], place = [1, 1, 0, 0], cut = 0, own = 0, clear = false, both = false }) {
    this.programs.skin ??= this.gpu.program(SKIN);
    this.white ??= this.gpu.texture({ width: 1, height: 1, levels: [new Uint8Array([255, 255, 255, 255])] });
    const values = { _Picture: picture ?? this.white, _Color: color, _Place: place, _Look: [cut, own, clear ? 1 : 0, 0] };
    return { ...this.paint(this.programs.skin, { ...SOLID, cull: both ? 0 : 2, ...clear && { blend: [5, 10, 0, 10, 0, 0], write: false } }, clear ? 3000 : cut ? 2450 : 2000), get: name => values[name] };
  }

  /** A PNG or JPEG as a texture. */
  async photo(blob) { return this.gpu.drawn(sizesOf(await createImageBitmap(blob, { premultiplyAlpha: 'none', colorSpaceConversion: 'none' }), 2048), { srgb: true, wrap: ['repeat', 'repeat'] }); }

  /** What is drawn with a copy of all that is behind it, taken once in a picture. */
  behind(material) { return { ...material, shader: { ...material.shader, passes: [{ grab: '_Behind' }, {}] } }; }

  constructor(gpu) {
    this.gpu = gpu;
    const [body, plain, wall, cut] = [BODY, PLAIN, WALL, CUT].map(p => gpu.program(p)), paint = (program, state, queue) => ({ queue, on: new Set(), get: () => undefined, state: () => state, shader: { casts: queue <= 2500, passes: [{}], program: (pass, on, deep) => deep ? program.deep ??= gpu.program(deepened(program.source)) : program } });
    this.body = paint(body, SOLID, 2000);
    this.half = paint(gpu.program(halved(BODY)), { ...SOLID, cull: 0 }, 2000);
    this.flat = paint(plain, { ...SOLID, cull: 0 }, 2010);
    this.shine = paint(plain, SHINE, 3100);
    this.glass = paint(wall, GLASS, 3000);
    this.veil = paint(plain, GLASS, 3050);

    this.layers = new Map();
    this.programs = { body, plain, cut };
    this.paint = paint;

    this.cube = box(SIZE, SIZE, SIZE, .035).mesh(gpu);
    this.head = box(SIZE, SIZE, SIZE, .035);
    for (let i = 1; i < this.head.points.length; i += 3) if (this.head.points[i] < 0) this.head.points[i] = this.head.points[i] * .25;
    this.head = this.head.mesh(gpu);
    this.link = box(SIZE * .95, SIZE * .2, SIZE * .95, .02).mesh(gpu);
    this.unit = box(.5, .5, .5).mesh(gpu);
    const front = -SIZE - .004;
    // Cut downwards: the arrow is at the top and points down
    this.arrow = new Shape().face([[-.15, .155, front], [.15, .155, front], [0, .02, front]], { normal: [0, 0, -1] }).mesh(gpu);
    const round = (radius, sides, z) => new Shape().face(Array.from({ length: sides }, (_, i) => [Math.cos(-i * 2 * Math.PI / sides) * radius, Math.sin(-i * 2 * Math.PI / sides) * radius, z]), { normal: [0, 0, -1] });
    this.dot = round(.075, 20, front).mesh(gpu);
    this.spot = round(.035, 12, front).mesh(gpu);
    this.bomb = this.#bomb();
    this.blade = this.#tube([[.006, 1], [.016, .98], [.016, 0]], 10);
    this.handle = this.#tube([[.02, .02], [.02, -.2]], 10);
  }

  #tube(rings, sides) {
    const s = new Shape(), at = ([r, z], i) => [Math.cos(i * 2 * Math.PI / sides) * r, Math.sin(i * 2 * Math.PI / sides) * r, z];
    for (let k = 1; k < rings.length; k++) for (let i = 0; i < sides; i++) s.face([at(rings[k - 1], i), at(rings[k], i), at(rings[k], i + 1), at(rings[k - 1], i + 1)]);
    s.face(Array.from({ length: sides }, (_, i) => at(rings[0], i)));
    s.face(Array.from({ length: sides }, (_, i) => at(rings.at(-1), -i)));
    return s.mesh(this.gpu);
  }

  /** What a part of a ReeSabers saber is drawn with. Its colours are already mixed with how solid they are. */
  layer(cull, queue, glows, covers = false) {
    const key = `${cull},${queue},${glows},${covers}`;
    if (!this.layers.has(key)) this.layers.set(key, this.paint(this.programs.cut, { ...SOLID, blend: [1, 10, glows ? 1 : 0, 10, 0, 0], write: covers, cull }, Math.max(covers ? 2020 : 3000, queue)));
    return this.layers.get(key);
  }

  /** What a trail of a ReeSabers preset is drawn with. */
  trail(queue, mix, picture, veil) {
    this.programs.trail ??= this.gpu.program(TRAIL);
    this.white ??= this.gpu.texture({ width: 1, height: 1, levels: [new Uint8Array([255, 255, 255, 255])] });
    return { ...this.paint(this.programs.trail, { ...SOLID, blend: MIXES[mix] ?? MIXES[0], write: false, cull: 0 }, Math.max(3000, queue)), get: name => name === '_Picture' ? picture?.now ?? this.white : name === '_Veil' ? veil?.now ?? this.white : undefined };
  }

  /** A picture of a preset, a PNG or JPEG in base64. `now` is null until it is read, and when it can't be. */
  picture(file, colors) {
    const found = { now: null }, known = this.pictures ??= new Map(), key = (colors ? 'c' : 'o') + file;
    if (known.has(key)) return known.get(key);
    known.set(key, found);
    found.ready = (async () => {
      const seen = await createImageBitmap(new Blob([Uint8Array.from(atob(file), c => c.charCodeAt(0))]), { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
      found.now = this.gpu.drawn(sizesOf(seen, 4096), { srgb: colors });
    })().catch(e => console.warn('A picture of a preset can\'t be shown:', e));
    return found;
  }

  /** What a solid model of a ReeSabers preset is drawn with. */
  solid(cull, queue, covers, cut = false) {
    const key = `solid,${cull},${queue},${covers},${cut}`;
    if (cut) this.programs.half ??= this.gpu.program(halved(BODY));
    if (!this.layers.has(key)) this.layers.set(key, this.paint(cut ? this.programs.half : this.programs.body, { ...SOLID, write: covers, cull }, queue));
    return this.layers.get(key);
  }

  /** Corners, normals and faces as plain lists. Every corner can be moved out, and the faces turned around. */
  model({ points, normals, faces }, grown = 0, turned = false) {
    const f = a => new Float32Array(a), indices = Uint32Array.from(faces);
    if (turned) for (let i = 0; i < indices.length; i += 3) [indices[i + 1], indices[i + 2]] = [indices[i + 2], indices[i + 1]];
    return this.gpu.mesh({ attributes: new Map([['in_POSITION0', { size: 3, data: f(grown ? points.map((v, i) => v + normals[i] * grown) : points) }], ['in_NORMAL0', { size: 3, data: f(turned ? normals.map(v => -v) : normals) }], ['in_COLOR0', { size: 4, data: f(points.length / 3 * 4).fill(1) }], ['in_TEXCOORD0', { size: 2, data: f(points.length / 3 * 2) }]]), indices });
  }

  /** A tube around z through rings of any size and colour. */
  rings(rings, sides) {
    const s = new Shape(), at = ({ z, radius }, i) => [Math.cos(i * 2 * Math.PI / sides) * radius, Math.sin(i * 2 * Math.PI / sides) * radius, z];
    for (let k = 1; k < rings.length; k++) {
      // The front is outside, whichever end comes first
      const [a, b] = rings[k - 1].z <= rings[k].z ? [rings[k], rings[k - 1]] : [rings[k - 1], rings[k]];
      for (let i = 0; i < sides; i++) s.face([at(a, i), at(b, i), at(b, i + 1), at(a, i + 1)], { normal: [0, 0, 1], colors: [a.color, b.color, b.color, a.color] });
    }
    return s.mesh(this.gpu);
  }

  #bomb() {
    const s = new Shape(), ways = [];
    for (let i = 0; i < 26; i++) { const y = 1 - 2 * (i + .5) / 26, r = Math.sqrt(1 - y * y), a = i * 2.39996; ways.push([Math.cos(a) * r, y, Math.sin(a) * r]); }
    const rows = 8, sides = 12, at = (j, i) => { const t = j * Math.PI / rows, p = i * 2 * Math.PI / sides; return [Math.sin(t) * Math.cos(p) * .16, Math.cos(t) * .16, Math.sin(t) * Math.sin(p) * .16]; };
    for (let j = 0; j < rows; j++) for (let i = 0; i < sides; i++) { const q = [at(j, i), at(j, i + 1), at(j + 1, i + 1), at(j + 1, i)]; s.face(q, { normal: q[0].map((v, k) => v + q[2][k]) }); }
    for (const w of ways) {
      const a = Math.abs(w[1]) < .9 ? [w[2], 0, -w[0]] : [1, 0, 0], l = Math.hypot(...a), u = a.map(v => v / l), v = [w[1] * u[2] - w[2] * u[1], w[2] * u[0] - w[0] * u[2], w[0] * u[1] - w[1] * u[0]], base = i => w.map((n, k) => n * .15 + (u[k] * Math.cos(i * 2.0944) + v[k] * Math.sin(i * 2.0944)) * .05);
      for (let i = 0; i < 3; i++) s.face([w.map(n => n * .25), base(i + 1), base(i)]);
    }
    return s.mesh(this.gpu);
  }

  /** A band of quads whose points change all the time. `across`: where its columns are, from 0 to 1. */
  band(pieces, across = [0, 1]) {
    const wide = across.length, count = (pieces + 1) * wide, indices = [], spots = new Float32Array(count * 2);
    for (let i = 0; i < pieces; i++) for (let k = 0; k + 1 < wide; k++) { const a = i * wide + k, b = a + wide; indices.push(a, a + 1, b + 1, a, b + 1, b); }
    for (let i = 0; i < count; i++) spots.set([across[i % wide], Math.floor(i / wide) / pieces], i * 2);
    const attributes = new Map([['in_POSITION0', { size: 3, data: new Float32Array(count * 3) }], ['in_COLOR0', { size: 4, data: new Float32Array(count * 4) }], ['in_TEXCOORD0', { size: 2, data: spots }]]), mesh = this.gpu.mesh({ attributes, indices: new Uint32Array(indices) });
    return Object.assign(mesh, { points: attributes.get('in_POSITION0').data, tints: attributes.get('in_COLOR0').data, save: () => this.gpu.move(mesh, attributes) });
  }
}
