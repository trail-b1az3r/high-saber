// The skill star month by month: a slider to go through them, and a GIF of all of it.
import { h, whole, pp } from './ui.js';
import { kinds, skillStar, levelText } from './progress.js';

const PerPrestige = 50, MostPrestige = 10;
const monthName = (month, options = { month: 'long', year: 'numeric' }) => new Intl.DateTimeFormat('en', { ...options, timeZone: 'UTC' }).format(new Date(month + '-01T00:00:00Z'));
const mix = (a, b, t) => a + (b - a) * t;
const ease = t => 1 - (1 - t) ** 3;
const placeOf = l => l.prestige * PerPrestige + l.level - 1 + l.into / l.needed;

/** What the star shows on the way from one month to another. */
export function between(a, b, t) {
  if (t >= 1) return b;
  const at = mix(placeOf(a.level), placeOf(b.level), t), prestige = Math.min(MostPrestige, Math.floor(at / PerPrestige)), level = Math.floor(at - prestige * PerPrestige);
  return { month: t < .5 ? a.month : b.month, pp: mix(a.pp, b.pp, t), level: { prestige, level: level + 1, into: at - prestige * PerPrestige - level, needed: 1 },
    skills: Object.fromEntries(kinds.map(([key]) => [key, { pp: mix(a.skills[key].pp, b.skills[key].pp, t), share: mix(a.skills[key].share, b.skills[key].share, t) }])) };
}

/** Which months a GIF shows, and in how many steps it goes from one to the next: a long history gets fewer, or it would take minutes and many megabytes. */
export const stepsOf = months => Math.max(2, Math.min(8, Math.round(200 / Math.max(1, months - 1))));

/** Draws a chart that is on the page on a canvas, with the colours and letters it has there. */
function paint(context, svg) {
  for (const shape of svg.querySelectorAll('circle, polygon, rect, text')) {
    const style = getComputedStyle(shape), number = name => +shape.getAttribute(name), turn = shape.transform.baseVal.consolidate()?.matrix;
    context.save();
    if (turn) context.transform(turn.a, turn.b, turn.c, turn.d, turn.e, turn.f);
    context.fillStyle = style.fill; context.strokeStyle = style.stroke;
    if (shape.tagName === 'text') {
      context.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
      if ('fontStretch' in context) context.fontStretch = 'semi-condensed';
      context.textAlign = { middle: 'center', end: 'right' }[style.textAnchor] ?? 'left';
      context.fillText(shape.textContent, number('x'), number('y'));
    } else {
      const path = new Path2D();
      if (shape.tagName === 'circle') path.arc(number('cx'), number('cy'), number('r'), 0, 2 * Math.PI);
      else if (shape.tagName === 'rect') path.roundRect(number('x'), number('y'), number('width'), number('height'), number('rx'));
      else { [...shape.points].forEach((p, i) => i ? path.lineTo(p.x, p.y) : path.moveTo(p.x, p.y)); path.closePath(); }
      if (style.fill !== 'none') context.fill(path);
      if (style.stroke !== 'none') {
        context.lineWidth = parseFloat(style.strokeWidth); context.lineCap = style.strokeLinecap; context.lineJoin = style.strokeLinejoin;
        context.setLineDash(style.strokeDasharray === 'none' ? [] : style.strokeDasharray.split(/[ ,]+/).map(parseFloat));
        context.stroke(path);
      }
    }
    context.restore();
  }
}

/** Every month after the other, with the name on top. Progress goes from 0 to 1. */
async function makeGif(name, months, holder, progress) {
  const { GIFEncoder, quantize, applyPalette } = await import('./vendor/gifenc.js');
  await document.fonts.ready;
  const W = 460, H = 460, canvas = h('canvas', { width: W, height: H }), context = canvas.getContext('2d', { willReadFrequently: true }), gif = GIFEncoder();
  const root = getComputedStyle(document.documentElement), color = key => root.getPropertyValue(key).trim(), steps = stepsOf(months.length);
  const frame = (state, delay) => {
    holder.replaceChildren(skillStar(state.skills, state.level));
    context.fillStyle = color('--ground'); context.fillRect(0, 0, W, H);
    context.textAlign = 'left'; context.fillStyle = color('--text'); context.font = '700 22px Saira, sans-serif'; context.fillText(name, 20, 36, 250);
    context.textAlign = 'right'; context.fillStyle = color('--dim'); context.font = '600 18px Saira, sans-serif'; context.fillText(monthName(state.month), W - 20, 35);
    context.save(); context.translate(20, 62); paint(context, holder.firstChild); context.restore();
    const { data } = context.getImageData(0, 0, W, H), palette = quantize(data, 128);
    gif.writeFrame(applyPalette(data, palette), W, H, { palette, delay });
  };
  frame(months[0], 700);
  for (let i = 1; i < months.length; i++) {
    for (let step = 1; step <= steps; step++) frame(between(months[i - 1], months[i], ease(step / steps)), step < steps ? 50 : i === months.length - 1 ? 2400 : months.length > 24 ? 160 : 500);
    progress(i / (months.length - 1));
    // Lets the page show it
    await new Promise(done => setTimeout(done));
  }
  gif.finish();
  return new Blob([gif.bytes()], { type: 'image/gif' });
}

/** What changed in a month, in words. */
export function changeText(now, before) {
  const news = [now.fresh > 0 && `${whole(now.fresh)} new best score${now.fresh === 1 ? '' : 's'}`, now.improved > 0 && `${whole(now.improved)} improved`].filter(Boolean).join(', ') || 'No new best scores';
  if (!before) return news + '.';
  const more = now.pp - before.pp, moved = kinds.map(([key, name]) => [name, Math.round((now.skills[key].share - before.skills[key].share) * 100)]).filter(([, v]) => v !== 0).sort((a, b) => Math.abs(b[1]) - Math.abs(a[1])).slice(0, 2);
  return `${news}, ${more < 0 ? '−' : '+'}${pp(Math.abs(more))}.` + (moved.length && before.pp > 0 ? ' ' + moved.map(([name, v]) => `${name} ${v > 0 ? '+' : '−'}${Math.abs(v)}%`).join(', ') + '.' : '');
}

/** The skills panel of a profile. The last month is today. */
export function skillsPanel(who, months) {
  const all = months.length ? [...months.slice(0, -1), { ...months.at(-1), skills: who.skills, level: who.level, pp: who.pp }] : [], last = all.length - 1;
  const star = h('div.star', {}, skillStar(who.skills, who.level)), xp = h('div', {}, levelText(who.level));
  if (last < 1) return [star, xp];
  const still = matchMedia('(prefers-reduced-motion: reduce)'), title = h('strong'), text = h('span.dim'), most = Math.max(1, ...all.map(m => m.fresh + m.improved)), place = i => `calc(9px + (100% - 18px) * ${i / last})`;
  let shown = all[last], frame = 0, playing = 0;
  const bars = all.map((m, i) => h('i', { style: { left: place(i), height: m.fresh + m.improved > 0 ? 3 + 25 * Math.sqrt((m.fresh + m.improved) / most) + 'px' : 0 } }));
  const label = i => i === last ? 'Today' : monthName(all[i].month);
  const slider = h('input.months', { type: 'range', min: 0, max: last, step: 1, value: last, 'aria-label': 'Month', oninput: () => { stop(); to(+slider.value); } });
  function to(i) {
    const from = shown, start = performance.now();
    slider.value = i; slider.setAttribute('aria-valuetext', label(i));
    title.textContent = label(i); text.textContent = changeText(all[i], all[i - 1]); xp.replaceChildren(levelText(all[i].level));
    bars.forEach((b, n) => b.classList.toggle('on', n === i));
    cancelAnimationFrame(frame);
    const draw = now => {
      const t = still.matches ? 1 : Math.max(0, Math.min(1, (now - start) / 400));
      shown = between(from, all[i], ease(t));
      star.replaceChildren(skillStar(shown.skills, shown.level));
      if (t < 1) frame = requestAnimationFrame(draw);
    };
    draw(still.matches ? start + 400 : start);
  }
  const play = h('button', { type: 'button', onclick: () => { if (playing) return stop(); if (+slider.value === last) to(0); play.textContent = 'Pause'; playing = setInterval(() => star.isConnected && +slider.value < last ? to(+slider.value + 1) : stop(), 650); } }, 'Play');
  function stop() { clearInterval(playing); playing = 0; play.textContent = 'Play'; }
  const hidden = h('div.offstage', { 'aria-hidden': 'true' }), note = h('span.dim', { role: 'status' });
  const save = h('button', { type: 'button', onclick: async () => {
    save.disabled = true; stop();
    try {
      note.textContent = 'Making the GIF…';
      const blob = await makeGif(who.name, all, hidden, done => { note.textContent = `Making the GIF, ${Math.round(done * 100)}%`; }), url = URL.createObjectURL(blob);
      h('a', { href: url, download: `${who.name.replace(/[^\p{L}\p{N}_-]+/gu, '-')}-skills.gif` }).click();
      setTimeout(() => URL.revokeObjectURL(url), 60000);
      note.textContent = `Saved, ${blob.size < 1048576 ? Math.ceil(blob.size / 1024) + ' KB' : (blob.size / 1048576).toFixed(1) + ' MB'}`;
    } catch (error) { note.textContent = 'The GIF couldn\'t be made: ' + error.message; }
    hidden.replaceChildren(); save.disabled = false;
  } }, 'Save as GIF');
  to(last);
  // Years below the slider, as many as fit
  const years = all.flatMap((m, i) => i === 0 || m.month.endsWith('-01') ? [[i, m.month.slice(0, 4)]] : []), every = Math.ceil(years.length / 6);
  return [star, h('div.timeline', {}, h('p.when', { 'aria-live': 'off' }, title, text),
    h('div.scrub', {}, h('div.bars', { 'aria-hidden': 'true' }, bars), slider, h('div.years', { 'aria-hidden': 'true' }, years.filter(([i], n) => n % every === 0 && i / last < .94).map(([i, year]) => h('span', { style: { left: place(i) } }, year)))),
    h('div.line', {}, play, save, note), hidden), xp];
}
