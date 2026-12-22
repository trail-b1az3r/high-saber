// An animation clip of a bundle: numbers over time, and what each of them moves.

const table = Uint32Array.from({ length: 256 }, (_, n) => { for (let i = 0; i < 8; i++) n = n & 1 ? n >>> 1 ^ 0xEDB88320 : n >>> 1; return n >>> 0; });
/** How Unity shortens names and paths. */
export function crc(text) {
  let c = 0xFFFFFFFF;
  for (const b of new TextEncoder().encode(text)) c = table[(c ^ b) & 255] ^ c >>> 8;
  return (c ^ 0xFFFFFFFF) >>> 0;
}

const WIDTH = { 1: 3, 2: 4, 3: 3, 4: 3 };

export class Clip {
  constructor(asset) {
    const { m_StreamedClip: streamed, m_DenseClip: dense, m_ConstantClip: constant } = asset.m_MuscleClip.m_Clip.data;
    this.length = asset.m_MuscleClip.m_StopTime - asset.m_MuscleClip.m_StartTime;
    this.start = asset.m_MuscleClip.m_StartTime;
    this.loops = asset.m_MuscleClip.m_LoopTime;
    this.count = streamed.curveCount + dense.m_CurveCount + constant.data.length;
    this.streamed = streamed.curveCount;
    this.dense = dense;
    this.constant = constant.data;

    // The file has all keys by time. Sorted by curve here, any time can be looked up
    const words = Uint32Array.from(streamed.data), floats = new Float32Array(words.buffer), sizes = new Uint32Array(this.streamed + 1);
    const each = action => { for (let at = 0; at + 1 < words.length;) { const time = floats[at], keys = words[at + 1]; at += 2; for (let i = 0; i < keys; i++, at += 5) action(time, words[at], at + 1); } };
    each((_, curve) => sizes[curve + 1]++);
    for (let i = 0; i < this.streamed; i++) sizes[i + 1] += sizes[i];
    this.from = sizes;
    this.times = new Float32Array(sizes[this.streamed]);
    this.keys = new Float32Array(sizes[this.streamed] * 4);
    const next = sizes.slice();
    each((time, curve, at) => { const to = next[curve]++; this.times[to] = time; for (let k = 0; k < 4; k++) this.keys[to * 4 + k] = floats[at + k]; });
    this.near = sizes.slice(0, this.streamed);

    // What is swapped for something else has its number in this list
    this.swapped = asset.m_ClipBindingConstant.pptrCurveMapping ?? [];
    this.bindings = [];
    let at = 0;
    for (const b of asset.m_ClipBindingConstant.genericBindings) {
      // 4 is a Transform: position, rotation, scale or angles
      const size = b.typeID === 4 ? WIDTH[b.attribute] ?? 1 : 1;
      this.bindings.push({ path: b.path, kind: b.typeID, what: b.attribute, at, size, swaps: Boolean(b.isPPtrCurve) });
      at += size;
    }
  }

  value(curve, time) {
    if (curve >= this.streamed) {
      const d = this.dense, i = curve - this.streamed;
      if (i >= d.m_CurveCount) return this.constant[i - d.m_CurveCount];
      const f = Math.min(Math.max(0, (time - d.m_BeginTime) * d.m_SampleRate), d.m_FrameCount - 1), a = Math.floor(f), b = Math.min(a + 1, d.m_FrameCount - 1);
      return d.m_SampleArray[a * d.m_CurveCount + i] * (1 - f + a) + d.m_SampleArray[b * d.m_CurveCount + i] * (f - a);
    }
    const first = this.from[curve], end = this.from[curve + 1], { times } = this;
    if (first === end) return 0;
    let k = this.near[curve];
    // Mostly it is the same key as in the picture before, or the next
    if (!(times[k] <= time && (k + 1 >= end || times[k + 1] > time))) {
      let low = first, high = end;
      while (low < high) { const middle = low + high >> 1; if (times[middle] <= time) low = middle + 1; else high = middle; }
      this.near[curve] = k = Math.max(first, low - 1);
    }
    const t = times[k] < -1e30 ? 0 : time - times[k], at = k * 4;
    return ((this.keys[at] * t + this.keys[at + 1]) * t + this.keys[at + 2]) * t + this.keys[at + 3];
  }
}
