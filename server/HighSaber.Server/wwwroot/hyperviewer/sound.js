// The song, and with it the clock of the viewer: what is heard decides what is seen.

export class Sound {
  rate = 1;
  playing = false;
  #at = 0;
  #since = 0;
  #source = null;
  #next = 0;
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
    this.length = length;
    if (!bytes) return false;
    try {
      this.song = await this.context.decodeAudioData(bytes.slice().buffer);
      this.length = Math.max(length, this.song.duration);
      return true;
    } catch { return false; }
  }

  set volume(v) { this.out.gain.value = this.#loud = v * v; }

  #click(good) {
    // A short tick, made once
    const { context } = this, name = good ? 'good' : 'bad';
    if (this[name]) return this[name];
    const size = Math.floor(context.sampleRate * (good ? .05 : .14)), made = context.createBuffer(1, size, context.sampleRate), data = made.getChannelData(0);
    let seed = 7;
    for (let i = 0; i < size; i++) { const t = i / context.sampleRate; seed = seed * 16807 % 2147483647; data[i] = good ? (Math.sin(t * 2 * Math.PI * 1900) * .5 + (seed / 1073741823 - 1) * .5) * Math.exp(-t * 110) : Math.sin(t * 2 * Math.PI * 140) * Math.exp(-t * 28); }
    return this[name] = made;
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
    const real = t => this.#since + (t - this.#at) / this.rate, soon = this.context.currentTime + .12;
    let last = -1;
    for (; this.#next < this.cuts.length && real(this.cuts[this.#next].time) < soon; this.#next++) {
      const cut = this.cuts[this.#next], when = real(cut.time);
      if (cut.time - last < .01) continue;
      last = cut.time;
      const source = this.context.createBufferSource();
      source.buffer = this.#click(cut.good);
      source.connect(this.hits);
      source.start(Math.max(when, this.context.currentTime));
      source.onended = () => { this.#clicks = this.#clicks.filter(c => c !== source); };
      this.#clicks.push(source);
    }
  }
}
