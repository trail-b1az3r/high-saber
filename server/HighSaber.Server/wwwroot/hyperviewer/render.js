// Videos of a replay, made on the viewer's own device. Every moment is drawn as the server's videos are, one after another, and the pictures and the song
// are encoded by the browser (WebCodecs) and put together in a file here: MP4, or WebM where the browser has no H.264 or AAC. Nothing leaves the device.

import { mp4 } from './mp4.js';

const FPS = 60, KEY = FPS * 2, RATE = 48000;

/** Whether this browser can make videos at all. */
export const canRender = () => typeof VideoEncoder === 'function' && typeof VideoFrame === 'function';

/**
 * Makes a video. picture(t): a promise of a canvas with the moment t on it. song: an AudioBuffer, or null for none.
 * over(): what goes over the picture. progress(share): how far it is. stopped(): true to stop, which gives null. Gives a Blob.
 */
export async function render({ picture, big = false, over = () => [], from, to, song, progress = () => {}, stopped = () => false }) {
  const width = big ? 1920 : 1280, height = big ? 1080 : 720, ways = await waysFor(width, height, song);
  if (!ways.length) throw new Error('This browser can\'t encode video.');
  let problem = null;
  for (const [i, way] of ways.entries()) {
    try { return await make(way, { picture, over, from, to, song, progress, stopped, width, height, last: i === ways.length - 1 }); } catch (error) {
      if (!(error instanceof Unfit)) throw error;
      // Another encoder then, from the start
      console.warn('The video is made in another way:', error.message);
      problem = error;
    }
  }
  throw problem;
}

/** An encoder that doesn't do what it should, while another could. */
class Unfit extends Error {}

/**
 * How it can be made here, best first. MP4 with H.264 and AAC, as phones play it with their video chip, while WebM is hard work for them. Then WebM with VP9.
 * Each also with the browser's own encoder instead of the video chip.
 */
async function waysFor(width, height, song) {
  const all = [], bitrate = height > 720 ? 20e6 : 12e6;
  // The levels say how many pixels a second there are at most: 1080p at 60 needs 4.2 of H.264 and 4.1 of VP9, 720p at 60 needs 3.2 and 4.0
  const kinds = [...(!song || await canAac() ? (height > 720 ? ['avc1.64002a', 'avc1.4d002a', 'avc1.42002a'] : ['avc1.640020', 'avc1.4d0020', 'avc1.420020']) : []), height > 720 ? 'vp09.00.41.08' : 'vp09.00.40.08', 'vp8'];
  for (const codec of kinds) for (const hardwareAcceleration of ['no-preference', 'prefer-software']) {
    const mp4 = codec.startsWith('avc1'), config = { codec, width, height, framerate: FPS, bitrate, latencyMode: 'quality', hardwareAcceleration, ...(mp4 ? { avc: { format: 'avc' } } : {}) };
    if (await VideoEncoder.isConfigSupported(config).then(r => r.supported, () => false)) all.push({ mp4, config });
  }
  return all;
}

async function make({ mp4: asMp4, config }, { picture, over, from, to, song, progress, stopped, width, height, last }) {
  const frames = Math.max(1, Math.round((to - from) * FPS)), out = { video: [], audio: [], opus: null, delay: 0 };
  // The song first: it is quick, and its encoder tells how long the start of it is
  const sound = song ? await (asMp4 ? aacOf : opusOf)(song, from, to, out).catch(error => { console.warn('The song can\'t be put in the video:', error); return false; }) : false;
  if (song && !sound && !last) throw new Unfit('no sound');
  let failed = null, description = null;
  const encoder = new VideoEncoder({ output: (chunk, meta) => { out.video.push(copy(chunk)); description ??= bytesOf(meta?.decoderConfig?.description); }, error: e => { failed = e; } });
  encoder.configure(config);
  // Each picture is copied to one of a fixed size, the same shape, with bars where the window is of another
  const page = new OffscreenCanvas(width, height), c = page.getContext('2d', { alpha: false });
  try {
    for (let i = 0; i < frames; i++) {
      if (stopped()) return null;
      const shown = await picture(from + i / FPS), k = Math.min(width / shown.width, height / shown.height), w = shown.width * k, h = shown.height * k;
      c.fillStyle = '#000'; c.fillRect(0, 0, width, height);
      c.drawImage(shown, (width - w) / 2, (height - h) / 2, w, h);
      // What is drawn over the picture in the page goes over it here too. rect: left, bottom, width, height as shares of the picture
      for (const { canvas: on, rect } of over()) if (rect && on.width > 1) c.drawImage(on, (width - w) / 2 + rect[0] * w, (height - h) / 2 + (1 - rect[1] - rect[3]) * h, rect[2] * w, rect[3] * h);
      if (failed) throw new Unfit(failed.message);
      const frame = new VideoFrame(page, { timestamp: Math.round(i * 1e6 / FPS), duration: Math.round(1e6 / FPS) });
      try { encoder.encode(frame, { keyFrame: i % KEY === 0 }); } catch (error) { throw new Unfit(error.message); } finally { frame.close(); }
      // The encoder works at its own pace. Waiting for it keeps memory low, and the page answers
      while (encoder.encodeQueueSize > 3 && !failed) await new Promise(r => setTimeout(r, 4));
      if (i % 15 === 0) { progress(i / frames); await new Promise(r => setTimeout(r, 0)); }
      // Video chips can leave pictures out to keep up, though they mustn't, and then the video isn't smooth. They are counted every two seconds
      if (i % KEY === KEY - 1 || i === frames - 1) {
        await encoder.flush().catch(error => { failed ??= error; });
        if (failed) throw new Unfit(failed.message);
        if (out.video.length <= i && !last) throw new Unfit('The encoder left pictures out.');
      }
    }
  } finally { if (encoder.state !== 'closed') encoder.close(); }
  if (asMp4 && !description) throw new Unfit('The encoder didn\'t say what it made.');
  progress(1);
  const duration = frames / FPS;
  if (asMp4) return mp4({ width, height, fps: FPS, duration, video: { chunks: out.video, description }, audio: sound ? { chunks: out.audio, description: out.aac, delay: out.delay, rate: RATE } : null });
  return webm({ width, height, codec: config.codec.startsWith('vp09') ? 'V_VP9' : 'V_VP8', duration, out: sound ? out : { ...out, audio: [] } });
}

const bytesOf = d => !d ? null : d instanceof ArrayBuffer ? new Uint8Array(d.slice(0)) : new Uint8Array(d.buffer.slice(d.byteOffset, d.byteOffset + d.byteLength));

const AAC = { codec: 'mp4a.40.2', sampleRate: RATE, numberOfChannels: 2, bitrate: 192000 }, OPUS = { codec: 'opus', sampleRate: RATE, numberOfChannels: 2, bitrate: 160000 };
const canEncode = config => typeof AudioEncoder === 'function' && typeof OfflineAudioContext === 'function' ? AudioEncoder.isConfigSupported(config).then(r => r.supported, () => false) : Promise.resolve(false);
const canAac = () => canEncode(AAC);

/** The song from `from` to `to`, at 48 kHz in stereo. */
async function mixOf(song, from, to) {
  const mix = new OfflineAudioContext(2, Math.max(1, Math.round((to - from) * RATE)), RATE), source = mix.createBufferSource();
  source.buffer = song; source.connect(mix.destination); source.start(0, from);
  const sound = await mix.startRendering();
  return [sound.getChannelData(0), sound.getChannelData(1)];
}

/** Sound encoded: its pieces, and what the encoder says about them. */
async function encoded(config, [left, right]) {
  const chunks = [];
  let failed = null, description = null;
  const encoder = new AudioEncoder({ output: (chunk, meta) => { chunks.push(copy(chunk)); description ??= bytesOf(meta?.decoderConfig?.description); }, error: e => { failed = e; } });
  encoder.configure(config);
  const length = left.length, step = RATE / 10;
  for (let at = 0; at < length; at += step) {
    const n = Math.min(step, length - at), data = new Float32Array(n * 2);
    data.set(left.subarray(at, at + n), 0); data.set(right.subarray(at, at + n), n);
    const piece = new AudioData({ format: 'f32-planar', sampleRate: RATE, numberOfFrames: n, numberOfChannels: 2, timestamp: Math.round(at * 1e6 / RATE), data });
    encoder.encode(piece); piece.close();
  }
  await encoder.flush(); encoder.close();
  if (failed) throw failed;
  return { chunks, description };
}

/** As Opus, for WebM. False when this browser can't. */
async function opusOf(song, from, to, out) {
  if (!await canEncode(OPUS)) return false;
  const { chunks, description } = await encoded(OPUS, await mixOf(song, from, to));
  out.audio = chunks;
  // Opus starts with a little silence of its own (pre-skip), which the file says, so that the song isn't late
  out.opus = description?.length >= 19 ? description : opusHead(312);
  out.delay = new DataView(out.opus.buffer, out.opus.byteOffset).getUint16(10, true);
  return chunks.length > 0;
}

/** As AAC, for MP4. */
async function aacOf(song, from, to, out) {
  const { chunks, description } = await encoded(AAC, await mixOf(song, from, to));
  out.audio = chunks;
  // Without a word from the encoder: AAC-LC, 48 kHz, stereo
  out.aac = description ?? Uint8Array.of(0x11, 0x90);
  out.delay = await aacDelay(out.aac);
  return chunks.length > 0;
}

/** How many samples of silence this AAC encoder puts before the sound, which it doesn't say: a click is encoded, decoded and looked for. */
async function aacDelay(description) {
  // What Apple's puts there
  const usual = 2112;
  try {
    const at = 12000, click = new Float32Array(24000), heard = [];
    for (let i = 0; i < 64; i++) click[at + i] = Math.sin(i / 64 * Math.PI) * .9;
    const { chunks } = await encoded(AAC, [click, click]);
    let failed = null;
    const decoder = new AudioDecoder({ output: data => { const one = new Float32Array(data.numberOfFrames); data.copyTo(one, { planeIndex: 0, format: 'f32-planar' }); heard.push(...one); data.close(); }, error: e => { failed = e; } });
    decoder.configure({ codec: AAC.codec, sampleRate: RATE, numberOfChannels: 2, description });
    chunks.forEach(({ data }, i) => decoder.decode(new EncodedAudioChunk({ type: 'key', timestamp: Math.round(i * 1024e6 / RATE), data })));
    await decoder.flush(); decoder.close();
    if (failed) throw failed;
    let loudest = 0;
    for (let i = 1; i < heard.length; i++) if (Math.abs(heard[i]) > Math.abs(heard[loudest])) loudest = i;
    const delay = loudest - at - 32;
    // None: the decoder has taken it away already, and players have to be told
    return delay > 256 && delay < 5000 ? delay : usual;
  } catch { return usual; }
}

function opusHead(skip) {
  const head = new Uint8Array(19), view = new DataView(head.buffer);
  head.set([...'OpusHead'].map(c => c.charCodeAt(0)));
  head[8] = 1; head[9] = 2; view.setUint16(10, skip, true); view.setUint32(12, RATE, true);
  return head;
}

const copy = chunk => { const data = new Uint8Array(chunk.byteLength); chunk.copyTo(data); return { time: chunk.timestamp, key: chunk.type === 'key', data }; };

// ---- WebM ----

/** An element: its id, then its length in 8 bytes, then what is in it. */
function element(id, ...parts) {
  const inside = parts.flat(Infinity), length = inside.reduce((s, p) => s + p.length, 0), head = new Uint8Array(id.length + 8);
  head.set(id); head[id.length] = 1;
  for (let i = 0, l = length; i < 7; i++, l = Math.floor(l / 256)) head[id.length + 7 - i] = l % 256;
  return [head, ...inside];
}
const ids = n => { const b = []; for (; n > 0; n = Math.floor(n / 256)) b.unshift(n % 256); return Uint8Array.from(b); };
const uint = (value, bytes = 0) => { const b = []; for (let v = value; v > 0 || b.length < Math.max(1, bytes); v = Math.floor(v / 256)) b.unshift(v % 256); return Uint8Array.from(b); };
const float = value => { const b = new Uint8Array(8); new DataView(b.buffer).setFloat64(0, value); return b; };
const text = value => new TextEncoder().encode(value);
const size = parts => parts.flat(Infinity).reduce((s, p) => s + p.length, 0);
const E = (id, ...parts) => element(ids(id), ...parts);

function webm({ width, height, codec, duration, out }) {
  const audio = out.audio.length > 0;
  const head = E(0x1A45DFA3, E(0x4286, uint(1)), E(0x42F7, uint(1)), E(0x42F2, uint(4)), E(0x42F3, uint(8)), E(0x4282, text('webm')), E(0x4287, uint(4)), E(0x4285, uint(2)));
  const info = E(0x1549A966, E(0x2AD7B1, uint(1e6)), E(0x4489, float(duration * 1000)), E(0x4D80, text('HyperViewer')), E(0x5741, text('HyperViewer')));
  const tracks = E(0x1654AE6B,
    E(0xAE, E(0xD7, uint(1)), E(0x73C5, uint(1)), E(0x83, uint(1)), E(0x86, text(codec)), E(0x23E383, uint(Math.round(1e9 / FPS))), E(0xE0, E(0xB0, uint(width)), E(0xBA, uint(height)))),
    audio ? E(0xAE, E(0xD7, uint(2)), E(0x73C5, uint(2)), E(0x83, uint(2)), E(0x86, text('A_OPUS')), E(0x63A2, out.opus), E(0x56AA, uint(Math.round(out.delay / RATE * 1e9))), E(0x56BB, uint(80e6)), E(0xE1, E(0xB5, float(RATE)), E(0x9F, uint(2)))) : []);
  // A cluster begins at every key picture, with the sound of the same time
  const clusters = [], cues = [], blocks = [...out.video.map(c => ({ ...c, track: 1 })), ...out.audio.map(c => ({ ...c, track: 2, key: true }))].sort((a, b) => a.time - b.time || a.track - b.track);
  let current = null;
  for (const b of blocks) {
    const ms = Math.round(b.time / 1000);
    if (!current || b.track === 1 && b.key || ms - current.ms > 30000) clusters.push(current = { ms, blocks: [], key: b.track === 1 && b.key });
    const block = new Uint8Array(4 + b.data.length), view = new DataView(block.buffer);
    block[0] = 0x80 | b.track; view.setInt16(1, ms - current.ms); block[3] = b.key ? 0x80 : 0; block.set(b.data, 4);
    current.blocks.push(E(0xA3, block));
  }
  // The seek head has a fixed length, so that where everything is can be worked out before
  const seek = (id, at) => E(0x4DBB, E(0x53AB, ids(id)), E(0x53AC, uint(at, 8)));
  const seekHead = at => E(0x114D9B74, seek(0x1549A966, at.info), seek(0x1654AE6B, at.tracks), seek(0x1C53BB6B, at.cues));
  const seekSize = size(seekHead({ info: 0, tracks: 0, cues: 0 })), made = [];
  let at = seekSize + size(info) + size(tracks);
  for (const cluster of clusters) {
    const one = E(0x1F43B675, E(0xE7, uint(cluster.ms)), cluster.blocks);
    if (cluster.key) cues.push(E(0xBB, E(0xB3, uint(cluster.ms)), E(0xB7, E(0xF7, uint(1)), E(0xF1, uint(at)))));
    made.push(one); at += size(one);
  }
  const cueList = E(0x1C53BB6B, cues), segment = E(0x18538067, seekHead({ info: seekSize, tracks: seekSize + size(info), cues: at }), info, tracks, made, cueList);
  return new Blob([...head, ...segment.flat(Infinity)], { type: 'video/webm' });
}

export const __test = { webm, element, uint };
