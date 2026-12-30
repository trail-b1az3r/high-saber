// HighSaber Rewind: a player's month, told card by card. Each card is cut in two by a saber to show the next.
import { h, api, whole, percent, pp, cover, avatar, difficultyName, mapLink, message, imageOf, ofGame } from './ui.js';
import { distance, energy } from './places.js';
import { kinds } from './progress.js';

const date = month => new Date(month + '-01T00:00:00Z');
export const monthName = (month, options = { month: 'long', year: 'numeric' }) => new Intl.DateTimeFormat('en', { ...options, timeZone: 'UTC' }).format(date(month));
const justMonth = month => monthName(month, { month: 'long' });
const monthBefore = month => { const at = date(month); at.setUTCMonth(at.getUTCMonth() - 1); return at.toISOString().slice(0, 7); };
const minutes = seconds => Math.round(seconds / 60);
const count = (n, one, many = one + 's') => `${whole(n)} ${n === 1 ? one : many}`;
const time = seconds => { const all = minutes(seconds), hours = Math.floor(all / 60); return hours ? `${count(hours, 'hour')}${all % 60 ? ` ${all % 60} min` : ''}` : count(all, 'minute'); };
const calm = () => matchMedia('(prefers-reduced-motion: reduce)').matches;
const signed = v => (v >= 0 ? '+' : '−') + pp(Math.abs(v));

// ---- pieces ----

const say = (...text) => h('p.rw-say', {}, text);
const songLine = (s, right) => h('li', {}, cover(s.cover), h('div', {}, h('a', { href: mapLink(s) }, s.name || s.hash), s.author && h('span', {}, s.author)), h('b', {}, right));
/** Lengths of one colour, each with its name and number beside it. */
const bars = rows => { const most = Math.max(...rows.map(r => r.value)); return h('ul.rw-bars', {}, rows.map(r => h('li', {}, h('span', {}, r.name), h('i', { vars: { '--long': r.value / most } }), h('b', {}, r.text)))); };

/** The month as a field of notes, a week a row. The more was played, the bigger the note. */
function calendar(r) {
  const most = Math.max(...r.days), first = (date(r.month).getUTCDay() + 6) % 7;
  return h('ol.rw-days', { 'aria-label': 'Time played on each day' }, r.days.map((seconds, i) => {
    const text = `${justMonth(r.month)} ${i + 1}: ${seconds > 0 ? time(seconds) : 'not played'}`;
    return h('li', { title: text, 'aria-label': text, vars: { '--size': seconds > 0 ? .35 + .65 * Math.sqrt(seconds / most) : 0, '--turn': r.days.length - i, ...(i === 0 && { 'grid-column-start': first + 1 }) } }, h('i'), h('span', {}, i + 1));
  }));
}

function ppLine(r) {
  const values = [r.pp.before, ...r.pp.days], low = Math.min(...values), high = Math.max(...values), span = Math.max(high - low, 1), w = 600, tall = 170;
  const x = i => i / (values.length - 1) * w, y = v => tall - 8 - (v - low) / span * (tall - 16);
  return h('svg.rw-line', { viewBox: `0 0 ${w} ${tall}`, role: 'img', 'aria-label': `PP from ${pp(r.pp.before)} to ${pp(r.pp.after)}` },
    h('path', { d: 'M' + values.map((v, i) => `${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('L') }), h('circle', { cx: w - 7, cy: y(r.pp.after), r: 7 }),
    r.pp.days.map((v, i) => h('rect', { x: x(i + .5), y: 0, width: w / values.length, height: tall }, h('title', {}, `${justMonth(r.month)} ${i + 1}: ${pp(v)}`))));
}

const styles = {
  acc: ['The surgeon', 'Clean cuts came before everything else.'], pass: ['The survivor', 'You went for maps that are hard to finish at all, and finished them.'], stamina: ['The engine', 'Long, dense maps, and your arms kept going.'],
  reading: ['The codebreaker', 'You read what others don\'t see coming.'], tech: ['The contortionist', 'Odd angles and awkward patterns are your thing.'],
};
const partsOfDay = [['at night', 0, 6], ['in the morning', 6, 12], ['in the afternoon', 12, 18], ['in the evening', 18, 24]];

// ---- the cards ----

/** Each: its colour, its headline and what is below it. One without anything to say isn't there. */
function cardsOf(r, own, others) {
  const who = own ? 'You' : r.name, whose = own ? 'your' : 'their', they = own ? 'you' : 'they', month = justMonth(r.month), last = justMonth(monthBefore(r.month)), change = r.secondsBefore > 0 ? r.seconds / r.secondsBefore - 1 : null;
  const top = r.days.indexOf(Math.max(...r.days));
  const cards = [{ look: 'open', title: `${month}, rewound`, body: [h('div.rw-who', {}, avatar(r.player, r.name, r.look), h('span', {}, r.name)), h('div.rw-month', {}, calendar(r), h('div', {},
    say(r.activeDays === r.days.length ? `Sabers in hand on every single day of ${month}.` : `Sabers in hand on ${count(r.activeDays, 'day')}.`),
    r.days[top] > 0 && say(`${month} ${top + 1} was the biggest, with ${time(r.days[top])}.`), r.streak > 1 && say(`The longest run was ${r.streak} days in a row.`)))] }];
  cards.push({ look: 'magenta', title: count(minutes(r.seconds), 'minute') + ' in songs', huge: true, body: [
    say(`${minutes(r.seconds) >= 60 ? `That's ${time(r.seconds)}, over ` : 'Over '}${count(r.runs, 'play')} of ${count(r.songCount, 'song')}. ${r.finished === r.runs ? 'Every one was finished.' : `${whole(r.finished)} of them were finished.`}`),
    change != null && say(Math.abs(change) < .05 ? `About as much as in ${last}.` : `${Math.round(Math.abs(change) * 100)}% ${change > 0 ? 'more' : 'less'} than in ${last}.`),
    r.place && say(r.place === 1 ? `Nobody on HighSaber finished more maps in ${month}.` : `${who} finished the ${place(r.place)} most maps of the ${whole(r.players)} players in ${month}.`)] });
  cards.push({ look: 'blue', title: r.songs.length > 1 ? `${own ? 'Your' : 'Their'} songs of the month` : 'One song all month', body: [h('ol.rw-songs', {}, r.songs.map(s => songLine(s, count(minutes(s.seconds), 'minute')))),
    r.newSongs > 0 && say(r.newSongs === r.songCount ? 'All of them were new.' : `${count(r.newSongs, 'song was', 'songs were')} new to ${own ? 'you' : 'them'}.`)] });
  if (r.genres.length) cards.push({ look: 'violet', title: r.genres.length === 1 ? `${r.genres[0].name}, and only that` : `Mostly ${r.genres[0].name}`, body: [
    bars(r.genres.slice(0, 6).map(g => ({ name: g.name, value: g.seconds, text: Math.max(1, Math.round(g.seconds / r.seconds * 100)) + '%' }))),
    r.genres.length > 6 && say(`And ${count(r.genres.length - 6, 'other genre')}.`), r.tagged < .95 && h('p.rw-fine', {}, `Genres come from BeatSaver, where mappers tag their maps. ${Math.round((1 - r.tagged) * 100)}% of the time went into songs without one.`)] });
  if (r.mappers.length || r.artists.length) cards.push({ look: 'red', title: r.mappers.length ? `${r.mappers[0].name} mapped ${whose} month` : 'The artists', body: [h('div.rw-pair', {}, [['Mappers', r.mappers], ['Artists', r.artists]].map(([name, list]) => list.length > 0 &&
    h('section', {}, h('h3', {}, name), h('ol.rw-names', {}, list.map(n => h('li', {}, h('span', {}, n.name), h('b', {}, count(minutes(n.seconds), 'min', 'min')))))))) ] });
  if (r.again) cards.push({ look: 'orange', title: `One more try, ${whole(r.again.runs)} times`, body: [h('ol.rw-songs.one', {}, songLine(r.again, difficultyName(r.again.difficulty))), say(`${time(r.again.seconds)} went into this one map.`)] });
  if (r.pp.after > 0) cards.push({ look: 'dark', title: r.pp.after - r.pp.before >= .01 ? `${signed(r.pp.after - r.pp.before)}` : 'PP held steady', huge: r.pp.after - r.pp.before >= .01, body: [ppLine(r),
    say(`From ${pp(r.pp.before)} to ${pp(r.pp.after)}`, r.pp.newMaps + r.pp.improved > 0 && `, with ${[r.pp.newMaps > 0 && count(r.pp.newMaps, 'new ranked map'), r.pp.improved > 0 && count(r.pp.improved, 'better score')].filter(Boolean).join(' and ')}`, '.'),
    r.rank.after && say(r.rank.before && r.rank.before !== r.rank.after ? `Rank #${whole(r.rank.before)} became #${whole(r.rank.after)}.` : `Rank #${whole(r.rank.after)} at the end of the month.`, r.rank.best < r.rank.after && ` The best was #${whole(r.rank.best)}.`)] });
  const plays = [[r.best, 'Most PP', b => pp(b.pp)], [r.accurate, 'Most accurate', b => percent(b.accuracy)], [r.hardest, 'Hardest finished', b => b.stars.toFixed(2) + '★']].filter(([play]) => play);
  if (plays.length) cards.push({ look: 'magenta', title: 'The plays to remember', body: [h('ul.rw-plays', {}, plays.map(([play, name, text]) => h('li', {}, cover(play.cover), h('div', {}, h('span', {}, name), h('strong', {}, text(play)),
    h('a', { href: '#/score/' + play.id }, `${play.name}, ${difficultyName(play.difficulty)}`)), play.replay && h('a.button', { href: `#/${ofGame(play.hash) ? 'watch' : 'replay'}/${play.id}` }, 'Watch replay')))) ] });
  const way = distance(r.metres);
  if (r.notes > 0) cards.push({ look: 'blue', title: count(r.notes, 'note') + ' cut', huge: true, body: [say(`${own ? 'Your' : 'Their'} hands travelled ${way.text} and burned about ${energy(r.kcal)}.`),
    r.fullCombos > 0 && say(`${count(r.fullCombos, 'full combo')}.`), r.perfect > 1 && say(`The best streak was ${whole(r.perfect)} perfect cuts in a row.`)] });
  const by = r.replays.by ?? [], seen = by.reduce((sum, p) => sum + p.times, 0);
  if (r.replays.watched + seen > 0) cards.push({ look: 'violet', title: seen > 0 ? `${count(seen, 'replay')} watched` : `Others watched ${whose} replays`, body: [
    seen > 0 && h('ol.rw-names.faces', {}, by.slice(0, 5).map(p => h('li', {}, avatar(p.id, p.name, p.look), h('span', {}, h('a', { href: '#/player/' + p.id }, p.name)), h('b', {}, count(p.times, 'time'))))),
    r.replays.watched > 0 && say(seen > 0 ? `And others watched yours ${count(r.replays.watched, 'time')}.` : `${count(r.replays.watched, 'time')} in ${month}.`), !r.replays.whole && h('p.rw-fine', {}, 'HighSaber only began to count this during the month, so there were more.')] });
  const strongest = r.skills && kinds.map(([key, name]) => ({ key, name, share: r.skills[key].share })).sort((a, b) => b.share - a.share);
  if (strongest?.[0].share > 0) cards.push({ look: 'red', title: styles[strongest[0].key][0], huge: true, body: [say(own ? styles[strongest[0].key][1] : styles[strongest[0].key][1].replace(/\byour?\b/gi, w => ({ you: 'they', your: 'their', You: 'They' })[w])),
    bars(strongest.map(s => ({ name: s.name, value: Math.max(s.share, .001), text: Math.round(s.share * 100) + '%' }))), h('p.rw-fine', {}, 'From the best scores of the month. 20% in each would be the usual mix.')] });
  if (r.hours) {
    const most = Math.max(...r.hours), parts = partsOfDay.map(([name, from, to]) => [name, r.hours.slice(from, to).reduce((a, b) => a + b, 0)]).sort((a, b) => b[1] - a[1]);
    cards.push({ look: 'orange', title: `You play ${parts[0][0]}`, body: [h('ol.rw-hours', { 'aria-label': 'Time played by hour' }, r.hours.map((v, i) => { const text = `${i}:00 to ${i + 1}:00: ${v > 0 ? time(v) : 'nothing'}`; return h('li', { title: text, 'aria-label': text }, h('i', { vars: { '--tall': v / most } }), i % 6 === 0 && h('span', {}, i + ':00')); })),
      say(`${Math.round(parts[0][1] / r.seconds * 100)}% of ${month} was ${parts[0][0]}.`)] });
  }
  cards.push(lastCard(r, own, others));
  return cards;
}
const place = n => n === 1 ? '' : n + (n % 100 > 10 && n % 100 < 14 ? 'th' : ['th', 'st', 'nd', 'rd'][n % 10] ?? 'th');

/** What the last card and the picture both say. */
const summary = r => [['Minutes in songs', whole(minutes(r.seconds))], ['Maps finished', whole(r.finished)], r.songs[0] && ['Top song', r.songs[0].name], r.genres[0] && ['Top genre', r.genres[0].name], r.mappers[0] && ['Top mapper', r.mappers[0].name],
  r.pp.after - r.pp.before >= .01 && ['PP gained', signed(r.pp.after - r.pp.before)], r.rank.after && ['Rank', '#' + whole(r.rank.after)]].filter(Boolean);

function lastCard(r, own, others) {
  const told = h('span', { role: 'status' }), link = `${location.origin}/rewind/${r.player}/${r.month}`;
  const save = async e => {
    e.target.disabled = true;
    try {
      const file = new File([await picture(r)], `highsaber-rewind-${r.month}.png`, { type: 'image/png' });
      if (matchMedia('(pointer: coarse)').matches && navigator.canShare?.({ files: [file] })) await navigator.share({ files: [file] });
      else { const url = URL.createObjectURL(file); h('a', { href: url, download: file.name }).click(); setTimeout(() => URL.revokeObjectURL(url), 10000); told.textContent = 'Picture saved.'; }
    } catch (error) { if (error.name !== 'AbortError') told.textContent = 'The picture couldn\'t be made: ' + error.message; }
    e.target.disabled = false;
  };
  const copy = async () => { told.textContent = await navigator.clipboard.writeText(link).then(() => 'Link copied.' + (r.private ? ' Others see your month without your private attempts, so their numbers are lower.' : ''), () => 'This browser didn\'t allow copying.'); };
  const more = others.filter(m => m.month !== r.month).slice(0, 12);
  return { look: 'open', title: `That was ${justMonth(r.month)}`, body: [h('dl.rw-sum', {}, summary(r).map(([name, value]) => h('div', {}, h('dt', {}, name), h('dd', {}, value)))),
    h('div.line', {}, h('button.primary', { type: 'button', onclick: save }, 'Save picture'), h('button', { type: 'button', onclick: copy }, 'Copy link'), told),
    more.length > 0 && h('nav.rw-more', { 'aria-label': 'Other months' }, h('span', {}, 'Other months'), more.map(m => h('a', { href: `#/rewind/${r.player}/${m.month}` }, monthName(m.month, { month: 'short', year: 'numeric' }))))] };
}

// ---- the picture to share ----

const load = url => new Promise(done => { if (!url) return done(null); const image = new Image(); if (/^https/.test(url)) image.crossOrigin = 'anonymous'; image.onload = () => done(image); image.onerror = () => done(null); image.src = url; });

export async function picture(r) {
  const w = 1080, tall = 1350, side = 80, canvas = h('canvas', { width: w, height: tall }), c = canvas.getContext('2d');
  await Promise.all(['700 40px Saira', '500 40px Saira'].map(f => document.fonts.load(f)));
  const [logo, face, ...covers] = await Promise.all([load('/logo.webp'), load(imageOf(r.player, r.look, 'picture')), ...r.songs.slice(0, 3).map(s => load(s.cover))]);
  const write = (text, x, y, size, { weight = 700, color = '#1d0320', most = w - side - x, align = 'left' } = {}) => {
    c.font = `${weight} ${size}px Saira, sans-serif`; if ('fontStretch' in c) c.fontStretch = 'condensed';
    c.fillStyle = color; c.textAlign = align;
    let shown = String(text);
    if (c.measureText(shown).width > most) { while (shown && c.measureText(shown + '…').width > most) shown = [...shown].slice(0, -1).join(''); shown = shown.trimEnd() + '…'; }
    c.fillText(shown, x, y);
  };
  // Two halves of a card that was just cut
  c.fillStyle = '#ff3df2'; c.fillRect(0, 0, w, tall);
  c.fillStyle = '#121014'; c.beginPath(); c.moveTo(0, 640); c.lineTo(w, 480); c.lineTo(w, tall); c.lineTo(0, tall); c.fill();
  let x = side;
  if (face) { c.save(); c.beginPath(); c.roundRect(side, 70, 84, 84, 16); c.clip(); c.drawImage(face, side, 70, 84, 84); c.restore(); x += 106; }
  write(r.name, x, 126, 46, { most: w - x - side });
  if (logo) c.drawImage(logo, w - side - 96, 566, 96, 96);
  write(whole(minutes(r.seconds)), side - 6, 380, 250);
  write(`minutes in songs, ${monthName(r.month)}`, side, 450, 44, { weight: 550 });
  let y = 690;
  r.songs.slice(0, 3).forEach((s, i) => {
    c.fillStyle = '#28242d'; c.fillRect(side, y, 100, 100);
    if (covers[i]) c.drawImage(covers[i], side, y, 100, 100);
    write(s.name, side + 128, y + 46, 42, { color: '#f3f0f5' }); write([s.author, count(minutes(s.seconds), 'minute')].filter(Boolean).join(', '), side + 128, y + 88, 30, { weight: 500, color: '#aaa3b2' });
    y += 124;
  });
  const rest = summary(r).filter(([name]) => !['Minutes in songs', 'Top song'].includes(name)).slice(0, 4), wide = (w - 2 * side) / 2;
  y = 1118;
  rest.forEach(([name, value], i) => { const left = side + i % 2 * wide, top = y + Math.floor(i / 2) * 104; write(name, left, top, 28, { weight: 500, color: '#aaa3b2' }); write(value, left, top + 48, 46, { color: '#f3f0f5', most: wide - 24 }); });
  return new Promise((done, failed) => canvas.toBlob(blob => blob ? done(blob) : failed(new Error('This browser has no room for it.')), 'image/png'));
}

// ---- the pages ----

export const seen = month => { try { localStorage.setItem('rewind', month); } catch { /* It is only shown once more */ } };
const isSeen = month => { try { return localStorage.getItem('rewind') >= month; } catch { return false; } };

/** On the home page in the first two weeks of a month, until it was opened. */
export async function rewindBand(me) {
  const { ready, next } = await api(`/players/${me.id}/rewind`).catch(() => ({ ready: [] }));
  if (!ready[0] || ready[0].month !== monthBefore(next.month) || new Date().getUTCDate() > 14 || isSeen(ready[0].month)) return null;
  return h('section.rw-band', {}, h('div', {}, h('h2', {}, `Your ${justMonth(ready[0].month)} Rewind is here`), h('p', {}, `${count(ready[0].runs, 'play')}, ${count(minutes(ready[0].seconds), 'minute')} in songs, and what they were made of.`)), h('a.button', { href: `#/rewind/${me.id}/${ready[0].month}` }, 'Open Rewind'));
}

/** Every month of a player. */
export async function rewinds(id) {
  const [who, { ready, next, nextAt }, me] = await Promise.all([api('/players/' + id), api(`/players/${id}/rewind`), api('/account')]), own = me.player?.id === +id;
  return { title: `${who.name}'s Rewinds`, content: [h('div.bar', {}, h('h1', {}, own ? 'Your Rewinds' : `${who.name}'s Rewinds`), h('a.button', { href: '#/player/' + id }, 'Profile')),
    own && h('p', {}, `${justMonth(next.month)} so far: ${count(next.runs, 'play')}, ${count(minutes(next.seconds), 'minute')} in songs. Its Rewind comes on ${new Date(nextAt * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long' })}.`),
    ready.length ? h('ul.rw-months', {}, ready.map(m => h('li', {}, h('a', { href: `#/rewind/${id}/${m.month}` }, h('strong', {}, monthName(m.month)), h('span', {}, `${count(minutes(m.seconds), 'minute')}, ${count(m.runs, 'play')}`)))))
      : message('No Rewind yet', 'One comes at the start of each month, about the month before. It needs at least one play.')] };
}

export async function rewind(id, month) {
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const [r, { ready }, me] = await Promise.all([api(`/players/${id}/rewind/${month}?` + new URLSearchParams({ zone })), api(`/players/${id}/rewind`), api('/account')]), own = me.player?.id === +id;
  if (own) seen(month);
  const cards = cardsOf(r, own, ready), stage = h('div.rw-stage'), steps = h('ol.rw-steps'), back = h('button', { type: 'button', onclick: () => go(at - 1) }, 'Back'), next = h('button', { type: 'button', onclick: () => go(at + 1) }, 'Next');
  let at = 0;
  const made = card => h(`article.rw-card.${card.look}`, { tabindex: -1 }, h('div.rw-inside', {}, h('h1' + (card.huge ? '.huge' : ''), {}, card.title), card.body));
  steps.append(...cards.map((card, i) => h('li', {}, h('button', { type: 'button', 'aria-label': `Card ${i + 1} of ${cards.length}: ${card.title}`, onclick: () => go(i) }))));
  function mark() {
    [...steps.children].forEach((step, i) => { step.classList.toggle('done', i <= at); if (i === at) step.firstChild.setAttribute('aria-current', 'step'); else step.firstChild.removeAttribute('aria-current'); });
    back.disabled = at === 0; next.disabled = at === cards.length - 1;
  }
  function go(to) {
    if (to < 0 || to >= cards.length || to === at) return;
    const forward = to > at, old = stage.querySelector('.rw-card:not(.half)'), card = made(cards[to]);
    at = to;
    stage.querySelectorAll('.half, .rw-saber').forEach(half => half.remove());
    old.replaceWith(card);
    mark();
    card.focus({ preventScroll: true });
    if (!forward || calm()) return;
    // The left saber and the right one take turns
    const left = at % 2, halves = ['upper', 'lower'].map(side => { const half = old.cloneNode(true); half.classList.remove('first'); half.classList.add('half', side, left ? 'left' : 'right'); half.setAttribute('aria-hidden', 'true'); half.inert = true; return half; });
    stage.append(...halves, h('i.rw-saber.' + (left ? 'left' : 'right'), { 'aria-hidden': 'true' }));
    halves.forEach((half, i) => { half.scrollTop = old.scrollTop; half.addEventListener('animationend', e => { if (e.target === half) { half.remove(); if (i) stage.querySelector('.rw-saber')?.remove(); } }); });
  }
  stage.append(made(cards[0])); stage.firstChild.classList.add('first');
  mark();
  // A tap goes on, one at the left edge goes back
  stage.addEventListener('click', e => { if (e.target.closest('a, button') || String(getSelection())) return; go(e.clientX - stage.getBoundingClientRect().left < stage.clientWidth * .25 ? at - 1 : at + 1); });
  const keys = e => { if (e.target.closest?.('input, textarea, select') || e.altKey || e.ctrlKey || e.metaKey) return; const step = { ArrowRight: 1, ArrowLeft: -1 }[e.key]; if (step) { e.preventDefault(); go(at + step); } };
  addEventListener('keydown', keys);
  return { title: `${r.name}'s ${monthName(month)} Rewind`, wide: true, leave: () => removeEventListener('keydown', keys), content: h('section.rewind', { 'aria-label': `${r.name}'s ${monthName(month)} Rewind` }, steps, stage, h('div.rw-nav', {}, back, next)) };
}
