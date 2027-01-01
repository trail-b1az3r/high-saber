// Avatars that players bring: bundles of Custom Avatars for PC (.avatar) and Quest (.qavatar, a zip around one), and VRM files, which avatar mods on Quest use.

import { Body } from './body.js';
import { lightOf, inverse, place, rotate, times } from './math.js';
import { readMesh } from './mesh.js';
import { carried, joints, rig } from './rig.js';
import { readTexture, ready } from './picture.js';
import { Bundle, Kind } from './unity.js';
import { unzip } from './unpack.js';

const three = v => [v.x, v.y, v.z], four = v => [v.x, v.y, v.z, v.w], word = (bytes, from, to) => String.fromCharCode(...bytes.subarray(from, to));
export const isBundle = bytes => word(bytes, 0, 7) === 'UnityFS', isVrm = bytes => word(bytes, 0, 4) === 'glTF';

/** The bundle or VRM inside of a file, which can be a zip. */
export async function openAvatar(bytes) {
  if (isBundle(bytes) || isVrm(bytes)) return bytes;
  if (word(bytes, 0, 2) === 'PK') for (const [name, read] of unzip(bytes)) {
    if (/\.(json|png|jpe?g|txt|so)$/.test(name)) continue;
    const inside = await read();
    if (isBundle(inside) || isVrm(inside)) return inside;
  }
  throw new Error('There is no avatar in this file. It has to be an .avatar, .qavatar or .vrm file.');
}

/** nodes, bones and looks of a file, before anything is on the GPU. */
export function readAvatar(bytes) {
  const model = readModel(bytes);
  model.knuckles = Object.fromEntries(Object.entries(model.fingers).filter(([, list]) => list).map(([side, list]) => [side, [list[3], list[12] >= 0 ? list[12] : list[9]]]));
  for (const side of Object.keys(model.fingers)) model.fingers[side] = held(model, model.fingers[side]) ? null : model.fingers[side];
  if (model.bones.hips >= 0) {
    joints(model);
    /** What had no bones and got some. */
    model.rigged = rig(model);
    Object.assign(model, carried(model));
  }
  return model;
}

/** Many avatars have closed hands in their mesh while the bones inside are straight. Closing those again would open them. */
export function held({ nodes, meshes }, list) {
  let closed = 0, seen = 0;
  for (const finger of [1, 2, 3, 4]) {
    const bone = list[finger * 3 + 2], node = nodes[bone], sum = [0, 0, 0];
    if (!node) continue;
    for (const { points, skin } of meshes) {
      const joint = skin ? Array.from(skin.bones).indexOf(bone) : -1, bind = skin?.binds[joint];
      if (!bind) continue;
      for (let v = 0; v < points.length / 3; v++) for (let k = 0; k < 4; k++) {
        const much = skin.weights[v * 4 + k];
        if (skin.joints[v * 4 + k] !== joint || !(much > .5)) continue;
        for (let r = 0; r < 3; r++) sum[r] += much * (bind[r] * points[v * 3] + bind[r + 4] * points[v * 3 + 1] + bind[r + 8] * points[v * 3 + 2] + bind[r + 12]);
      }
    }
    // From its last joint, a straight finger goes on the way it came
    const tip = Math.hypot(...sum), [x, y, z, w] = node.rotation, came = rotate([-x, -y, -z, w], node.position), far = Math.hypot(...came);
    if (!(tip > 0 && far > 0)) continue;
    seen++;
    if (sum.reduce((all, v, k) => all + v * came[k], 0) / tip / far < .3) closed++;
  }
  return seen > 0 && closed * 2 > seen;
}

function readModel(bytes) {
  const made = isVrm(bytes) ? fromVrm(bytes) : fromBundle(new Bundle(bytes));
  if (!made.meshes.length) throw new Error('Nothing in this avatar can be shown.');
  return made;
}

// ---- Unity ----

// In the order Unity keeps them
const BONES = ['hips', 'leftUpperLeg', 'rightUpperLeg', 'leftLowerLeg', 'rightLowerLeg', 'leftFoot', 'rightFoot', 'spine', 'chest', 'upperChest', 'neck', 'head', 'leftShoulder', 'rightShoulder', 'leftUpperArm', 'rightUpperArm', 'leftLowerArm', 'rightLowerArm', 'leftHand', 'rightHand', 'leftToes', 'rightToes'];

export function fromBundle(bundle) {
  const root = bundle.asset('assets/_customavatar.prefab') ?? bundle.of(Kind.GameObject).find(o => /^_?customavatar$/i.test(o.m_Name));
  if (!root) throw new Error('There is no avatar in this file. It has to be made for the Custom Avatars mod.');
  const parts = object => object.m_Component.map(c => bundle.at(c.component ?? c.second ?? c[1])).filter(Boolean), nodes = [], byObject = new Map(), byTransform = new Map(), pathOf = [];
  (function add(transform, parent, path, on) {
    const object = bundle.at(transform.m_GameObject), i = nodes.length, shown = on && Boolean(object.m_IsActive);
    // The avatar stands where the player does, wherever it was when it was made
    nodes.push({ name: object.m_Name, parent, position: parent < 0 ? [0, 0, 0] : three(transform.m_LocalPosition), rotation: parent < 0 ? [0, 0, 0, 1] : four(transform.m_LocalRotation), scale: three(transform.m_LocalScale), shown, object });
    byObject.set(object.id, i);
    byTransform.set(transform.id, i);
    pathOf.push(path);
    for (const child of transform.m_Children) { const t = bundle.at(child); if (t) add(t, i, [...path, bundle.at(t.m_GameObject).m_Name], shown); }
  })(parts(root).find(c => c.kind === Kind.Transform || c.kind === Kind.RectTransform), -1, [], true);

  const tracked = {}, targets = {}, bones = {}, fingers = {}, top = name => nodes.findIndex(n => n.parent === 0 && n.name === name);
  for (const [name, object] of [['head', 'Head'], ['left', 'LeftHand'], ['right', 'RightHand'], ['body', 'Body']]) tracked[name] = top(object);
  // How the avatar's maker placed the hands and the head
  for (const script of bundle.of(Kind.MonoBehaviour)) for (const [name, ...fields] of [['head', 'HeadTarget', 'solver_spine_headTarget'], ['left', 'LeftHandTarget', 'solver_leftArm_target'], ['right', 'RightHandTarget', 'solver_rightArm_target']])
    for (const field of fields) { const i = byTransform.get(bundle.at(script[field])?.id); if (i >= 0) targets[name] ??= i; }
  for (const [name, target] of [['head', 'HeadTarget'], ['left', 'LeftHandTarget'], ['right', 'RightHandTarget']]) targets[name] ??= nodes.findIndex(n => n.name === target && n.parent === tracked[name]);

  // Which of the nodes is which part of a human
  for (const animator of bundle.of(Kind.Animator)) {
    const avatar = bundle.at(animator.m_Avatar), from = byObject.get(bundle.at(animator.m_GameObject)?.id), human = avatar?.m_Avatar?.m_Human?.data;
    if (!human || from === undefined || !(human.m_HumanBoneIndex?.[0] >= 0)) continue;
    const numbers = new Map(avatar.m_TOS.map(([number, path]) => [path, number])), here = new Map();
    nodes.forEach((n, i) => { const path = pathOf[i]; if (path.length > pathOf[from].length && pathOf[from].every((v, k) => path[k] === v)) { const number = numbers.get(path.slice(pathOf[from].length).join('/')); if (number !== undefined) here.set(number, i); } });
    const ids = human.m_Skeleton.data.m_ID, node = i => i >= 0 ? here.get(ids[i]) ?? -1 : -1, list = human.m_HumanBoneIndex.map(Number);
    // Before Unity 5.6 nobody had an upper chest
    const names = list.length < 25 ? BONES.filter(b => b !== 'upperChest') : BONES;
    names.forEach((name, i) => { bones[name] = node(list[i]); });
    for (const [side, hand] of [['left', human.m_LeftHand], ['right', human.m_RightHand]]) if (hand?.data?.m_HandBoneIndex) fingers[side] = Array.from(hand.data.m_HandBoneIndex, i => node(Number(i)));
    break;
  }

  const looks = [], known = new Map(), look = reference => {
    const material = bundle.at(reference);
    if (!known.has(material?.id)) { known.set(material?.id, looks.length); looks.push(material ? lookOf(material, bundle) : {}); }
    return known.get(material?.id);
  };
  const meshes = [];
  for (const [i, node] of nodes.entries()) {
    if (!node.shown) continue;
    const all = parts(node.object), skin = all.find(c => c.kind === Kind.SkinnedMeshRenderer), plain = all.find(c => c.kind === Kind.MeshRenderer), renderer = skin ?? plain, mesh = renderer && bundle.at(skin ? skin.m_Mesh : all.find(c => c.kind === Kind.MeshFilter)?.m_Mesh);
    if (!mesh || renderer.m_Enabled === 0 || renderer.m_Enabled === false) continue;
    try {
      const { attributes, indices, parts: pieces, count } = readMesh(mesh, bundle), get = name => attributes.get(name)?.data;
      if (skin) shaped(mesh.m_Shapes, skin.m_BlendShapeWeights, get('in_POSITION0'), get('in_NORMAL0'));
      const bending = skin?.m_Bones.length && mesh.m_BindPose?.length ? { bones: skin.m_Bones.map(b => byTransform.get(bundle.at(b)?.id) ?? i), binds: mesh.m_BindPose.map(m => Float32Array.from([0, 1, 2, 3].flatMap(c => [0, 1, 2, 3].map(r => m[`e${r}${c}`])))), ...weightsOf(mesh, attributes, count) } : null;
      const uv = attributes.get('in_TEXCOORD0');
      meshes.push({ node: i, count, points: get('in_POSITION0'), normals: get('in_NORMAL0'), spots: uv && (uv.size === 2 ? uv.data : Float32Array.from({ length: count * 2 }, (_, k) => uv.data[(k >> 1) * uv.size + (k & 1)])), indices, skin: bending?.weights ? bending : null,
        parts: pieces.map((part, k) => ({ ...part, look: look(renderer.m_Materials[Math.min(k, renderer.m_Materials.length - 1)]) })).filter(p => p.count) });
    } catch (error) { console.warn('A part of an avatar can\'t be shown:', error); }
  }
  return { nodes, bones, fingers, tracked, targets, meshes, looks, bundle };
}

/** Four bones for each corner, from any version of Unity. */
function weightsOf(mesh, attributes, count) {
  const w = attributes.get('weights'), b = attributes.get('bones'), weights = new Float32Array(count * 4), joints = new Uint16Array(count * 4);
  if (b) for (let v = 0; v < count; v++) for (let k = 0; k < Math.min(4, b.size); k++) { joints[v * 4 + k] = b.data[v * b.size + k]; weights[v * 4 + k] = w ? w.data[v * w.size + k] ?? 0 : k ? 0 : 1; }
  else if (mesh.m_Skin?.length) mesh.m_Skin.forEach((one, v) => { for (let k = 0; k < 4; k++) { joints[v * 4 + k] = one[`boneIndex[${k}]`]; weights[v * 4 + k] = one[`weight[${k}]`]; } });
  else return {};
  return { weights, joints };
}

/** The face and shapes the avatar's maker chose. */
function shaped(shapes, weights, points, normals) {
  weights?.forEach((weight, i) => {
    const channel = shapes?.channels[i];
    if (!(Math.abs(weight) > .01) || !channel) return;
    const frame = channel.frameIndex + channel.frameCount - 1, shape = shapes.shapes[frame], much = weight / (shapes.fullWeights[frame] || 100);
    for (const one of shapes.vertices.slice(shape.firstVertex, shape.firstVertex + shape.vertexCount)) three(one.vertex).forEach((v, k) => { points[one.index * 3 + k] += v * much; if (normals) normals[one.index * 3 + k] += three(one.normal)[k] * much; });
  });
}

/** What of a material can be shown without its shader, which only runs in the game. */
function lookOf(material, bundle) {
  const { m_TexEnvs: pictures, m_Floats: floats, m_Colors: colors } = material.m_SavedProperties, find = (list, ...names) => { for (const name of names) { const found = list.find(([n]) => (n.name ?? n) === name); if (found) return found[1]; } };
  const shader = bundle.at(material.m_Shader)?.m_ParsedForm, name = shader?.m_Name ?? '', pass = shader?.m_SubShaders?.[0], tag = key => (pass?.m_Tags?.tags ?? []).find(([k]) => k.toUpperCase() === key)?.[1] ?? '';
  const words = Array.isArray(material.m_ValidKeywords) ? material.m_ValidKeywords : (material.m_ShaderKeywords ?? '').split(' '), has = env => env?.m_Texture && bundle.at(env.m_Texture)?.kind === Kind.Texture2D;
  const chosen = ['_MainTex', '_Tex', '_BaseMap', '_BaseColorMap', '_BaseTex', '_Albedo', '_Diffuse', '_ColorMap'].map(n => find(pictures, n)).find(has) ?? pictures.filter(([n]) => !/bump|normal|mask|metal|occlu|rough|spec|emis|ramp|matcap|cube|noise|detail|parallax/i.test(n.name ?? n)).map(([, env]) => env).find(has);
  const color = find(colors, '_Color', '_BaseColor', '_MainColor', '_Tint'), mode = /standard/i.test(name) ? find(floats, '_Mode') ?? 0 : 0, queue = material.m_CustomRenderQueue > 0 ? material.m_CustomRenderQueue : /^transparent/i.test(tag('QUEUE')) ? 3000 : /^alphatest/i.test(tag('QUEUE')) ? 2450 : 2000;
  const clear = queue >= 2900 && queue < 4000 && !/unlit glow$|cellshading/i.test(name) || mode >= 2, cut = !clear && (/cut-?out|dither/i.test(name) || words.includes('_ALPHATEST_ON') || mode === 1 || queue >= 2450 && queue < 2900);
  const [r, g, b] = color ? lightOf([color.r, color.g, color.b]) : [1, 1, 1];
  // Unity's cutoff, a little lower so that hair keeps its ends
  return { texture: chosen && bundle.at(chosen.m_Texture), place: chosen ? [chosen.m_Scale.x, chosen.m_Scale.y, chosen.m_Offset.x, chosen.m_Offset.y] : undefined, color: [r, g, b, clear ? color?.a ?? 1 : 1], cut: cut ? Math.min(.9, Math.max(.05, find(floats, '_Cutoff') ?? .5)) : 0,
    own: /unlit/i.test(name) ? .7 : 0, clear, both: cut || clear || find(floats, '_Cull', '_CullMode') === 0 || pass?.m_Passes?.[0]?.m_State?.culling?.val === 0 };
}

// ---- VRM ----

const SIZES = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT4: 16 }, NUMBERS = { 5120: Int8Array, 5121: Uint8Array, 5122: Int16Array, 5123: Uint16Array, 5125: Uint32Array, 5126: Float32Array }, MOST = { 5120: 127, 5121: 255, 5122: 32767, 5123: 65535 };
const FINGERS = ['Thumb', 'Index', 'Middle', 'Ring', 'Little'];

export function fromVrm(bytes) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), json = JSON.parse(new TextDecoder().decode(bytes.subarray(20, 20 + view.getUint32(12, true)))), start = 20 + view.getUint32(12, true) + 8;
  const vrm = json.extensions?.VRMC_vrm ?? json.extensions?.VRM, newer = Boolean(json.extensions?.VRMC_vrm);
  if (!vrm?.humanoid) throw new Error('This isn\'t a VRM file with a body.');
  if (json.extensionsRequired?.some(e => /draco|meshopt|basisu/i.test(e))) throw new Error('This VRM file is packed in a way that isn\'t supported.');
  // These files have the other hand's kind of space. Older ones look backwards, newer ones forwards: one direction is turned around, so that all look ahead
  const flip = newer ? [-1, 1, 1] : [1, 1, -1];
  const quaternion = q => newer ? [q[0], -q[1], -q[2], q[3]] : [-q[0], -q[1], q[2], q[3]], move = v => v.map((n, i) => n * flip[i]);
  const list = i => {
    const { bufferView, byteOffset = 0, componentType, count, type, normalized, sparse } = json.accessors[i], size = SIZES[type], made = new Float32Array(count * size), Type = NUMBERS[componentType], each = Type.BYTES_PER_ELEMENT;
    if (sparse) throw new Error('A part of this VRM file is packed in a way that isn\'t supported.');
    if (bufferView === undefined) return made;
    const { byteOffset: from = 0, byteStride = size * each } = json.bufferViews[bufferView], read = { 5120: 'getInt8', 5121: 'getUint8', 5122: 'getInt16', 5123: 'getUint16', 5125: 'getUint32', 5126: 'getFloat32' }[componentType], by = normalized ? 1 / MOST[componentType] : 1;
    for (let v = 0, to = 0; v < count; v++) for (let k = 0; k < size; k++) made[to++] = view[read](start + from + byteOffset + v * byteStride + k * each, true) * by;
    return made;
  };

  const nodes = [{ name: '', parent: -1, position: [0, 0, 0], rotation: [0, 0, 0, 1], scale: [1, 1, 1] }], number = new Map();
  const add = (i, parent) => {
    const { name = '', translation = [0, 0, 0], rotation = [0, 0, 0, 1], scale = [1, 1, 1], children = [] } = json.nodes[i], at = nodes.length;
    if (number.has(i)) return;
    number.set(i, at);
    nodes.push({ name, parent, position: move(translation), rotation: quaternion(rotation), scale });
    for (const child of children) add(child, at);
  };
  for (const i of json.scenes[json.scene ?? 0].nodes) add(i, 0);

  const given = Array.isArray(vrm.humanoid.humanBones) ? Object.fromEntries(vrm.humanoid.humanBones.map(b => [b.bone, b.node])) : Object.fromEntries(Object.entries(vrm.humanoid.humanBones).map(([name, b]) => [name, b.node])), bone = name => number.get(given[name]) ?? -1;
  const bones = Object.fromEntries(BONES.map(name => [name, bone(name)]));
  const fingers = Object.fromEntries(['left', 'right'].map(side => [side, FINGERS.flatMap(f => (f === 'Thumb' && newer ? ['Metacarpal', 'Proximal', 'Distal'] : ['Proximal', 'Intermediate', 'Distal']).map(part => bone(side + f + part)))]));
  // How far the eyes are from the head's bone. A headset is a little before them
  const eye = newer ? vrm.lookAt?.offsetFromHeadBone ?? [0, .06, 0] : [0, vrm.firstPerson?.firstPersonBoneOffset?.y ?? .06, 0];

  const looks = (json.materials ?? []).map((m, i) => {
    const pbr = m.pbrMetallicRoughness ?? {}, old = vrm.materialProperties?.[i], picture = pbr.baseColorTexture ?? (old?.textureProperties?._MainTex >= 0 ? { index: old.textureProperties._MainTex } : null), change = pbr.baseColorTexture?.extensions?.KHR_texture_transform;
    const [sx, sy] = change?.scale ?? [1, 1], [ox, oy] = change?.offset ?? [0, 0], clear = m.alphaMode === 'BLEND', image = picture && json.images[json.textures[picture.index]?.source];
    const part = image?.bufferView !== undefined && json.bufferViews[image.bufferView];
    return { file: part ? new Blob([bytes.subarray(start + (part.byteOffset ?? 0), start + (part.byteOffset ?? 0) + part.byteLength)], { type: image.mimeType }) : null, image: picture && json.textures[picture.index]?.source,
      // Its pictures begin at the top
      place: [sx, sy, ox, 1 - sy - oy], color: pbr.baseColorFactor ?? [1, 1, 1, 1], cut: m.alphaMode === 'MASK' ? m.alphaCutoff ?? .5 : 0, own: .35, clear, both: Boolean(m.doubleSided) || clear };
  });
  if (!looks.length) looks.push({});

  const meshes = [], corners = new Map(), corner = i => { if (!corners.has(i)) corners.set(i, list(i)); return corners.get(i); };
  for (const [i, at] of number) {
    const node = json.nodes[i];
    if (node.mesh === undefined) continue;
    const skin = json.skins?.[node.skin], binds = skin && (skin.inverseBindMatrices === undefined ? skin.joints.map(() => Float32Array.from([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1])) : skin.joints.map((_, k) => { const m = corner(skin.inverseBindMatrices).slice(k * 16, k * 16 + 16); return m.map((v, n) => v * (flip[n >> 2] ?? 1) * (flip[n & 3] ?? 1)); }));
    // Parts of a face often share all corners. They are bent once
    const shared = new Map();
    for (const part of json.meshes[node.mesh].primitives) {
      const { POSITION, NORMAL, TEXCOORD_0, JOINTS_0, WEIGHTS_0 } = part.attributes;
      if ((part.mode ?? 4) !== 4 || POSITION === undefined) continue;
      const key = [POSITION, NORMAL, TEXCOORD_0, JOINTS_0].join(), faces = part.indices === undefined ? Uint32Array.from({ length: json.accessors[POSITION].count }, (_, k) => k) : Uint32Array.from(corner(part.indices));
      if (!shared.has(key)) {
        const points = Float32Array.from(corner(POSITION), (v, k) => v * flip[k % 3]), count = points.length / 3;
        shared.set(key, { node: at, count, points, normals: NORMAL === undefined ? null : Float32Array.from(corner(NORMAL), (v, k) => v * flip[k % 3]), spots: TEXCOORD_0 === undefined ? null : Float32Array.from(corner(TEXCOORD_0), (v, k) => k & 1 ? 1 - v : v), pieces: [], parts: [], total: 0,
          skin: skin && JOINTS_0 !== undefined ? { bones: skin.joints.map(j => number.get(j) ?? at), binds, joints: Uint16Array.from(corner(JOINTS_0)), weights: corner(WEIGHTS_0) } : null });
      }
      const mesh = shared.get(key);
      // Turning one axis round turns every triangle inside out
      for (let k = 0; k + 2 < faces.length; k += 3) [faces[k], faces[k + 1]] = [faces[k + 1], faces[k]];
      mesh.pieces.push(faces);
      mesh.parts.push({ start: mesh.total, count: faces.length, look: part.material ?? 0 });
      mesh.total += faces.length;
    }
    for (const { pieces, total, ...mesh } of shared.values()) {
      const indices = new Uint32Array(total);
      pieces.reduce((to, piece) => { indices.set(piece, to); return to + piece.length; }, 0);
      meshes.push({ ...mesh, indices });
    }
  }
  return { nodes, bones, fingers, tracked: {}, targets: {}, meshes, looks, eyes: [0, eye[1], .08] };
}

// ---- on the screen ----

export class Avatar {
  static async load(bytes, shapes) {
    await ready();
    const model = readAvatar(await openAvatar(bytes)), { gpu } = shapes, pictures = new Map();
    const used = new Set(model.meshes.flatMap(m => m.parts.map(p => p.look)));
    const materials = await Promise.all(model.looks.map(async (look, i) => {
      if (!used.has(i)) return null;
      let picture = null;
      try {
        if (look.texture) { if (!pictures.has(look.texture)) pictures.set(look.texture, readTexture(look.texture, model.bundle, gpu)); picture = pictures.get(look.texture); }
        else if (look.file) { if (!pictures.has(look.image)) pictures.set(look.image, shapes.photo(look.file)); picture = await pictures.get(look.image); }
      } catch (error) { console.warn('A picture of an avatar can\'t be shown:', error); }
      return shapes.skin({ ...look, picture });
    }));
    return new Avatar(model, materials, gpu);
  }

  constructor(model, materials, gpu) {
    this.body = new Body(model);
    this.gpu = gpu;
    this.time = null;
    this.inside = false;
    this.chest = false;
    this.model = model;
    this.meshes = model.meshes.map(mesh => {
      const { count, points, normals = null, spots, indices, skin, node, parts } = mesh, attributes = new Map([['in_POSITION0', { size: 3, data: points.slice() }], ['in_NORMAL0', { size: 3, data: normals?.slice() ?? new Float32Array(count * 3) }], ['in_TEXCOORD0', { size: 2, data: spots ?? new Float32Array(count * 2) }]]);
      return { node, points, normals, indices, attributes, skin: skin && { ...skin, now: new Float32Array(skin.bones.length * 16) }, plain: skin?.plain && { ...skin.plain, now: new Float32Array(skin.plain.bones.length * 16) }, drawn: gpu.mesh({ attributes, indices }), moved: new Map([...attributes].slice(0, 2)), parts: parts.map(p => ({ start: p.start, count: p.count, material: materials[p.look] })) };
    });
  }

  /** Whether only what the player sees of themselves is there: arms, hands, hips and legs, with what hangs on those. */
  get within() { return this.inside; }
  set within(on) { if (this.inside !== on) { this.inside = on; this.#shown(); } }

  /** In first person, also the body between the hips and the neck, with what is on it. Never the head. */
  get torso() { return this.chest; }
  set torso(on) { if (this.chest !== on) { this.chest = on; if (this.inside) this.#shown(); } }

  // What the player sees of themselves is a mesh of its own, beside the whole one: a picture can show both at once, as the player's view in a corner of one from outside
  #shown() {
    if (!this.inside) return;
    for (const mesh of this.meshes) {
      const kind = this.chest ? 'torso' : 'limbs';
      mesh[kind] ??= limbs(this.model, mesh, this.chest);
      if (!mesh.inner) mesh.inner = this.gpu.mesh({ attributes: mesh.attributes, indices: mesh[kind] });
      else if (mesh.innerKind !== kind) this.gpu.move(mesh.inner, NOTHING, mesh[kind]);
      mesh.innerKind = kind;
    }
  }

  /** Whether hair and clothes move by themselves. */
  get physics() { return this.body.moves; }
  set physics(on) { this.body.moves = on; this.time = null; if (this.body.cloth) this.body.cloth.time = null; }

  /** Whether the whole body has weight, jumps and walks for real. Worked out anew for the whole replay when it changes. */
  get advanced() { return this.body.advanced; }
  set advanced(on) { if (this.body.advanced === on) return; this.body.advanced = on; if (this.body.poseAt) this.walk(this.body.poseAt, this.end); }

  /** The larger network for hips and feet (people.js), before it walks. */
  set plus(network) { this.body.plus = network; }

  walk(poseAt, end) { this.end = end; this.body.walk(poseAt, end); this.time = null; }

  /** root: where the player's own space is in the world. */
  add(painter, time, pose, root) {
    const { body, gpu } = this;
    if (this.time !== time) {
      this.time = time;
      body.pose(time, pose);
      for (const mesh of this.meshes) if (mesh.skin) { bend(mesh, body.matrices, this.physics ? mesh.skin : mesh.plain ?? mesh.skin); gpu.move(mesh.drawn, mesh.moved); if (mesh.inner) gpu.move(mesh.inner, mesh.moved); }
    }
    const whole = times(root, place([0, 0, 0], [0, 0, 0, 1], [body.scale, body.scale, body.scale]));
    painter.tracks = [];
    for (const mesh of this.meshes) {
      const matrix = mesh.skin ? whole : times(whole, body.matrices[mesh.node]);
      const drawn = this.inside && mesh.inner ? mesh.inner : mesh.drawn;
      for (const { material, start, count } of mesh.parts) painter.put({ material, mesh: drawn, part: { start, count }, matrix, order: 0, far: matrix[14], own: NONE });
    }
  }

  free() { for (const mesh of this.meshes) { mesh.drawn.free?.(); mesh.inner?.free?.(); } }
}

const NONE = new Map();

/** Every corner follows its bones. */
const NOTHING = new Map(), LIMBS = /^(hips|(left|right)(UpperLeg|LowerLeg|Foot|Toes|UpperArm|LowerArm|Hand))$/, TORSO = /^(spine|chest|upperChest|(left|right)Shoulder)$/;
/** The triangles of a mesh on arms, hips and legs, and with torso also on the body up to the neck. The others shrink to nothing, so that every part stays where it was in the list. */
export function limbs({ nodes, bones }, { node, indices, skin, points }, torso = false) {
  const kinds = new Map(Object.entries(bones).filter(([, i]) => i >= 0).map(([name, i]) => [i, LIMBS.test(name) || torso && TORSO.test(name)]));
  // Skirts belong to the hips, and hair to the head
  const seen = nodes.map((_, i) => { for (; i >= 0; i = nodes[i].parent) if (kinds.has(i)) return kinds.get(i); return false; });
  const own = Uint8Array.from({ length: points.length / 3 }, (_, v) => {
    if (!skin) return +seen[node];
    let sum = 0, all = 0;
    for (let k = v * 4; k < v * 4 + 4; k++) { const w = skin.weights[k]; if (w > 0) { all += w; if (seen[skin.bones[skin.joints[k]]]) sum += w; } }
    return +(sum > all / 2);
  });
  const out = new Uint32Array(indices.length);
  for (let i = 0; i + 2 < indices.length; i += 3) if (own[indices[i]] && own[indices[i + 1]] && own[indices[i + 2]]) out.set(indices.subarray(i, i + 3), i);
  return out;
}

function bend({ points, normals, moved }, matrices, { bones, binds, weights, joints, now }) {
  const one = new Float32Array(16), to = moved.get('in_POSITION0').data, ways = moved.get('in_NORMAL0').data;
  bones.forEach((bone, i) => { if (binds[i]) now.set(times(matrices[bone], binds[i], one), i * 16); });
  for (let v = 0, p = 0, w = 0; p < points.length; v++, p += 3, w += 4) {
    let a = 0, b = 0, c = 0, d = 0, e = 0, f = 0, g = 0, h = 0, i = 0, x = 0, y = 0, z = 0, all = 0;
    for (let k = 0; k < 4; k++) {
      const much = weights[w + k];
      if (!(much > 0)) continue;
      const m = joints[w + k] * 16;
      a += now[m] * much; b += now[m + 1] * much; c += now[m + 2] * much; d += now[m + 4] * much; e += now[m + 5] * much; f += now[m + 6] * much;
      g += now[m + 8] * much; h += now[m + 9] * much; i += now[m + 10] * much; x += now[m + 12] * much; y += now[m + 13] * much; z += now[m + 14] * much; all += much;
    }
    if (!all) all = 1;
    const px = points[p], py = points[p + 1], pz = points[p + 2];
    to[p] = (a * px + d * py + g * pz + x) / all; to[p + 1] = (b * px + e * py + h * pz + y) / all; to[p + 2] = (c * px + f * py + i * pz + z) / all;
    if (normals) { const nx = normals[p], ny = normals[p + 1], nz = normals[p + 2]; ways[p] = a * nx + d * ny + g * nz; ways[p + 1] = b * nx + e * ny + h * nz; ways[p + 2] = c * nx + f * ny + i * nz; }
  }
}
