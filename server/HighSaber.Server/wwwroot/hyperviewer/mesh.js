// Vertices and triangles out of a Unity mesh, as plain floats that both kinds of drawing take.

const small = (bits, exponent = bits >> 10 & 31, part = bits & 1023) =>
  (bits & 0x8000 ? -1 : 1) * (exponent === 0 ? part * 2 ** -24 : exponent === 31 ? (part ? NaN : Infinity) : (1 + part / 1024) * 2 ** (exponent - 15));

// By Unity's number for the format: bytes for one value, and how to read it
const formats = [
  [4, (v, at) => v.getFloat32(at, true)], [2, (v, at) => small(v.getUint16(at, true))],
  [1, (v, at) => v.getUint8(at) / 255], [1, (v, at) => Math.max(-1, v.getInt8(at) / 127)],
  [2, (v, at) => v.getUint16(at, true) / 65535], [2, (v, at) => Math.max(-1, v.getInt16(at, true) / 32767)],
  [1, (v, at) => v.getUint8(at)], [1, (v, at) => v.getInt8(at)], [2, (v, at) => v.getUint16(at, true)], [2, (v, at) => v.getInt16(at, true)],
  [4, (v, at) => v.getUint32(at, true)], [4, (v, at) => v.getInt32(at, true)],
];

/** Unity's order of channels, by the names shaders use. */
const channels = ['in_POSITION0', 'in_NORMAL0', 'in_TANGENT0', 'in_COLOR0', 'in_TEXCOORD0', 'in_TEXCOORD1', 'in_TEXCOORD2', 'in_TEXCOORD3', 'in_TEXCOORD4', 'in_TEXCOORD5', 'in_TEXCOORD6', 'in_TEXCOORD7', 'weights', 'bones'];

// Before Unity 2019 formats had other numbers, with one for colours, and before 2018 channels another order
const before2019 = [0, 1, 2, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11], before2018 = ['in_POSITION0', 'in_NORMAL0', 'in_COLOR0', 'in_TEXCOORD0', 'in_TEXCOORD1', 'in_TEXCOORD2', 'in_TEXCOORD3', 'in_TANGENT0'];

/** Meshes that bend also have `weights` and `bones` (older ones in m_Skin instead).
 * { count, attributes: name → { size, data }, indices, parts: [{ start, count }], box: { center, extent } } */
export function readMesh(mesh, bundle) {
  if (mesh.m_MeshCompression) throw new Error('This mesh is packed in a way that isn\'t supported.');
  const { m_VertexCount: count, m_Channels: given } = mesh.m_VertexData;
  const bytes = mesh.m_StreamData?.path ? bundle.stream(mesh.m_StreamData) : mesh.m_VertexData.m_DataSize;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), strides = [];
  // The upper half of the dimension says other things
  const year = parseInt(bundle?.unity) || 2019, names = year < 2018 ? before2018 : channels;
  const used = given.map((c, i) => ({ ...c, format: year < 2019 ? before2019[c.format] : c.format, name: names[i], size: c.dimension & 15 })).filter(c => c.size > 0);
  for (const c of used) strides[c.stream] = Math.max(strides[c.stream] ?? 0, Math.ceil((c.offset + formats[c.format][0] * c.size) / 4) * 4);
  const starts = [];
  let at = 0;
  for (let i = 0; i < strides.length; i++) { starts[i] = at; at = Math.ceil((at + count * (strides[i] ?? 0)) / 16) * 16; }

  const attributes = new Map();
  for (const c of used) {
    if (!c.name) continue;
    const [bytesEach, read] = formats[c.format], data = new Float32Array(count * c.size);
    for (let v = 0, to = 0; v < count; v++)
      for (let i = 0, from = starts[c.stream] + v * strides[c.stream] + c.offset; i < c.size; i++, from += bytesEach) data[to++] = c.name === 'bones' ? Math.round(read(view, from)) : read(view, from);
    attributes.set(c.name, { size: c.size, data });
  }

  const raw = mesh.m_IndexBuffer, wide = mesh.m_IndexFormat === 1, own = raw.slice().buffer, all = wide ? new Uint32Array(own) : new Uint16Array(own);
  const indices = new Uint32Array(all.length), parts = [];
  for (const part of mesh.m_SubMeshes) {
    const start = part.firstByte / (wide ? 4 : 2);
    for (let i = start; i < start + part.indexCount; i++) indices[i] = all[i] + part.baseVertex;
    // 0 is triangles. Lines and points aren't drawn
    parts.push({ start, count: part.topology === 0 ? part.indexCount : 0 });
  }
  const box = mesh.m_LocalAABB, three = v => [v.x, v.y, v.z];
  return { count, attributes, indices, parts, box: { center: three(box.m_Center), extent: three(box.m_Extent) } };
}
