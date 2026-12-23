// Lines and bars drawn at their real width, with a reading under the pointer. One axis each; what has another unit gets a chart of its own.
import { h } from './ui.js';

/** A round step that splits a range in about so many parts. */
export const stepOf = (range, parts) => { const rough = range / parts, size = 10 ** Math.floor(Math.log10(rough)); return [1, 2, 2.5, 5, 10].find(s => s * size >= rough * .999) * size; };
const swatch = color => h('i', { style: { background: color } });

/** Draws again whenever the width changes. */
function fitted(box, draw) {
  let width = 0;
  new ResizeObserver(([entry]) => { const now = Math.round(entry.contentRect.width); if (now !== width && now > 50) { width = now; draw(now); } }).observe(box);
}

/**
 * series: [{ name, color, values: [[x, y], …], text? }]. x and y: { format, from?, to?, step?, most? }. marks: [{ x, color, name }] stand on the axis.
 * read(x) can add words to the reading. Names of several series are buttons that hide them.
 */
export function lines({ series, x, y, marks = [], height = 220, label, read = () => '', smallest = 0 }) {
  const box = h('div.plot'), note = h('p.reading.short', { role: 'status' }), hidden = new Set(), first = Math.min(...series.map(s => s.values[0][0])), end = Math.max(first + 1e-6, ...series.map(s => s.values.at(-1)[0]));
  const near = (values, at) => { let low = 0, high = values.length - 1; while (high - low > 1) { const middle = low + high >> 1; values[middle][0] <= at ? low = middle : high = middle; } return at - values[low][0] <= values[high][0] - at ? values[low] : values[high]; };
  const say = at => { const shown = series.filter((_, i) => !hidden.has(i)); note.replaceChildren(h('strong', {}, x.format(at)), ...shown.flatMap(s => [' ', h('span.key', {}, series.length > 1 && swatch(s.color), series.length > 1 && s.name + ' ', y.format(near(s.values, at)[1]))]), read(at)); };
  let resting = end;
  function draw(W) {
    const shown = series.filter((_, i) => !hidden.has(i)), all = shown.flatMap(s => s.values.map(v => v[1]));
    let low = y.from ?? Math.min(...all), high = y.to ?? Math.max(...all);
    if (!all.length) [low, high] = [0, 1];
    if (high - low < smallest) { const more = (smallest - high + low) / 2; low -= more; high += more; }
    const step = y.step ?? stepOf(Math.max(1e-9, high - low), height < 180 ? 3 : 5);
    low = Math.floor(low / step + 1e-9) * step; high = Math.min(y.most ?? Infinity, Math.max(low + step, Math.ceil(high / step - 1e-9) * step));
    const ticks = Array.from({ length: Math.floor((high - low) / step + 1e-6) + 1 }, (_, i) => low + i * step), left = Math.max(...ticks.map(t => (y.tick ?? y.format)(t).length)) * 7.6 + 12, right = 12, top = 10, bottom = 26;
    const X = v => left + (v - first) / (end - first) * (W - left - right), Y = v => top + (1 - (Math.max(low, Math.min(high, v)) - low) / (high - low)) * (height - top - bottom);
    const count = Math.max(2, Math.min(8, Math.floor((W - left - right) / 64))), across = x.steps?.find(s => (end - first) / s <= count) ?? stepOf(end - first, count);
    const below = Array.from({ length: Math.floor((end - Math.ceil(first / across) * across) / across + 1e-6) + 1 }, (_, i) => (Math.ceil(first / across) + i) * across);
    const cursor = h('line', { y1: top, y2: height - bottom, stroke: '#fff8', visibility: 'hidden' }), dots = shown.map(s => h('circle', { r: 4, stroke: 'var(--panel)', 'stroke-width': 2, visibility: 'hidden', style: { fill: s.color } }));
    const svg = h('svg', { width: W, height, viewBox: `0 0 ${W} ${height}`, role: 'img', 'aria-label': label, tabindex: 0 },
      ticks.map(t => [h('line', { x1: left, x2: W - right, y1: Y(t), y2: Y(t), stroke: 'var(--line)' }), h('text', { x: left - 7, y: Y(t) + 4, 'text-anchor': 'end' }, (y.tick ?? y.format)(t))]),
      below.map(t => h('text', { x: X(t), y: height - 6, 'text-anchor': X(t) > W - 26 ? 'end' : X(t) < left + 10 ? 'start' : 'middle' }, (x.tick ?? x.format)(t))),
      marks.map(m => h('line', { x1: X(m.x), x2: X(m.x), y1: height - bottom - 12, y2: height - bottom, stroke: m.color, 'stroke-width': 2 })),
      shown.map(s => h('path', { d: s.values.map((v, i) => (i ? 'L' : 'M') + X(v[0]).toFixed(1) + ' ' + Y(v[1]).toFixed(1)).join(''), fill: 'none', 'stroke-width': 2, 'stroke-linejoin': 'round', 'stroke-linecap': 'round', style: { stroke: s.color } })), cursor, dots);
    const point = at => { const v = near(shown[0]?.values ?? series[0].values, at)[0]; resting = v; for (const [name, value] of [['x1', X(v)], ['x2', X(v)], ['visibility', 'visible']]) cursor.setAttribute(name, value); shown.forEach((s, i) => { const [a, b] = near(s.values, v); dots[i].setAttribute('cx', X(a)); dots[i].setAttribute('cy', Y(b)); dots[i].setAttribute('visibility', 'visible'); }); say(v); };
    const rest = () => { cursor.setAttribute('visibility', 'hidden'); dots.forEach(d => d.setAttribute('visibility', 'hidden')); say(resting = end); };
    const move = e => point(first + (e.clientX - svg.getBoundingClientRect().left - left) / (W - left - right) * (end - first));
    svg.addEventListener('pointermove', move); svg.addEventListener('pointerdown', move); svg.addEventListener('pointerleave', rest); svg.addEventListener('blur', rest);
    svg.addEventListener('keydown', e => { const way = { ArrowLeft: -1, ArrowRight: 1 }[e.key]; if (way) { e.preventDefault(); point(Math.max(first, Math.min(end, resting + way * (end - first) / 60))); } });
    box.replaceChildren(svg); say(end);
  }
  fitted(box, draw);
  const keys = series.length > 1 && h('div.line.keys', { role: 'group', 'aria-label': 'Show or hide' }, series.map((s, i) => h('button.chip', { type: 'button', 'aria-pressed': 'true', onclick: e => {
    if (hidden.has(i)) hidden.delete(i); else if (hidden.size < series.length - 1) hidden.add(i); else return;
    e.currentTarget.setAttribute('aria-pressed', String(!hidden.has(i))); draw(Math.round(box.clientWidth));
  } }, swatch(s.color), s.text ?? s.name)));
  return h('div.ppgraph', {}, keys, note, box);
}

/** groups: names under the axis. series: [{ name, color, values }], side by side. read(i) says everything about a group. */
export function bars({ groups, series, format, height = 200, label, read, axis }) {
  const box = h('div.plot'), note = h('p.reading.short', { role: 'status' }), rest = () => note.replaceChildren(...[read(null)].flat());
  fitted(box, W => {
    const most = Math.max(1e-6, ...series.flatMap(s => s.values)), step = Math.max(axis?.least ?? 0, stepOf(most, 4)), high = Math.ceil(most / step - 1e-9) * step, ticks = Array.from({ length: Math.round(high / step) + 1 }, (_, i) => i * step);
    const left = Math.max(...ticks.map(t => format(t).length)) * 7.6 + 12, top = 10, bottom = 26, slot = (W - left - 4) / groups.length, wide = Math.min(22, (slot - 4) / series.length - 1), Y = v => top + (1 - v / high) * (height - top - bottom), X = i => left + (i + .5) * slot;
    const lit = h('rect', { y: top, width: slot, height: height - top - bottom, fill: '#ffffff14', visibility: 'hidden' });
    const svg = h('svg', { width: W, height, viewBox: `0 0 ${W} ${height}`, role: 'img', 'aria-label': label },
      ticks.map(t => [h('line', { x1: left, x2: W, y1: Y(t), y2: Y(t), stroke: 'var(--line)' }), h('text', { x: left - 7, y: Y(t) + 4, 'text-anchor': 'end' }, format(t))]), lit,
      groups.map((name, i) => [(slot > 22 || i % 2 === 0) && h('text', { x: X(i), y: height - 6, 'text-anchor': 'middle' }, name),
        series.map((s, k) => { const v = s.values[i], tall = height - bottom - Y(v), x = X(i) + (k - series.length / 2) * (wide + 2) + 1, r = Math.min(3, wide / 2, tall); return v > 0 && h('path', { d: `M${x} ${height - bottom}V${Y(v) + r}q0 ${-r} ${r} ${-r}h${wide - 2 * r}q${r} 0 ${r} ${r}V${height - bottom}z`, style: { fill: s.color } }); })]));
    const point = e => { const i = Math.max(0, Math.min(groups.length - 1, Math.floor((e.clientX - svg.getBoundingClientRect().left - left) / slot))); lit.setAttribute('x', left + i * slot); lit.setAttribute('visibility', 'visible'); note.replaceChildren(...[read(i)].flat()); };
    svg.addEventListener('pointermove', point); svg.addEventListener('pointerdown', point); svg.addEventListener('pointerleave', () => { lit.setAttribute('visibility', 'hidden'); rest(); });
    box.replaceChildren(svg);
  });
  rest();
  return h('div.ppgraph', {}, series.length > 1 && h('div.legend', {}, series.map(s => h('span', {}, swatch(s.color), s.name))), note, box);
}

/** One dot for each entry; the dots are links. */
export function dots({ points, x, y, height = 280, label, read }) {
  const box = h('div.plot'), note = h('p.reading.short', { role: 'status' }, read(null));
  fitted(box, W => {
    let low = Math.min(...points.map(p => p.y)), high = Math.max(...points.map(p => p.y));
    const step = stepOf(Math.max(.02, high - low), 5); low = Math.floor(low / step) * step; high = Math.min(y.most ?? Infinity, Math.max(low + step, Math.ceil(high / step) * step));
    const from = Math.min(...points.map(p => p.x)), to = Math.max(from + 86400, ...points.map(p => p.x)), left = 58, right = 14, top = 12, bottom = 26, X = v => left + 8 + (v - from) / (to - from) * (W - left - right - 16), Y = v => top + (1 - (v - low) / (high - low)) * (height - top - bottom);
    box.replaceChildren(h('svg', { width: W, height, viewBox: `0 0 ${W} ${height}`, role: 'group', 'aria-label': label },
      Array.from({ length: Math.floor((high - low) / step + 1e-6) + 1 }, (_, i) => low + i * step).map(t => [h('line', { x1: left, x2: W - right, y1: Y(t), y2: Y(t), stroke: 'var(--line)' }), h('text', { x: left - 7, y: Y(t) + 4, 'text-anchor': 'end' }, y.format(t))]),
      h('text', { x: left, y: height - 6 }, x.format(from)), h('text', { x: W - right, y: height - 6, 'text-anchor': 'end' }, x.format(to)),
      points.map(p => { const open = () => { location.hash = p.href; }, a = h('g', { role: 'link', tabindex: 0, 'aria-label': p.name, onclick: open, onkeydown: e => e.key === 'Enter' && open(), style: { cursor: 'pointer' } }, h('circle', { cx: X(p.x), cy: Y(p.y), r: 14, fill: 'transparent' }), h('circle', { cx: X(p.x), cy: Y(p.y), r: 5.5, stroke: 'var(--panel)', 'stroke-width': 2, style: { fill: p.color } })); for (const kind of ['pointerenter', 'focus']) a.addEventListener(kind, () => note.replaceChildren(read(p))); return a; })));
  });
  return h('div.ppgraph', {}, note, box);
}
