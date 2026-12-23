// Reads Unity asset bundles: the UnityFS container, the files in it, and every object by the type tree the bundle brings.
import { lz4, lzma } from './unpack.js';

// Names a type tree refers to by their place in Unity's own list
const COMMON = 'AABB|AnimationClip|AnimationCurve|AnimationState|Array|Base|BitField|bitset|bool|char|ColorRGBA|Component|data|deque|double|dynamic_array|FastPropertyName|first|float|Font|GameObject|Generic Mono|GradientNEW|GUID|GUIStyle|int|list|long long|map|Matrix4x4f|MdFour|MonoBehaviour|MonoScript|m_ByteSize|m_Curve|m_EditorClassIdentifier|m_EditorHideFlags|m_Enabled|m_ExtensionPtr|m_GameObject|m_Index|m_IsArray|m_IsStatic|m_MetaFlag|m_Name|m_ObjectHideFlags|m_PrefabInternal|m_PrefabParentObject|m_Script|m_StaticEditorFlags|m_Type|m_Version|Object|pair|PPtr<Component>|PPtr<GameObject>|PPtr<Material>|PPtr<MonoBehaviour>|PPtr<MonoScript>|PPtr<Object>|PPtr<Prefab>|PPtr<Sprite>|PPtr<TextAsset>|PPtr<Texture>|PPtr<Texture2D>|PPtr<Transform>|Prefab|Quaternionf|Rectf|RectInt|RectOffset|second|set|short|size|SInt16|SInt32|SInt64|SInt8|staticvector|string|TextAsset|TextMesh|Texture|Texture2D|Transform|TypelessData|UInt16|UInt32|UInt64|UInt8|unsigned int|unsigned long long|unsigned short|vector|Vector2f|Vector3f|Vector4f|m_ScriptingClassIdentifier|Gradient|Type*|int2_storage|int3_storage|BoundsInt|m_CorrespondingSourceObject|m_PrefabInstance|m_PrefabAsset|FileSize|Hash128|RenderingLayerMask|fixed_array|EntityId|LoadableObjectId|LoadableSceneId'.split('|');
const commonAt = new Map();
COMMON.reduce((at, name) => (commonAt.set(at, name), at + name.length + 1), 0);

const text = new TextDecoder();

class Bytes {
  constructor(bytes, big = false) { this.bytes = bytes; this.view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength); this.at = 0; this.little = !big; }
  u8() { return this.view.getUint8(this.at++); }
  u16() { return this.view.getUint16((this.at += 2) - 2, this.little); }
  i16() { return this.view.getInt16((this.at += 2) - 2, this.little); }
  i32() { return this.view.getInt32((this.at += 4) - 4, this.little); }
  u32() { return this.view.getUint32((this.at += 4) - 4, this.little); }
  i64() { return this.view.getBigInt64((this.at += 8) - 8, this.little); }
  take(size) { if (size < 0 || this.at + size > this.bytes.length) throw new Error('This bundle is damaged.'); return this.bytes.subarray(this.at, this.at += size); }
  word() { const end = this.bytes.indexOf(0, this.at), word = text.decode(this.bytes.subarray(this.at, end)); this.at = end + 1; return word; }
  align(to = 4) { this.at = Math.ceil(this.at / to) * to; }
}

function unpack(bytes, size, kind) {
  if (kind === 0) return bytes;
  if (kind === 1) return lzma(bytes, size);
  if (kind === 2 || kind === 3) return lz4(bytes, size);
  throw new Error('This bundle is packed in a way that isn\'t supported.');
}

/** The files inside of a bundle, by name. */
function unwrap(bytes) {
  const head = new Bytes(bytes, true);
  if (head.word() !== 'UnityFS') throw new Error('This isn\'t a Unity bundle.');
  const version = head.u32();
  head.word();
  const unity = head.word();
  head.i64();
  const packed = head.u32(), size = head.u32(), flags = head.u32();
  if (version >= 7) head.align(16);
  let infoBytes, start = head.at;
  if (flags & 0x80) infoBytes = bytes.subarray(bytes.length - packed);
  else {
    // Some 2019.4 bundles are padded here without saying so. The list of blocks begins right after
    if (version < 7 && +unity.split('.')[0] === 2019 && start % 16 && bytes.subarray(start, Math.ceil(start / 16) * 16).every(b => b === 0)) head.align(16);
    infoBytes = head.take(packed);
    start = head.at;
  }
  if (flags & 0x200) start = Math.ceil(start / 16) * 16;
  const info = new Bytes(unpack(infoBytes, size, flags & 63), true);
  info.at = 16;
  const blocks = Array.from({ length: info.i32() }, () => ({ size: info.u32(), packed: info.u32(), flags: info.u16() }));
  const nodes = Array.from({ length: info.i32() }, () => ({ at: Number(info.i64()), size: Number(info.i64()), flags: info.u32(), name: info.word() }));
  const total = blocks.reduce((sum, b) => sum + b.size, 0);
  if (total > 1536 * 1024 * 1024) throw new Error('This bundle is too large.');
  const all = new Uint8Array(total);
  let to = 0;
  for (const block of blocks) {
    all.set(unpack(bytes.subarray(start, start += block.packed), block.size, block.flags & 63), to);
    to += block.size;
  }
  return new Map(nodes.map(n => [n.name.split('/').at(-1), all.subarray(n.at, n.at + n.size)]));
}

/** The tree of a type, from the packed form Unity writes. */
function typeTree(file, version) {
  const count = file.i32(), size = file.i32(), nodes = [];
  for (let i = 0; i < count; i++) {
    file.at += 2;
    const level = file.u8();
    file.u8();
    const type = file.u32(), name = file.u32(), bytes = file.i32();
    file.at += 4;
    const align = (file.i32() & 0x4000) !== 0;
    if (version >= 19) file.at += 8;
    nodes.push({ level, type, name, size: bytes, align, children: [] });
  }
  const own = new Bytes(file.take(size)), above = [];
  const named = offset => { if (offset & 0x80000000) return commonAt.get(offset & 0x7FFFFFFF) ?? ''; own.at = offset; return own.word(); };
  for (const node of nodes) {
    node.type = named(node.type);
    node.name = named(node.name);
    above[node.level] = node;
    if (node.level > 0) above[node.level - 1].children.push(node);
  }
  return nodes[0];
}

const plain = {
  SInt8: ['getInt8', 1, Int8Array], UInt8: ['getUint8', 1, Uint8Array], char: ['getUint8', 1, Uint8Array], bool: ['getUint8', 1, Uint8Array],
  short: ['getInt16', 2, Int16Array], SInt16: ['getInt16', 2, Int16Array], UInt16: ['getUint16', 2, Uint16Array], 'unsigned short': ['getUint16', 2, Uint16Array],
  int: ['getInt32', 4, Int32Array], SInt32: ['getInt32', 4, Int32Array], UInt32: ['getUint32', 4, Uint32Array], 'unsigned int': ['getUint32', 4, Uint32Array], 'Type*': ['getUint32', 4, Uint32Array],
  float: ['getFloat32', 4, Float32Array], double: ['getFloat64', 8, Float64Array],
  'long long': ['getBigInt64', 8, BigInt64Array], SInt64: ['getBigInt64', 8, BigInt64Array], UInt64: ['getBigUint64', 8, BigUint64Array], 'unsigned long long': ['getBigUint64', 8, BigUint64Array], FileSize: ['getBigUint64', 8, BigUint64Array],
};

function list(node, file) {
  const count = file.i32(), item = node.children[1], kind = plain[item.type];
  if (count < 0 || count > file.bytes.length) throw new Error('This bundle is damaged.');
  let values;
  if (kind && !(item.align && kind[1] < 4)) {
    const bytes = file.take(count * kind[1]);
    // A view needs its bytes at a round place
    values = kind[1] === 1 ? new kind[2](bytes.buffer, bytes.byteOffset, count) : new kind[2](bytes.slice().buffer);
  } else values = Array.from({ length: count }, () => read(item, file));
  if (node.align) file.align();
  return values;
}

function read(node, file) {
  const kind = plain[node.type];
  let value;
  if (kind) {
    value = file.view[kind[0]](file.at, true);
    file.at += kind[1];
    if (node.type === 'bool') value = value !== 0;
  } else if (node.type === 'string') {
    value = text.decode(file.take(file.i32()));
    file.align();
  } else if (node.type === 'TypelessData') value = file.take(file.i32());
  else if (node.type === 'pair') value = [read(node.children[0], file), read(node.children[1], file)];
  else if (node.children.length === 1 && node.children[0].type === 'Array') value = list(node.children[0], file);
  else if (node.type === 'Array') value = list(node, file);
  else {
    value = {};
    for (const child of node.children) value[child.name] = read(child, file);
  }
  if (node.align) file.align();
  return value;
}

/** Class numbers of what the viewer uses. */
export const Kind = { GameObject: 1, Transform: 4, Camera: 20, Material: 21, MeshRenderer: 23, Texture2D: 28, Cubemap: 89, ParticleSystem: 198, ParticleSystemRenderer: 199, MeshFilter: 33, Mesh: 43, Shader: 48, AnimationClip: 74, AnimatorController: 91, RenderTexture: 84, Animator: 95, Light: 108, MonoBehaviour: 114, MonoScript: 115, LineRenderer: 120, SkinnedMeshRenderer: 137, AssetBundle: 142, ParticleSystem: 198, ParticleSystemRenderer: 199, SpriteRenderer: 212, Sprite: 213, AnimatorOverrideController: 221, RectTransform: 224, ReflectionProbe: 215, VideoPlayer: 328, VideoClip: 329 };

export class Bundle {
  constructor(bytes) {
    this.files = unwrap(bytes);
    this.objects = new Map();
    for (const [name, file] of this.files) if (!/\.res(S|ource)$/i.test(name)) this.#open(file);
    this.assets = new Map();
    for (const one of this.of(Kind.AssetBundle)) for (const [path, asset] of one.m_Container) this.assets.set(path.toLowerCase(), asset.asset.m_PathID);
  }

  #open(bytes) {
    const head = new Bytes(bytes, true);
    head.at = 8;
    const version = head.u32();
    if (version < 17 || version > 22) throw new Error('This Unity version isn\'t supported.');
    let start = head.u32();
    const big = head.u8() !== 0;
    head.at += 3;
    if (version >= 22) { head.at += 12; start = Number(head.i64()); head.at += 8; }
    if (big) throw new Error('This bundle is made for another kind of device.');
    const file = new Bytes(bytes);
    file.at = head.at;
    this.unity = file.word();
    this.target = file.i32();
    if (!file.u8()) throw new Error('This bundle doesn\'t say how to read it.');
    const types = Array.from({ length: file.i32() }, () => {
      const id = file.i32();
      file.at += 3;
      file.at += id === 114 ? 32 : 16;
      const tree = typeTree(file, version);
      if (version >= 21) { const others = file.i32(); file.at += 4 * others; }
      return { id, tree };
    });
    for (let left = file.i32(); left > 0; left--) {
      file.align();
      const id = file.i64(), at = version >= 22 ? Number(file.i64()) : file.u32(), size = file.u32(), type = types[file.i32()];
      this.objects.set(id, { kind: type.id, tree: type.tree, bytes: bytes.subarray(start + at, start + at + size) });
    }
  }

  kind(id) { return this.objects.get(id)?.kind; }

  /** An object by its number, or null. The same object every time. */
  get(id) {
    const found = this.objects.get(id);
    if (!found) return null;
    return found.value ??= Object.assign(read(found.tree, new Bytes(found.bytes)), { id, kind: found.kind });
  }

  /** What a reference inside of the bundle points to. References to other files, such as Unity's own shapes, give null. */
  at(reference) { return reference && reference.m_FileID === 0 ? this.get(reference.m_PathID) : null; }

  /** What a map calls by its path. */
  asset(path) { const id = typeof path === 'string' ? this.assets.get(path.toLowerCase()) : undefined; return id === undefined ? null : this.get(id); }

  of(kind) { return [...this.objects].filter(([, o]) => o.kind === kind).map(([id]) => this.get(id)); }

  /** Bytes a texture or mesh keeps in the file beside. */
  stream({ path, offset, size }) {
    const file = this.files.get(path.split('/').at(-1));
    if (!file) throw new Error('A part of this bundle is missing.');
    return file.subarray(Number(offset), Number(offset) + size);
  }
}
