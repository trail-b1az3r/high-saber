// A player's page: who they are, every number HighSaber has about them, and their scores.
import { h, api, whole, percent, pp, ago, glow, avatar, badge, imageOf, shadeOf, message, go, playlistRow, gradeColors } from './ui.js';
import { kinds, ppGraph, rankGraph } from './progress.js';
import { skillsPanel } from './skills.js';
import { awards } from './community.js';
import { clanTags, inviteButton } from './clans.js';
import { countryName, distance, energy, flag, moonText } from './places.js';
import { bioPanel } from './bio.js';

export const bytes = n => n < 1048576 ? Math.max(n > 0 ? 1 : 0, Math.round(n / 1024)) + ' KB' : n < 1073741824 ? (n / 1048576).toFixed(n < 10485760 ? 1 : 0) + ' MB' : (n / 1073741824).toFixed(1) + ' GB';
const figure = (name, value, title) => value == null || value === false ? null : h('div', { title }, h('dt', {}, name), h('dd', {}, value));
const short = v => new Intl.NumberFormat('en', { notation: 'compact', maximumFractionDigits: 1 }).format(v);
const ms = v => v == null ? null : (v * 1000).toFixed(0) + ' ms', acc = v => v == null ? null : percent(v), place = v => v == null ? null : '#' + v.toFixed(v < 10 ? 1 : 0);
const day = at => at && new Date(at * 1000).toLocaleDateString('en', { dateStyle: 'medium' });

/** How many ranked maps reached each grade. */
const grades = who => h('ul.grades', { 'aria-label': 'Grades on ranked maps' }, who.grades.map(g => h('li', { vars: { '--grade': gradeColors[g.name] ?? 'var(--dim)' } }, h('b', {}, g.name), h('span', {}, whole(g.count)))));

/** Only for the player: how much room their replays take. */
export const storageBar = s => s && h('section.panel.room', {}, h('p', {}, h('strong', {}, 'Replay storage'), h('span.dim', {}, s.limit ? `${bytes(Math.max(0, s.limit - s.used))} left of ${bytes(s.limit)}` : `${bytes(s.used)} used, no limit`)),
  s.limit > 0 && h('progress', { max: s.limit, value: s.used, 'aria-label': `${bytes(s.used)} of ${bytes(s.limit)} used` }), h('p.dim', {}, 'When it is full, your oldest attempts make room. Your best scores keep their replays, and every score stays.'));

const group = (title, ...figures) => { const some = figures.filter(Boolean); return some.length > 0 && h('section', {}, h('h3', {}, title), h('dl.figures', {}, some)); };

function numbers(who) {
  const n = who.numbers;
  return h('section.panel.metrics', {},
    group('Accuracy', figure('Weighted', acc(n.weightedAccuracy), 'Counts better plays more, as PP does'), figure('Average', acc(n.rankedAccuracy)), figure('Median', acc(n.medianAccuracy)), figure('Best', acc(n.topAccuracy)), n.unrankedMaps > 0 && figure('With unranked maps', acc(n.averageAccuracy))),
    group('Standing', figure('Best rank', n.peakRank && '#' + whole(n.peakRank)), figure('Average on maps', place(n.averageRank)), figure('Weighted on maps', place(n.weightedRank)), figure('First places', n.rankedMaps > 0 && whole(n.firstPlaces)), n.firstPlacesUnranked > 0 && figure('First, unranked', whole(n.firstPlacesUnranked))),
    n.rankedMaps > 0 && group('Most PP in one play', figure('Total', pp(who.topPp)), ...kinds.map(([key, name]) => { const v = n['top' + key[0].toUpperCase() + key.slice(1)]; return v > 0 && figure(name, pp(v)); })),
    group('Hands', figure('Left cut', n.leftCut?.toFixed(2), 'Average out of 115'), figure('Right cut', n.rightCut?.toFixed(2), 'Average out of 115'), figure('Left timing', ms(n.leftTiming)), figure('Right timing', ms(n.rightTiming)), n.streak > 0 && figure('115 streak', whole(n.streak), 'Perfect cuts in a row')),
    group('Plays', figure('Ranked maps', whole(n.rankedMaps)), figure('Unranked maps', whole(n.unrankedMaps)), figure('All plays', whole(who.plays)), figure('Improvements', whole(n.improvements)), figure('Full combos', whole(who.fullCombos))),
    group('Score', figure('Total', short(n.totalScore), whole(n.totalScore)), figure('Ranked', short(n.rankedScore), whole(n.rankedScore)), figure('Replays watched', whole(n.replaysWatched), 'How often others watched this player\'s replays')),
    group('Time', figure('First play', day(n.firstPlay)), figure('Last play', n.lastPlay && ago(n.lastPlay)), figure('Headset', n.headset || null)));
}

/** How far their hands moved, measured from replays and estimated for the plays without one. */
function moved(m) {
  if (!m.runs) return null;
  const how = `Both hands together, over ${whole(m.runs)} plays. ${m.measured === m.runs ? 'Measured from their replays' : `Measured from ${whole(m.measured)} replays, estimated for the others`}.`, way = distance(m.metres);
  return h('dl.figures.moved', {}, figure('Moon and back', moonText(m.moon), how + ' The whole trip is about 768,800 km.'), figure(way.name, way.text, how), figure('Energy burned', energy(m.kcal), how + ' A rough estimate for somebody of 70 kg.'));
}

function friendButton(who, friends) {
  let on = friends?.includes(who.id);
  const button = h('button', { 'aria-pressed': String(!!on), onclick: async () => {
    button.disabled = true;
    try { await api(`/players/${who.id}/friend`, { method: on ? 'DELETE' : 'PUT' }); on = !on; button.textContent = on ? 'Remove friend' : 'Add friend'; button.setAttribute('aria-pressed', String(on)); } catch (error) { button.textContent = error.message; }
    button.disabled = false;
  } }, on ? 'Remove friend' : 'Add friend');
  return button;
}

const sorts = [['pp', 'Top plays'], ['recent', 'Recent'], ['accuracy', 'Most accurate'], ['stars', 'Hardest'], ['mistakes', 'Cleanest']];

export async function profile(id, query, { playRow, tabs, blockButton, rolesForm, banForm }) {
  const me = await api('/account'), own = me.player?.id === +id, sort = query.get('sort') === 'attempts' || sorts.some(([key]) => key === query.get('sort')) ? query.get('sort') : 'pp', at = +(query.get('page') ?? 1);
  const [who, { scores, more }, history, { playlists: lists }, months, releases, tier] = await Promise.all([api('/players/' + id), api(sort === 'attempts' ? `/players/${id}/attempts?page=${at}` : `/players/${id}/scores?` + new URLSearchParams({ sort, page: at })), api(`/players/${id}/history`), api('/playlists?player=' + id), api(`/players/${id}/skills`), api('/pp-releases'), api(`/players/${id}/tier`)]);
  // Others only find attempts here that the player made public
  const options = own || who.sharedAttempts > 0 || sort === 'attempts' ? [...sorts, ['attempts', 'Attempts']] : sorts;
  // What admins see of a player who sent more than 100%
  const marked = me.roles?.admin && (await api('/suspects')).find(s => s.player === +id);
  const other = me.player && !own, invite = other && me.leads && await inviteButton(me.leads, who.id);
  return { title: who.name, content: [
    h('section.profile', { vars: { '--shade': shadeOf(who.id, who.look) } },
      h('div.hero', {}, who.look?.banner ? h('img.banner', { src: imageOf(who.id, who.look, 'banner'), alt: '' }) : glow(scores[0]?.cover), avatar(who.id, who.name, who.look),
        h('div.what', {}, h('div.line', {}, h('h1', {}, who.name), h('span.tag.tier' + (tier.letter.startsWith('SS') ? '.top' : ''), { title: 'Rank by PP' }, tier.letter + ' rank'), clanTags(who.clans, who.eyes)), who.look?.bio && h('p.bio', {}, who.look.bio),
          h('div.line', {}, who.badge && h('span.tag.badged', {}, badge(who.badge, true), who.badge.text), who.roles?.admin && h('span.tag', {}, 'Admin'), who.roles?.ranker && h('span.tag', {}, 'Rank admin'), marked && h('a.tag.wrong', { href: '#/watch/' + marked.score, title: `They sent ${percent(marked.accuracy)}. Only admins see this.` }, 'Possible cheater'), who.plays > 0 && h('a.button', { href: '#/rewind/' + who.id }, 'Rewind'), own && h('a.button', { href: '#/account' }, 'Edit profile'), other && friendButton(who, me.friends), invite, other && blockButton(who, me.blocked)))),
      h('div.stats', {}, h('p.standingbig', {}, h('strong', {}, '#' + whole(who.rank)), who.country && h('a.inland', { href: '#/players?country=' + who.country, title: 'Rank in ' + countryName(who.country) }, flag(who.country), '#' + whole(who.countryRank)), h('span.big', {}, pp(who.pp))), moved(who.moved), who.ranked > 0 && grades(who))),
    own && storageBar(me.storage),
    awards(who.awards),
    who.pinned.length > 0 && h('section.main', {}, h('h2', {}, 'Pinned'), h('ul.rows', {}, who.pinned.map(s => playRow(s)))),
    bioPanel(who, me.roles?.admin && !own),
    who.plays > 0 && h('div.two.progress', {}, h('section.panel', {}, h('h2', {}, 'Skills'), skillsPanel(who, months)),
      history.length > 0 && h('section.panel', {}, h('h2', {}, 'PP and scores'), ppGraph(history, releases), rankGraph(history))),
    who.plays > 0 && numbers(who),
    lists.length > 0 && h('section.main', {}, h('h2', {}, 'Playlists'), h('ul.rows', {}, lists.map(l => playlistRow(l)))),
    me.player?.badge?.kind === 'owner' && !own && rolesForm(who, me.launched),
    me.roles?.admin && !own && who.badge?.kind !== 'owner' && (!who.roles?.admin || me.player.badge?.kind === 'owner') && banForm(who),
    h('div.bar', { 'data-stay': '' }, tabs(options, sort, key => `#/player/${id}?sort=${key}`)),
    sort === 'attempts' && h('p.dim', {}, own ? 'Runs you failed, quit or restarted. From 6,500 PP on, also those that didn\'t beat your best. Only you can see them, unless you open one and make it public.' : `Runs that ${who.name} made public. They don't count.`),
    scores.length ? h(sort === 'attempts' ? 'ul.rows.unfinished' : 'ul.rows', {}, scores.map(s => playRow(s, sort === 'attempts' && own && s.shared && 'Public'))) : sort === 'attempts' ? message(own ? 'No attempts yet' : 'No public attempts', own ? 'Runs you fail, quit or restart with the mod show up here.' : 'This player hasn\'t made any public.') : message(sort === 'recent' ? 'No plays yet' : 'No ranked plays yet', 'Finish a map from BeatSaver to earn PP.'),
    (more || at > 1) && h('div.pages', {}, h('button', { disabled: at <= 1, onclick: () => go('/player/' + id, { sort, page: at - 1 }) }, 'Previous'), h('button', { disabled: !more, onclick: () => go('/player/' + id, { sort, page: at + 1 }) }, 'Next')),
  ] };
}

// ---- storage, for the owner and admins ----

const slices = ['#d62fd0', '#2fa35f', '#7a5cff', '#d98a14', '#1f9fc4'];
/** All replays together, and whose they are. */
export function storageOverview(s) {
  if (!s) return null;
  const mine = s.largest.reduce((n, p) => n + p.bytes, 0), own = s.used - s.copies;
  const parts = [...s.largest.map((p, i) => ({ name: p.name, href: '#/player/' + p.id, bytes: p.bytes, color: slices[i] })), { name: 'Everyone else', bytes: own - mine, color: '#8a7a9c' }, { name: 'Copies from BeatLeader', bytes: s.copies, color: '#4b3a61' }].filter(p => p.bytes > 0);
  const total = parts.reduce((n, p) => n + p.bytes, 0), R = 70, r = 44, turn = 2 * Math.PI, middle = h('text.much', { x: 80, y: 78, 'text-anchor': 'middle' }), under = h('text', { x: 80, y: 97, 'text-anchor': 'middle' });
  const say = p => { middle.textContent = bytes(p ? p.bytes : s.used); under.textContent = p ? `${(p.bytes / total * 100).toFixed(p.bytes / total < .1 ? 1 : 0)}%` : 'used'; };
  let from = 0;
  const at = (a, size) => `${(80 + Math.sin(a) * size).toFixed(2)} ${(80 - Math.cos(a) * size).toFixed(2)}`;
  const pie = h('svg.pie', { viewBox: '0 0 160 160', role: 'img', 'aria-label': parts.map(p => `${p.name} ${bytes(p.bytes)}`).join(', ') }, parts.map(p => {
    // A whole circle can't be one arc
    const a = from * turn, b = Math.min(from + p.bytes / total, 1) * turn - (parts.length === 1 ? .0001 : 0), big = b - a > Math.PI ? 1 : 0; from += p.bytes / total;
    return h('path', { d: `M${at(a, R)}A${R} ${R} 0 ${big} 1 ${at(b, R)}L${at(b, r)}A${r} ${r} 0 ${big} 0 ${at(a, r)}Z`, fill: p.color, stroke: 'var(--panel)', 'stroke-width': 2, onpointerenter: () => say(p), onpointerleave: () => say() });
  }), middle, under);
  say();
  return h('section.panel.storage', {}, h('div.bar', {}, h('h2', {}, 'Replay storage'), h('span.dim', {}, 'Only admins see this')),
    h('div.sharing', {}, pie, h('div.stack', {}, h('p.left', {}, h('strong', {}, bytes(s.left)), ` left of ${bytes(s.total)}`), h('progress', { max: s.total || 1, value: s.used, 'aria-label': `${bytes(s.used)} of ${bytes(s.total)} used` }),
      h('table.shares', {}, h('thead', {}, h('tr', {}, h('th', { scope: 'col' }, `Most of it (${s.users === 1 ? '1 player' : whole(s.users) + ' players'})`), h('th', { scope: 'col' }, 'Size'))), h('tbody', {}, parts.map(p => h('tr', {}, h('th', { scope: 'row' }, h('i', { style: { background: p.color } }), p.href ? h('a', { href: p.href }, p.name) : p.name), h('td', {}, bytes(p.bytes)))))))));
}
