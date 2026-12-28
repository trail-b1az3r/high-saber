// What a player's page shows about their progress: the skill star with level and prestige, and pp over time.
import { h, whole, pp } from './ui.js';

/** The five kinds of pp, in the order they go around the star. */
export const kinds = [['acc', 'Accuracy', 'var(--acc)'], ['pass', 'Pass', 'var(--pass)'], ['stamina', 'Stamina', 'var(--stamina)'], ['reading', 'Reading', 'var(--reading)'], ['tech', 'Tech', 'var(--tech)']];

const at = (cx, cy, angle, size) => [cx + Math.sin(angle) * size, cy - Math.cos(angle) * size];
const points = list => list.map(p => p.map(v => v.toFixed(1)).join()).join(' ');
const turn = 2 * Math.PI;

/** Prestige 0 is a circle. Then a shape with one more corner each time, and from 6 on stars. */
function prestigeShape(prestige, cx, cy, size) {
  if (prestige <= 0) return h('circle.prestige', { cx, cy, r: size * .7 });
  const star = prestige >= 6, corners = star ? prestige - 2 : prestige + 2;
  // A square stands on its side, everything else on a point
  const start = prestige === 2 ? Math.PI / 4 : 0;
  return h('polygon.prestige', { points: points(Array.from({ length: corners * (star ? 2 : 1) }, (_, i) => at(cx, cy, start + i * turn / corners / (star ? 2 : 1), star && i % 2 ? size * .5 : size))) });
}

/** A pentagram with one arm per kind of pp, in the ring of the player's level, around the shape of their prestige. */
export function skillStar(skills, level) {
  const cx = 210, cy = 190, ring = 132, tip = 116, inner = tip * .382, step = turn / 5;
  // 20% is the typical mix and reaches half way out
  const reach = share => inner + (tip - inner) * Math.min(1, share / .4);
  const star = size => points(kinds.flatMap((k, i) => [at(cx, cy, i * step, size(k[0])), at(cx, cy, (i + .5) * step, inner)]));
  const done = Math.min(1, level.into / level.needed), around = turn * ring;
  const share = key => Math.round(skills[key].share * 100) + '%';
  const labels = [[cx, 18, 'middle'], [418, 104, 'end'], [418, 318, 'end'], [2, 318, 'start'], [2, 104, 'start']];
  return h('svg.skills', { viewBox: '0 0 420 376', role: 'img', 'aria-label': `Level ${level.level}, prestige ${level.prestige}. ` + kinds.map(([key, name]) => `${name} ${pp(skills[key].pp)}, ${share(key)}`).join('. ') },
    h('circle', { cx, cy, r: ring, fill: '#0003', stroke: 'var(--raised)', 'stroke-width': 7 }),
    done > 0 && h('circle', { cx, cy, r: ring, fill: 'none', stroke: 'var(--accent)', 'stroke-width': 7, 'stroke-linecap': 'round', 'stroke-dasharray': `${done * around} ${around}`, transform: `rotate(-90 ${cx} ${cy})` }),
    h('polygon', { points: star(() => tip), fill: 'none', stroke: '#fff5', 'stroke-dasharray': '6 5' }),
    h('polygon', { points: star(key => reach(skills[key].share)), fill: '#ff3df24d', stroke: '#fff', 'stroke-width': 1.5, 'stroke-linejoin': 'round' }),
    kinds.map(([key, , color], i) => { const [x, y] = at(cx, cy, i * step, reach(skills[key].share)); return h('circle', { cx: x, cy: y, r: 5, stroke: 'var(--panel)', 'stroke-width': 2, style: { fill: color } }); }),
    prestigeShape(level.prestige, cx, cy, 25),
    h('rect', { x: cx - 42, y: cy + ring - 14, width: 84, height: 28, rx: 8, fill: 'var(--raised)' }), h('text.level', { x: cx, y: cy + ring + 5.500, 'text-anchor': 'middle' }, 'Level ' + level.level),
    kinds.map(([key, name], i) => {
      const [x, y, anchor] = labels[i], text = `${pp(skills[key].pp)}  ${share(key)}`;
      return i === 0 ? h('text', { x, y, 'text-anchor': anchor }, `${name}  ${text}`)
        : [h('text', { x, y, 'text-anchor': anchor }, name), h('text', { x, y: y + 19, 'text-anchor': anchor }, pp(skills[key].pp)), h('text.dim', { x, y: y + 38, 'text-anchor': anchor }, share(key))];
    }));
}

export const levelText = level => h('p.dim', {}, `${level.prestige > 0 ? `Prestige ${level.prestige}. ` : ''}${whole(level.needed - level.into)} XP to level ${level.level === 50 && level.prestige < 10 ? `1 of prestige ${level.prestige + 1}` : level.level + 1}.`);

const kindsOfScores = [['ranked', 'New ranked scores', '#ff2fe6'], ['rankedImproved', 'Improved ranked', '#ffb02e'], ['blRanked', 'New BL ranked', '#12a150'], ['blRankedImproved', 'Improved BL ranked', '#a8ef6b'], ['unranked', 'New unranked scores', '#6f7fb0'], ['unrankedImproved', 'Improved unranked', '#b9c4e8']];
const dayText = (day, options = { day: 'numeric', month: 'short' }) => new Intl.DateTimeFormat('en', { ...options, timeZone: 'UTC' }).format(day * 86400000);
/** A round step that splits a range in about so many parts. */
const stepOf = (range, parts) => { const rough = range / parts, size = 10 ** Math.floor(Math.log10(rough)); return [1, 2, 5, 10].find(s => s * size >= rough) * size; };

/** Like BeatLeader's: pp as a line, and each day's new best scores as bars behind it. */
export function ppGraph(history, releases = []) {
  const released = new Map(releases.map(r => [r.day, r.name]));
  const today = Math.floor(Date.now() / 86400000), byDay = new Map(history.map(d => [d.day, d])), first = Math.min(history[0].day, today);
  const ranges = [[60, '60 days'], [365, '1 year'], [0, 'All']].filter(([n]) => n === 0 ? today - first >= 60 : n === 60 || today - first >= 60);
  // Only what this player has
  const bars = kindsOfScores.filter(([key]) => history.some(d => d[key] > 0));
  const hidden = new Set();
  let range = 60;
  const box = h('div.plot'), note = h('p.reading', { role: 'status' });
  const daysOf = () => {
    const from = range ? today - range + 1 : first, days = [];
    let total = history.findLast(d => d.day < from)?.pp ?? 0;
    for (let day = from; day <= today; day++) { const d = byDay.get(day); total = d?.pp ?? total; days.push({ ranked: 0, rankedImproved: 0, blRanked: 0, blRankedImproved: 0, unranked: 0, unrankedImproved: 0, ...d, day, pp: total }); }
    return days;
  };
  const read = d => note.replaceChildren(h('strong', {}, dayText(d.day, { day: 'numeric', month: 'short', year: 'numeric' })), ` ${pp(d.pp)}`, released.has(d.day) ? `, PPv${released.get(d.day)} released` : '', ...bars.filter(([key]) => d[key] > 0).map(([key, name]) => `, ${d[key]} ${(name[0].toLowerCase() + name.slice(1)).replace(d[key] === 1 ? ' scores' : '\0', d[key] === 1 ? ' score' : '')}`));

  function draw() {
    const W = Math.round(box.clientWidth), H = 280, top = 10, bottom = 30, days = daysOf();
    if (W < 50) return;
    const shown = bars.filter(([key]) => !hidden.has(key)), line = !hidden.has('pp');
    const values = days.map(d => d.pp), step = Math.max(1, stepOf(Math.max(10, Math.max(...values) - Math.min(...values)), 5));
    const low = Math.floor(Math.min(...values) / step) * step, high = Math.max(low + step, Math.ceil(Math.max(...values) / step) * step);
    const count = d => shown.reduce((n, [key]) => n + d[key], 0), most = Math.max(4, ...days.map(count)), each = Math.max(1, stepOf(most, 5)), tall = Math.ceil(most / each) * each;
    const left = line ? whole(high).length * 8 + 10 : 6, right = shown.length ? whole(tall).length * 8 + 10 : 6, slot = (W - left - right) / days.length, x = i => left + (i + .5) * slot;
    const y = v => top + (1 - (v - low) / (high - low)) * (H - top - bottom), yn = n => top + (1 - n / tall) * (H - top - bottom);
    const every = Math.ceil(days.length / Math.max(2, Math.floor((W - left - right) / 74)));
    const cursor = h('line', { y1: top, y2: H - bottom, stroke: '#fff8', visibility: 'hidden' });
    const svg = h('svg', { width: W, height: H, viewBox: `0 0 ${W} ${H}`, role: 'img', 'aria-label': `PP from ${pp(values[0])} on ${dayText(days[0].day)} to ${pp(values.at(-1))} today` },
      line && Array.from({ length: Math.round((high - low) / step) + 1 }, (_, i) => low + i * step).map(v => [h('line', { x1: left, x2: W - right, y1: y(v), y2: y(v), stroke: 'var(--line)' }), h('text', { x: left - 7, y: y(v) + 4, 'text-anchor': 'end' }, whole(v))]),
      // A new PP version: its whole day is shaded, behind the bars and the line
      days.map((d, i) => released.has(d.day) && h('rect', { class: 'release', x: x(i) - Math.max(6, slot) / 2, width: Math.max(6, slot), y: top, height: H - top - bottom, fill: 'var(--accent)', 'fill-opacity': .22 })),
      shown.length > 0 && Array.from({ length: Math.round(tall / each) + 1 }, (_, i) => i * each).map(n => h('text', { x: W - right + 7, y: yn(n) + 4 }, whole(n))),
      days.map((d, i) => i % every === 0 && x(i) > 20 && x(i) < W - right - 20 && h('text', { x: x(i), y: H - 9, 'text-anchor': 'middle' }, dayText(d.day, days.length > 400 ? { month: 'short', year: '2-digit' } : undefined))),
      days.map((d, i) => { let under = 0; return shown.map(([key, , color]) => { const from = under; under += d[key]; return d[key] > 0 && h('rect', { x: x(i) - Math.min(24, Math.max(1, slot * .72)) / 2, width: Math.min(24, Math.max(1, slot * .72)), y: yn(under), height: Math.max(1, yn(from) - yn(under) - (from ? 1 : 0)), fill: color }); }); }),
      line && ['var(--panel)', 'var(--pass)'].map((stroke, i) => h('path', { d: days.map((d, i) => (i ? 'L' : 'M') + x(i).toFixed(1) + ' ' + y(d.pp).toFixed(1)).join(''), fill: 'none', stroke, 'stroke-width': i ? 2 : 5, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' })),
      line && h('circle', { cx: x(days.length - 1), cy: y(values.at(-1)), r: 4, stroke: 'var(--panel)', 'stroke-width': 2, style: { fill: 'var(--pass)' } }), cursor);
    const point = e => { const i = Math.max(0, Math.min(days.length - 1, Math.floor((e.clientX - svg.getBoundingClientRect().left - left) / slot))); cursor.setAttribute('x1', x(i)); cursor.setAttribute('x2', x(i)); cursor.setAttribute('visibility', 'visible'); read(days[i]); };
    svg.addEventListener('pointermove', point); svg.addEventListener('pointerdown', point);
    svg.addEventListener('pointerleave', () => { cursor.setAttribute('visibility', 'hidden'); read(days.at(-1)); });
    box.replaceChildren(svg); read(days.at(-1));
  }
  const toggle = (key, name, color) => h('button.chip', { type: 'button', 'aria-pressed': 'true', onclick: e => { hidden.has(key) ? hidden.delete(key) : hidden.add(key); e.currentTarget.setAttribute('aria-pressed', String(!hidden.has(key))); draw(); } }, h('i', { style: { background: color } }), name);
  const choose = ranges.length > 1 && h('div.line', { role: 'group', 'aria-label': 'Time' }, ranges.map(([n, name]) => h('button.chip', { type: 'button', 'aria-pressed': String(n === range), onclick: e => { range = n; for (const b of e.currentTarget.parentNode.children) b.setAttribute('aria-pressed', String(b === e.currentTarget)); draw(); } }, name)));
  let width = 0;
  new ResizeObserver(([entry]) => { if (Math.round(entry.contentRect.width) !== width) { width = Math.round(entry.contentRect.width); draw(); } }).observe(box);
  return h('div.ppgraph', {}, choose, h('div.line.keys', { role: 'group', 'aria-label': 'Show or hide' }, toggle('pp', 'PP', 'var(--pass)'), bars.map(b => toggle(...b))), note, box,
    h('details', {}, h('summary', {}, 'Show as a table'), h('div.scroll', {}, h('table.sabers', {}, h('thead', {}, h('tr', {}, ['Day', 'PP', ...bars.map(b => b[1])].map(t => h('th', { scope: 'col' }, t)))),
      h('tbody', {}, history.slice(-60).reverse().map(d => h('tr', {}, h('th', { scope: 'row' }, dayText(d.day)), h('td', {}, pp(d.pp)), bars.map(([key]) => h('td', {}, whole(d[key]))))))))),
    h('p.dim', {}, 'Worked out from the dates of the plays HighSaber has, with today\'s PP formula.' + (bars.some(([key]) => key.startsWith('bl')) ? ' BL ranked: maps that BeatLeader ranks too.' : '')));
}

/** The rank on its own scale, 1 on top. HighSaber writes it down once a day, so there is nothing from before that. */
export function rankGraph(history) {
  const days = history.filter(d => d.rank > 0);
  if (days.length < 2) return h('p.dim', {}, days.length ? `Rank #${whole(days[0].rank)} today. A line of the rank shows up from tomorrow on.` : 'The rank is written down from today on.');
  const box = h('div.plot.ranks'), note = h('p.reading.short', { role: 'status' }), read = d => note.replaceChildren(h('strong', {}, dayText(d.day)), ` rank #${whole(d.rank)}`);
  function draw() {
    const W = Math.round(box.clientWidth), H = 130, top = 12, bottom = 26;
    if (W < 50) return;
    const low = Math.min(...days.map(d => d.rank)), high = Math.max(low + 1, ...days.map(d => d.rank)), left = Math.max(whole(high).length, 2) * 8 + 18, first = days[0].day, span = Math.max(1, days.at(-1).day - first);
    const x = d => left + (d.day - first) / span * (W - left - 10), y = v => top + (v - low) / (high - low) * (H - top - bottom), cursor = h('circle', { r: 4, stroke: 'var(--panel)', 'stroke-width': 2, style: { fill: 'var(--accent)' } });
    const mark = d => { cursor.setAttribute('cx', x(d)); cursor.setAttribute('cy', y(d.rank)); read(d); };
    const svg = h('svg', { width: W, height: H, viewBox: `0 0 ${W} ${H}`, role: 'img', 'aria-label': `Rank #${days[0].rank} on ${dayText(first)}, #${days.at(-1).rank} on ${dayText(days.at(-1).day)}` },
      [low, high].map(v => [h('line', { x1: left, x2: W - 10, y1: y(v), y2: y(v), stroke: 'var(--line)' }), h('text', { x: left - 7, y: y(v) + 4, 'text-anchor': 'end' }, '#' + whole(v))]), h('text', { x: left, y: H - 6 }, dayText(first)), h('text', { x: W - 10, y: H - 6, 'text-anchor': 'end' }, dayText(days.at(-1).day)),
      h('path', { d: days.map((d, i) => (i ? 'L' : 'M') + x(d).toFixed(1) + ' ' + y(d.rank).toFixed(1)).join(''), fill: 'none', stroke: 'var(--accent)', 'stroke-width': 2, 'stroke-linejoin': 'round' }), cursor);
    svg.addEventListener('pointermove', e => { const at = e.clientX - svg.getBoundingClientRect().left; mark(days.reduce((a, b) => Math.abs(x(b) - at) < Math.abs(x(a) - at) ? b : a)); });
    svg.addEventListener('pointerleave', () => mark(days.at(-1)));
    box.replaceChildren(svg); mark(days.at(-1));
  }
  new ResizeObserver(draw).observe(box);
  return h('div.ppgraph', {}, h('h3', {}, 'Rank'), note, box);
}
