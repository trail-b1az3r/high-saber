// Videos in a bundle, for the screens some maps have. The browser plays them, and the song says how far they are.

/** Seconds a video may be off before it jumps. Below this nobody sees it, and every jump is a hitch. */
const OFF = .12;

export class Films {
  #films = new Map();
  constructor(gpu) { this.gpu = gpu; }

  /** things: what is there now. rate: how fast the song goes, or 0. Puts the picture of this moment on every screen. */
  show(things, rate) {
    const now = new Set();
    for (const thing of things) for (const { film } of thing.nodes) if (film) {
      now.add(film);
      if (!this.#films.has(film)) this.#films.set(film, this.#open(film));
      this.#play(this.#films.get(film), film, thing.age ?? 0, rate);
    }
    for (const [film, { video }] of this.#films) if (!now.has(film) && !video.paused) video.pause();
  }

  #open({ bytes }) {
    const video = document.createElement('video'), url = URL.createObjectURL(new Blob([bytes()]));
    Object.assign(video, { muted: true, playsInline: true, preload: 'auto', src: url });
    return { video, url, shown: -1 };
  }

  #play(state, film, age, rate) {
    const { video } = state;
    if (video.error || video.readyState < 1) return;
    const long = video.duration || film.length, at = film.loops ? age * film.speed % long : Math.min(age * film.speed, long - .02), speed = rate * film.speed, off = at - video.currentTime;
    if (!video.seeking && Math.abs(off) > (speed ? OFF * Math.max(1, speed) : .01)) video.currentTime = at;
    if (speed && at < long - .05) {
      // Small differences are caught up without a jump
      video.playbackRate = Math.max(.1, Math.min(8, speed * (1 + Math.max(-.08, Math.min(.08, off)))));
      if (video.paused) video.play().catch(() => {});
    } else if (!video.paused) video.pause();
    if (video.readyState < 2 || video.seeking || state.shown === video.currentTime) return;
    // WebGPU refuses a picture that isn't ready yet. The last one stays, and the next frame tries again
    try { this.gpu.film(film.texture, video); state.shown = video.currentTime; } catch { /* not ready */ }
  }

  free() { for (const { video, url } of this.#films.values()) { video.pause(); video.removeAttribute('src'); video.load(); URL.revokeObjectURL(url); } this.#films.clear(); }
}
