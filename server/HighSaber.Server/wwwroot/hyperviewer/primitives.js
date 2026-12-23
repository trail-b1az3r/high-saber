// The shapes that come with Unity. Bundles only name them, by numbers that are the same everywhere.

/** A grid of points over u and v, each made by at(u, v) → [place, normal]. */
function grid(across, up, at, uv = (u, v) => [u, v]) {
  const points = [], faces = [];
  for (let j = 0; j <= up; j++) for (let i = 0; i <= across; i++) points.push([...at(i / across, j / up), uv(i / across, j / up)]);
  for (let j = 0; j < up; j++) for (let i = 0; i < across; i++) { const a = j * (across + 1) + i, b = a + across + 1; faces.push([a, b, a + 1], [b, b + 1, a + 1]); }
  return { points, faces };
}

function build(pieces, extent) {
  const points = [], indices = [];
  for (const { points: more, faces } of pieces) {
    const base = points.length;
    points.push(...more);
    for (const face of faces) {
      const [a, b, c] = face.map(i => more[i][0]), n = more[face[0]][1], x = b.map((v, i) => v - a[i]), y = c.map((v, i) => v - a[i]);
      const cross = [x[1] * y[2] - x[2] * y[1], x[2] * y[0] - x[0] * y[2], x[0] * y[1] - x[1] * y[0]], size = Math.hypot(...cross);
      if (size < 1e-9) continue;
      // Every one with its front to the outside
      const [i, j, k] = face.map(v => v + base), out = more[face[0]][1].reduce((sum, v, q) => sum + v * cross[q], 0) + more[face[1]][1].reduce((sum, v, q) => sum + v * cross[q], 0);
      indices.push(...n && out < 0 ? [i, k, j] : [i, j, k]);
    }
  }
  const list = (k, size) => ({ size, data: Float32Array.from(points.flatMap(p => p[k])) });
  return { count: points.length, attributes: new Map([['in_POSITION0', list(0, 3)], ['in_NORMAL0', list(1, 3)], ['in_TANGENT0', { size: 4, data: Float32Array.from(points.flatMap(([, [x, , z]]) => { const far = Math.hypot(x, z); return far < 1e-4 ? [1, 0, 0, -1] : [-z / far, 0, x / far, -1]; })) }], ['in_TEXCOORD0', list(2, 2)]]),
    indices: Uint32Array.from(indices), parts: [{ start: 0, count: indices.length }], box: { center: [0, 0, 0], extent } };
}

const turn = 2 * Math.PI, side = u => [Math.sin(u * turn), -Math.cos(u * turn)];
const disc = y => grid(24, 1, (u, v) => { const [x, z] = side(u); return [[x * v / 2, y, z * v / 2], [0, Math.sign(y), 0]]; }, (u, v) => { const [x, z] = side(u); return [.5 + x * v / 2, .5 + z * v / 2]; });
/** A ball that can be pulled apart in the middle. */
const ball = apart => grid(32, 24, (u, v) => { const [x, z] = side(u), up = (v - .5) * Math.PI, n = [x * Math.cos(up), Math.sin(up), z * Math.cos(up)]; return [[n[0] / 2, n[1] / 2 + (v < .5 ? -apart : v > .5 ? apart : 0), n[2] / 2], n]; });

const made = {
  10202: () => build([[0, 0, -1], [1, 0, 0], [0, 0, 1], [-1, 0, 0], [0, 1, 0], [0, -1, 0]].map(n => {
    // What is right and what is up for somebody who looks at this side
    const right = n[1] ? [1, 0, 0] : [-n[2], 0, n[0]], up = n[1] ? [0, 0, n[1]] : [0, 1, 0];
    return grid(1, 1, (u, v) => [n.map((d, i) => d / 2 + right[i] * (u - .5) + up[i] * (v - .5)), n]);
  }), [.5, .5, .5]),
  10206: () => build([grid(24, 1, (u, v) => { const [x, z] = side(u); return [[x / 2, v * 2 - 1, z / 2], [x, 0, z]]; }), disc(1), disc(-1)], [.5, 1, .5]),
  10207: () => build([ball(0)], [.5, .5, .5]),
  10208: () => build([ball(.5)], [.5, 1, .5]),
  10209: () => build([grid(10, 10, (u, v) => [[5 - u * 10, 0, 5 - v * 10], [0, 1, 0]])], [5, 0, 5]),
  10210: () => build([grid(1, 1, (u, v) => [[u - .5, v - .5, 0], [0, 0, -1]])], [.5, .5, 0]),
};

/** Chroma's own one: a triangle that looks both ways. */
const triangle = () => build([1, -1].map(z => ({ points: [[[-.5, -.5, 0], [0, 0, z], [0, 0]], [[.5, -.5, 0], [0, 0, z], [1, 0]], [[0, .5, 0], [0, 0, z], [.5, 1]]], faces: [[0, 1, 2]] })), [.5, .5, 0]);
const named = { Cube: 10202, Cylinder: 10206, Sphere: 10207, Capsule: 10208, Plane: 10209, Quad: 10210 };

/** A shape by the name maps give it, or null. */
export const shapeOf = name => name === 'Triangle' ? triangle() : made[named[name]]?.() ?? null;

/** The shape a reference into Unity's own files means, as readMesh gives it, or null. */
export const primitive = reference => reference && reference.m_FileID !== 0 ? made[String(reference.m_PathID)]?.() ?? null : null;
