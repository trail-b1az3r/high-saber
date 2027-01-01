import { h, api, isOld, whole, percent, pp, clock, ago, difficultyTag, difficultyName, starsTag, accuracyTag, cover, glow, mistakes, message, pages, avatar, imageOf, shadeOf, shades, badge, playButton, go, rank, mapCard, hasStars, ofGame, mapLink, tabs, result, share } from './ui.js';
import { profile, storageOverview } from './profile.js';
import { clans, clan, newClan, clanMap, eyes, clanTags } from './clans.js';
import { eventBand, events, event, playlists, playlist, getMod, passwordForms, changePassword, deleteAccount, forgot, newPassword, confirmEmail, emailForm } from './community.js';
import { rules, checked } from './rules.js';
import { map } from './map.js';
import { score } from './play.js';
import { countries, countryName, flag, setCountry } from './places.js';
import { bioForm } from './bio.js';
import { make } from './make.js';
import { countdown } from './countdown.js';
import { suggest, songLook, playerLook, fits } from './suggest.js';
import { modRequests } from './modrequests.js';
import { rewind, rewinds, rewindBand } from './rewind.js';
import { discover, discordLogin, discordForm } from './discover.js';

const page = document.getElementById('page'), find = document.getElementById('find');
let leave = null, visit = 0;

const routes = [
  [/^\/?$/, 'home', home], [/^\/discover(?:\?.*)?$/, 'discover', discover], [/^\/discord\/(\w+)$/, 'account', discordLogin], [/^\/maps(?:\?.*)?$/, 'maps', maps], [/^\/players(?:\?.*)?$/, 'players', players], [/^\/player\/(\d+)(?:\?.*)?$/, 'players', player], [/^\/map\/([^/]+)\/([^/]+)\/(\w+)(?:\?.*)?$/, 'maps', map],
  [/^\/score\/(\d+)$/, 'maps', score], [/^\/watch\/(\d+)(?:\?.*)?$/, 'maps', watch], [/^\/replay\/(\d+)(?:\?.*)?$/, 'maps', replay], [/^\/artifact\/(\d+)(?:\?.*)?$/, 'maps', artifact], [/^\/look\/([^/]+)\/([^/]+)\/(\w+)$/, 'maps', look], [/^\/link$/, 'link', link],
  [/^\/signin(?:\?.*)?$/, 'account', signin], [/^\/account$/, 'account', account], [/^\/forgot$/, 'account', forgot], [/^\/password\/(\w+)$/, 'account', newPassword(async () => { await whoAmI(); location.hash = '/account'; })], [/^\/email\/(\w+)$/, 'account', confirmEmail], [/^\/request$/, 'maps', request], [/^\/rules$/, 'maps', rules], [/^\/requests(?:\?.*)?$/, 'requests', requests],
  [/^\/rewind\/(\d+)$/, 'players', rewinds], [/^\/rewind\/(\d+)\/(\d{4}-\d{2})$/, 'players', rewind],
  [/^\/clans$/, 'clans', clans], [/^\/clans\/new$/, 'clans', newClan], [/^\/clans\/map(?:\?.*)?$/, 'clans', clanMap], [/^\/clan\/(\d+)$/, 'clans', clan], [/^\/eyes$/, 'clans', eyes],
  [/^\/events$/, 'events', events], [/^\/make(?:\?.*)?$/, 'events', make], [/^\/event\/([\w-]+)$/, 'events', event], [/^\/playlists(?:\?.*)?$/, 'playlists', playlists], [/^\/playlist\/(\d+)$/, 'playlists', playlist], [/^\/get$/, 'get', getMod], [/^\/credits$/, 'credits', credits], [/^\/owners$/, 'owners', owners],
];

/** Where the page is. Plays, and the pages that search engines list, have addresses without the #, which Discord, search engines and others can read.
 * The server opens this page at each of them (SearchEngines.Fixed and the routes beside it in Program.cs). */
const shared = /^\/(?:(?:watch|replay|score|artifact)\/\d+|rewind\/\d+\/\d{4}-\d{2}|discover|maps|players|clans|clans\/map|events|playlists|requests|rules|get|credits|owners|player\/\d+|map\/[^/?#]+\/[^/?#]+\/\w+|clan\/\d+|event\/[\w-]+|playlist\/\d+)(\?.*)?$/;
const here = () => location.hash.length > 1 ? location.hash.slice(1) : shared.test(location.pathname + location.search) ? location.pathname + location.search : '';
let opened = null;

async function open() {
  const path = decodeURI(here()), mine = ++visit;
  opened = path;
  // The address as it can be pasted elsewhere
  if (location.hash.length > 1 && (shared.test(path) || location.pathname !== '/')) history.replaceState(history.state, '', shared.test(path) ? path : path === '/' ? '/' : '/' + location.hash);
  leave?.(); leave = null;
  const [pattern, section, show] = routes.find(r => r[0].test(path)) ?? [];
  mark();
  find.search.value = section === 'maps' ? new URLSearchParams(path.split('?')[1]).get('search') ?? '' : '';
  // The same page, sorted another way or a page further: what was in view stays there
  const base = path.split('?')[0], same = base === open.base ? page.querySelector('[data-stay]')?.getBoundingClientRect().top : undefined;
  open.base = base;
  if (same !== undefined) page.setAttribute('aria-busy', 'true');
  const waiting = same !== undefined ? 0 : setTimeout(() => mine === visit && page.replaceChildren(message('Loading…')), 250);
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
  page.removeAttribute('aria-busy');
  const bar = same !== undefined && page.querySelector('[data-stay]');
  if (bar) stay(bar, Math.max(same, document.querySelector('.top').offsetHeight + 12)); else scrollTo(0, 0);
}
/** Keeps something at its height in the window while what is above it still loads, until the player scrolls. */
function stay(bar, top) {
  const put = () => scrollBy({ top: bar.getBoundingClientRect().top - top, behavior: 'instant' }), look = new ResizeObserver(put), kinds = ['wheel', 'touchstart', 'pointerdown', 'keydown'];
  const end = () => { look.disconnect(); kinds.forEach(k => removeEventListener(k, end)); };
  put();
  look.observe(page);
  kinds.forEach(k => addEventListener(k, end, { passive: true }));
  setTimeout(end, 3000);
}
/** Which of the links on top is open. Your own profile is under your name, not under the ranking. */
function mark() {
  const path = here().split('?')[0], section = document.getElementById('me').hash === '#' + path ? 'account' : routes.find(([pattern]) => pattern.test(path))?.[1];
  document.querySelectorAll('.top [data-page]').forEach(a => a.dataset.page === section ? a.setAttribute('aria-current', 'page') : a.removeAttribute('aria-current'));
}
async function run(show, values, query) { const made = await show(...values, query); return { ...made, wide: made.wide ? 'wide' : '' }; }
countdown(document.getElementById('release'));
addEventListener('hashchange', () => isOld() ? location.reload() : open());
// Nobody who reads a pasted link sees what is after its #, so a link to a play that is about to be copied loses it
for (const kind of ['contextmenu', 'dragstart']) addEventListener(kind, e => { const link = e.target.closest?.('a[href^="#/"]'), path = link?.getAttribute('href').slice(1); if (path && shared.test(path)) link.href = path; }, true);
// Back and forward between two of those addresses change no #
addEventListener('popstate', () => setTimeout(() => decodeURI(here()) !== opened && open()));
find.addEventListener('submit', e => { e.preventDefault(); go('/maps', { search: find.search.value.trim() }); find.search.blur(); });
suggest(find.search, async text => {
  const { maps, players } = await fits(text), to = href => () => { find.search.value = ''; find.search.blur(); location.hash = href; };
  return [...maps.map(m => ({ group: 'Maps', look: songLook(m.song, starsTag(m.stars, m.state)), choose: to(mapLink(m)) })), ...players.map(p => ({ group: 'Players', look: playerLook(p), choose: to('#/player/' + p.id) }))];
});

/** Who is signed in. Also keeps the name in the top bar right. */
async function whoAmI() {
  const state = await api('/account'), me = document.getElementById('me');
  setCountry(state.player?.country);
  me.textContent = state.player?.name ?? 'Sign in';
  me.href = state.player ? '#/player/' + state.player.id : '#/signin';
  mark();
  const judge = document.getElementById('judge');
  judge.hidden = !state.roles?.ranker;
  judge.textContent = state.openRequests ? `Requests (${whole(state.openRequests)})` : 'Requests';
  return state;
}


// ---- pages ----

async function home() {
  const [{ counts, plays, batches, rerank, storage }, { maps: fresh }, all, [next], { player: me }] = await Promise.all([api('/home'), api('/maps?sort=new'), api('/players'), api('/events'), api('/account')]);
  const mine = me && all.find(p => p.id === me.id), once = fresh.filter((one, i) => fresh.findIndex(f => f.map.hash === one.map.hash) === i).slice(0, 8);
  const band = me && await rewindBand(me);
  return { content: [
    band, mine ? standingOf(mine, all) : h('section.welcome', {}, h('h1', {}, 'Scores, replays and PP for Beat Saber on Quest'),
      h('p', {}, `Play a map with the mod and it shows up here with its replay. ${whole(counts.difficulties)} difficulties on ${whole(counts.maps)} maps give PP so far, and you can ask for the ones you miss.`),
      h('div.line', {}, h('a.button.primary', { href: '#/get' }, 'Get the mod'), me ? h('a.button', { href: '#/link' }, 'Link headset') : h('a.button', { href: '#/signin' }, 'Sign in'))),
    eventBand(next), batchLine(batches), rerankLine(rerank),
    h('div.split', {},
      h('section.main', {}, h('div.bar', {}, h('h2', {}, 'Latest plays'), h('span.dim', {}, whole(counts.plays) + ' in all')), plays.length ? h('ul.rows', {}, plays.map(s => playRow(s, s.playerName))) : message('No plays yet', 'Finish a map with the mod and it shows up here.')),
      h('aside', {}, h('div.bar', {}, h('h2', {}, 'Top players'), h('a.more', { href: '#/players' }, 'Ranking')),
        all.length ? h('ol.top5', {}, all.slice(0, 10).map(p => h('li', {}, rank(p.rank), avatar(p.id, p.name, p.look), h('a', { href: '#/player/' + p.id }, p.name), h('strong', {}, pp(p.pp))))) : h('p.dim', {}, 'Link a headset to be the first.'))),
    h('section.main', {}, h('div.bar', {}, h('h2', {}, 'Just rated'), h('a.more', { href: '#/maps?sort=new' }, 'All maps')), once.length ? h('ul.cards', {}, once.map(mapCard)) : message('No maps yet', 'Ranked maps show up here with their stars.')),
    storageOverview(storage),
  ] };
}

/** Where the visitor stands, and who is next. */
function standingOf(me, all) {
  const above = all[all.indexOf(me) - 1], below = all[all.indexOf(me) + 1];
  const about = above ? [`${pp(above.pp - me.pp)} behind `, h('a', { href: '#/player/' + above.id }, above.name)] : below ? [`${pp(me.pp - below.pp)} ahead of `, h('a', { href: '#/player/' + below.id }, below.name)] : null;
  return h('section.you', {}, avatar(me.id, me.name, me.look), h('div', {}, h('h1', {}, h('a', { href: '#/player/' + me.id }, me.name)), about && h('p.dim', {}, about)), h('p.standingbig', {}, h('strong', {}, '#' + whole(me.rank)), h('span.big', {}, pp(me.pp))));
}

const batchLine = b => b && b.state !== 'done' && h('section.panel.batches', { role: 'status' },
  h('p', {}, h('strong', {}, b.first === 0 ? 'Rating all of BeatLeader\'s ranked maps' : `Rating BeatLeader's ranked batches ${b.first} to ${b.last}`), h('span.dim', {}, b.total === 0 ? 'Getting the list…' : `${b.state === 'waiting' ? 'Paused, goes on in a few minutes' : b.batch === 0 ? 'Maps from before the batches' : b.batch === 2147483647 ? 'Vivify maps' : b.batch > b.last ? 'Maps added by link' : `Batch ${b.batch}`}, ${whole(b.done)} of ${whole(b.total)} difficulties done`)),
  h('progress', { max: b.total || 1, value: b.done, 'aria-label': 'Difficulties done' }));

const rerankText = r => `${r.step === 'maps' ? 'Measuring every map again' : 'Working out the new PP'}, ${whole(r.done)} of ${whole(r.total)} difficulties done`;
const rerankLine = r => r && h('section.panel.batches', { role: 'status' }, h('p', {}, h('strong', {}, 'Re-ranking'), h('span.dim', {}, rerankText(r))), h('progress', { max: r.total || 1, value: r.done, 'aria-label': 'Difficulties done' }));

const sorts = [['recent', 'Latest plays'], ['new', 'Just rated'], ['stars', 'Hardest'], ['easiest', 'Easiest'], ['played', 'Most players']];
const difficulties = ['Easy', 'Normal', 'Hard', 'Expert', 'ExpertPlus'];

async function maps(query) {
  const at = +(query.get('page') ?? 1), chosen = Object.fromEntries(['search', 'sort', 'difficulty', 'from', 'to', 'played', 'status'].map(k => [k, query.get(k) ?? '']).filter(([, v]) => v));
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
      h('label', {}, 'Map status', h('select', { onchange: e => filter({ status: e.target.value }) }, [['', 'All maps'], ['unranked-played', 'Unranked (played)'], ['ranked', 'Ranked']].map(([key, name]) => h('option', { value: key, selected: key === (chosen.status ?? '') }, name)))),
      h('fieldset', {}, h('legend', {}, 'Difficulty'), h('div.line', {}, difficulties.map(d => h('button.chip', { type: 'button', 'aria-pressed': String(chosen.difficulty === d), onclick: () => filter({ difficulty: chosen.difficulty === d ? '' : d }) }, difficultyName(d))))),
      h('div.pair', {}, stars('from', 'Stars from'), stars('to', 'Stars to')),
      h('label.check', {}, h('input', { type: 'checkbox', checked: chosen.played === 'true', onchange: e => filter({ played: e.target.checked ? 'true' : '' }) }), 'Only maps with plays'),
      filtered && h('a.button', { href: '#/maps' }, 'Clear filters')))) };
}

async function players(query) {
  const all = await api('/players'), by = { pp: p => p.pp, accuracy: p => p.accuracy, best: p => p.topPp, plays: p => p.plays }, sort = by[query.get('sort')] ? query.get('sort') : 'pp';
  const counts = new Map(); all.forEach(p => p.country && counts.set(p.country, (counts.get(p.country) ?? 0) + 1));
  const land = counts.has(query.get('country')) ? query.get('country') : '', mine = (await whoAmI()).player?.country, shown = land ? all.filter(p => p.country === land) : all;
  const at = (sort, country) => '#/players?' + new URLSearchParams({ ...sort !== 'pp' && { sort }, ...country && { country } });
  const near = [...new Set([mine, land].filter(code => counts.has(code)))], others = [...counts].map(([code, count]) => [code, countryName(code), count]).sort((a, b) => b[2] - a[2] || a[1].localeCompare(b[1]));
  const sorted = [...shown].sort((a, b) => by[sort](b) - by[sort](a) || a.rank - b.rank);
  const head = (key, name, extra) => h('a.right' + (extra ? '.extra' : ''), { href: at(key, land), 'aria-current': key === sort && 'true' }, name);
  return { title: 'Ranking', content: [h('div.bar', {}, h('h1', {}, 'Ranking'), h('span.dim', {}, shown.length === 1 ? '1 player' : whole(shown.length) + ' players')),
    others.length > 0 && h('div.bar.countrybar', {}, h('nav.tabs', { 'aria-label': 'Where from' }, [['', 'World'], ...near.map(code => [code, countryName(code)])].map(([code, name]) => h('a', { href: at(sort, code), 'aria-current': code === land && 'true' }, flag(code, true), name))),
      h('label.line', {}, 'Country', h('select', { onchange: e => { location.hash = at(sort, e.target.value); } }, h('option', { value: '' }, 'All of them'), others.map(([code, name, count]) => h('option', { value: code, selected: code === land }, `${name} (${whole(count)})`))))),
    all.length ? h('div.table', {}, h('div.row.player.head', {}, h('span', {}, 'Rank'), h('span'), h('span', {}, 'Player'), head('plays', 'Plays', true), h('span.right.extra', {}, 'Ranked maps'), head('accuracy', 'Average accuracy', true), head('best', 'Best play', true), head('pp', 'PP')),
      h('ul.rows', {}, sorted.map(p => h('li.row.player', {}, rank(land ? p.countryRank : p.rank), avatar(p.id, p.name, p.look), h('div.title', {}, flag(p.country), h('a', { href: '#/player/' + p.id }, p.name), badge(p.badge), clanTags(p.clans)),
        h('span.right.extra', {}, whole(p.plays)), h('span.right.extra', {}, whole(p.ranked)), h('span.right.extra', {}, p.ranked ? percent(p.accuracy) : '–'), h('span.right.extra', {}, p.ranked ? pp(p.topPp) : '–'), h('span.tag.pp', {}, pp(p.pp))))))
    : message('No players yet', 'Sign in or link a headset to be the first.', h('a.button.primary', { href: '#/link' }, 'Link headset'))] };
}

function player(id, query) { return profile(id, query, { playRow, tabs, blockButton, rolesForm, banForm }); }

const playRow = (s, by) => h('li.row.play', {}, cover(s.cover),
  h('div', {}, h('div.title', {}, h('a', { href: '#/score/' + s.id }, s.song || s.hash)), h('div.sub', {}, [by, difficultyName(s.difficulty), hasStars(s.state) && s.stars.toFixed(2) + '★', s.modifiers.replaceAll(',', ' '), s.heldUntil > 0 && 'event leaderboard only', ago(s.setAt)].filter(Boolean).join(', '))),
  h('span.right.extra', {}, mistakes(s)), accuracyTag(s.accuracy), result(s), h('span.right.dim.extra', {}, whole(s.baseScore)), playButton(s));

/** HyperViewer, over the whole page. */
const viewer = (settings, title) => h('div.watch', {}, h('iframe.viewer', { src: 'hyperviewer/index.html?' + new URLSearchParams(settings), title, allow: 'fullscreen; autoplay; clipboard-write', allowfullscreen: '' }), h('p.dim', {}, 'Turn your phone sideways for a bigger picture.'));

/** Without full screen, as on iPhones, BeatLeader's viewers only fill their own frame. This makes the frame as big as the window then. */
function wholeWindow(frame) {
  frame.addEventListener('load', () => {
    const inside = frame.contentDocument, root = inside?.documentElement;
    if (!root) return;
    const fill = on => frame.classList.toggle('filled', on), button = () => inside.querySelectorAll('.controlsFullscreen');
    // The newer one says so itself
    new MutationObserver(() => fill(root.classList.contains('pageFullscreen'))).observe(root, { attributeFilter: ['class'] });
    if (!frame.src.includes('/webreplays/') || inside.fullscreenEnabled || inside.webkitFullscreenEnabled) return;
    const turn = e => { e.preventDefault(); e.stopImmediatePropagation(); const on = !frame.classList.contains('filled'); fill(on); for (const b of button()) b.classList.toggle('inFullscreen', on); };
    inside.addEventListener('click', e => { if (e.target.closest?.('.controlsFullscreen')) turn(e); }, true);
    inside.addEventListener('keydown', e => { if (e.code === 'KeyF' && !e.shiftKey && !e.ctrlKey && !e.metaKey && !e.target.matches?.('input, select, textarea') || e.code === 'Escape' && frame.classList.contains('filled')) turn(e); }, true);
  });
  return frame;
}

// HyperViewer asks for the whole window where a browser has no full screen for it
addEventListener('message', e => {
  const frame = document.querySelector('iframe.viewer');
  if (e.origin === location.origin && frame && e.source === frame.contentWindow && e.data?.hyperviewer === 'fill') frame.classList.toggle('filled', e.data.on === true);
});

async function watch(id, query) {
  const { score } = await api('/scores/' + id), title = `Replay: ${score.song}`;
  // What a copied link of the viewer brings: the moment and its settings
  const kept = Object.fromEntries(['camera', 'speed', 'graphics', 'lights', 'hits', 'counters', 'mirrors', 'headset', 'avatar', 'within', 'torso'].filter(k => query.has(k)).map(k => [k, query.get(k).slice(0, 40)]));
  const shown = viewer({ score: id, ...(+query.get('t') > 0 && { t: +query.get('t') }), ...kept }, `${title}, played by ${score.playerName}`);
  shown.append(share(id));
  return { title, wide: true, content: shown };
}

/** BeatLeader's web replays with this server's files: any map and play that is here. Its time is in milliseconds. */
async function replay(id, query) {
  const { score, replay: there } = await api('/scores/' + id), title = `Replay: ${score.song}`;
  if (!there) throw new Error('This play has no replay.');
  if (ofGame(score.hash)) return watch(id, query);
  const map = new URL(`/api/maps/${encodeURIComponent(score.hash)}/files.zip`, location), run = new URL(`/api/scores/${id}/replay.bsor`, location), start = +query.get('t') > 0 && { time: Math.round(+query.get('t') * 1000) };
  // Firefox on Linux is one of the browsers without WebGPU, and some have it but find no graphics card for it. BeatLeader's older viewer does with WebGL
  const modern = await navigator.gpu?.requestAdapter().catch(() => null);
  const address = modern ? 'replayer/index.html?' + new URLSearchParams({ map, bsor: run, sabers: `/api/scores/${id}/reesabers`, avatar: `/api/scores/${id}/avatar`, autoplay: 'true', ...start }) : 'webreplays/index.html?' + new URLSearchParams({ link: run, mapLink: map, cover: score.cover, autoplay: 'true', ...start });
  return { title, wide: true, content: h('div.watch', {}, wholeWindow(h('iframe.viewer.whole', { src: address, title: `${title}, played by ${score.playerName}`, allow: 'fullscreen; autoplay; clipboard-write', allowfullscreen: '' }))) };
}

/** The video the server made of a replay, to watch and save while it is kept: it is deleted 6 hours after it was made, and made again when asked for. */
async function artifact(id) {
  const [{ score }, clip] = await Promise.all([api('/scores/' + id), api(`/scores/${id}/clip`)]), title = `Video: ${score.song}`;
  const name = `${score.playerName} ${score.song}`.replace(/[^\p{L}\p{N} _-]+/gu, '').trim().slice(0, 80) || 'replay';
  const at = seconds => new Date(seconds * 1000).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }), hours = clip.keepHours ?? 6;
  const head = [h('h1', {}, title), h('p.dim', {}, `${score.playerName}, ${percent(score.accuracy)}. `, h('a', { href: '#/watch/' + id }, 'Watch the replay in 3D'))];
  if (clip.state !== 'ready' || !clip.gone) return { title, content: [...head, message(clip.state === 'making' || clip.state === 'waiting' ? 'The server is making this video' : 'There is no video of this replay now',
    clip.state === 'making' || clip.state === 'waiting' ? 'Open this page again in a while.' : `Videos are deleted ${hours} hours after they are made. Ask for a new one from the replay with Show, then Video.`, h('a.button', { href: '#/watch/' + id }, 'Open the replay'))] };
  const file = `/clips/${id}.mp4`;
  return { title, content: [...head, h('section.panel.stack', {},
    h('video', { src: file, controls: true, playsinline: true, preload: 'metadata', poster: `/clips/${id}.jpg`, style: { width: '100%', maxHeight: '70vh', background: '#000', borderRadius: '8px' } }),
    h('p', {}, h('a.button.primary', { href: file, download: name + '.mp4' }, 'Download the video'), ' ', !clip.whole && h('span.dim', {}, 'This is the beginning; the whole video is on its way.')),
    h('p.dim', {}, `Made ${at(clip.made)}. HighSaber deletes it ${hours} hours after it was made, at ${at(clip.gone)}.`))] };
}

/** Whose the game's music and pictures are. */
function owners() {
  return { title: 'Music and game assets', content: [h('h1', {}, 'Music and game assets'),
    h('p.lead', {}, 'HighSaber doesn\'t own the music, sounds or other parts of Beat Saber.'),
    h('p', {}, 'The Beat Saber soundtrack (OST), and all other audio, pictures and assets from the game, belong to Meta, Beat Games and the artists who made them. None of it belongs to HighSaber or the person who runs it.'),
    h('p', {}, 'Custom maps and their songs belong to their mappers and artists.'),
    h('p.dim', {}, 'HighSaber is a fan project. It isn\'t made by, connected to or endorsed by Meta or Beat Games. ', h('a', { href: '#/credits' }, 'Credits and licences'), ' lists what the site itself is built from.')] };
}

/** What HighSaber is built from. The licences ask for this, and for a way to the source. */
function credits() {
  const parts = [
    ['BeatLeader Replayer', 'https://github.com/BeatLeader/BeatLeader-Replayer', 'The BeatLeader viewer for replays. GPL 3.0 or later.', ['replayer/SOURCE.txt', 'Source and changes']],
    ['ArcViewer', 'https://github.com/AllPoland/ArcViewer', 'Its notes, walls and environments, with their lights, in HyperViewer. GPL 3.0.', ['hyperviewer/arcviewer/SOURCE.txt', 'Source and changes']],
    ['Carnegie Mellon Motion Capture Database', 'http://mocap.cs.cmu.edu', 'Recordings of real people. The bodies of avatars in HyperViewer move by numbers learnt from them. The database was created with funding from NSF EIA-0196217.'],
    ['AIST++ Dance Motion Dataset', 'https://google.github.io/aistplusplus_dataset/', 'Dances of 24 people by Google, from the AIST Dance Video Database. Where the elbows of avatars point is measured from them too. CC BY 4.0.'],
    ['VRMotion', 'https://huggingface.co/datasets/strfysy/VRMotion', 'Recordings of people who play Beat Saber and other VR games, by Zhang et al. Hips and legs of avatars are learnt from them too. CC BY 4.0.'],
    ['BeatSaber Web Replays', 'https://github.com/BeatLeader/BeatSaber-Web-Replays', 'The BeatLeader viewer for browsers without WebGPU. MIT.', ['webreplays/SOURCE.txt', 'Source and changes']],
    ['BeatLeader', 'https://github.com/BeatLeader', 'Ratings, map analyzer, parser, replay format, parts of the mod, several icons and the covers of the game\'s own songs. MIT, and GPL 3.0 for the replay icon.'],
    ['game-icons.net', 'https://game-icons.net', 'Icons for some map types. CC BY 3.0.'],
    ['gifenc', 'https://github.com/mattdesl/gifenc', 'Writes the GIFs. MIT.'],
    ['Saira', 'https://github.com/Omnibus-Type/Saira', 'The typeface. SIL Open Font License 1.1.'],
  ];
  return { title: 'Credits', content: [h('h1', {}, 'Credits'), h('p.lead', {}, 'HighSaber stands on the work of others. It isn\'t made by or connected to Beat Games, Meta, BeatLeader or ScoreSaber.'),
    h('ul.rows', {}, parts.map(([name, href, about, source]) => h('li.row.credit', {}, h('div', {}, h('strong', {}, h('a', { href, target: '_blank', rel: 'noopener' }, name)), h('div.dim', {}, about)), source && h('a.more', { href: source[0] }, source[1]))))] };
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
  deleted: 'This account was deleted. Only signing in with Steam brings it back, if Steam was connected and the next monthly batch hasn\'t begun.',
  missing: 'This way to sign in isn\'t set up on this server.',
};

// A side site that somebody came from to sign in. Kept in the tab, because Steam and BeatLeader lead away from here in between
const cameFrom = 'highsaber-to';
async function signin(query) {
  const to = query.get('to');
  try { if (/^[a-z0-9-]{1,40}$/.test(to ?? '')) sessionStorage.setItem(cameFrom, to); else if (!query.get('problem')) sessionStorage.removeItem(cameFrom); } catch { /* They stay here after signing in */ }
  const { player: me, providers, mails } = await whoAmI(), until = +query.get('until'), problem = query.get('problem') === 'banned' ? `This account is banned${until ? ' until ' + new Date(until * 1000).toLocaleString('en', { dateStyle: 'long', timeStyle: 'short' }) : ''}.` : problems[query.get('problem')];
  if (me && !problem) { location.replace('#/account'); return { content: null }; }
  return { title: 'Sign in', content: [h('h1', {}, 'Sign in'), problem && message('That didn\'t work', problem),
    h('section.panel.stack', {}, h('p', {}, 'Your BeatLeader plays come with you. HighSaber gives them its own stars, PP and ranks.'),
      h('div.line', {}, providerNames.filter(([key]) => providers[key]).map(([, name, path]) => h('a.button.primary', { href: `/auth/${path}/start` }, 'Sign in with ' + name))),
      h('p.dim', {}, 'With Steam, this works if BeatLeader knows your Steam account. HighSaber never sees your password there.')),
    passwordForms(async () => { await whoAmI(); location.hash = '/account'; }, mails)] };
}

/** Cuts the middle out of a picture and makes it small. This also drops what a camera hides in it, such as the place. */
async function shrink(file, width, height) {
  const picture = await createImageBitmap(file).catch(() => { throw new Error('This file isn\'t a picture this browser can open.'); });
  const canvas = Object.assign(document.createElement('canvas'), { width, height }), scale = Math.max(width / picture.width, height / picture.height), draw = canvas.getContext('2d');
  draw.fillStyle = '#1b1226'; draw.fillRect(0, 0, width, height); draw.imageSmoothingQuality = 'high';
  draw.drawImage(picture, (width - picture.width * scale) / 2, (height - picture.height * scale) / 2, picture.width * scale, picture.height * scale);
  return { shown: canvas.toDataURL('image/jpeg', .88), file: await new Promise(done => canvas.toBlob(done, 'image/jpeg', .88)) };
}

const frames = [['plain', 'Plain'], ['glow', 'Glow'], ['cut', 'Cut'], ['none', 'None']];

function profileForm(me, state) {
  const look = { color: '', frame: 'plain', ...me.look, frame: me.look?.frame || 'plain' }, chosen = {}, status = h('p', { role: 'status' }), preview = h('div.hero.preview', { 'aria-hidden': 'true' });
  const name = h('input', { name: 'name', required: true, maxlength: 36, autocomplete: 'nickname', value: me.name }), bio = h('textarea', { name: 'bio', maxlength: 500, rows: 3 }, me.look?.bio ?? '');
  const land = h('select', { name: 'country' }, h('option', { value: '' }, 'Not shown'), countries.map(([code, text]) => h('option', { value: code, selected: code === me.country }, text)));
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
      const saved = await api('/account/profile', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name: name.value, bio: bio.value, color: look.color, frame: look.frame, country: land.value }) });
      for (const [kind, one] of Object.entries(chosen)) {
        await api('/account/' + kind, one ? { method: 'PUT', headers: { 'Content-Type': 'image/jpeg' }, body: one.file } : { method: 'DELETE' });
        if (one === null) me.look = { ...me.look, [kind]: 0 };
      }
      document.querySelector('#page h1').textContent = me.name = saved.name;
      await whoAmI();
      status.textContent = 'Profile saved.';
    } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    save.disabled = false;
  } }, h('label', {}, 'Name', name), h('label', {}, 'Summary', bio), h('label', {}, 'Country', land), h('fieldset', {}, h('legend', {}, 'Colour'), colors), h('fieldset', {}, h('legend', {}, 'Frame'), framePicks), uploads.map(u => u.row), !state.mayHaveBanner && h('p.dim', {}, `Your own banner unlocks at ${whole(state.bannerFrom)}pp.`), !state.hasPlus && h('p.dim', {}, `More lifelike avatars in your replays, and better map previews, unlock at ${whole(state.plusFrom)}pp.`), h('div.line', {}, save, status));
  show();
  return h('section.panel', {}, h('h2', {}, 'Your profile'), h('div.two', {}, form, h('div.stack', {}, h('span.dim', {}, 'How others see you'), preview)));
}

/** The player's own avatar. It is tried here, before it is sent, because only the viewer can read one. */
async function avatarForm() {
  const rows = h('div.edit', {}), status = h('p', { role: 'status' }), input = h('input', { type: 'file', accept: '.avatar,.qavatar,.vrm', hidden: true }), choose = h('button', { type: 'button', onclick: () => input.click() });
  const show = list => {
    choose.textContent = 'Add avatar';
    choose.hidden = list.length > 1;
    rows.replaceChildren(...list.map(one => h('div.line', {}, h('span.what', {}, one.name), h('span.dim', {}, (one.bytes / 1048576).toFixed(1) + ' MB'),
      list.length > 1 && (one.picked ? h('span.dim', {}, 'In your replays') : h('button', { type: 'button', 'aria-label': `Show ${one.name} in your replays`, onclick: () => work(() => api(`/account/avatars/${one.stamp}/pick`, { method: 'PUT' }), 'Your replays show it now.') }, 'Use in replays')),
      h('label.check', { title: 'Public: others who wear this very avatar are shown with it without uploading it. Private: only your replays show it.' }, h('input', { type: 'checkbox', checked: one.shared !== false, 'aria-label': `Let others who wear ${one.name} use it`, onchange: e => work(() => api(`/account/avatars/${one.stamp}/shared?on=${e.target.checked}`, { method: 'PUT' }), e.target.checked ? 'Public: others who wear it are shown with it.' : 'Private: only your replays show it.') }), 'Public'),
      h('button', { type: 'button', 'aria-label': `Remove ${one.name}`, onclick: () => work(() => api(`/account/avatars/${one.stamp}`, { method: 'DELETE' }), 'Avatar removed.') }, 'Remove'))));
  };
  // Whether those who watch your replays see you as your avatar at all
  const settings = await api('/account/avatar-settings').catch(() => ({ shown: true }));
  const seen = h('label.check', {}, h('input', { type: 'checkbox', checked: settings.shown, onchange: async e => {
    const on = e.target.checked;
    try { await api(`/account/avatar-settings?shown=${on}`, { method: 'PUT' }); status.className = ''; status.textContent = on ? 'Others see your avatar in your replays.' : 'Others see no avatar in your replays. You still do.'; }
    catch (error) { e.target.checked = !on; status.className = 'wrong'; status.textContent = error.message; }
  } }), 'Others see my avatar in my replays');
  const work = async (does, done, doing = '') => {
    choose.disabled = true; status.className = ''; status.textContent = doing;
    try { const { now, more = '' } = await does().then(got => Array.isArray(got) ? { now: got } : got); show(now); status.textContent = done + more; } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    choose.disabled = false;
  };
  input.addEventListener('change', () => {
    const [file] = input.files;
    input.value = '';
    if (file) work(async () => {
      if (file.size > 40 * 1048576) throw new Error('This avatar is over 40 MB.');
      const { openAvatar, readAvatar } = await import('./hyperviewer/avatar.js'), { Body } = await import('./hyperviewer/body.js'), model = readAvatar(await openAvatar(new Uint8Array(await file.arrayBuffer()))), body = new Body(model), loose = body.human && body.cloth?.kinds, moves = loose ? [loose.has('hair') && 'hair', (loose.has('cloth') || loose.has('skirt')) && 'clothes', loose.has('short') && 'small parts'].filter(Boolean) : [];
      return { now: await api('/account/avatars?name=' + encodeURIComponent(file.name), { method: 'PUT', headers: { 'Content-Type': 'application/octet-stream' }, body: file }), more: !body.human ? ' It has no arms and legs that can move, so only its head, hands and body do.' : moves.length ? ` Its ${new Intl.ListFormat('en').format(moves)} move by themselves in realistic graphics.` + (model.rigged?.length ? ` The ${new Intl.ListFormat('en').format(model.rigged)} had no bones for that, so HighSaber added some.` : '') : '' };
    }, 'Avatar added.', 'Trying it…');
  });
  show(await api('/account/avatars'));
  return h('section.panel', {}, h('h2', {}, 'Your avatars'), h('p.dim', {}, 'Who watches your replays from behind or from the side in HyperViewer sees you as your avatar. The HighSaber mod notes which one you wear in the CustomAvatars mod, and replays show that one when it is here. All others show the one you choose. You can also choose yours under Show when you watch others. Add up to two, from PC (.avatar) or Quest (.qavatar or .vrm), 40 MB each. Replays only know where your head and hands were, so the legs and steps are an estimate.'), h('p.dim', {}, 'A public avatar is also shown in the replays of anyone else who wore the very same one, so they don\'t have to upload it. A private one only shows in your replays, and others see it there while the setting below is on.'), seen, rows, h('div.line', {}, choose, input, status));
}

/** Presets for replays that were recorded without any. The server tells what a file is for. */
async function sabersForm() {
  const rows = h('div.edit', {}), status = h('p', { role: 'status' }), input = h('input', { type: 'file', accept: '.reesaber,.json', multiple: true, hidden: true }), choose = h('button', { type: 'button', onclick: () => input.click() }, 'Add presets');
  const size = bytes => bytes < 104858 ? Math.ceil(bytes / 1024) + ' KB' : (bytes / 1048576).toFixed(1) + ' MB', all = list => list.reduce((sum, one) => sum + one.bytes, 0);
  const kinds = [['sabers', 'Sabers', 4, [['leftSaber', 'Left'], ['rightSaber', 'Right']]], ['notes', 'Notes', 4, [['leftArrow', 'Left with an arrow'], ['rightArrow', 'Right with an arrow'], ['leftDot', 'Left with a dot'], ['rightDot', 'Right with a dot']]], ['bombs', 'Bomb', 1, []]];
  const checks = { waiting: 'Trying it on a map…', fine: 'Cuts the notes', turned: 'Was the wrong way round, now fixed', short: 'Doesn\'t reach the notes', empty: 'Nothing here can be shown' };
  let now, timer;
  const show = mine => {
    now = mine;
    clearTimeout(timer);
    // A new saber is tried in the background
    if (mine.sabers.some(one => one.check === 'waiting')) timer = setTimeout(async () => { const next = rows.isConnected && await api('/account/reesabers').catch(() => null); if (next && !choose.disabled && !rows.contains(document.activeElement)) show(next); else if (rows.isConnected) show(now); }, 1500);
    rows.replaceChildren(...kinds.map(([kind, label, most, places]) => h('fieldset.presets', {}, h('legend', {}, label, ' ', h('span.dim', {}, `${mine[kind].length} of ${most}${kind === 'sabers' && mine[kind].length ? `, ${size(all(mine[kind]))} of 24.1 MB` : ''}`)),
      mine[kind].map(one => h('div.line', {}, h('span.what', {}, one.name), one.check && h('span.dim', {}, checks[one.check]), h('span.dim', {}, size(one.bytes)), h('button', { type: 'button', 'aria-label': `Remove ${one.name}`, onclick: () => work(() => api(`/account/reesabers/${kind}/${encodeURIComponent(one.name)}`, { method: 'DELETE' }), 'Preset removed.') }, 'Remove'))),
      mine[kind].length > 0 && places.length > 0 && h('div.places', {}, places.map(([place, name]) => {
        const pick = h('select', { onchange: () => work(() => api(`/account/reesabers/places/${place}?name=${encodeURIComponent(pick.value)}`, { method: 'PUT' }), 'Your replays show it now.', place), 'data-place': place }, h('option', { value: '' }, 'The game\'s own'), mine[kind].map(one => h('option', { value: one.name }, one.name)));
        pick.value = mine.picks[place] ?? '';
        return h('label', {}, name, pick);
      })))));
  };
  const work = async (does, done, place) => {
    choose.disabled = true; status.className = ''; status.textContent = '';
    try { show(await does()); status.textContent = done; } catch (error) { show(now); status.className = 'wrong'; status.textContent = error.message; }
    choose.disabled = false;
    if (place) rows.querySelector(`[data-place=${place}]`)?.focus();
  };
  input.addEventListener('change', () => {
    const files = [...input.files];
    input.value = '';
    // Those before one that can't be added are there all the same
    if (files.length) work(async () => { for (const file of files) now = await api('/account/reesabers?name=' + encodeURIComponent(file.name), { method: 'PUT', headers: { 'Content-Type': 'application/octet-stream' }, body: file }); return now; }, 'Your replays can show it now.');
  });
  show(await api('/account/reesabers'));
  return h('section.panel', {}, h('h2', {}, 'ReeSabers in your replays'), h('p.dim', {}, 'Replays show the preset that your headset recorded. Those recorded without one show the files you add here: .reesaber or .json, up to 8 MB each. You can keep 4 sabers (24.1 MB together), 4 notes and 1 bomb.'), rows, h('div.line', {}, choose, input, status));
}

async function account() {
  const state = await whoAmI();
  if (!state.player) { location.replace('#/signin'); return { content: null }; }
  let to = null; try { to = sessionStorage.getItem(cameFrom); sessionStorage.removeItem(cameFrom); } catch { /* Then nobody came from elsewhere */ }
  if (to) { location.replace(`/api/sites/${to}/enter`); return { content: null }; }
  state.links ??= [];
  const [bans, suspects, mods] = state.roles.admin ? await Promise.all([api('/bans'), api('/suspects'), modRequests()]) : [[], [], null];
  const [sabers, avatar] = await Promise.all([sabersForm(), avatarForm()]);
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
    h('div.bar', {}, h('h1', {}, me.name), h('a.button', { href: '#/player/' + me.id }, 'See your profile'), state.links.map(l => h('a.button', { href: l.address }, l.text)), h('button', { onclick: async () => { await api('/account/signout', { method: 'POST' }); await whoAmI(); location.hash = '/'; } }, 'Sign out')),
    state.limitedUntil && h('section.panel.stack', {}, h('h2', {}, 'New account'), h('p', {}, `Until you pass ${whole(state.limitedUntil)}pp, you can send fewer scores per hour and your replays aren't kept. Scores and PP count as for everyone. Connecting Steam or BeatLeader lifts this right away.`)),
    profileForm(me, state), sabers, avatar,
    await bioForm(me, state),
    h('div.two', {}, h('section.panel.stack', {}, h('h2', {}, 'BeatLeader plays'), connected.steam || connected.beatLeader ? [status, bar, update] : h('p', {}, 'Connect Steam or BeatLeader to bring your plays over.')),
      h('section.panel.stack', {}, h('h2', {}, 'Ways to sign in'), providerNames.filter(([key]) => providers[key] || connected[key]).map(([key, name, path]) => h('div.line', {}, h('span', {}, name), connected[key] ? h('span.tag', {}, 'Connected') : h('a.button', { href: `/auth/${path}/start` }, 'Connect'))),
        state.password && changePassword(), h('a.button', { href: '#/link' }, 'Link a headset'))),
    emailForm(state), discordForm(state),
    h('section.panel.stack', {}, h('h2', {}, 'Your HighSaber secret'), h('p', {}, 'Type this in the mod to link your Quest: open HighSaber in the left menu and choose Use my secret. Anyone who has it can post scores as you, so keep it to yourself.'),
      h('div.line', {}, secret, reveal, copy, renew), told),
    state.blocked.length > 0 && listPanel('Players you blocked', 'They can\'t open your page, plays and replays while signed in.', state.blocked, p => [h('strong', {}, p.name)], 'Unblock', p => `/players/${p.id}/block`),
    suspects.length > 0 && h('section.panel.stack', {}, h('h2', {}, 'Scores over 105%'), h('p', {}, 'These players are marked as possible cheaters. Only admins see this. The scores are worth nothing and have no place, and nobody is banned for them by itself.'),
      suspects.map(s => h('div.line', {}, h('a', { href: '#/player/' + s.player }, h('strong', {}, s.name)), h('span', {}, percent(s.accuracy)), h('span.dim', {}, s.song), h('a.button', { href: '#/watch/' + s.score }, 'Watch')))),
    mods,
    bans.length > 0 && listPanel('Banned players', null, bans, b => [h('strong', {}, b.name), h('span', {}, b.until ? 'until ' + dateOf(b.until) : 'for good'), h('span.dim', {}, [b.reason, b.by && 'by ' + b.by].filter(Boolean).join(', '))], 'Lift ban', b => `/players/${b.player}/ban`),
    state.roles.ranker && reranker(() => gone),
    state.owner ? await linksForm() : deleteAccount(me, state, async () => { await whoAmI(); location.hash = '/'; })] };
}

/** Buttons on the account page for the owner and the players they put in. */
async function linksForm() {
  const rows = h('div.edit', {}), status = h('p', { role: 'status' });
  let links;
  const show = given => { links = given; rows.replaceChildren(...links.map(linkRow)); };
  const save = async (wanted, done) => {
    status.className = ''; status.textContent = '';
    try { show(await api('/links', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(wanted.map(l => ({ text: l.text, address: l.address, players: l.players.map(p => p.id) }))) })); status.textContent = done; }
    catch (error) { status.className = 'wrong'; status.textContent = error.message; }
  };
  const linkRow = link => {
    const who = h('input', { placeholder: 'Profile address or number', required: true, 'aria-label': `Player who may see ${link.text}` }), others = links.filter(l => l !== link), at = links.indexOf(link);
    const change = (players, done) => save(links.with(at, { ...link, players }), done);
    return h('fieldset', {}, h('legend', {}, link.text), h('div.line', {}, h('span.dim', {}, link.address), h('button', { type: 'button', 'aria-label': `Remove ${link.text}`, onclick: () => save(others, 'Link removed.') }, 'Remove link')),
      link.players.map(p => h('div.line', {}, h('span', {}, p.name ?? `Player ${p.id}`), h('button', { type: 'button', 'aria-label': `${p.name ?? p.id} may no longer see ${link.text}`, onclick: () => change(link.players.filter(o => o !== p), 'They can\'t see it any more.') }, 'Remove'))),
      h('form.line', { onsubmit: e => {
        e.preventDefault();
        const id = +(who.value.match(/player\/(\d+)/)?.[1] ?? who.value.trim());
        if (!Number.isSafeInteger(id) || id < 1) { status.className = 'wrong'; status.textContent = 'Paste the address of their profile, or the number in it.'; return; }
        change([...link.players, { id }], 'They can see it now.');
      } }, who, h('button', {}, 'Let them see it')));
  };
  const text = h('input', { required: true, maxLength: 40 }), address = h('input', { type: 'url', required: true, placeholder: 'https://' });
  show(await api('/links'));
  return h('section.panel.stack', {}, h('h2', {}, 'Private links'), h('p.dim', {}, 'Buttons on top of this page. Only you and the players you add here see them. Being an admin isn\'t enough.'), rows,
    h('form.line', { onsubmit: async e => { e.preventDefault(); const wanted = links.length; await save([...links, { text: text.value, address: address.value, players: [] }], 'Link added.'); if (links.length > wanted) text.value = address.value = ''; } }, h('label', {}, 'Text', text), h('label', {}, 'Address', address), h('button', {}, 'Add link')), status);
}

/** Only the owner of the server sees this, on the pages of others. */
function rolesForm(who, launched) {
  const status = h('span', { role: 'status' }), has = { admin: false, ranker: false, manager: false, ...who.roles };
  const role = (key, name, about) => h('label.check', {}, h('input', { type: 'checkbox', checked: has[key], onchange: async e => {
    const box = e.target, wanted = { admin: has.admin, ranker: has.ranker, manager: has.manager, [key]: box.checked };
    box.disabled = true; status.className = ''; status.textContent = '';
    try { Object.assign(has, await api(`/players/${who.id}/roles`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(wanted) })); status.textContent = 'Saved.'; }
    catch (error) { box.checked = has[key]; status.className = 'wrong'; status.textContent = error.message; }
    box.disabled = false;
  } }), h('span', {}, h('strong', {}, name), ' ', h('span.dim', {}, about)));
  return h('section.panel.stack', {}, h('h2', {}, 'Roles'), role('admin', 'Admin', 'can kick and ban players'), role('ranker', 'Rank admin', launched ? 'decides which requested maps get ranked, and can re-rank everything' : 'decides which requested maps get ranked, can re-rank everything, and maps they open are ranked right away'), role('manager', 'Event manager', 'can make events and news'), status);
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
  const overrideStatus = h('p', { role: 'status', hidden: true });
  const overrideHash = h('input', { type: 'text', name: 'hash', required: true, spellcheck: false, autocapitalize: 'off', placeholder: 'BeatSaver map ID (e.g. 56982)' });
  const overrideButton = h('button', { type: 'button' }, 'Vote to bypass like minimum');
  overrideButton.addEventListener('click', async () => {
    const entered = overrideHash.value.trim();
    const mapId = entered.match(/beatsaver\.com\/maps\/([a-zA-Z0-9]+)/i)?.[1] ?? (/^[a-zA-Z0-9]+$/.test(entered) ? entered : null);
    if (!mapId) {
      overrideStatus.hidden = false; overrideStatus.className = 'wrong';
      overrideStatus.textContent = 'Enter a BeatSaver map ID or paste its map URL.';
      return;
    }
    overrideButton.disabled = true; overrideStatus.hidden = false; overrideStatus.className = '';
    overrideStatus.textContent = 'Recording your rank-admin vote…';
    try {
      const { votes, needed = 3 } = await api('/requests/beatsaver/' + encodeURIComponent(mapId) + '/overrule', { method: 'POST' });
      overrideStatus.textContent = votes >= needed
        ? `Override reached: ${votes} of ${needed}. The map is in Approved and gets ranked with the next monthly batch.`
        : `Vote recorded: ${votes} of ${needed} weighted votes. The map is approved once the threshold is reached.`;
      await show();
    } catch (error) {
      overrideStatus.className = 'wrong'; overrideStatus.textContent = error.message;
    } finally { overrideButton.disabled = false; }
  });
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
    judge && h('section.panel.stack', {}, h('h2', {}, 'BeatSaver like-minimum override'), h('p', {}, 'Rank admins can vote to let a map through even when it has too few BeatSaver likes. Three weighted votes are required; the owner vote counts as three. This bypasses the like minimum only, not the ranking rules. Enter the BeatSaver map ID or paste its map URL.'), h('label', {}, 'BeatSaver map ID', overrideHash), overrideButton, overrideStatus),
    state.player ? h('form.panel.stack.ask', { onsubmit: e => { e.preventDefault(); ask({ link: link.value }, send); } },
      h('p', {}, 'A link to BeatSaver requests every difficulty of the map, one to a BeatLeader leaderboard only that difficulty. HighSaber checks it against the ranking rules, then a rank admin decides. Approved maps are ranked once a month. You can ask for a map once you have passed it and it has enough likes on BeatSaver, and runs that No Fail saved don\'t count. A map that a rank admin declined can be requested again after 6 months. On the headset, use the star next to the leaderboard.'), h('label', {}, 'Link to the map', link), send, status)
      : h('div.line', {}, h('a.button.primary', { href: '#/signin' }, 'Sign in to request a map')), list] };
}

/** Only for rank admins. The server tells everyone else that this doesn't exist. */
async function requests(query) {
  const all = await api('/requests/all'), me = (await whoAmI().catch(() => null))?.player, status = h('p', { role: 'status', hidden: true }), wanted = query.get('map');
  const answer = (r, approve, name) => h(approve ? 'button.primary' : 'button', { 'aria-label': `${name} ${r.song.name}`, onclick: async e => {
    const buttons = e.target.parentElement.querySelectorAll('button');
    buttons.forEach(b => { b.disabled = true; });
    try { await api('/requests/' + r.song.hash, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ approve, from: r.state }) }); await whoAmI(); if (location.hash === '#/requests') open(); else if (location.hash.startsWith('#/requests?')) location.hash = '/requests'; }
    catch (error) { status.hidden = false; status.className = 'wrong'; status.textContent = error.message; buttons.forEach(b => { b.disabled = false; }); }
  } }, name);
  const votesOf = r => all.overrules?.[r.song.hash] ?? [], needed = all.overruleVotes ?? 3;
  const countVotes = r => votesOf(r).reduce((total, vote) => total + (vote.weight ?? 1), 0);
  const overruled = r => countVotes(r) >= needed;
  const by = r => ['First requested by ', h('a', { href: '#/player/' + r.player }, r.playerName), ' ' + ago(r.at), r.judgeName ? `, ${r.state === 'declined' ? 'declined' : 'approved'} by ${r.judgeName}` : r.state === 'declined' && ', declined by the checker',
    countVotes(r) > 0 && `. ${overruled(r) ? 'The checker is overruled' : 'Votes to overrule the checker'}: ${votesOf(r).map(v => v.name).join(', ')}`];
  // A map that the checker declined can be approved once enough rank admins vote for it
  const overrule = r => {
    const mine = votesOf(r).some(v => v.player === me?.id), count = countVotes(r);
    return h('button', { disabled: mine, 'aria-label': `Overrule the check for ${r.song.name}`, title: `Needs ${needed} rank admins`, onclick: async e => {
      e.target.disabled = true;
      try { const { votes } = await api('/requests/' + r.song.hash + '/overrule', { method: 'POST' }); status.hidden = false; status.className = ''; status.textContent = votes >= needed ? `The check is overruled on ${r.song.name}. It waits for an answer again.` : `Your vote is in: ${votes} of ${needed}.`; if (votes >= needed) open(); else e.target.textContent = `Overrule the check (${votes} of ${needed})`; }
      catch (error) { status.hidden = false; status.className = 'wrong'; status.textContent = error.message; e.target.disabled = false; }
    } }, mine ? `You voted (${count} of ${needed})` : `Overrule the check (${count} of ${needed})`);
  };
  const section = (title, about, rows, ...buttons) => rows.length > 0 && h('section.main', {}, h('div.bar', {}, h('h2', {}, title), about && h('span.dim', {}, about)), h('ul.rows', {}, rows.map(r => requestRow(r, true, by(r), onBeatSaver(r), ...buttons.map(make => make(r))))));
  const content = [h('h1', {}, 'Requests'), status,
    all.open.length ? section('Waiting for your answer', null, all.open, r => answer(r, true, 'Approve'), r => answer(r, false, 'Decline')) : message('Nothing to answer', 'New requests from players show up here.'),
    section('Approved', (all.running ? 'This month\'s batch is being ranked. ' : '') + 'The next monthly batch is on ' + monthDay(all.next), all.approved, r => answer(r, false, 'Decline')),
    section('Finished', null, all.done), section('Declined', null, all.declined, r => !(!r.judgeName && r.difficulties.every(d => d.check?.breaks)) && answer(r, true, 'Approve'), r => !r.judgeName && overrule(r))].filter(Boolean);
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
