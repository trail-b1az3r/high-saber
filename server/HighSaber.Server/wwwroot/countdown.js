// The time left until the mod is out, on every page. The server says when it begins to show and when it ends.
import { h, api } from './ui.js';

const two = n => String(n).padStart(2, '0');
/** Whole seconds as hours, minutes and seconds. */
export const clockOf = left => `${two(Math.floor(left / 3600))}:${two(Math.floor(left / 60) % 60)}:${two(left % 60)}`;

export async function countdown(place) {
  const { begins, left } = await api('/release').catch(() => ({ left: null }));
  if (left === null) return;
  // Counted from when the answer came, so a clock that is wrong or a page that slept doesn't matter
  const since = performance.now(), end = since + left * 1000, first = since + begins * 1000, time = h('strong', { role: 'timer' });
  let shown = false;
  const tick = () => {
    const now = performance.now(), rest = Math.ceil((end - now) / 1000);
    if (rest <= 0) {
      place.hidden = false;
      place.replaceChildren(h('span', {}, 'HighSaber is out'), h('a.button', { href: '#/get' }, 'Get the mod'));
      return;
    }
    if (now >= first) {
      if (!shown) { shown = true; place.replaceChildren(h('span', {}, 'HighSaber comes out in'), time); place.hidden = false; }
      time.textContent = clockOf(rest);
    }
    setTimeout(tick, 1000 - (now - since + 1000 - (left * 1000) % 1000) % 1000 + 5);
  };
  tick();
}
