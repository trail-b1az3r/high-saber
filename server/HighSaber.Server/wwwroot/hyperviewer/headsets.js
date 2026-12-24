// The headset a player wears, seen from outside. Where the models come from: headsets/SOURCE.txt

/** By the name of the file: what it is called, and what drivers and recorders call it, from the most to the least particular. */
export const HEADSETS = [
  ['quest1', 'Quest 1', null], ['quest2', 'Quest 2', /quest2|hollywood|miramar/], ['quest3s', 'Quest 3S', /quest3s|panther/], ['quest3', 'Quest 3', /quest3|eureka/], ['questpro', 'Quest Pro', /questpro|seacliff/],
  ['cv1', 'Oculus Rift CV1', /rift/], ['vivepro2', 'HTC Vive Pro 2', /vivepro2/], ['vivepro', 'HTC Vive Pro', /vivepro/], ['vive', 'HTC Vive', /vive/],
  ['beyond2', 'Bigscreen Beyond 2', /beyond/], ['index', 'Valve Index', /index/], ['steamframe', 'Steam Frame', /steamframe|deckard/],
];

/** The model for a headset by any of its names. One there is no model of, or that nobody knows, is shown as the most common one. */
export function headsetOf(...names) {
  for (const name of names) {
    const plain = (name ?? '').toLowerCase().replace(/[^a-z0-9]/g, '');
    if (!plain) continue;
    const found = HEADSETS.find(([, , is]) => is?.test(plain));
    if (found) return found[0];
    if (/^(oculus|meta)?quest1?$|monterey/.test(plain)) return 'quest1';
  }
  return 'quest3';
}

const RANGE = .4, linear = Array.from({ length: 256 }, (_, i) => { const v = i / 255; return v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4; });

/** Corners, normals, colours with how rough they are, how much of a metal, and triangles. */
export function readHeadset(buffer) {
  const view = new DataView(buffer), count = view.getUint32(0, true), sides = view.getUint32(4, true), list = size => ({ size, data: new Float32Array(count * size) });
  const places = list(3), normals = list(3), colors = list(4), metals = list(2), indices = new Uint32Array(sides);
  for (let i = 0; i < count; i++) {
    const at = 8 + i * 14;
    for (let k = 0; k < 3; k++) {
      places.data[i * 3 + k] = view.getInt16(at + k * 2, true) / 32767 * RANGE;
      normals.data[i * 3 + k] = view.getInt8(at + 6 + k) / 127;
      colors.data[i * 4 + k] = linear[view.getUint8(at + 9 + k)];
    }
    colors.data[i * 4 + 3] = view.getUint8(at + 12) / 255;
    metals.data[i * 2] = view.getUint8(at + 13) / 255;
  }
  for (let i = 0; i < sides; i++) indices[i] = view.getUint16(8 + count * 14 + i * 2, true);
  return { attributes: new Map([['in_POSITION0', places], ['in_NORMAL0', normals], ['in_COLOR0', colors], ['in_TEXCOORD0', metals]]), indices };
}

export async function loadHeadset(name) {
  const response = await fetch(`headsets/${name}.bin`);
  if (!response.ok) throw new Error('This headset can\'t be loaded.');
  return readHeadset(await response.arrayBuffer());
}
