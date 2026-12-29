// Matrices are 16 numbers, column by column. Space is Unity's: x right, y up, z forward.

export const IDENTITY = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);

export function place([x, y, z], [qx, qy, qz, qw], [sx, sy, sz], to = new Float32Array(16)) {
  const xx = 2 * qx * qx, yy = 2 * qy * qy, zz = 2 * qz * qz, xy = 2 * qx * qy, xz = 2 * qx * qz, yz = 2 * qy * qz, wx = 2 * qw * qx, wy = 2 * qw * qy, wz = 2 * qw * qz;
  to[0] = (1 - yy - zz) * sx; to[1] = (xy + wz) * sx; to[2] = (xz - wy) * sx; to[3] = 0;
  to[4] = (xy - wz) * sy; to[5] = (1 - xx - zz) * sy; to[6] = (yz + wx) * sy; to[7] = 0;
  to[8] = (xz + wy) * sz; to[9] = (yz - wx) * sz; to[10] = (1 - xx - yy) * sz; to[11] = 0;
  to[12] = x; to[13] = y; to[14] = z; to[15] = 1;
  return to;
}

export function times(a, b, to = new Float32Array(16)) {
  for (let c = 0; c < 16; c += 4) {
    const x = b[c], y = b[c + 1], z = b[c + 2], w = b[c + 3];
    for (let r = 0; r < 4; r++) to[c + r] = a[r] * x + a[r + 4] * y + a[r + 8] * z + a[r + 12] * w;
  }
  return to;
}

export const point = (m, [x, y, z]) => [m[0] * x + m[4] * y + m[8] * z + m[12], m[1] * x + m[5] * y + m[9] * z + m[13], m[2] * x + m[6] * y + m[10] * z + m[14]];

/** Of the turning and scaling part. Below zero, the object is a mirror image. */
export const volume = m => m[0] * (m[5] * m[10] - m[6] * m[9]) - m[4] * (m[1] * m[10] - m[2] * m[9]) + m[8] * (m[1] * m[6] - m[2] * m[5]);

export function inverse(m, to = new Float32Array(16)) {
  const d = 1 / (volume(m) || Infinity), [a, b, c, , e, f, g, , i, j, k] = m;
  to[0] = (f * k - g * j) * d; to[1] = (c * j - b * k) * d; to[2] = (b * g - c * f) * d;
  to[4] = (g * i - e * k) * d; to[5] = (a * k - c * i) * d; to[6] = (c * e - a * g) * d;
  to[8] = (e * j - f * i) * d; to[9] = (b * i - a * j) * d; to[10] = (a * f - b * e) * d;
  const x = m[12], y = m[13], z = m[14];
  to[12] = -(to[0] * x + to[4] * y + to[8] * z); to[13] = -(to[1] * x + to[5] * y + to[9] * z); to[14] = -(to[2] * x + to[6] * y + to[10] * z);
  to[3] = to[7] = to[11] = 0; to[15] = 1;
  return to;
}

/** From the world to what a camera sees, looking along -z as OpenGL has it. */
export function viewFrom(position, rotation) {
  const seen = inverse(place(position, rotation, [1, 1, 1]));
  for (const i of [2, 6, 10, 14]) seen[i] = -seen[i];
  return seen;
}

export function lens(angle, aspect, near, far) {
  const f = 1 / Math.tan(angle * Math.PI / 360), to = new Float32Array(16);
  to[0] = f / aspect; to[5] = f; to[10] = -(far + near) / (far - near); to[11] = -1; to[14] = -2 * far * near / (far - near);
  return to;
}

/** A camera's picture in a floor at a height, turned left to right so that what faces the camera still does. Nothing below the floor is in it. */
export function mirrored({ position: [x, y, z], view, projection }, height) {
  const up = Float32Array.from([1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1, 0, 0, 2 * height, 0, 1]), seen = times(view, up), p = Float32Array.from(projection);
  p[0] = -p[0];
  // The floor becomes the near side of what is seen (Lengyel's oblique near plane)
  const back = inverse(seen), [a, b, c, d] = [0, 4, 8, 12].map(i => back[i + 1]), plane = [a, b, c, d - height], sign = v => v < 0 ? -1 : 1;
  const q = [(sign(plane[0] / p[0]) + p[8]) / p[0], (sign(plane[1] / p[5]) + p[9]) / p[5], -1, (1 + p[10]) / p[14]], scale = 2 / plane.reduce((sum, v, i) => sum + v * q[i], 0);
  p[2] = plane[0] * scale; p[6] = plane[1] * scale; p[10] = plane[2] * scale + 1; p[14] = plane[3] * scale;
  return { position: [x, 2 * height - y, z], view: seen, projection: p };
}

export const spin = ([ax, ay, az, aw], [bx, by, bz, bw]) => [aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx, aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz];
export function rotate([x, y, z, w], [a, b, c]) {
  const tx = 2 * (y * c - z * b), ty = 2 * (z * a - x * c), tz = 2 * (x * b - y * a);
  return [a + w * tx + y * tz - z * ty, b + w * ty + z * tx - x * tz, c + w * tz + x * ty - y * tx];
}

/** The rotation whose z looks along a direction. */
export function facing([x, y, z], up = [0, 1, 0]) {
  const l = Math.hypot(x, y, z) || 1, f = [x / l, y / l, z / l];
  let r = [up[1] * f[2] - up[2] * f[1], up[2] * f[0] - up[0] * f[2], up[0] * f[1] - up[1] * f[0]];
  const n = Math.hypot(...r);
  if (n < 1e-6) return [0, 0, 0, 1];
  r = r.map(v => v / n);
  const u = [f[1] * r[2] - f[2] * r[1], f[2] * r[0] - f[0] * r[2], f[0] * r[1] - f[1] * r[0]], trace = r[0] + u[1] + f[2];
  if (trace > 0) { const s = Math.sqrt(trace + 1) * 2; return [(u[2] - f[1]) / s, (f[0] - r[2]) / s, (r[1] - u[0]) / s, s / 4]; }
  if (r[0] > u[1] && r[0] > f[2]) { const s = Math.sqrt(1 + r[0] - u[1] - f[2]) * 2; return [s / 4, (u[0] + r[1]) / s, (f[0] + r[2]) / s, (u[2] - f[1]) / s]; }
  if (u[1] > f[2]) { const s = Math.sqrt(1 + u[1] - r[0] - f[2]) * 2; return [(u[0] + r[1]) / s, s / 4, (f[1] + u[2]) / s, (f[0] - r[2]) / s]; }
  const s = Math.sqrt(1 + f[2] - r[0] - u[1]) * 2;
  return [(f[0] + r[2]) / s, (f[1] + u[2]) / s, s / 4, (r[1] - u[0]) / s];
}

/** The same picture size however far something is. high: from the middle to the top. */
export const evenly = (high, wide, near, far) => new Float32Array([1 / (high * wide), 0, 0, 0, 0, 1 / high, 0, 0, 0, 0, -2 / (far - near), 0, 0, 0, -(far + near) / (far - near), 1]);

/** Colours in files are as a screen shows them. Drawing needs them as light. */
export const toLight = v => v <= .04045 ? v / 12.92 : v < 1 ? ((v + .055) / 1.055) ** 2.4 : v ** 2.2;
export const lightOf = ([r, g, b, a = 1]) => [toLight(r), toLight(g), toLight(b), a];
