import { h, api, whole, percent, pp, clock, ago, difficultyTag, difficultyName, starsTag, typeTag, accuracyTag, cover, glow, mapLink, mistakes, message, pages, triangle, avatar, imageOf, shadeOf, shades, badge, playButton, go, rank, mapCard, playlistRow } from './ui.js';
import { kinds } from './progress.js';
import { profile, storageOverview } from './profile.js';
import { clans, clan, newClan, clanMap, clanTags, standing } from './clans.js';
import { eventBand, events, event, playlists, playlist, addToPlaylist, getMod, passwordForms, changePassword, awards } from './community.js';
import { rules, brokenRules, checked } from './rules.js';

const page = document.getElementById('page'), find = document.getElementById('find');
let leave = null, visit = 0;

const routes = [
  [/^\/?$/, 'home', home], [/^\/maps(?:\?.*)?$/, 'maps', maps], [/^\/players(?:\?.*)?$/, 'players', players], [/^\/player\/(\d+)(?:\?.*)?$/, 'players', player], [/^\/map\/([^/]+)\/([^/]+)\/(\w+)(?:\?.*)?$/, 'maps', map],
  [/^\/score\/(\d+)$/, 'maps', score], [/^\/watch\/(\d+)(?:\?.*)?$/, 'maps', watch], [/^\/look\/([^/]+)\/([^/]+)\/(\w+)$/, 'maps', look], [/^\/link$/, 'link', link],
  [/^\/signin(?:\?.*)?$/, 'account', signin], [/^\/account$/, 'account', account], [/^\/request$/, 'maps', request], [/^\/rules$/, 'maps', rules], [/^\/requests(?:\?.*)?$/, 'requests', requests],
  [/^\/clans$/, 'clans', clans], [/^\/clans\/new$/, 'clans', newClan], [/^\/clans\/map(?:\?.*)?$/, 'clans', clanMap], [/^\/clan\/(\d+)$/, 'clans', clan],
  [/^\/events$/, 'events', events], [/^\/event\/([\w-]+)$/, 'events', event], [/^\/playlists(?:\?.*)?$/, 'playlists', playlists], [/^\/playlist\/(\d+)$/, 'playlists', playlist], [/^\/get$/, 'get', getMod],
];

async function open() {
  const path = decodeURI(location.hash.slice(1)), mine = ++visit;
  leave?.(); leave = null;
  const [pattern, section, show] = routes.find(r => r[0].test(path)) ?? [];
  mark();
  find.search.value = section === 'maps' ? new URLSearchParams(path.split('?')[1]).get('search') ?? '' : '';
  const waiting = setTimeout(() => mine === visit && page.replaceChildren(message('Loading…')), 250);
  let content, title;
  try {
    if (!show) throw new Error('This page doesn\'t exist.');
    ({ content, title, wide: page.className, leave } = { className: '', leave: null, ...await run(show, path.match(pattern).slice(1).map(decodeURIComponent), new URLSearchParams(path.split('?')[1])) });
  } catch (error) {
    content = message('That didn\'t work', error.message, h('button', { onclick: open }, 'Try again'));
    page.className = '';
  }
  clearTimeout(waiting);
  if (mine !== visit) { leave?.(); return; }
  document.title = title ? `${title} – HighSaber` : 'HighSaber';
  page.replaceChildren(...[content].flat().filter(Boolean));
  scrollTo(0, 0);
}
/** Which of the links on top is open. Your own profile is under your name, not under the ranking. */
function mark() {
  const path = location.hash.slice(1).split('?')[0], section = document.getElementById('me').hash === '#' + path ? 'account' : routes.find(([pattern]) => pattern.test(path))?.[1];
  document.querySelectorAll('.top [data-page]').forEach(a => a.dataset.page === section ? a.setAttribute('aria-current', 'page') : a.removeAttribute('aria-current'));
}
async function run(show, values, query) { const made = await show(...values, query); return { ...made, wide: made.wide ? 'wide' : '' }; }
addEventListener('hashchange', open);
find.addEventListener('submit', e => { e.preventDefault(); go('/maps', { search: find.search.value.trim() }); find.search.blur(); });

/** Who is signed in. Also keeps the name in the top bar right. */
async function whoAmI() {
  const state = await api('/account'), me = document.getElementById('me');
  me.textContent = state.player?.name ?? 'Sign in';
  me.href = state.player ? '#/player/' + state.player.id : '#/signin';
  mark();
  const judge = document.getElementById('judge');
  judge.hidden = !state.roles?.ranker;
  judge.textContent = state.openRequests ? `Requests (${whole(state.openRequests)})` : 'Requests';
  return state;
}

const tabs = (options, chosen, href) => h('div.tabs', {}, options.map(([key, name]) => h('a', { href: href(key), 'aria-current': key === chosen && 'true' }, name)));

// ---- pages ----

async function home() {
  const [{ counts, plays, batches, rerank, storage }, { maps: fresh }, all, [next]] = await Promise.all([api('/home'), api('/maps?sort=new'), api('/players'), api('/events')]);
  return { content: [
    h('section.welcome', {}, h('div', {}, h('h1', {}, 'Every map counts'),
      h('p', {}, 'Play any map from BeatSaver. HighSaber keeps your replay and shows you what cost you points. Ranked maps give PP, and you can request the ones you want ranked.'),
      h('div.line', {}, h('a.button.primary', { href: '#/get' }, 'Get the mod'), h('a.button', { href: '#/link' }, 'Link headset'), h('a.button', { href: '#/maps' }, 'Browse maps')),
      h('dl.counts', {}, [['Ranked maps', counts.maps], ['Difficulties', counts.difficulties], ['Players', counts.players], ['Plays', counts.plays]].map(([name, n]) => h('div', {}, h('dt', {}, name), h('dd', {}, whole(n)))))),
      h('img', { src: 'logo.webp', alt: '', width: 560, height: 560 })),
    eventBand(next), batchLine(batches), rerankLine(rerank), storageOverview(storage),
    h('div.split', {},
      h('div.main', {}, h('div.bar', {}, h('h2', {}, 'Just rated'), h('a.more', { href: '#/maps?sort=new' }, 'All maps')), fresh.length ? h('ul.cards', {}, fresh.filter((one, i) => fresh.findIndex(f => f.map.hash === one.map.hash) === i).slice(0, 8).map(mapCard)) : message('No maps yet', 'Ranked maps show up here with their stars.')),
      h('aside', {}, h('section.panel', {}, h('div.bar', {}, h('h2', {}, 'Top players'), h('a.more', { href: '#/players' }, 'Ranking')),
        all.length ? h('ol.top5', {}, all.slice(0, 5).map(p => h('li', {}, rank(p.rank), avatar(p.id, p.name, p.look), h('a', { href: '#/player/' + p.id }, p.name), h('strong', {}, pp(p.pp))))) : h('p.dim', {}, 'Link a headset to be the first.')))),
    plays.length > 0 && h('section.main', {}, h('h2', {}, 'Latest plays'), h('ul.rows', {}, plays.map(s => playRow(s, s.playerName)))),
  ] };
}

const batchLine = b => b && b.state !== 'done' && h('section.panel.batches', { role: 'status' },
  h('p', {}, h('strong', {}, b.first === 0 ? 'Rating all of BeatLeader\'s ranked maps' : `Rating BeatLeader's ranked batches ${b.first} to ${b.last}`), h('span.dim', {}, b.total === 0 ? 'Getting the list…' : `${b.state === 'waiting' ? 'Paused, goes on in a few minutes' : b.batch === 0 ? 'Maps from before the batches' : b.batch === 2147483647 ? 'Vivify maps' : b.batch > b.last ? 'Maps added by link' : `Batch ${b.batch}`}, ${whole(b.done)} of ${whole(b.total)} difficulties done`)),
  h('progress', { max: b.total || 1, value: b.done, 'aria-label': 'Difficulties done' }));

const rerankText = r => `${r.step === 'maps' ? 'Measuring every map again' : 'Working out the new PP'}, ${whole(r.done)} of ${whole(r.total)} difficulties done`;
const rerankLine = r => r && h('section.panel.batches', { role: 'status' }, h('p', {}, h('strong', {}, 'Re-ranking'), h('span.dim', {}, rerankText(r))), h('progress', { max: r.total || 1, value: r.done, 'aria-label': 'Difficulties done' }));

const sorts = [['recent', 'Latest plays'], ['new', 'Just rated'], ['stars', 'Hardest'], ['easiest', 'Easiest'], ['played', 'Most players']];
const difficulties = ['Easy', 'Normal', 'Hard', 'Expert', 'ExpertPlus'];

async function maps(query) {
  const at = +(query.get('page') ?? 1), chosen = Object.fromEntries(['search', 'sort', 'difficulty', 'from', 'to', 'played'].map(k => [k, query.get(k) ?? '']).filter(([, v]) => v));
  const [found, { batches }] = await Promise.all([api('/maps?' + new URLSearchParams({ ...chosen, page: at })), api('/home')]);
  const filter = change => go('/maps', Object.fromEntries(Object.entries({ ...chosen, ...change }).filter(([, v]) => v)));
  const stars = (key, name) => h('label', {}, name, h('input', { type: 'number', min: 0, max: 30, step: .5, value: chosen[key] ?? '', inputmode: 'decimal', onchange: e => filter({ [key]: e.target.value }) }));
  const wide = matchMedia('(min-width: 900px)').matches, filtered = Object.keys(chosen).some(k => k !== 'sort');
  return { title: 'Maps', content: h('div.split', {},
    h('div.main', {}, h('div.bar', {}, h('h1', {}, chosen.search ? `Maps matching “${chosen.search}”` : 'Maps'), h('span.dim', {}, found.total === 1 ? '1 difficulty' : whole(found.total) + ' difficulties'), h('a.button', { href: '#/request' }, 'Requested maps'), h('a.button', { href: '#/rules' }, 'Ranking rules')),
      batchLine(batches),
      found.maps.length ? h('ul.cards', {}, found.maps.map(mapCard)) : filtered ? message('No map matches', 'Try fewer letters or a wider range of stars.', h('a.button', { href: '#/maps' }, 'Clear filters'))
        : message('No maps yet', 'Link your headset, then play any map. It shows up here.', h('a.button.primary', { href: '#/link' }, 'Link headset')),
      pages(at, found.pageSize, found.total, p => go('/maps', { ...chosen, page: p }))),
    h('aside', {}, h('details.panel.filters', { open: wide }, h('summary', {}, 'Sort and filter'),
      h('label', {}, 'Sort by', h('select', { onchange: e => filter({ sort: e.target.value }) }, sorts.map(([key, name]) => h('option', { value: key, selected: key === (chosen.sort ?? 'recent') }, name)))),
      h('fieldset', {}, h('legend', {}, 'Difficulty'), h('div.line', {}, difficulties.map(d => h('button.chip', { type: 'button', 'aria-pressed': String(chosen.difficulty === d), onclick: () => filter({ difficulty: chosen.difficulty === d ? '' : d }) }, difficultyName(d))))),
      h('div.pair', {}, stars('from', 'Stars from'), stars('to', 'Stars to')),
      h('label.check', {}, h('input', { type: 'checkbox', checked: chosen.played === 'true', onchange: e => filter({ played: e.target.checked ? 'true' : '' }) }), 'Only maps with plays'),
      filtered && h('a.button', { href: '#/maps' }, 'Clear filters')))) };
}

async function players(query) {
  const all = await api('/players'), by = { pp: p => p.pp, accuracy: p => p.accuracy, best: p => p.topPp, plays: p => p.plays }, sort = by[query.get('sort')] ? query.get('sort') : 'pp';
  const sorted = [...all].sort((a, b) => by[sort](b) - by[sort](a) || a.rank - b.rank);
  const head = (key, name, extra) => h('a.right' + (extra ? '.extra' : ''), { href: '#/players?sort=' + key, 'aria-current': key === sort && 'true' }, name);
  return { title: 'Ranking', content: [h('div.bar', {}, h('h1', {}, 'Ranking'), h('span.dim', {}, all.length === 1 ? '1 player' : whole(all.length) + ' players')),
    all.length ? h('div.table', {}, h('div.row.player.head', {}, h('span', {}, 'Rank'), h('span'), h('span', {}, 'Player'), head('plays', 'Plays', true), h('span.right.extra', {}, 'Ranked maps'), head('accuracy', 'Average accuracy', true), head('best', 'Best play', true), head('pp', 'PP')),
      h('ul.rows', {}, sorted.map(p => h('li.row.player', {}, rank(p.rank), avatar(p.id, p.name, p.look), h('div.title', {}, h('a', { href: '#/player/' + p.id }, p.name), badge(p.badge), clanTags(p.clans)),
        h('span.right.extra', {}, whole(p.plays)), h('span.right.extra', {}, whole(p.ranked)), h('span.right.extra', {}, p.ranked ? percent(p.accuracy) : '–'), h('span.right.extra', {}, p.ranked ? pp(p.topPp) : '–'), h('span.tag.pp', {}, pp(p.pp))))))
    : message('No players yet', 'Sign in or link a headset to be the first.', h('a.button.primary', { href: '#/link' }, 'Link headset'))] };
}

function player(id, query) { return profile(id, query, { playRow, tabs, blockButton, rolesForm, banForm }); }

const endings = { failed: 'Failed', quit: 'Quit', restart: 'Restarted' }, ended = s => (endings[s.ending] ?? 'Failed') + (s.reached > 0 ? ` at ${Math.round(s.reached * 100)}%` : '');
const result = s => s.failed ? h('span.tag.wrong', { title: 'How much of the map was played' }, ended(s)) : s.state === 'ranked' ? h('span.tag.pp', {}, pp(s.pp)) : h('span.tag.dim', {}, s.state === 'pending' ? 'Rating…' : 'Unranked');
const playRow = (s, by) => h('li.row.play', {}, cover(s.cover),
  h('div', {}, h('div.title', {}, h('a', { href: '#/score/' + s.id }, s.song || s.hash)), h('div.sub', {}, [by, difficultyName(s.difficulty), s.state === 'ranked' && s.stars.toFixed(2) + '★', s.modifiers.replaceAll(',', ' '), ago(s.setAt)].filter(Boolean).join(', '))),
  h('span.right.extra', {}, mistakes(s)), accuracyTag(s.accuracy), result(s), h('span.right.dim.extra', {}, whole(s.baseScore)), playButton(s));

/** On the page of a map that isn't ranked yet. */
function notRequested(m, request) {
  const says = { open: `${request?.count === 1 ? '1 player has' : whole(request?.count ?? 0) + ' players have'} asked for it. A rank admin decides.`, approved: 'It is approved and gets ranked with the next monthly batch.', declined: 'The request for it was declined.' }[request?.state];
  const text = h('span', {}, says ?? 'Request it, and a rank admin decides. Scores set before then get their PP once it is ranked.');
  const button = !request?.mine && request?.state !== 'declined' && h('button.primary', { onclick: async () => {
    button.disabled = true;
    try { const { count } = await askFor({ hash: m.hash }); text.textContent = count === 1 ? 'Requested. You are the first to ask for it.' : `Requested. ${whole(count)} players have asked for it.`; button.remove(); }
    catch (error) { if (error.status === 401) { location.hash = '/signin'; return; } text.textContent = error.message; button.disabled = false; }
  } }, 'Request ranking');
  return message('This map isn\'t ranked yet', null, text, button || '');
}

/** Every run of the one who looks, under the leaderboard. Loads more on request. */
function ownRuns(m) {
  const list = h('ul.rows'), more = h('button', { onclick: () => load() }, 'Show more'), box = h('section.stack.attempts', { hidden: true }, h('h2', {}, 'Your attempts'), list, more);
  let at = 0;
  const load = async () => {
    more.disabled = true;
    try {
      const got = await api(`/attempts/${encodeURIComponent(m.hash)}/${encodeURIComponent(m.mode)}/${m.difficulty}?page=${++at}`);
      list.append(...got.scores.map(s => h('li.row.attempt', {}, h('div', {}, h('div.title', {}, h('a', { href: '#/score/' + s.id }, ago(s.setAt))), h('div.sub', {}, [whole(s.baseScore), s.modifiers.replaceAll(',', ' ')].filter(Boolean).join(', '))), h('span.right.extra', {}, mistakes(s)), accuracyTag(s.accuracy), result(s), playButton(s))));
      box.hidden = !list.children.length;
      more.hidden = !got.more;
    } catch (error) { at--; if (error.status !== 401) more.textContent = 'Try again'; }
    more.disabled = false;
  };
  load();
  return box;
}

async function map(hash, mode, difficulty, query) {
  const at = +(query.get('page') ?? 1), kind = query.get('kind') ?? '', scope = query.get('scope') ?? '';
  const board = await api(`/leaderboard/${encodeURIComponent(hash)}/${encodeURIComponent(mode)}/${difficulty}?` + new URLSearchParams({ page: at, kind, scope })), m = board.map, none = m.ratings.none;
  const speeds = [['SS', 'Slower'], ['FS', 'Faster'], ['SF', 'Super fast']].filter(([key]) => m.ratings[key]);
  const pick = (label, key, chosen, options) => h('label.inline', {}, label, h('select', { onchange: e => go(mapLink(m).slice(1), Object.fromEntries(Object.entries({ kind, scope, [key]: e.target.value }).filter(([, v]) => v))) }, options.map(([value, name]) => h('option', { value, selected: value === chosen }, name))));
  const text = [m.song.author, m.song.mapper && 'mapped by ' + m.song.mapper].filter(Boolean).join(', ');
  return { title: m.song.name, content: h('div.split.board', {},
    h('div.main', {},
      h('div.levels', { role: 'group', 'aria-label': 'Difficulties' }, board.others.map(o => h('a', { href: mapLink({ ...m, ...o }), 'aria-current': o.mode === m.mode && o.difficulty === m.difficulty && 'true' }, difficultyName(o.difficulty) + (o.mode === 'Standard' ? '' : ' ' + o.mode), h('span', {}, o.state === 'ranked' ? o.stars.toFixed(2) + '★' : 'Unranked')))),
      m.state === 'unrequested' ? board.broken ? brokenRules(board.broken) : notRequested(m, board.request) : board.broken ? brokenRules(board.broken) : m.state !== 'ranked' && message(m.state === 'pending' ? 'Waiting for BeatSaver' : 'This map is unranked', m.state === 'pending' ? 'The map is rated as soon as BeatSaver can be reached. The scores are safe.' : 'It isn\'t on BeatSaver, or it is too short to rate.'),
      (board.total > 0 || kind || scope) && h('div.line', {}, pick('Scores', 'scope', scope, [['', 'Everyone'], ['friends', 'Friends'], ['clan', 'My clans']]), pick('Runs', 'kind', kind, [['', 'All runs'], ['nomods', 'No modifiers'], ['nopause', 'No pauses'], ['scpm', 'Small notes and pro mode']])),
      h('ul.rows', {}, board.scores.map(s => h('li.row.score', {}, rank(s.rank), avatar(s.playerId, s.playerName, board.looks[s.playerId]), h('div', {}, h('div.title', {}, h('a', { href: '#/score/' + s.id }, s.playerName), badge(board.badges[s.playerId]), clanTags(board.clans[s.playerId])), h('div.sub', {}, [s.modifiers.replaceAll(',', ' '), ago(s.setAt)].filter(Boolean).join(', '))),
        h('span.right.extra', {}, mistakes(s)), accuracyTag(s.accuracy), result(s), h('span.right.dim.extra', {}, whole(s.baseScore)), playButton(s)))),
      board.total === 0 && (kind || scope) && message('No such scores yet', scope === 'friends' ? 'Add friends on their profiles to compare with them.' : 'Choose other runs or players above.'),
      board.total === 0 && !kind && !scope && message('Nobody has cleared this yet', m.state === 'ranked' ? 'Its stars are ready. The first clear takes rank 1.' : 'The first clear shows up here.'),
      pages(at, board.pageSize, board.total, p => go(mapLink(m).slice(1), { ...kind && { kind }, ...scope && { scope }, page: p })), ownRuns(m)),
    h('aside', {}, h('section.panel.song', {}, glow(m.song.cover), cover(m.song.cover), h('h1', {}, m.song.name || m.hash), h('p.dim', {}, text),
        h('div.line', {}, starsTag(m.stars, m.state), typeTag(m.type), difficultyTag(m.difficulty, m.mode)), none && triangle(none),
        h('dl.figures', {}, m.notes > 0 && figure('Notes', whole(m.notes)), m.njs > 0 && figure('Jump speed', m.njs), m.song.bpm > 0 && figure('BPM', Math.round(m.song.bpm)), m.song.duration > 0 && figure('Length', clock(m.song.duration))),
        h('a.button', { href: `#/look/${m.hash}/${encodeURIComponent(m.mode)}/${m.difficulty}` }, 'Preview map'), m.state === 'ranked' && addToPlaylist(m),
        /^[0-9a-f]{1,8}$/i.test(m.song.key) && h('a.button', { href: 'https://beatsaver.com/maps/' + m.song.key, target: '_blank', rel: 'noreferrer' }, 'Open on BeatSaver')),
      standing(board.standing),
      m.modifiers && h('section.panel', {}, h('h2', {}, 'Modifiers here'), h('dl.figures', {}, Object.entries(m.modifiers).map(([key, v]) => figure(modifierNames[key], '+' + (v * 100).toFixed(1) + '%'))), h('p.dim', {}, 'Extra PP, worked out from how fast, dense and varied this map is. With several, the largest counts in full, the next half and so on.')),
      none && h('section.panel', {}, h('h2', {}, 'How PPv0.1 rates it'),
        h('dl.figures', {}, figure('BeatLeader v4.1', none.baseStars.toFixed(2) + '★'), figure('With patterns and objects', none.stars.toFixed(2) + '★'),
          none.stamina > 0 && figure('Stamina', none.stamina.toFixed(2)), none.length > 0 && figure('Song length', none.length.toFixed(2)),
          speeds.map(([key, name]) => figure(name, m.ratings[key].stars.toFixed(2) + '★'))),
        h('p.dim', {}, patternText(none)), objectText(none.objects) && h('p.dim', {}, objectText(none.objects))))) };
}

const modifierNames = { GN: 'Ghost notes', PM: 'Pro mode', DA: 'Disappearing arrows', SC: 'Small notes', SA: 'Strict angles' };
const figure = (name, value) => h('div', {}, h('dt', {}, name), h('dd', {}, value));
function patternText(rating) {
  const moves = [['Pass', rating.adjustment.pass], ['Tech', rating.adjustment.tech], ['Acc', rating.adjustment.acc]].filter(([, v]) => Math.abs(v) >= .005).map(([n, v]) => `${n} ${v > 0 ? '+' : '−'}${Math.abs(v * 100).toFixed(1)}%`);
  const p = rating.patterns, share = v => Math.round(v * 100) + '%';
  return `${share(p.crossover)} crossovers, ${share(p.rhythm)} rhythm changes, ${share(p.repetition)} repeated swings. ` + (moves.length ? `The patterns change ${moves.join(', ')}.` : 'These patterns are typical, so nothing changes.');
}

/** Decor isn't listed: it changes nothing. */
function objectText(o) {
  if (!o) return '';
  const some = [[o.bottomResets, 'bottom reset'], [o.topResets, 'top reset'], [o.bombObstacles, 'bomb in the way', 'bombs in the way'], [o.ducks, 'duck wall'], [o.jumps, 'jump wall'], [o.inside, 'wall to stand in', 'walls to stand in'], [o.wallObstacles, 'wall to dodge', 'walls to dodge']]
    .filter(([n]) => n > 0).map(([n, one, many = one + 's']) => `${whole(n)} ${n === 1 ? one : many}`);
  if (o.arcNotes > 0) some.push(`${o.arcNotes === 1 ? '1 note on an arc,' : whole(o.arcNotes) + ' notes on arcs, each'} worth ${Math.round(o.arcWorth * 100)}% of a normal one`);
  return some.length ? some.join(', ') + '.' : '';
}

async function score(id) {
  const { score: s, map: m, replay, bsrp, graph, hits, accuracy, mistakes: wrong, more, win } = await api('/scores/' + id), me = await api('/account');
  const own = me.player?.id === s.playerId;
  const name = () => h('h2', {}, 'Ayva');
  const coach = h('section.panel', {}, name());
  const saved = await api(`/scores/${id}/coach`).catch(() => null);
  const show = report => coach.replaceChildren(name(), ...coaching(report));
  if (saved) show(saved);
  else {
    const button = h('button.primary', { style: { justifySelf: 'start' }, onclick: async () => {
      button.disabled = true; button.textContent = 'Ayva is looking at your swings…';
      try { show(await api(`/scores/${id}/coach`, { method: 'POST' })); }
      catch (error) { button.disabled = false; button.textContent = 'Ask Ayva'; failed.textContent = error.message; }
    } }, 'Ask Ayva'), failed = h('p.wrong', { role: 'status' });
    coach.append(h('p.dim', {}, 'Ayva, the Assistant for Your VR Accuracy, finds what cost you points in this run, from the replay, the map and your other plays.'), button, failed);
  }
  return { title: `${s.playerName} on ${s.song}`, content: [
    h('section.hero', {}, glow(s.cover), cover(s.cover), h('div.what', {}, h('h1', {}, h('a', { href: mapLink(s) }, s.song || s.hash)),
      h('div.line', {}, difficultyTag(s.difficulty, s.mode), starsTag(s.stars, s.state), h('a', { href: '#/player/' + s.playerId }, s.playerName), clanTags(more.clans), h('span.dim', {}, ago(s.setAt))),
      replay && h('div.line', {}, h('a.button.primary', { href: '#/watch/' + s.id }, 'Watch replay'), bsrp && h('a.button', { href: `/api/scores/${s.id}/replay.bsrp`, download: true }, 'Save BSRP'), h('a.button', { href: `/api/scores/${s.id}/replay.bsor`, download: true }, 'Save BSOR'), own && !s.failed && toggle(more.pinned, 'Pin to profile', 'Unpin', `/scores/${s.id}/pin`)))),
    replay && more.removal != null && removal(s.id, more.removal),
    h('section.panel', {}, h('dl.figures', {}, s.failed ? figure('Result', ended(s)) : figure('Rank', '#' + s.rank), figure('Accuracy', percent(s.accuracy)), s.pp > 0 && figure('PP', pp(s.pp)), figure('Score', whole(s.baseScore)), figure('Missed', s.misses),
      figure('Bad cuts', s.badCuts), figure('Bombs', s.bombs), figure('Max combo', whole(s.maxCombo)), figure('Pauses', s.pauses), s.modifiers && figure('Modifiers', s.modifiers.replaceAll(',', ' ')),
      more.fcPp > s.pp + .005 && figure('PP without mistakes', pp(more.fcPp)), more.metrics?.fcAccuracy > s.accuracy + .00005 && figure('Accuracy without mistakes', percent(more.metrics.fcAccuracy)), more.metrics?.streak > 0 && figure('115 streak', whole(more.metrics.streak)),
      win?.jumpDistance > 0 && figure('Jump distance', win.jumpDistance.toFixed(1) + ' m'), win?.averageHeight > 0 && figure('Player height', win.averageHeight.toFixed(2) + ' m'), more.watched > 0 && figure('Replay watched', more.watched === 1 ? 'Once' : whole(more.watched) + ' times')),
      more.bonus > 0 && s.pp > 0 && h('p.dim', {}, `The modifiers add ${(more.bonus * 100).toFixed(1)}% PP on this map.`),
      s.pp > 0 && h('p.dim', {}, kinds.map(([key, name]) => `${name} ${pp(s[key + 'Pp'])}`).join(', ') + '.'),
      s.pausePenalty > 0 && h('p.dim', {}, `${s.pausePenalty + 5} pauses took 20 seconds or longer. Five are free, the others cost 1% of the score each: ${s.pausePenalty}% here.`),
      s.pp > 0 && s.modifiers.split(',').includes('NF') && h('p.dim', {}, 'No Fail saved this run, so it is worth 10% of its PP.'),
      s.imported && h('p.dim', {}, replay ? 'Played with BeatLeader. The stars, PP and rank are HighSaber\'s.' : 'Played with BeatLeader, which has no replay of it to show here. The stars, PP and rank are HighSaber\'s.')),
    graph && h('section.panel', {}, h('h2', {}, 'Accuracy through the song'), accuracyGraph(graph, wrong),
      wrong.length > 0 && h('div.legend', {}, [['miss', 'Missed'], ['bad', 'Bad cut'], ['bomb', 'Bomb']].filter(([k]) => wrong.some(w => w.kind === k)).map(([k, name]) => h('span', {}, h('i', { style: { background: kindColor[k] } }), name))),
      replay && wrong.length > 0 && h('div.moments', {}, h('span.dim', {}, 'Watch from'), moments(wrong).map(w => h('a.chip', { href: `#/watch/${s.id}?t=${Math.max(0, Math.floor(w.time - 3))}`, title: kindName[w.kind] }, h('i', { style: { background: kindColor[w.kind] } }), clock(w.time))))),
    h('div.two', {}, accuracy && hands(hits, accuracy), accuracy && gridPanel(accuracy.gridAcc), h('section.panel', {}, h('h2', {}, 'Equipment'), h('dl.figures', {}, figure('Headset', s.hmd || 'Unknown'), figure('Controllers', s.controller || 'Unknown')))),
    replay && coach,
  ] };
}

/** A button that is on or off on the server. */
function toggle(on, turnOn, turnOff, path, changed) {
  const button = h('button', { type: 'button', onclick: async () => {
    button.disabled = true;
    try { await api(path, { method: on ? 'DELETE' : 'PUT' }); on = !on; button.textContent = on ? turnOff : turnOn; changed?.(on); } catch (error) { button.textContent = error.message; }
    button.disabled = false;
  } }, on ? turnOff : turnOn);
  return button;
}
/** For rank admins. */
function removal(id, on) {
  const text = h('span', { role: 'status' }), say = on => { text.textContent = on ? 'This replay is removed when the next batch comes out. The score stays.' : 'Rank admins can have this replay removed when the next batch comes out. The score stays.'; };
  say(on);
  return h('section.panel.judging', {}, text, toggle(on, 'Remove replay with next batch', 'Keep replay', `/scores/${id}/removal`, say));
}

/** Average cut for each place a note can be in, as seen by the player. */
function gridPanel(grid) {
  if (!grid?.some(v => v > 0)) return null;
  const seen = grid.filter(v => v > 0), low = Math.min(...seen, 108), at = (row, column) => grid[row * 4 + column];
  return h('section.panel', {}, h('h2', {}, 'Where you cut best'), h('div.cuts', { role: 'img', 'aria-label': 'Average cut by position. ' + [2, 1, 0].map(row => ['Top', 'Middle', 'Bottom'][2 - row] + ' row: ' + [0, 1, 2, 3].map(c => at(row, c) > 0 ? at(row, c).toFixed(1) : 'no notes').join(', ')).join('. ') },
    [2, 1, 0].flatMap(row => [0, 1, 2, 3].map(c => { const v = at(row, c), share = (v - low) / (115 - low); return h('span', { style: v > 0 ? { background: `color-mix(in oklab, var(--raised), #b93aff ${Math.round(15 + share * 75)}%)` } : {} }, v > 0 ? v.toFixed(1) : '–'); }))), h('p.dim', {}, 'Average points out of 115 for notes in each place.'));
}

function hands(hits, a) {
  const parts = c => c?.length === 3 ? c.map(v => v.toFixed(1)).join(' / ') : '–';
  const rows = [['Average cut', a.accLeft.toFixed(2), a.accRight.toFixed(2)], ['Before, centre, after', parts(a.leftAverageCut), parts(a.rightAverageCut)], ['Time dependence', a.leftTimeDependence.toFixed(2), a.rightTimeDependence.toFixed(2)], ['Before the cut', percent(a.leftPreswing), percent(a.rightPreswing)], ['After the cut', percent(a.leftPostswing), percent(a.rightPostswing)],
    ['Missed', hits.leftMiss, hits.rightMiss], ['Bad cuts', hits.leftBadCuts, hits.rightBadCuts], ['Timing', (hits.leftTiming * 1000).toFixed(0) + ' ms', (hits.rightTiming * 1000).toFixed(0) + ' ms']];
  return h('section.panel', {}, h('h2', {}, 'Each hand'), h('table.hands', {}, h('thead', {}, h('tr', {}, h('td'), h('th.l', { scope: 'col' }, 'Left'), h('th.r', { scope: 'col' }, 'Right'))),
    h('tbody', {}, rows.map(([name, l, r]) => h('tr', {}, h('th', { scope: 'row' }, name), h('td', {}, String(l)), h('td', {}, String(r)))))));
}

const kindName = { miss: 'Missed', bad: 'Bad cut', bomb: 'Bomb' };
// Mistakes close together are one moment to watch
const moments = wrong => wrong.filter((w, i) => i === 0 || w.time - wrong[i - 1].time > 3).slice(0, 12);
const kindColor = { miss: '#ff8b7a', bad: '#ffd76a', bomb: '#8fc7ff' };
function accuracyGraph(graph, wrong) {
  const W = 1000, H = 190, left = 0, bottom = 24, top = 8;
  const values = graph.slice(1).filter(v => v > 0), low = Math.max(0, Math.floor((Math.min(...values.slice(Math.min(10, values.length >> 2)), .99) - .01) * 50) / 50), end = Math.max(1, graph.length - 1);
  // Nothing to show before the first note
  const first = Math.max(0, graph.findIndex(v => v > 0 && v < 1) - 1);
  const x = t => left + t / end * (W - left - 6), y = v => top + (1 - (Math.max(low, Math.min(1, v)) - low) / (1 - low)) * (H - top - bottom);
  const grid = [0, .5, 1].map(p => low + (1 - low) * p);
  const cursor = h('line', { y1: top, y2: H - bottom, stroke: '#fff8', visibility: 'hidden' }), label = h('text', { y: 20, fill: '#fff', 'font-size': 15, 'font-weight': 600 });
  // Drawn at its real width, so text and lines aren't stretched
  const svg = h('svg.graph', { viewBox: `0 0 ${W} ${H}`, preserveAspectRatio: 'none', role: 'img', 'aria-label': `Accuracy from ${percent(graph[Math.min(10, end)] ?? 0)} to ${percent(graph.at(-1) ?? 0)}, ${wrong.length} mistakes` },
    grid.map(v => [h('line', { x1: 0, x2: W, y1: y(v), y2: y(v), stroke: '#3f2b55' }), h('text', { x: 0, y: y(v) + (v === grid[2] ? 14 : -4), fill: '#b9a6cc', 'font-size': 13 }, (v * 100).toFixed(low > .9 ? 1 : 0) + '%')]),
    wrong.map(w => h('line', { x1: x(w.time), x2: x(w.time), y1: H - bottom - 14, y2: H - bottom, stroke: kindColor[w.kind], 'stroke-width': 2 })),
    h('path', { d: graph.map((v, i) => i < first ? '' : (i > first ? 'L' : 'M') + x(i).toFixed(1) + ' ' + y(v || graph.find(g => g > 0) || 0).toFixed(1)).join(''), fill: 'none', stroke: '#ff4dff', 'stroke-width': 2.5, 'vector-effect': 'non-scaling-stroke', 'stroke-linejoin': 'round' }),
    [0, .25, .5, .75, 1].map(p => h('text', { x: x(end * p), y: H - 6, 'text-anchor': p === 0 ? 'start' : p === 1 ? 'end' : 'middle', fill: '#b9a6cc', 'font-size': 13 }, clock(end * p))), cursor, label);
  svg.addEventListener('pointermove', e => {
    const box = svg.getBoundingClientRect(), t = Math.max(0, Math.min(end, Math.round(((e.clientX - box.left) / box.width * W - left) / (W - left - 6) * end)));
    cursor.setAttribute('x1', x(t)); cursor.setAttribute('x2', x(t)); cursor.setAttribute('visibility', 'visible');
    label.textContent = `${clock(t)}  ${percent(graph[t])}`;
    const place = x(t) + (t > end * .8 ? -8 : 8), squash = W / box.width; label.setAttribute('x', place); label.setAttribute('transform', `translate(${place} 0) scale(${squash} 1) translate(${-place} 0)`); label.setAttribute('text-anchor', t > end * .8 ? 'end' : 'start');
  });
  svg.addEventListener('pointerleave', () => { cursor.setAttribute('visibility', 'hidden'); label.textContent = ''; });
  const fit = new ResizeObserver(([entry]) => { const scale = entry.contentRect.width / W; if (scale > 0) svg.querySelectorAll('text').forEach(t => { const at = t.getAttribute('x') ?? 0; t.setAttribute('transform', `translate(${at} 0) scale(${1 / scale} 1) translate(${-at} 0)`); }); });
  fit.observe(svg);
  return svg;
}

function coaching(r) {
  const degrees = v => v == null ? '' : Math.round(v) + '°';
  return [
    r.advice ? h('p.advice', {}, r.advice) : null,
    r.advice ? h('p.dim', {}, 'Ayva runs on this server and can be wrong. The measurements below are exact.') : h('p.dim', {}, 'Measured from your replay. When Ayva\'s model is on, you also get tips in plain words.'),
    h('ul.findings', {}, r.findings.map(f => h('li', {}, h('strong', {}, f.title), h('span.dim', {}, f.detail + (f.time != null ? ` First at ${clock(f.time)}.` : '')), h('div', {}, f.advice)))),
    r.detailed && r.mistakes.length > 0 && h('details', {}, h('summary', {}, `Saber angles around ${r.mistakes.length === 1 ? 'the mistake' : `all ${r.mistakes.length} mistakes`}`), r.mistakes.map(m => h('div', { style: { marginTop: '14px' } },
      h('strong', {}, `${clock(m.time)} ${m.saber} ${m.kind}, ${m.direction}${m.reasons.length ? ` (${m.reasons.join(', ')})` : ''}`),
      h('div.scroll', {}, h('table.sabers', {}, h('thead', {}, h('tr', {}, ['Note', 'Off the arrow', 'Pitch', 'Yaw', 'Roll', ...m.kind === 'miss' ? [] : ['Right (m)', 'Up (m)', 'Forward (m)']].map(t => h('th', { scope: 'col' }, t)))),
        h('tbody', {}, m.sabers.map(s => h('tr' + (s.step === 0 ? '.here' : ''), {}, h('td', {}, s.step === 0 ? 'Mistake' : s.step < 0 ? `${-s.step} before` : `${s.step} after`), [s.swingOff, s.pitch, s.yaw, s.roll].map(v => h('td', {}, degrees(v))), (s.position ?? []).map(v => h('td', {}, v.toFixed(2)))))))))))
  ].filter(Boolean);
}

/** HyperViewer, over the whole page. */
const viewer = (settings, title) => h('div.watch', {}, h('iframe.viewer', { src: 'hyperviewer/index.html?' + new URLSearchParams(settings), title, allow: 'fullscreen; autoplay' }), h('p.dim', {}, 'Turn your phone sideways for a bigger picture.'));

// HyperViewer asks for the whole window where a browser has no full screen for it
addEventListener('message', e => {
  const frame = document.querySelector('iframe.viewer');
  if (e.origin === location.origin && frame && e.source === frame.contentWindow && e.data?.hyperviewer === 'fill') frame.classList.toggle('filled', e.data.on === true);
});

async function watch(id, query) {
  const { score } = await api('/scores/' + id), title = `Replay: ${score.song}`;
  return { title, wide: true, content: viewer({ score: id, ...(+query.get('t') > 0 && { t: +query.get('t') }) }, `${title}, played by ${score.playerName}`) };
}

async function look(hash, mode, difficulty) {
  const { map: m } = await api(`/leaderboard/${encodeURIComponent(hash)}/${encodeURIComponent(mode)}/${difficulty}`), title = `Preview: ${m.song.name || m.hash}`;
  return { title, wide: true, content: viewer({ map: m.hash, mode: m.mode, difficulty: m.difficulty }, title) };
}

async function link() {
  const state = await api('/link');
  if (!state.player && !state.allowed && !state.key) return { title: 'Link headset', content: [h('h1', {}, 'Link a headset'), message('Sign in to link your headset', 'Its scores then go to your player.', h('a.button.primary', { href: '#/signin' }, 'Sign in'))] };
  const status = h('p', { role: 'status' }), code = h('input.code', { name: 'code', required: true, maxlength: 6, autocomplete: 'off', spellcheck: 'false' }),
    name = state.player ? null : h('input', { name: 'name', required: true, maxlength: 40, autocomplete: 'nickname' }), key = state.player || state.allowed ? null : h('input', { type: 'password', name: 'key', required: true, autocomplete: 'current-password' });
  const button = h('button.primary', {}, 'Link headset');
  const form = h('form', { onsubmit: async e => {
    e.preventDefault(); button.disabled = true; status.className = ''; status.textContent = '';
    try {
      const done = await api('/link/approve', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: code.value, name: name?.value, key: key?.value }) });
      status.textContent = `Headset linked. Its scores go to ${done.name}.`; code.value = '';
    } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    button.disabled = false;
  } }, h('label', {}, 'Code from the headset', code), name ? h('label', {}, 'Player name', name) : h('p.dim', {}, `Scores will go to ${state.player}.`), key && h('label', {}, 'Admin key', key), button, status);
  return { title: 'Link headset', content: [h('h1', {}, 'Link a headset'), h('div.two', {}, h('section.panel', {}, form), h('section.panel', {}, h('h2', {}, 'In the headset'),
    h('ol', {}, h('li', {}, 'Open Beat Saber and press HighSaber in the left menu.'), h('li', {}, 'Press Link headset. A code appears.'), h('li', {}, state.player ? 'Type the code here.' : 'Type the code here with your player name.')),
    !state.player && h('p.dim', {}, 'Use the same name again to link a second headset to the same player.'),
    state.addresses.length > 0 && h('p.dim', {}, `If the headset can't find this PC, type this address in the mod: ${state.addresses.join(' or ')}`)))] };
}

const providerNames = [['steam', 'Steam', 'steam'], ['beatLeader', 'BeatLeader', 'beatleader']];
const problems = {
  cancelled: 'You cancelled it. Nothing was changed.',
  refused: 'The answer didn\'t match this sign-in. Try again from this page.',
  unreachable: 'Steam or BeatLeader can\'t be reached right now. Try again in a few minutes.',
  address: 'Sign-in isn\'t set up for this address yet. The owner has to enter it as PublicUrl in HighSaber\'s settings.',
  missing: 'This way to sign in isn\'t set up on this server.',
};

async function signin(query) {
  const { player: me, providers } = await whoAmI(), until = +query.get('until'), problem = query.get('problem') === 'banned' ? `This account is banned${until ? ' until ' + new Date(until * 1000).toLocaleString('en', { dateStyle: 'long', timeStyle: 'short' }) : ''}.` : problems[query.get('problem')];
  if (me && !problem) { location.replace('#/account'); return { content: null }; }
  return { title: 'Sign in', content: [h('h1', {}, 'Sign in'), problem && message('That didn\'t work', problem),
    h('section.panel.stack', {}, h('p', {}, 'Your BeatLeader plays come with you. HighSaber gives them its own stars, PP and ranks.'),
      h('div.line', {}, providerNames.filter(([key]) => providers[key]).map(([, name, path]) => h('a.button.primary', { href: `/auth/${path}/start` }, 'Sign in with ' + name))),
      h('p.dim', {}, 'With Steam, this works if BeatLeader knows your Steam account. HighSaber never sees your password there.')),
    passwordForms(async () => { await whoAmI(); location.hash = '/account'; })] };
}

/** Cuts the middle out of a picture and makes it small. This also drops what a camera hides in it, such as the place. */
async function shrink(file, width, height) {
  const picture = await createImageBitmap(file).catch(() => { throw new Error('This file isn\'t a picture this browser can open.'); });
  const canvas = Object.assign(document.createElement('canvas'), { width, height }), scale = Math.max(width / picture.width, height / picture.height), draw = canvas.getContext('2d');
  draw.fillStyle = '#1b1226'; draw.fillRect(0, 0, width, height); draw.imageSmoothingQuality = 'high';
  draw.drawImage(picture, (width - picture.width * scale) / 2, (height - picture.height * scale) / 2, picture.width * scale, picture.height * scale);
  return { shown: canvas.toDataURL('image/jpeg', .88), file: await new Promise(done => canvas.toBlob(done, 'image/jpeg', .88)) };
}

const frames = [['plain', 'Plain'], ['glow', 'Glow'], ['cut', 'Cut']];

function profileForm(me, state) {
  const look = { color: '', frame: 'plain', ...me.look, frame: me.look?.frame || 'plain' }, chosen = {}, status = h('p', { role: 'status' }), preview = h('div.hero.preview', { 'aria-hidden': 'true' });
  const name = h('input', { name: 'name', required: true, maxlength: 36, autocomplete: 'nickname', value: me.name }), bio = h('textarea', { name: 'bio', maxlength: 500, rows: 3 }, me.look?.bio ?? '');
  const own = h('input', { type: 'color', 'aria-label': 'Your own colour', value: shadeOf(me.id, look), oninput: e => { look.color = e.target.value; show(); } });
  const image = kind => chosen[kind] === null ? null : chosen[kind]?.shown ?? imageOf(me.id, me.look, kind);
  const pick = (key, value, label, props = {}, text = label) => h('button.pick' + (key === 'color' ? '.swatch' : ''), { type: 'button', 'data-key': key, 'data-value': value, 'aria-label': label, onclick: () => { look[key] = value; show(); }, ...props }, text);
  const colors = h('div.line', {}, shades.map((c, i) => pick('color', c, ['Magenta', 'Violet', 'Pink', 'Cyan', 'Rose', 'Blue'][i], { vars: { '--shade': c } }, '')), h('label.own', {}, own, 'Your own'));
  const framePicks = h('div.line', {}, frames.map(([key, label]) => pick('frame', key, label)));
  const upload = (kind, label, width, height) => {
    const input = h('input', { type: 'file', accept: 'image/*', hidden: true, onchange: async () => {
      if (!input.files[0]) return;
      status.className = ''; status.textContent = '';
      try { chosen[kind] = await shrink(input.files[0], width, height); } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
      input.value = ''; show();
    } });
    const remove = h('button', { type: 'button', onclick: () => { chosen[kind] = null; show(); } }, 'Remove');
    return { kind, remove, row: h('div.line', {}, h('span.what', {}, label), h('button', { type: 'button', onclick: () => input.click() }, 'Choose a picture'), remove, input) };
  };
  const uploads = [upload('picture', 'Picture', 256, 256), ...state.mayHaveBanner ? [upload('banner', 'Banner', 1200, 320)] : []], save = h('button.primary', {}, 'Save profile');
  function show() {
    const banner = image('banner');
    preview.replaceChildren(...[banner && h('img.banner', { src: banner, alt: '' }), avatar(me.id, name.value.trim() || '?', look, image('picture')), h('div.what', {}, h('strong.name', {}, name.value.trim() || '?'), bio.value.trim() && h('p.bio', {}, bio.value.trim()))].filter(Boolean));
    form.querySelectorAll('.pick').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.key === 'color' ? shadeOf(me.id, look) === b.dataset.value : look[b.dataset.key] === b.dataset.value)));
    own.value = shadeOf(me.id, look);
    uploads.forEach(u => { u.remove.hidden = !image(u.kind); });
  }
  const form = h('form.edit', { oninput: () => show(), onsubmit: async e => {
    e.preventDefault(); save.disabled = true; status.className = ''; status.textContent = '';
    try {
      const saved = await api('/account/profile', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name: name.value, bio: bio.value, color: look.color, frame: look.frame }) });
      for (const [kind, one] of Object.entries(chosen)) {
        await api('/account/' + kind, one ? { method: 'PUT', headers: { 'Content-Type': 'image/jpeg' }, body: one.file } : { method: 'DELETE' });
        if (one === null) me.look = { ...me.look, [kind]: 0 };
      }
      document.querySelector('#page h1').textContent = me.name = saved.name;
      await whoAmI();
      status.textContent = 'Profile saved.';
    } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    save.disabled = false;
  } }, h('label', {}, 'Name', name), h('label', {}, 'About you', bio), h('fieldset', {}, h('legend', {}, 'Colour'), colors), h('fieldset', {}, h('legend', {}, 'Frame'), framePicks), uploads.map(u => u.row), !state.mayHaveBanner && h('p.dim', {}, `Your own banner unlocks at ${whole(state.bannerFrom)}pp.`), h('div.line', {}, save, status));
  show();
  return h('section.panel', {}, h('h2', {}, 'Your profile'), h('div.two', {}, form, h('div.stack', {}, h('span.dim', {}, 'How others see you'), preview)));
}

async function account() {
  const state = await whoAmI();
  if (!state.player) { location.replace('#/signin'); return { content: null }; }
  const bans = state.roles.admin ? await api('/bans') : [];
  const { player: me, providers, connected } = state, status = h('p', { role: 'status' }), bar = h('progress', { 'aria-label': 'Plays brought over' }), update = h('button', {}, 'Update plays');
  let timer, gone = false;
  const show = run => {
    const busy = run?.state === 'waiting' || run?.state === 'running';
    bar.hidden = run?.state !== 'running'; bar.max = run?.total || 1; bar.value = run?.done ?? 0; update.disabled = busy;
    status.textContent = !run ? 'New BeatLeader plays come over when you sign in or update.' : {
      waiting: 'Your plays come next. You can close this page.',
      running: `${whole(run.done)} of ${whole(run.total)} plays. You can close this page.`,
      done: run.total === 1 ? '1 play is here, with HighSaber\'s PP.' : `${whole(run.total)} plays are here, with HighSaber\'s PP.`,
      none: 'BeatLeader doesn\'t know this Steam account. Sign in to beatleader.com with Steam, or link it there, then update.',
      banned: 'BeatLeader has banned this player, so its plays don\'t come over.',
      failed: 'BeatLeader couldn\'t be reached. Try again in a few minutes.',
    }[run.state];
    clearTimeout(timer);
    if (busy && !gone) timer = setTimeout(async () => { const next = await api('/account').catch(() => null); if (!gone) show(next ? next.import : run); }, 2000);
  };
  update.addEventListener('click', async () => { try { show(await api('/account/import', { method: 'POST' })); } catch (error) { status.textContent = error.message; } });
  show(state.import);
  const secret = h('code.secret', {}, '••••-••••-••••'), told = h('p.dim', { role: 'status' }), reveal = h('button', {}, 'Show'), copy = h('button', { hidden: true }, 'Copy'), renew = h('button', { hidden: true }, 'Make a new one');
  let sure = false;
  const load = async method => {
    try { secret.textContent = (await api('/account/secret', { method })).secret; reveal.textContent = 'Hide'; copy.hidden = !navigator.clipboard; renew.hidden = false; return true; }
    catch (error) { told.textContent = error.message; }
  };
  reveal.addEventListener('click', () => {
    if (reveal.textContent === 'Show') return load('GET');
    secret.textContent = '••••-••••-••••'; reveal.textContent = 'Show'; copy.hidden = renew.hidden = true; told.textContent = ''; sure = false; renew.textContent = 'Make a new one';
  });
  copy.addEventListener('click', async () => { told.textContent = await navigator.clipboard.writeText(secret.textContent).then(() => 'Copied.', () => 'This browser didn\'t allow copying. Select the secret instead.'); });
  renew.addEventListener('click', async () => {
    if (!sure) { sure = true; renew.textContent = 'Yes, make a new one'; told.textContent = 'The old secret stops working, and headsets that used it have to sign in again.'; return; }
    sure = false; renew.textContent = 'Make a new one';
    if (await load('POST')) told.textContent = 'This is your new secret.';
  });
  return { title: 'Your account', leave: () => { gone = true; clearTimeout(timer); }, content: [
    h('div.bar', {}, h('h1', {}, me.name), h('a.button', { href: '#/player/' + me.id }, 'See your profile'), h('button', { onclick: async () => { await api('/account/signout', { method: 'POST' }); await whoAmI(); location.hash = '/'; } }, 'Sign out')),
    state.limitedUntil && h('section.panel.stack', {}, h('h2', {}, 'New account'), h('p', {}, `Until you pass ${whole(state.limitedUntil)}pp, you can send fewer scores per hour and your replays aren't kept. Scores and PP count as for everyone. Connecting Steam or BeatLeader lifts this right away.`)),
    profileForm(me, state),
    h('div.two', {}, h('section.panel.stack', {}, h('h2', {}, 'BeatLeader plays'), connected.steam || connected.beatLeader ? [status, bar, update] : h('p', {}, 'Connect Steam or BeatLeader to bring your plays over.')),
      h('section.panel.stack', {}, h('h2', {}, 'Ways to sign in'), providerNames.filter(([key]) => providers[key] || connected[key]).map(([key, name, path]) => h('div.line', {}, h('span', {}, name), connected[key] ? h('span.tag', {}, 'Connected') : h('a.button', { href: `/auth/${path}/start` }, 'Connect'))),
        state.password && changePassword(), h('a.button', { href: '#/link' }, 'Link a headset'))),
    h('section.panel.stack', {}, h('h2', {}, 'Your HighSaber secret'), h('p', {}, 'Type this in the mod to link your Quest: open HighSaber in the left menu and choose Use my secret. Anyone who has it can post scores as you, so keep it to yourself.'),
      h('div.line', {}, secret, reveal, copy, renew), told),
    state.blocked.length > 0 && listPanel('Players you blocked', 'They can\'t open your page, plays and replays while signed in.', state.blocked, p => [h('strong', {}, p.name)], 'Unblock', p => `/players/${p.id}/block`),
    bans.length > 0 && listPanel('Banned players', null, bans, b => [h('strong', {}, b.name), h('span', {}, b.until ? 'until ' + dateOf(b.until) : 'for good'), h('span.dim', {}, [b.reason, b.by && 'by ' + b.by].filter(Boolean).join(', '))], 'Lift ban', b => `/players/${b.player}/ban`),
    state.roles.ranker && reranker(() => gone)] };
}

/** Only the owner of the server sees this, on the pages of others. */
function rolesForm(who, launched) {
  const status = h('span', { role: 'status' }), has = { admin: false, ranker: false, ...who.roles };
  const role = (key, name, about) => h('label.check', {}, h('input', { type: 'checkbox', checked: has[key], onchange: async e => {
    const box = e.target, wanted = { admin: has.admin, ranker: has.ranker, [key]: box.checked };
    box.disabled = true; status.className = ''; status.textContent = '';
    try { Object.assign(has, await api(`/players/${who.id}/roles`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(wanted) })); status.textContent = 'Saved.'; }
    catch (error) { box.checked = has[key]; status.className = 'wrong'; status.textContent = error.message; }
    box.disabled = false;
  } }), h('span', {}, h('strong', {}, name), ' ', h('span.dim', {}, about)));
  return h('section.panel.stack', {}, h('h2', {}, 'Roles'), role('admin', 'Admin', 'can kick and ban players'), role('ranker', 'Rank admin', launched ? 'decides which requested maps get ranked, and can re-rank everything' : 'decides which requested maps get ranked, can re-rank everything, and maps they open are ranked right away'), status);
}

const dateOf = seconds => new Date(seconds * 1000).toLocaleString('en', { dateStyle: 'medium', timeStyle: 'short' });

function blockButton(who, blocked) {
  let on = blocked.some(b => b.id === who.id);
  const says = () => on ? 'Unblock' : 'Block';
  const button = h('button', { title: 'Blocked players can\'t open your page, plays and replays', onclick: async () => {
    button.disabled = true;
    try { await api(`/players/${who.id}/block`, { method: on ? 'DELETE' : 'PUT' }); on = !on; button.textContent = says(); }
    catch (error) { button.textContent = error.message; }
    button.disabled = false;
  } }, says());
  return button;
}

/** Rows that can each be taken back. */
function listPanel(title, about, rows, show, undo, path) {
  const status = h('p.wrong', { role: 'status', hidden: true });
  return h('section.panel.stack', {}, h('h2', {}, title), about && h('p', {}, about), rows.map(r => {
    const row = h('div.line', {}, show(r), h('button', { 'aria-label': `${undo}: ${r.name}`, onclick: async () => {
      try { await api(path(r), { method: 'DELETE' }); row.remove(); }
      catch (error) { status.hidden = false; status.textContent = error.message; }
    } }, undo));
    return row;
  }), status);
}

/** Only admins see this, on the pages of others. */
function banForm(who) {
  const status = h('p', { role: 'status' }), reason = h('input', { name: 'reason', maxlength: 200, autocomplete: 'off' });
  const time = h('select', { name: 'time', onchange: () => { sure = false; ban.textContent = 'Ban'; } }, [[1, '1 hour'], [24, '1 day'], [72, '3 days'], [168, '7 days'], [720, '30 days'], ['', 'For good']].map(([hours, name]) => h('option', { value: hours, selected: hours === 24 }, name)));
  let sure = false;
  const act = async (path, options, done) => {
    kick.disabled = ban.disabled = true; status.className = '';
    try { await api(`/players/${who.id}/${path}`, options); status.textContent = done; }
    catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    kick.disabled = ban.disabled = false;
  };
  const kick = h('button', { type: 'button', onclick: () => act('kick', { method: 'POST' }, `${who.name} is signed out everywhere and can sign in again.`) }, 'Kick');
  const ban = h('button.primary', {}, 'Ban');
  return h('form.panel.stack', { onsubmit: e => {
    e.preventDefault();
    if (!time.value && !sure) { sure = true; ban.textContent = 'Yes, ban for good'; status.className = ''; status.textContent = `This also takes ${who.name} out of every ranking.`; return; }
    sure = false; ban.textContent = 'Ban';
    act('ban', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ hours: time.value ? +time.value : null, reason: reason.value }) }, `${who.name} is banned ${time.value ? 'for ' + time.selectedOptions[0].textContent : 'for good'}. You can lift the ban under Edit profile on your page.`);
  } }, h('h2', {}, 'Moderation'), h('p', {}, 'A kick signs the player out on every browser and headset. A ban also keeps them from signing in, posting scores and requesting maps.'),
    h('div.line', {}, h('label', {}, 'Ban time', time), h('label', {}, 'Reason, shown to the player', reason)), h('div.line', {}, ban, kick), status);
}

const requestStates = { open: 'Waiting for an answer', approved: 'Approved, gets ranked with the next monthly batch', declined: 'Declined', done: 'Finished' };
const monthDay = seconds => new Date(seconds * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long' });
const requestCount = r => h('span.tag.count', { title: 'Requests' }, r.count === 1 ? '1 request' : whole(r.count) + ' requests');
const requestRow = (r, judge, about, href, ...buttons) => h('li.row.request', { 'data-hash': r.song.hash }, cover(r.song.cover), h('div', {}, h('div.title', {}, href ? h('a', href.startsWith('#') ? { href } : { href, target: '_blank', rel: 'noopener' }, r.song.name || r.song.hash) : r.song.name || r.song.hash),
  h('div.sub', {}, [r.song.author, r.song.mapper && 'Mapper: ' + r.song.mapper, r.song.duration > 0 && clock(r.song.duration)].filter(Boolean).join(', ')), h('div.sub', {}, about),
  h('div.line', {}, r.difficulties.map(d => [difficultyTag(d.name, d.mode), r.state === 'done' && d.state && starsTag(d.stars, d.state)]).flat().filter(Boolean)), r.state !== 'done' && checked(r.difficulties, judge)), h('div.line.end', {}, requestCount(r), buttons));
const onBeatSaver = r => r.song.key ? 'https://beatsaver.com/maps/' + encodeURIComponent(r.song.key) : null;
const askFor = wish => api('/requests', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(wish) });

/** What players want ranked, for everyone to see and to add to. */
async function request() {
  const state = await whoAmI(), judge = state.roles?.ranker;
  const list = h('div.main'), status = h('p', { role: 'status' }), link = h('input', { type: 'url', name: 'link', required: true, placeholder: 'https://beatsaver.com/maps/…' }), send = h('button.primary', {}, 'Request map');
  const ask = async (wish, button) => {
    button.disabled = true; status.className = ''; status.textContent = 'Looking up the map…';
    try { const { song, count } = await askFor(wish); if (wish.link) link.value = ''; status.textContent = `${song.name || 'The map'} is requested${count > 1 ? `, by ${whole(count)} players so far` : ''}.`; await show(); whoAmI().catch(() => {}); }
    catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    button.disabled = false;
  };
  const row = r => requestRow(r, false, requestStates[r.state], judge ? '#/requests?map=' + r.song.hash : onBeatSaver(r),
    r.state === 'open' && state.player && (r.mine ? h('span.dim', {}, 'You asked for this') : h('button', { 'aria-label': 'Request ' + r.song.name, onclick: e => ask({ hash: r.song.hash }, e.target) }, 'Request too')));
  const section = (title, rows, about) => rows.length > 0 && h('section.main', {}, h('div.bar', {}, h('h2', {}, title), about && h('span.dim', {}, about)), h('ul.rows', {}, rows.map(row)));
  async function show() {
    const all = await api('/requests');
    list.replaceChildren(...[all.open.length ? section('Requested by players', all.open) : message('No open requests', 'Be the first to ask for a map.'), section('Approved', all.approved, 'The next monthly batch is on ' + monthDay(all.next)), section('Your answered requests', all.answered)].filter(Boolean));
  }
  await show();
  return { title: 'Requested maps', content: [h('div.bar', {}, h('h1', {}, 'Requested maps'), h('a.button', { href: '#/rules' }, 'Ranking rules')),
    state.player ? h('form.panel.stack.ask', { onsubmit: e => { e.preventDefault(); ask({ link: link.value }, send); } },
      h('p', {}, 'A link to BeatSaver requests every difficulty of the map, one to a BeatLeader leaderboard only that difficulty. HighSaber checks it against the ranking rules, then a rank admin decides. Approved maps are ranked once a month. On the headset, use Request ranking in the mod.'), h('label', {}, 'Link to the map', link), send, status)
      : h('div.line', {}, h('a.button.primary', { href: '#/signin' }, 'Sign in to request a map')), list] };
}

/** Only for rank admins. The server tells everyone else that this doesn't exist. */
async function requests(query) {
  const all = await api('/requests/all'), status = h('p', { role: 'status', hidden: true }), wanted = query.get('map');
  const answer = (r, approve, name) => h(approve ? 'button.primary' : 'button', { 'aria-label': `${name} ${r.song.name}`, onclick: async e => {
    const buttons = e.target.parentElement.querySelectorAll('button');
    buttons.forEach(b => { b.disabled = true; });
    try { await api('/requests/' + r.song.hash, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ approve, from: r.state }) }); await whoAmI(); if (location.hash === '#/requests') open(); else if (location.hash.startsWith('#/requests?')) location.hash = '/requests'; }
    catch (error) { status.hidden = false; status.className = 'wrong'; status.textContent = error.message; buttons.forEach(b => { b.disabled = false; }); }
  } }, name);
  const by = r => ['First requested by ', h('a', { href: '#/player/' + r.player }, r.playerName), ' ' + ago(r.at), r.judgeName ? `, ${r.state === 'declined' ? 'declined' : 'approved'} by ${r.judgeName}` : r.state === 'declined' && ', declined by the checker'];
  const section = (title, about, rows, ...buttons) => rows.length > 0 && h('section.main', {}, h('div.bar', {}, h('h2', {}, title), about && h('span.dim', {}, about)), h('ul.rows', {}, rows.map(r => requestRow(r, true, by(r), onBeatSaver(r), ...buttons.map(make => make(r))))));
  const content = [h('h1', {}, 'Requests'), status,
    all.open.length ? section('Waiting for your answer', null, all.open, r => answer(r, true, 'Approve'), r => answer(r, false, 'Decline')) : message('Nothing to answer', 'New requests from players show up here.'),
    section('Approved', (all.running ? 'This month\'s batch is being ranked. ' : '') + 'The next monthly batch is on ' + monthDay(all.next), all.approved, r => answer(r, false, 'Decline')),
    section('Finished', null, all.done), section('Declined', null, all.declined, r => !(!r.judgeName && r.difficulties.every(d => d.check?.breaks)) && answer(r, true, 'Approve'))].filter(Boolean);
  // The map that was clicked on the public page
  const row = wanted && content.flatMap(part => [...part.querySelectorAll('[data-hash]')]).find(one => one.dataset.hash === wanted);
  if (row) { row.classList.add('chosen'); setTimeout(() => row.scrollIntoView({ block: 'center' })); }
  return { title: 'Requests', content };
}

/** Only admins see this. */
function reranker(gone) {
  const status = h('p', { role: 'status' }), bar = h('progress', { 'aria-label': 'Difficulties done', hidden: true });
  const start = async measure => {
    for (const b of buttons) b.disabled = true;
    try { await api('/rerank', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ measure }) }); status.textContent = 'Starting…'; setTimeout(() => look(true), 700); }
    catch (error) { status.textContent = error.message; for (const b of buttons) b.disabled = false; }
  };
  const buttons = [h('button', { onclick: () => start(false) }, 'Re-rank PP'), h('button', { onclick: () => start(true) }, 'Rate every map again')];
  async function look(started) {
    const run = (await api('/home').catch(() => null))?.rerank;
    if (gone()) return;
    for (const b of buttons) b.disabled = !!run;
    bar.hidden = !run; bar.max = run?.total || 1; bar.value = run?.done ?? 0;
    status.textContent = run ? rerankText(run) : started ? 'Done. Every map and score is up to date.' : '';
    if (run) setTimeout(() => look(true), 2000);
  }
  look();
  return h('section.panel.stack', {}, h('h2', {}, 'Re-rank'), h('p', {}, 'Re-rank PP works out all stars and PP again from what is stored, in seconds. Rate every map again also downloads and measures each map, which can take an hour. Scores stay on the site meanwhile.'), h('div.line', {}, buttons), status, bar);
}

whoAmI().catch(() => {});
open();
