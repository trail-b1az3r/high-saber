// Gives an avatar what its cape, dress or long hair needs to move by itself, when its maker didn't: rows of bones in the cloth, and weights for its corners.

import { IDENTITY, inverse, place, times } from './math.js';

const ROWS = 14, clamp = (v, low, high) => Math.min(high, Math.max(low, v));

/** Where everything of a model stands before it moves. */
function standing({ nodes }) {
  const made = [];
  nodes.forEach((n, i) => { const own = place(n.position, n.rotation, n.scale); made[i] = n.parent >= 0 ? times(made[n.parent], own) : own; });
  return made;
}

/** The corners of a mesh on the model as it stands. */
function corners({ points, skin }, matrices) {
  const made = new Float32Array(points.length), now = skin.bones.map((b, i) => skin.binds[i] ? times(matrices[b], skin.binds[i]) : IDENTITY);
  for (let v = 0; v < points.length / 3; v++) {
    let all = 0;
    for (let k = 0; k < 4; k++) {
      const w = skin.weights[v * 4 + k], m = now[skin.joints[v * 4 + k]];
      if (!(w > 0) || !m) continue;
      all += w;
      for (let r = 0; r < 3; r++) made[v * 3 + r] += w * (m[r] * points[v * 3] + m[r + 4] * points[v * 3 + 1] + m[r + 8] * points[v * 3 + 2] + m[r + 12]);
    }
    if (all) for (let r = 0; r < 3; r++) made[v * 3 + r] /= all;
  }
  return made;
}

/** Which corners belong together: those of one piece of cloth, also where its texture has a seam. */
function pieces(at, indices, scale) {
  const count = at.length / 3, up = Uint32Array.from({ length: count }, (_, i) => i), top = i => { while (up[i] !== i) { up[i] = up[up[i]]; i = up[i]; } return i; }, same = new Map(), fine = 4000 / scale;
  for (let v = 0; v < count; v++) { const key = `${Math.round(at[v * 3] * fine)},${Math.round(at[v * 3 + 1] * fine)},${Math.round(at[v * 3 + 2] * fine)}`, first = same.get(key); if (first === undefined) same.set(key, v); else up[top(v)] = top(first); }
  for (let t = 0; t + 2 < indices.length; t += 3) { const a = top(indices[t]); up[top(indices[t + 1])] = a; up[top(indices[t + 2])] = a; }
  const found = new Map();
  for (let v = 0; v < count; v++) { const t = top(v); if (!found.has(t)) found.set(t, []); found.get(t).push(v); }
  return [...found.values()];
}

/** How much each bone carries, where the middle of that is, and how thick the body is around it. */
export function carried(model) {
  const { nodes, bones, meshes } = model, matrices = standing(model), used = new Map(), far = new Map(), spot = i => [matrices[i][12], matrices[i][13], matrices[i][14]], next = new Map();
  for (const [a, b] of [['hips', 'spine'], ['spine', 'chest'], ['chest', 'neck'], ['neck', 'head'], ...['left', 'right'].flatMap(s => [[s + 'UpperLeg', s + 'LowerLeg'], [s + 'LowerLeg', s + 'Foot'], [s + 'UpperArm', s + 'LowerArm']])]) if (bones[a] >= 0 && bones[b] >= 0) next.set(bones[a], bones[b]);
  const hold = [bones.hips, bones.leftUpperLeg, bones.rightUpperLeg], legs = hold.every(i => i >= 0) && bones.leftLowerLeg >= 0, thigh = legs ? Math.hypot(...[0, 1, 2].map(k => spot(bones.leftLowerLeg)[k] - spot(bones.leftUpperLeg)[k])) : 0, low = legs ? spot(bones.leftUpperLeg)[1] - .35 * thigh : 0, high = legs ? spot(bones.hips)[1] + .05 * thigh : 0, pelvis = [];
  for (const mesh of meshes) {
    if (!mesh.skin) { const m = matrices[mesh.node], sum = [0, 0, 0]; for (let i = 0; i < mesh.points.length; i++) sum[i % 3] += mesh.points[i] / mesh.count; put(mesh.node, [0, 1, 2].map(r => m[r] * sum[0] + m[r + 4] * sum[1] + m[r + 8] * sum[2] + m[r + 12]), mesh.count); continue; }
    const at = corners(mesh, matrices), { joints, weights, bones: list } = mesh.skin;
    // What of the body is around the hips: on them or on the tops of the legs
    if (legs) for (let v = 0; v < mesh.count; v++) {
      let own = 0;
      for (let k = 0; k < 4; k++) if (weights[v * 4 + k] > 0 && hold.includes(list[joints[v * 4 + k]])) own += weights[v * 4 + k];
      if (own > .7 && at[v * 3 + 1] >= low && at[v * 3 + 1] <= high) pelvis.push([at[v * 3], at[v * 3 + 1], at[v * 3 + 2]]);
    }
    for (let v = 0; v < mesh.count; v++) for (let k = 0; k < 4; k++) {
      const w = weights[v * 4 + k], bone = list[joints[v * 4 + k]];
      if (!(w > .2)) continue;
      const p = [at[v * 3], at[v * 3 + 1], at[v * 3 + 2]];
      put(bone, p, w);
      if (w > .6 && next.has(bone)) { const d = beside(p, spot(bone), spot(next.get(bone))); if (d !== null) { if (!far.has(bone)) far.set(bone, []); far.get(bone).push(d); } }
    }
  }
  function put(i, p, w) { const u = used.get(i) ?? { at: [0, 0, 0], much: 0 }; u.much += w; u.at = u.at.map((v, k) => v + (p[k] - v) * w / u.much); used.set(i, u); }
  // Clothes are around the body, so not the farthest corners
  return { used, around: new Map([...far].map(([i, list]) => [i, list.sort((a, b) => a - b)[Math.floor(list.length * .45)]])), pelvis: legs ? hipsOf(pelvis, spot(bones.leftUpperLeg), spot(bones.rightUpperLeg)) : null };

  /** The hips as one round bar across, from one leg to the other, as high and as far forward as most of them. */
  function hipsOf(list, left, right) {
    if (list.length < 30) return null;
    const share = (values, q) => values.sort((a, b) => a - b)[Math.floor(values.length * q)], middle = values => (share(values, .05) + share(values, .95)) / 2;
    const off = [0, middle(list.map(p => p[1])) - (left[1] + right[1]) / 2, middle(list.map(p => p[2])) - (left[2] + right[2]) / 2], a = left.map((v, k) => v + off[k]), b = right.map((v, k) => v + off[k]);
    // Most of the hips are inside of it, all but where they are widest
    return { from: a, to: b, wide: share(list.map(p => { const t = clamp(p.reduce((sum, v, k) => sum + (v - a[k]) * (b[k] - a[k]), 0) / (b.reduce((sum, v, k) => sum + (v - a[k]) ** 2, 0) || 1), 0, 1); return Math.hypot(...p.map((v, k) => v - a[k] - (b[k] - a[k]) * t)); }), .75) };
  }
}

/** How far something is from the line between two places, or null when it is before or behind it. */
function beside(p, a, b) {
  const d = b.map((v, i) => v - a[i]), l = d.reduce((s, v) => s + v * v, 0), t = l ? d.reduce((s, v, i) => s + v * (p[i] - a[i]), 0) / l : 0;
  return t < .05 || t > .95 ? null : Math.hypot(...p.map((v, i) => v - a[i] - d[i] * t));
}

/** Adds what a body needs to roll its feet and to turn its lower arms, when its maker didn't: toes, and a bone that turns with the wrist. */
export function joints(model) {
  const { nodes, bones, meshes } = model, matrices = standing(model), spot = i => [matrices[i][12], matrices[i][13], matrices[i][14]], made = [], below = i => nodes.flatMap((n, k) => n.parent === i ? [k] : []);
  if (!(bones.head >= 0)) return made;
  const tall = spot(bones.head)[1];
  /** share: how much of what a corner has from the bone the new one gets. */
  const split = (from, name, at, share) => {
    const m = inverse(matrices[from]), i = nodes.length, slots = [];
    for (const mesh of meshes) {
      const { skin } = mesh, old = skin?.weights ? Array.from(skin.bones).indexOf(from) : -1;
      if (old < 0 || !skin.binds[old]) continue;
      const places = corners(mesh, matrices), { joints: j, weights: w } = skin;
      let slot = -1;
      for (let v = 0; v < mesh.count; v++) for (let k = 0; k < 4; k++) {
        if (j[v * 4 + k] !== old || !(w[v * 4 + k] > 0)) continue;
        const much = share([places[v * 3], places[v * 3 + 1], places[v * 3 + 2]]);
        if (!(much > .02)) continue;
        // Into an empty place, or the one that counts least
        let empty = -1; for (let q = 0; q < 4; q++) if (q !== k && !(w[v * 4 + q] > .02)) empty = q;
        if (much < .98 && empty < 0) continue;
        if (slot < 0) { slot = skin.bones.length; skin.bones = [...skin.bones, i]; skin.binds = [...skin.binds, null]; slots.push([skin, slot, times(matrices[from], skin.binds[old])]); }
        if (much >= .98) { j[v * 4 + k] = slot; break; }
        const all = w[v * 4 + k]; w[v * 4 + k] = all * (1 - much); j[v * 4 + empty] = slot; w[v * 4 + empty] = all * much;
        break;
      }
    }
    if (!slots.length) return -1;
    nodes.push({ name, parent: from, position: [0, 1, 2].map(k => m[k] * at[0] + m[k + 4] * at[1] + m[k + 8] * at[2] + m[k + 12]), ...upright(matrices[from]), shown: true, added: true });
    matrices[i] = place(at, [0, 0, 0, 1], [1, 1, 1]);
    for (const [skin, slot, whole] of slots) skin.binds[slot] = times(inverse(matrices[i]), whole);
    made.push(name);
    return i;
  };
  for (const side of ['left', 'right']) {
    const foot = bones[side + 'Foot'], arm = bones[side + 'LowerArm'], hand = bones[side + 'Hand'], soft = t => { const p = clamp(t, 0, 1); return p * p * (3 - 2 * p); };
    if (foot >= 0 && !(bones[side + 'Toes'] >= 0)) {
      const own = below(foot).find(i => /toe|ball/i.test(nodes[i].name ?? '')), [x, , z] = spot(foot), line = z + .075 * tall;
      bones[side + 'Toes'] = own ?? split(foot, side + ' toes', [x, .012 * tall, line], p => soft((p[2] - line) / (.03 * tall) + .5));
    }
    if (arm >= 0 && hand >= 0 && !below(arm).some(i => /twist|roll/i.test(nodes[i].name ?? ''))) {
      const a = spot(arm), b = spot(hand), d = b.map((v, i) => v - a[i]), l = d.reduce((s, v) => s + v * v, 0);
      if (l > 0) split(arm, side + ' arm twist', a.map((v, i) => v + d[i] * .6), p => soft((d.reduce((s, v, i) => s + v * (p[i] - a[i]), 0) / l - .3) / .6));
    }
  }
  return made;
}

/** Adds bones for the cloth that has none. The meshes keep their old bending as skin.plain, for when nothing moves by itself. */
export function rig(model) {
  const { nodes, bones, meshes } = model;
  if (!['hips', 'spine', 'head', 'leftUpperLeg', 'rightUpperLeg', 'leftLowerLeg', 'rightLowerLeg', 'leftFoot', 'rightFoot'].every(b => bones[b] >= 0)) return [];
  const matrices = standing(model), spot = name => { const m = matrices[bones[name]]; return [m[12], m[13], m[14]]; }, head = spot('head'), hips = spot('hips'), tall = head[1], legs = ['left', 'right'].map(s => [spot(s + 'UpperLeg'), spot(s + 'LowerLeg'), spot(s + 'Foot')]);
  const crotch = (legs[0][0][1] + legs[1][0][1]) / 2, middle = [(legs[0][0][0] + legs[1][0][0]) / 2, 0, (legs[0][0][2] + legs[1][0][2]) / 2], apart = Math.abs(legs[0][0][0] - legs[1][0][0]) / 2, trunk = bones.upperChest >= 0 ? 'upperChest' : bones.chest >= 0 ? 'chest' : 'spine', neck = bones.neck >= 0 ? spot('neck') : head;
  const human = new Set(); for (const start of [...Object.values(bones), ...Object.values(model.fingers).flatMap(f => f ?? [])]) for (let i = start; i >= 0; i = nodes[i].parent) human.add(i);
  const found = [];
  for (const mesh of meshes) {
    const { skin } = mesh;
    if (!skin?.weights || !mesh.indices) continue;
    const at = corners(mesh, matrices), x = v => at[v * 3], y = v => at[v * 3 + 1], z = v => at[v * 3 + 2];
    // Cloth and hair with bones of their own are left to those
    const free = v => { let w = 0; for (let k = 0; k < 4; k++) if (!human.has(skin.bones[skin.joints[v * 4 + k]]) && !/twist|roll|breast|bust|toe/i.test(nodes[skin.bones[skin.joints[v * 4 + k]]]?.name ?? '')) w += skin.weights[v * 4 + k]; return w < .3; };
    const share = (v, names) => { let w = 0; for (let k = 0; k < 4; k++) if (names.has(skin.bones[skin.joints[v * 4 + k]])) w += skin.weights[v * 4 + k]; return w; };
    const upon = names => new Set(names.map(n => bones[n]).filter(i => i >= 0)), onHead = upon(['head', 'neck']), onArms = upon(['leftUpperArm', 'rightUpperArm', 'leftLowerArm', 'rightLowerArm', 'leftHand', 'rightHand']);
    for (const piece of pieces(at, mesh.indices, tall)) {
      if (piece.length < 24) continue;
      const own = piece.filter(free);
      if (own.length < piece.length * .7) continue;
      const mean = f => own.reduce((s, v) => s + f(v), 0) / own.length, headed = mean(v => share(v, onHead));
      if (mean(v => share(v, onArms)) > .4) continue;
      const plan = headed > .6 ? hair() : cape() ?? skirt();
      if (plan) found.push({ mesh, ...plan });

      function skirt() {
        // Below the legs' beginning, in front or behind between both legs. Trousers have nothing there but the inside of a leg
        const low = own.filter(v => y(v) < crotch - .012 * tall && y(v) > legs[0][2][1]);
        if (low.length < 20) return null;
        const between = low.filter(v => Math.abs(x(v) - middle[0]) < apart * .45), front = between.filter(v => z(v) - middle[2] > .035 * tall), behind = between.filter(v => z(v) - middle[2] < -.035 * tall), inside = between.length - front.length - behind.length;
        if (front.length + behind.length < 4 || inside > (front.length + behind.length) * .5) return null;
        const bottom = lowest(low);
        return crotch - bottom < .035 * tall ? null : { kind: 'skirt', on: 'hips', centre: middle, top: crotch + .01 * tall, bottom, list: own };
      }
      function cape() {
        // A wide sheet behind the back
        const line = v => { const t = clamp((y(v) - hips[1]) / Math.max(.01, neck[1] - hips[1]), 0, 1); return hips[2] + (neck[2] - hips[2]) * t; }, behind = own.filter(v => z(v) < line(v) - .045 * tall), xs = behind.map(x), high = Math.max(...own.map(y)), bottom = lowest(own);
        if (behind.length < own.length * .6 || high < hips[1] || high - bottom < .22 * tall || Math.max(...xs) - Math.min(...xs) < .1 * tall) return null;
        return { kind: 'cape', on: high > neck[1] - .16 * tall ? trunk : 'hips', centre: [middle[0], 0, middle[2] + .05 * tall], top: high - .05 * tall, bottom, list: own };
      }
      function hair() {
        const bottom = lowest(own), top = neck[1] + .015 * tall;
        return top - bottom < .07 * tall ? null : { kind: 'hair', on: 'head', centre: [head[0], 0, head[2]], top, bottom, list: own };
      }
      function lowest(list) { const all = list.map(y).sort((a, b) => a - b); return all[Math.floor(all.length * .02)]; }
    }
  }
  // Pieces of the same cloth, like a skirt and its lining, move as one
  for (const kind of new Set(found.map(f => f.kind))) {
    const same = found.filter(f => f.kind === kind), top = Math.max(...same.map(f => f.top)), bottom = Math.min(...same.map(f => f.bottom)), { on, centre } = same[0], levels = clamp(Math.round((top - bottom) / (.06 * tall)), 2, 8), deep = (top - bottom) / levels;
    const angle = (px, pz) => ((Math.atan2(px - centre[0], pz - centre[2]) / (2 * Math.PI) + 1) % 1) * ROWS, sums = Array.from({ length: ROWS }, () => Array.from({ length: levels + 1 }, () => [0, 0, 0]));
    const each = f => f.list.map(v => [v, ...[0, 1, 2].map(k => f.at[v * 3 + k])]);
    for (const f of same) f.at = corners(f.mesh, matrices);
    for (const f of same) for (const [, px, py, pz] of each(f)) { const l = Math.round((top - py) / deep); if (l < 0 || l > levels) continue; const s = sums[Math.round(angle(px, pz)) % ROWS][l]; s[0] += Math.hypot(px - centre[0], pz - centre[2]); s[1]++; }
    const rows = sums.map((row, r) => {
      const known = row.map(s => s[1] ? s[0] / s[1] : null);
      if (known.filter(v => v !== null).length < Math.max(2, levels * .4)) return null;
      const near = l => { for (let d = 0; d <= levels; d++) for (const k of [l - d, l + d]) if (known[k] != null) return known[k]; return 0; }, a = r / ROWS * 2 * Math.PI;
      return known.map((_, l) => { const far = known[l] ?? near(l); return [centre[0] + Math.sin(a) * far, top - l * deep, centre[2] + Math.cos(a) * far]; });
    });
    if (!rows.some(Boolean)) continue;
    const parent = bones[on], numbers = rows.map((row, r) => row?.slice(0, -1).map((p, l) => {
      const above = l ? null : parent, m = above === null ? null : inverse(matrices[parent]), i = nodes.length;
      // The first of a row hangs on the body, the others on the one before
      nodes.push(l ? { name: `${kind} ${r} ${l}`, parent: i - 1, position: p.map((v, k) => v - row[l - 1][k]), rotation: [0, 0, 0, 1], scale: [1, 1, 1], shown: true, added: true }
        : { name: `${kind} ${r} 0`, parent, position: [0, 1, 2].map(k => m[k] * p[0] + m[k + 4] * p[1] + m[k + 8] * p[2] + m[k + 12]), ...upright(matrices[parent]), shown: true, added: true });
      matrices[i] = place(p, [0, 0, 0, 1], [1, 1, 1]);
      return i;
    }));
    // The last one needs something to point at
    numbers.forEach((row, r) => { if (row) { const p = rows[r], i = nodes.length; nodes.push({ name: `${kind} ${r} end`, parent: row.at(-1), position: p.at(-1).map((v, k) => v - p.at(-2)[k]), rotation: [0, 0, 0, 1], scale: [1, 1, 1], shown: true, added: true }); matrices[i] = place(p.at(-1), [0, 0, 0, 1], [1, 1, 1]); } });
    const real = r => { for (let d = 0; d < ROWS; d++) for (const k of [r - d, r + d]) if (numbers[(k + ROWS) % ROWS]) return (k + ROWS) % ROWS; };
    for (const f of same) {
      const { mesh } = f, old = mesh.skin;
      if (!old.plain) mesh.skin = { ...old, plain: old, bones: [...old.bones], binds: [...old.binds], weights: old.weights.slice(), joints: old.joints.slice() };
      const { skin } = mesh, slots = new Map(), here = matrices[mesh.node], slot = i => { if (!slots.has(i)) { slots.set(i, skin.bones.length); skin.bones.push(i); skin.binds.push(null); } return slots.get(i); };
      // A corner is where its old bones had put it: that place is what the new bones start from
      const first = old.bones.map((b, i) => old.binds[i] ? times(matrices[b], old.binds[i]) : null), common = first.find(Boolean) ?? here;
      for (const [v, px, py, pz] of each(f)) {
        const d = (top - py) / deep;
        if (d <= -.5) continue;
        const a = angle(px, pz), r = Math.floor(a), side = a - r, l = clamp(d - .5, 0, levels - 1), upper = Math.floor(l), t = l - upper, hold = clamp(.5 - d, 0, 1), next = [];
        for (const [row, w] of [[real(r % ROWS), 1 - side], [real((r + 1) % ROWS), side]]) for (const [level, u] of [[upper, 1 - t], [upper + 1, t]]) if (w * u > .001) next.push([slot(numbers[row][Math.min(level, levels - 1)]), w * u * (1 - hold)]);
        if (hold > 0) next.push([slot(parent), hold]);
        const best = new Map(); for (const [j, w] of next) best.set(j, (best.get(j) ?? 0) + w);
        const four = [...best].sort((a, b) => b[1] - a[1]).slice(0, 4), all = four.reduce((s, [, w]) => s + w, 0);
        for (let k = 0; k < 4; k++) { skin.joints[v * 4 + k] = four[k]?.[0] ?? 0; skin.weights[v * 4 + k] = four[k] ? four[k][1] / all : 0; }
      }
      for (const [i, s] of slots) skin.binds[s] = times(inverse(matrices[i]), common);
    }
  }
  return [...new Set(found.map(f => f.kind))];
}

/** Turned and sized so that what is below a bone stands as in the world. */
function upright(m) {
  const size = [0, 4, 8].map(k => Math.hypot(m[k], m[k + 1], m[k + 2]) || 1), r = [0, 1, 2, 4, 5, 6, 8, 9, 10].map((k, n) => m[k] / size[Math.floor(n / 3)]), [a, b, c, d, e, f, g, h, i] = r, t = a + e + i;
  // As a quaternion, from the largest part
  const q = t > 0 ? [f - h, g - c, b - d, 1 + t] : a > e && a > i ? [1 + a - e - i, b + d, g + c, f - h] : e > i ? [b + d, 1 + e - a - i, f + h, g - c] : [g + c, f + h, 1 + i - a - e, b - d], l = Math.hypot(...q);
  return { rotation: [-q[0] / l, -q[1] / l, -q[2] / l, q[3] / l], scale: size.map(v => 1 / v) };
}
