// Videos of a replay, made on the viewer's own device. Every moment is drawn as the server's videos are, one after another, and the pictures and the song
// are encoded by the browser (WebCodecs) and put together in a WebM file here. Nothing leaves the device.

const FPS = 60, KEY = FPS * 2, RATE = 48000;

/** Whether this browser can make videos at all. */
export const canRender = () => typeof VideoEncoder === 'function' && typeof VideoFrame === 'function';

/**
 * Makes a video. canvas: what is drawn on, which may change. draw(t): draws the moment t on it, at once. song: an AudioBuffer, or null for none.
 * progress(share): how far it is. stopped(): true to stop, which gives null. Gives a Blob.
 */
export async function render({ canvas, draw, over = () => [], from, to, song, progress = () => {}, stopped = () => false }) {
  const big = canvas().width >= 1600, width = big ? 1920 : 1280, height = big ? 1080 : 720, frames = Math.max(1, Math.round((to - from) * FPS));
  const video = await videoCodec(width, height);
  if (!video) throw new Error('This browser can\'t encode video.');
  const out = { video: [], audio: [], opus: null, delay: 0 };
  // The song first: it is quick, and its encoder tells how long the start of it is
  const sound = song ? await audioOf(song, from, to, out).catch(error => { console.warn('The song can\'t be put in the video:', error); return false; }) : false;
  let failed = null, chunks = [], encoder = null;
  const start = hardwareAcceleration => {
    failed = null; chunks = [];
    encoder = new VideoEncoder({ output: chunk => chunks.push(copy(chunk)), error: e => { failed = e; } });
    encoder.configure({ ...video, width, height, framerate: FPS, bitrate: big ? 18e6 : 9e6, latencyMode: 'quality', hardwareAcceleration });
  };
  let own = false, undrawn = null;
  start('no-preference');
  // Each picture is copied to one of a fixed size, the same shape, with bars where the window is of another
  const page = new OffscreenCanvas(width, height), c = page.getContext('2d', { alpha: false });
  const picture = t => {
    draw(t);
    const shown = canvas(), k = Math.min(width / shown.width, height / shown.height), w = shown.width * k, h = shown.height * k;
    c.fillStyle = '#000'; c.fillRect(0, 0, width, height);
    c.drawImage(shown, (width - w) / 2, (height - h) / 2, w, h);
    // What is drawn over the picture in the page goes over it here too. rect: left, bottom, width, height as shares of the picture
    for (const { canvas: on, rect } of over()) if (rect && on.width > 1) c.drawImage(on, (width - w) / 2 + rect[0] * w, (height - h) / 2 + (1 - rect[1] - rect[3]) * h, rect[2] * w, rect[3] * h);
  };
  try {
    // Two seconds at a time. The video chip of a phone can leave pictures out to keep up, though it mustn't, and then the video isn't smooth.
    // From where it did, the browser's own encoder makes the rest: slower, with every picture
    for (let first = 0; first < frames;) {
      const end = Math.min(frames, first + KEY);
      try {
        for (let i = first; i < end; i++) {
          if (failed) throw failed;
          if (stopped()) return null;
          try { picture(from + i / FPS); } catch (error) { undrawn = error; throw error; }
          const frame = new VideoFrame(page, { timestamp: Math.round(i * 1e6 / FPS), duration: Math.round(1e6 / FPS) });
          encoder.encode(frame, { keyFrame: i === first });
          frame.close();
          // The encoder works at its own pace. Waiting for it keeps memory low, and the page answers
          while (encoder.encodeQueueSize > 3 && !failed) await new Promise(r => setTimeout(r, 4));
          if (i % 15 === 0) { progress(i / frames); await new Promise(r => setTimeout(r, 0)); }
        }
        await encoder.flush();
        if (failed) throw failed;
      } catch (error) { failed ??= error; }
      if (undrawn) throw undrawn;
      if (failed || chunks.length < end - first) {
        const why = failed ?? new Error('The encoder left pictures out.');
        if (!own && await supported({ ...video, width, height, framerate: FPS, bitrate: 9e6, hardwareAcceleration: 'prefer-software' })) {
          console.warn('The video is made without the video chip:', why);
          own = true;
          if (encoder.state !== 'closed') encoder.close();
          start('prefer-software');
          continue;
        }
        if (failed) throw failed;
      }
      out.video.push(...chunks); chunks = [];
      first = end;
    }
  } finally { if (encoder.state !== 'closed') encoder.close(); }
  progress(1);
  return webm({ width, height, codec: video.codec.startsWith('vp09') ? 'V_VP9' : 'V_VP8', duration: frames / FPS, out: sound ? out : { ...out, audio: [] } });
}

const supported = config => VideoEncoder.isConfigSupported(config).then(r => r.supported, () => false);

async function videoCodec(width, height) {
  // The levels of VP9 say how many pixels a second there are at most: 4.1 is for 1080p at 60, 4.0 for 720p
  for (const codec of [height > 720 ? 'vp09.00.41.08' : 'vp09.00.40.08', 'vp8']) if (await supported({ codec, width, height, framerate: FPS, bitrate: 9e6 })) return { codec };
  return null;
}

/** The song from `from` to `to`, at 48 kHz in stereo, encoded as Opus. False when this browser can't. */
async function audioOf(song, from, to, out) {
  if (typeof AudioEncoder !== 'function' || typeof OfflineAudioContext !== 'function') return false;
  const config = { codec: 'opus', sampleRate: RATE, numberOfChannels: 2, bitrate: 160000 };
  if (!(await AudioEncoder.isConfigSupported(config)).supported) return false;
  const length = Math.max(1, Math.round((to - from) * RATE)), mix = new OfflineAudioContext(2, length, RATE), source = mix.createBufferSource();
  source.buffer = song; source.connect(mix.destination); source.start(0, from);
  const sound = await mix.startRendering();
  let failed = null;
  const encoder = new AudioEncoder({ output: (chunk, meta) => { out.audio.push(copy(chunk)); const d = meta?.decoderConfig?.description; if (d && !out.opus) out.opus = d instanceof ArrayBuffer ? new Uint8Array(d.slice(0)) : new Uint8Array(d.buffer.slice(d.byteOffset, d.byteOffset + d.byteLength)); }, error: e => { failed = e; } });
  encoder.configure(config);
  const left = sound.getChannelData(0), right = sound.getChannelData(1), step = RATE / 10;
  for (let at = 0; at < length; at += step) {
    const n = Math.min(step, length - at), data = new Float32Array(n * 2);
    data.set(left.subarray(at, at + n), 0); data.set(right.subarray(at, at + n), n);
    const piece = new AudioData({ format: 'f32-planar', sampleRate: RATE, numberOfFrames: n, numberOfChannels: 2, timestamp: Math.round(at * 1e6 / RATE), data });
    encoder.encode(piece); piece.close();
  }
  await encoder.flush(); encoder.close();
  if (failed) throw failed;
  // Opus starts with a little silence of its own (pre-skip), which the file says, so that the song isn't late
  if (!out.opus || out.opus.length < 19) out.opus = opusHead(312);
  out.delay = new DataView(out.opus.buffer, out.opus.byteOffset).getUint16(10, true);
  return out.audio.length > 0;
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
