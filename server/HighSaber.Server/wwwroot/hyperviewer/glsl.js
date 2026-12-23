// Turns a program out of a Unity shader, or one written for the viewer in the same style, into what WebGL 2 and WebGPU take.
// Loose uniforms become one block, laid out the same way for both, so the rest of the viewer doesn't care which one draws.

/** Where a vertex attribute goes. The same for every program and mesh. */
export const ATTRIBUTES = ['in_POSITION0', 'in_NORMAL0', 'in_TANGENT0', 'in_COLOR0', 'in_TEXCOORD0', 'in_TEXCOORD1', 'in_TEXCOORD2', 'in_TEXCOORD3', 'in_TEXCOORD4', 'in_TEXCOORD5', 'in_TEXCOORD6', 'in_TEXCOORD7'];

const sizes = { float: [4, 1], int: [4, 1], uint: [4, 1], bool: [4, 1], vec2: [8, 2], ivec2: [8, 2], uvec2: [8, 2], vec3: [16, 3], ivec3: [16, 3], uvec3: [16, 3], vec4: [16, 4], ivec4: [16, 4], uvec4: [16, 4] };
// What has no direction (a sprite has no normals) would be 0 × infinity, and what that looks like is up to the graphics card. So it is nothing
const ROOT = 'float hyper_root(float v) { return v > 0.0 ? inversesqrt(v) : 0.0; }\n' + [2, 3, 4].map(n => `vec${n} hyper_root(vec${n} v) { return vec${n}(${[...'xyzw'].slice(0, n).map(c => `hyper_root(v.${c})`)}); }\n`).join('');
const precision = /\b(?:highp|mediump|lowp)\s+/g;

function stage(source, name) {
  const start = source.indexOf(`#ifdef ${name}`);
  if (start < 0) throw new Error('This shader has no ' + name.toLowerCase() + ' part.');
  const next = source.slice(start + 7 + name.length).search(/^#ifdef (?:VERTEX|FRAGMENT|GEOMETRY|HULL|DOMAIN)\b/m), end = next < 0 ? source.length : start + 7 + name.length + next;
  const part = source.slice(start + 7 + name.length, end);
  return part.slice(0, part.lastIndexOf('#endif'))
    .replace(/^#version.*$/m, '').replace(/^#define HLSLCC_ENABLE_UNIFORM_BUFFERS[\s\S]*?#endif[\s\S]*?#endif$/m, '')
    .replace(/^#extension.*$/gm, '').replace(/^precision .*$/gm, '').replace(/\bUNITY_LOCATION\(\d+\)\s*/g, '').replace(/\bUNITY_UNIFORM\s/g, '');
}

/**
 * Takes the text with both stages, between #ifdef VERTEX and #ifdef FRAGMENT.
 * uniforms: name → { type, count, at (in words), whole: it holds whole numbers }.
 */
export function prepare(source) {
  const uniforms = new Map(), samplers = [], attributes = [], varyings = [];
  const parts = ['VERTEX', 'FRAGMENT'].map(name => stage(source, name).replace(/^[ \t]*(?:layout\([^)]*\)\s*)?uniform\s+(?:(?:highp|mediump|lowp)\s+)?(\w+)\s+(?:(?:highp|mediump|lowp)\s+)?(\w+)(?:\[(\d+)\])?\s*;.*$/gm, (line, type, uniform, count) => {
    if (/sampler/.test(type)) { if (!samplers.some(s => s.name === uniform)) samplers.push({ name: uniform, type }); }
    else if (sizes[type]) uniforms.set(uniform, { type, count: +(count ?? 0) });
    else throw new Error(`This shader uses a kind of value that isn't supported: ${type}.`);
    return '';
  }));
  if (/^[ \t]*(?:UNITY_BINDING|layout\([^)]*std140)/m.test(parts[0] + parts[1])) throw new Error('This shader draws many copies at once, which isn\'t supported.');
  parts.forEach((part, i) => { if (/\binversesqrt\b/.test(part)) parts[i] = ROOT + part.replace(/\binversesqrt\b/g, 'hyper_root'); });
  // A pass that only leaves its depth or a mark writes no colour, but something has to be said about it
  if (!/^[ \t]*(?:layout\([^)]*\)\s*)?out\s/m.test(parts[1])) parts[1] = 'layout(location = 0) out vec4 SV_Target0;\n' + parts[1].replace(/\bvoid\s+main\s*\(\s*(?:void)?\s*\)\s*\{/, '$& SV_Target0 = vec4(0.0);');
  let at = 0;
  for (const u of uniforms.values()) {
    const [align, words] = u.count ? [16, 4] : sizes[u.type];
    at = Math.ceil(at * 4 / align) * align / 4;
    u.at = at;
    u.words = sizes[u.type][1];
    u.whole = !/^(?:float|vec)/.test(u.type);
    at += u.count ? u.count * 4 : words;
  }
  const words = Math.max(4, Math.ceil(at / 4) * 4), block = [...uniforms].map(([name, u]) => `  ${u.whole ? '' : 'highp '}${u.type} ${name}${u.count ? `[${u.count}]` : ''};`).join('\n') || '  highp vec4 hyper_nothing;';
  for (const [, name] of parts[0].matchAll(/^[ \t]*in\s+(?:(?:highp|mediump|lowp)\s+)?\w+\s+(\w+)\s*;/gm)) attributes.push(name);
  for (const [, name] of parts[0].matchAll(/^[ \t]*(?:flat\s+|centroid\s+)?out\s+(?:(?:highp|mediump|lowp)\s+)?\w+\s+(\w+)\s*;/gm)) varyings.push(name);
  return { parts, uniforms, samplers, attributes, varyings, words, block };
}

/** The same program, but what it draws is how close each point is: 1 right in front, 0 far away. That keeps its precision in half floats. For the depth textures of the camera. */
export function deepened(source) {
  const start = source.indexOf('#ifdef FRAGMENT');
  if (start < 0) return source;
  let part = source.slice(start);
  const out = /^[ \t]*(?:layout\([^)]*\)\s*)?out\s+(?:(?:highp|mediump|lowp)\s+)?vec4\s+(\w+)\s*;/m.exec(part)?.[1], own = /\bgl_FragDepth\b/.test(part);
  const end = part.search(/^#endif\s*(?:#ifdef|$(?![\s\S]))/m), last = end < 0 ? part.lastIndexOf('#endif') : end;
  part = part.slice(0, last).replace(/\bvoid main\(\s*(?:void)?\s*\)/, `${out ? '' : 'layout(location = 0) out vec4 SV_Target0;\n'}void hyper_look()`)
    + `\nvoid main() {\n  hyper_look();\n  ${out ?? 'SV_Target0'} = vec4(1.0 - ${own ? 'gl_FragDepth' : 'gl_FragCoord.z'}, 0.0, 0.0, 1.0);\n}\n` + part.slice(last);
  return source.slice(0, start) + part;
}

/** Shaders for OpenGL count depth from the camera on, and the textures here the other way round. names: which ones hold depth. */
export function fromFar(source, names) {
  for (const name of names) for (let at = 0, found; (found = new RegExp(`\\b(?:texture\\w*|texelFetch)\\(\\s*${name}\\b`).exec(source.slice(at)));) {
    const start = at + found.index;
    let end = source.indexOf('(', start) + 1;
    for (let open = 1; open && end < source.length; end++) open += source[end] === '(' ? 1 : source[end] === ')' ? -1 : 0;
    const call = `(vec4(1.0) - ${source.slice(start, end)})`;
    source = source.slice(0, start) + call + source.slice(end);
    at = start + call.length;
  }
  return source;
}

export function forWebGL({ parts, samplers, block }) {
  const textures = samplers.map(s => `uniform highp ${s.type} ${s.name};\n`).join('');
  return parts.map(part => `#version 300 es\nprecision highp float;\nprecision highp int;\n${textures}layout(std140) uniform Hyper {\n${block}\n};\n${part}`);
}

/** Goes in front of the translated text: Unity's shaders sample inside of branches, which WebGPU would refuse. */
export const WGSL_HEAD = 'diagnostic(off, derivative_uniformity);\n';

/** Binding 0 is the block. Then each texture and, right behind it, its sampler. */
export function forWebGPU({ parts, samplers, varyings, block }) {
  const head = `#version 450\nlayout(set = 0, binding = 0, std140) uniform Hyper {\n${block.replace(precision, '')}\n};\n`;
  const place = name => { const at = varyings.indexOf(name); if (at < 0) throw new Error('The two parts of this shader don\'t fit together.'); return at; };
  return parts.map((part, second) => {
    let text = part.replace(precision, '');
    // Only what this part samples
    const used = samplers.map((s, i) => [s, i]).filter(([s]) => new RegExp(`\\b${s.name}\\b`).test(text));
    const names = used.map(([s, i]) => `layout(set = 0, binding = ${1 + i * 2}) uniform ${s.type.replace('sampler', 'texture')} hyper_t${i};\nlayout(set = 0, binding = ${2 + i * 2}) uniform sampler hyper_s${i};\n`).join('');
    for (const [s, i] of used) text = text.replace(new RegExp(`\\b${s.name}\\b`, 'g'), `${s.type}(hyper_t${i}, hyper_s${i})`);
    text = text.replace(/\bgl_VertexID\b/g, 'gl_VertexIndex');
    text = text.replace(/\btexture2DLodEXT\b|\btextureLodEXT\b/g, 'textureLod');
    if (second) text = text.replace(/^([ \t]*)((?:flat\s+|centroid\s+)?in\s+\w+\s+(\w+)\s*;)/gm, (_, space, rest, name) => `${space}layout(location = ${place(name)}) ${rest}`);
    else {
      text = text.replace(/^([ \t]*)(in\s+\w+\s+(\w+)\s*;)/gm, (_, space, rest, name) => `${space}layout(location = ${ATTRIBUTES.indexOf(name)}) ${rest}`)
        .replace(/^([ \t]*)((?:flat\s+|centroid\s+)?out\s+\w+\s+(\w+)\s*;)/gm, (_, space, rest, name) => `${space}layout(location = ${place(name)}) ${rest}`);
      // Upside down, so pictures lie in memory as in OpenGL and nothing else has to know. Depth goes from 0 to 1 here
      text = text.replace(/\bvoid main\(\s*(?:void)?\s*\)/, 'void hyper_main()') + '\nvoid main() {\n  hyper_main();\n  gl_Position = vec4(gl_Position.x, -gl_Position.y, (gl_Position.z + gl_Position.w) * 0.5, gl_Position.w);\n}\n';
    }
    return head + names + text;
  });
}
