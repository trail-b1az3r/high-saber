// The song, and with it the clock of the viewer: what is heard decides what is seen.

// Ticks come this long after the cut, plus however late this song's beats are against its notes
const DELAY = .035, STEP = .005;

/** How many seconds the song's attacks come after the notes. The same song and notes always give the same answer. */
export function songLag(samples, rate, beats) {
  // How much louder the sharp part of the sound gets, every 5 ms
  const hop = rate * STEP, rise = new Float32Array(Math.floor(samples.length / hop));
  let before = 0;
  for (let i = 0; i < rise.length; i++) {
    let sum = 0;
    const from = Math.floor(i * hop), to = Math.floor((i + 1) * hop);
    for (let k = Math.max(1, from); k < to; k++) sum += (samples[k] - samples[k - 1]) ** 2;
    const loud = Math.sqrt(sum / (to - from));
    rise[i] = Math.max(0, loud - before);
    before = loud;
  }
  // From 20 ms early to 60 ms late
  const times = [...new Set(beats)], scores = [];
  for (let lag = -4; lag <= 12; lag++) scores.push(times.reduce((sum, t) => sum + (rise[Math.round(t / STEP) + lag] ?? 0), 0));
  const best = Math.max(...scores), mean = scores.reduce((a, b) => a + b, 0) / scores.length;
  // Too few notes, or no beat that stands out: no guess
  return times.length >= 16 && best > mean * 1.2 ? (scores.indexOf(best) - 4) * STEP : 0;
}

/** A blade through a block: a crack, a falling swish and a low knock. */
export function cutSamples(rate) {
  const data = new Float32Array(Math.floor(rate * .18));
  let seed = 7, low = 0, band = 0, phase = 0;
  for (let i = 0; i < data.length; i++) {
    const t = i / rate;
    seed = seed * 16807 % 2147483647;
    const noise = seed / 1073741823 - 1;
    // A band of noise that falls from 7 kHz to 2 kHz
    const f = 2 * Math.sin(Math.PI * (2000 + 5000 * Math.exp(-t * 30)) / rate);
    low += f * band;
    band += f * (noise - low - .7 * band);
    phase += 2 * Math.PI * (70 + 130 * Math.exp(-t * 40)) / rate;
    const sample = band * Math.exp(-t * 28) * .7 + noise * Math.exp(-t * 400) * .4 + Math.sin(phase) * Math.exp(-t * 35) * .5;
    // No pop at either end
    data[i] = Math.max(-1, Math.min(1, sample)) * Math.min(1, t / .001, (data.length - i) / (rate * .01));
  }
  return data;
}

export class Sound {
  rate = 1;
  playing = false;
  #at = 0;
  #since = 0;
  #source = null;
  #next = 0;
  #lag = 0;
  #samples = {};
  #clicks = [];

  /** Phones can put a page's sound to sleep for good while something else is on the screen. Then the next play starts with new sound. */
  slept = false;
  /** Told when it stops by itself. */
  onstop = () => {};
  #loud = 1;

  constructor(context, cuts) {
    this.cuts = cuts;
    this.length = 0;
    this.#wire(context);
  }

  #wire(context) {
    this.context = context;
    this.out = context.createGain();
    this.out.connect(context.destination);
    this.music = context.createGain();
    this.music.connect(this.out);
    this.hits = context.createGain();
    this.hits.gain.value = .35;
    this.hits.connect(this.out);
    this.out.gain.value = this.#loud;
  }

  /** Without a song that this browser can play, the clock still runs. */
  async load(bytes, length) {
    await this.#loadSamples();
    this.length = length;
    if (!bytes) return false;
    try {
      this.song = await this.context.decodeAudioData(bytes.slice().buffer);
      this.length = Math.max(length, this.song.duration);
      this.#lag = songLag(this.song.getChannelData(0), this.song.sampleRate, this.cuts.filter(c => c.kind !== 'bomb').map(c => c.time));
      return true;
    } catch { return false; }
  }

  set volume(v) { this.out.gain.value = this.#loud = v * v; }

  // The clips from scripts/cut-hitsounds.py. Without them, the made sound
  async #loadSamples() {
    const names = [0, 1, 2, 3].map(i => 'BadCut' + i).concat(['HitLongLeft', 'HitLongRight', 'HitShortLeft', 'HitShortRight'].flatMap(kind => [1, 2, 3, 4, 5].map(i => kind + i)));
    await Promise.all(names.map(async name => {
      try {
        const response = await fetch(new URL(`hitsounds/${name}.wav`, import.meta.url));
        if (!response.ok) return;
        const buffer = await this.context.decodeAudioData(await response.arrayBuffer()), data = buffer.getChannelData(0);
        // How far into the clip the hit is, which is what has to be on the note
        let peak = 0;
        for (let i = 1; i < data.length; i++) if (Math.abs(data[i]) > Math.abs(data[peak])) peak = i;
        this.#samples[name] = { buffer, lead: peak / buffer.sampleRate };
      } catch (error) { console.warn('Hit sound not loaded:', name, error); }
    }));
  }

  /** The clips of a kind take turns by their place in the map, so a replay always sounds the same. */
  #click(kind, index) {
    const sample = this.#samples[kind === 'bad' || kind === 'bomb' ? 'BadCut' + index % 4 : kind + (index % 5 + 1)];
    if (sample) return sample;
    if (!this.cut) {
      const { context } = this, data = cutSamples(context.sampleRate), made = context.createBuffer(1, data.length, context.sampleRate);
      made.getChannelData(0).set(data);
      this.cut = { buffer: made, lead: 0 };
    }
    return this.cut;
  }

  get time() {
    if (!this.playing) return this.#at;
    // What was handed over isn't heard at once
    const late = Math.min(.2, this.context.outputLatency || this.context.baseLatency || 0);
    return Math.min(this.length, this.#at + Math.max(0, this.context.currentTime - this.#since - late) * this.rate);
  }

  async play() {
    if (this.playing) return;
    if (this.#at >= this.length - .05) this.#at = 0;
    // Within the tap that asked for it, as phones want
    if (this.slept) { this.context.close?.().catch(() => {}); this.#wire(new this.context.constructor()); this.slept = false; }
    // On some phones this is never answered
    await Promise.race([this.context.resume(), new Promise(done => setTimeout(done, 1000))]);
    if (this.playing) return;
    this.#since = this.context.currentTime + .03;
    if (this.song && this.#at < this.song.duration) {
      this.#source = this.context.createBufferSource();
      this.#source.buffer = this.song;
      this.#source.playbackRate.value = this.rate;
      this.#source.connect(this.music);
      this.#source.start(this.#since, this.#at);
    }
    this.playing = true;
    this.#next = this.cuts.findIndex(c => c.time >= this.#at);
    if (this.#next < 0) this.#next = this.cuts.length;
  }

  pause() {
    if (!this.playing) return;
    this.#at = this.time;
    this.playing = false;
    this.#source?.stop();
    this.#source = null;
    for (const c of this.#clicks) c.stop();
    this.#clicks = [];
  }

  async seek(time) { const was = this.playing; this.pause(); this.#at = Math.max(0, Math.min(this.length, time)); if (was) await this.play(); }
  async speed(rate) { const was = this.playing; this.pause(); this.rate = rate; if (was) await this.play(); }

  /** Called with every picture: hands over the ticks that are due soon. */
  tick() {
    if (!this.playing) return;
    // A call came in, or the phone wants quiet
    if (this.context.state !== 'running') { this.pause(); this.slept = true; return this.onstop(); }
    // The song's own lag stretches with its speed, the fixed delay doesn't
    const real = t => this.#since + (t + this.#lag - this.#at) / this.rate + DELAY, soon = this.context.currentTime + .6;
    const last = {};
    for (; this.#next < this.cuts.length && real(this.cuts[this.#next].time) < soon; this.#next++) {
      const cut = this.cuts[this.#next];
      // One of each sound for notes that are cut together
      if (cut.time - last[cut.kind] < .01) continue;
      last[cut.kind] = cut.time;
      const source = this.context.createBufferSource();
      const { buffer, lead } = this.#click(cut.kind, this.#next), when = real(cut.time) - lead, late = Math.max(0, this.context.currentTime - when);
      source.buffer = buffer;
      source.connect(this.hits);
      // Just after a jump the start may be past: then from further in, so the hit stays on time
      source.start(Math.max(when, this.context.currentTime), late);
      source.onended = () => { this.#clicks = this.#clicks.filter(c => c !== source); };
      this.#clicks.push(source);
    }
  }
}
