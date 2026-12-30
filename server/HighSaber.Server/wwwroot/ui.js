// Small pieces every page uses. Text always goes in as text, never as HTML.
export function h(tag, props = {}, ...children) {
  const [name, ...classes] = tag.split('.');
  const svg = ['svg', 'path', 'line', 'text', 'polygon', 'circle', 'rect', 'title', 'g'].includes(name);
  const element = svg ? document.createElementNS('http://www.w3.org/2000/svg', name) : document.createElement(name || 'div');
  if (classes.length) element.setAttribute('class', classes.join(' '));
  for (const [key, value] of Object.entries(props ?? {})) {
    if (value == null || value === false) continue;
    if (key.startsWith('on')) element.addEventListener(key.slice(2), value);
    else if (key === 'style') Object.assign(element.style, value);
    else if (key === 'vars') for (const [k, v] of Object.entries(value)) element.style.setProperty(k, v);
    else element.setAttribute(key, value === true ? '' : value);
  }
  element.append(...children.flat(Infinity).filter(c => c != null && c !== false));
  return element;
}

export class ApiError extends Error { constructor(message, status) { super(message); this.status = status; } }

// The version of these scripts is in their address. Answers say which one the server has now
const version = import.meta.url.match(/\/v\/(\w+)\//)?.[1];
let updated = false;
/** The website has changed since this page was opened. */
export const isOld = () => updated;

export async function api(path, options) {
  let response;
  try { response = await fetch('/api' + path, options); }
  catch { throw new ApiError('HighSaber isn\'t running, or this device lost the connection to it.', 0); }
  // Cloudflare's answer when no server is there. Its page for that knows whether the other one takes over
  if (response.status === 530) {
    const { moving, seconds } = await fetch('/moving').then(r => r.json()).catch(() => ({}));
    throw new ApiError(moving ? `HighSaber is changing server. ${seconds > 0 ? `It should be back in about ${seconds} seconds.` : 'It should be back any moment.'}` : 'HighSaber\'s server is offline.', 530);
  }
  const now = response.headers.get('X-Site-Version');
  if (version && now && now !== version) updated = true;
  const body = await response.json().catch(() => null);
  if (!response.ok) throw new ApiError(body?.error ?? `The server answered with error ${response.status}.`, response.status);
  return body;
}

const number = new Intl.NumberFormat('en');
export const whole = v => number.format(Math.round(v));
export const percent = v => (v * 100).toFixed(2) + '%';
export const pp = v => v.toFixed(v >= 1000 ? 0 : 2) + 'pp';
export const clock = s => `${Math.floor(Math.max(0, s) / 60)}:${String(Math.floor(Math.max(0, s) % 60)).padStart(2, '0')}`;
export const ago = seconds => {
  const past = Date.now() / 1000 - seconds, words = new Intl.RelativeTimeFormat('en', { numeric: 'auto' });
  for (const [unit, size] of [['year', 31536000], ['month', 2592000], ['week', 604800], ['day', 86400], ['hour', 3600], ['minute', 60]])
    if (past >= size) return words.format(-Math.floor(past / size), unit);
  return 'just now';
};

// The game's difficulty colours
export const colors = { Easy: '#5fd38a', Normal: '#6fc3ff', Hard: '#ff9d57', Expert: '#ff7684', ExpertPlus: '#c9a0ff' };
export const difficultyName = d => d === 'ExpertPlus' ? 'Expert+' : d;
/** A padlock in chains: a light show, which can never be ranked. */
export const chainedLock = () => h('svg.chained', { viewBox: '0 0 24 24', role: 'img', 'aria-label': 'Light show, can never be ranked' }, h('title', {}, 'Light show, can never be ranked'),
  h('path', { d: 'M8 11V8a4 4 0 0 1 8 0v3' }), h('rect', { x: 5, y: 11, width: 14, height: 10, rx: 2 }),
  [[3, 10], [8, 13.5], [13, 17], [21, 10], [16, 13.5], [11, 17]].map(([x, y], i) => h('rect', { x: x - 3, y: y - 1.6, width: 6, height: 3.2, rx: 1.6, transform: `rotate(${i < 3 ? 35 : -35} ${x} ${y})` })));
export const difficultyTag = (difficulty, mode, lightShow) =>
  h('span.tag.diff', { vars: { '--diff': colors[difficulty] ?? '' } }, difficultyName(difficulty) + (mode && mode !== 'Standard' ? ' ' + mode : ''), (lightShow || mode === 'Lightshow') && chainedLock());
/** A song that comes with the game or was bought in it has a name where maps have a hash. Its files are only on the headset. */
export const ofGame = hash => !/^[0-9a-f]{40}$/i.test(hash);
/** "rated" maps have stars but give no pp. */
export const hasStars = state => state === 'ranked' || state === 'rated';
/** Was: the stars from before a new PP version, which the server only sends in its first week. */
export const starsTag = (stars, state, was) => h('span.tag' + (hasStars(state) ? '.stars' : '.dim'), was ? { title: `${was.stars.toFixed(2)}★ before PPv${was.release}` } : {}, was && h('span.was', {}, was.stars.toFixed(2) + ' → '), hasStars(state) ? stars.toFixed(2) + '★' : state === 'pending' ? 'Rating…' : 'Unranked');
const typeAbout = { rattlesnake: 'Unusual angles and patterns', cobra: 'Unusual angles and patterns, and hard ones', penguin: 'Clean, precise cuts, at an easy level', seal: 'Clean, precise cuts', snail: 'Regular patterns at a low speed', turtle: 'Regular patterns at a moderate speed', rabbit: 'Fast swings', cheetah: 'Very fast swings', camel: 'Fast and long: made to tire you out', linear: 'Straight up and down, with few turns', bombs: 'Bombs that force resets', fitbeat: 'Walls to duck under' };
const typeIcon = sign => h('i.sign', { vars: { '--sign': `url(/types/${sign.icon}.png)` } });
/** What a ranked map asks for most, then what else is special about it. */
export const typeTag = map => map.signs?.map(sign => sign.kind === 'extra' ? h('span.tag.sort.extra', { title: `${sign.name}: ${typeAbout[sign.icon]}`, role: 'img', 'aria-label': sign.name }, typeIcon(sign)) : h('span.tag.sort.' + sign.kind, { title: typeAbout[sign.icon] }, typeIcon(sign), sign.name));
// Warmer to cooler, like BeatLeader's accuracy colours
export const accuracyColor = a => a >= 1 ? '#d9a6ff' : a >= .95 ? '#ff8296' : a >= .9 ? '#ffb454' : a >= .85 ? '#7ddf9c' : '#8fc7ff';
export const gradeColors = { SSS: '#d9a6ff', 'SS+': '#ff8296', SS: '#ffb454', 'S+': '#7ddf9c', S: '#8fc7ff', A: '#b9a6cc' };
// SSS needs every note at 115, which is 100%
export const grades = [['SSS', 1], ['SS+', .95], ['SS', .9], ['S+', .85], ['S', .8], ['A', 0]];
export const gradeOf = a => grades.find(([, from]) => a >= from)[0];
export const accuracyTag = a => h('span.tag', { style: { color: accuracyColor(a) } }, percent(a));
// Covers of maps come from BeatSaver, those of the game's own songs from BeatLeader
export const cover = url => /^https:\/\/(([\w-]+\.)*beatsaver\.com|cdn\.assets\.beatleader\.com)\//.test(url ?? '') ? h('img.cover', { src: url, alt: '', loading: 'lazy' }) : h('img.cover.none', { src: 'logo.webp', alt: '' });
export const glow = url => /^https:\/\/(([\w-]+\.)*beatsaver\.com|cdn\.assets\.beatleader\.com)\/[\w./-]+$/.test(url ?? '') ? h('div.glow', { style: { backgroundImage: `url("${url}")` } }) : null;
export const mapLink = m => `#/map/${encodeURIComponent(m.hash)}/${encodeURIComponent(m.mode)}/${m.difficulty}`;
export const mistakes = s => s.fullCombo ? h('span', {}, 'FC') : h('span.wrong', { title: `${s.misses} missed, ${s.badCuts} bad cuts, ${s.bombs} bombs` }, s.misses + s.badCuts + s.bombs + '✕');
export const message = (title, text, ...more) => h('div.note', {}, h('strong', {}, title), text && h('span', {}, text), ...more);
export const pages = (page, size, total, go) => total <= size ? null : h('div.pages', {},
  h('button', { disabled: page <= 1, onclick: () => go(page - 1) }, 'Previous'), h('span.dim', {}, `Page ${page} of ${Math.ceil(total / size)}`),
  h('button', { disabled: page * size >= total, onclick: () => go(page + 1) }, 'Next'));

// A player's picture, or their first letter, in a frame of their colour. The logo's colours are the start
export const shades = ['#ff1fff', '#b93aff', '#ff2d7e', '#8cffff', '#ff8ad8', '#8f7bff'];
export const shadeOf = (id, look) => /^#[0-9a-f]{6}$/.test(look?.color ?? '') ? look.color : shades[id % shades.length];
export const imageOf = (id, look, kind) => look?.[kind] ? `/api/players/${id}/${kind}?v=${look[kind]}` : null;
export const avatar = (id, name, look, picture = imageOf(id, look, 'picture')) => h('span.avatar' + ({ glow: '.glow', cut: '.cut', none: '.bare' }[look?.frame] ?? ''), { 'aria-hidden': 'true', vars: { '--shade': shadeOf(id, look) } },
  picture ? h('img', { src: picture, alt: '' }) : h('b', {}, [...name][0]?.toUpperCase() ?? '?'));

/** A small emblem next to the name: a crown for the owner, a star for the first players. */
export const badge = (of, plain) => of && h('svg.badge.' + (of.kind === 'owner' ? 'owner' : of.kind === 'pcvr' ? 'pcvr' : 'first'), { viewBox: '0 0 24 24', ...plain ? { 'aria-hidden': 'true' } : { role: 'img', 'aria-label': of.text } }, plain ? null : h('title', {}, of.text),
  of.kind === 'pcvr' ? h('path', { d: 'M4.1 3.2 9 6.4a8.4 8.4 0 0 1 6 0l4.9-3.2-.6 7.1a9 9 0 1 1-14.6 0z' }) : h('path', { d: 'M12 1 22 6.5v11L12 23 2 17.5v-11z' }),
  of.kind === 'pcvr' ? h('path', { d: 'M8.1 13.2a1.15 1.15 0 1 0 0-.01zm7.8 0a1.15 1.15 0 1 0 0-.01zM9 17q3 2.2 6 0', fill: 'none', stroke: 'currentColor', 'stroke-width': 1.5, 'stroke-linecap': 'round' }) : h('path', { d: of.kind === 'owner' ? 'M6 16.5V8.5l3.5 3L12 7l2.5 4.5 3.5-3v8z' : 'm12 5.800 1.900 4 4.300.5-3.200 3 .9 4.300-3.900-2.200-3.900 2.200.9-4.300-3.200-3 4.300-.5z' }));

/** BeatLeader's skill triangle: how much of the map is tech, accuracy and passing. */
export function triangle(rating) {
  const top = 15, center = [95, 92], corners = [['Tech', rating.tech, -90, 'var(--tech)'], ['Acc', rating.acc, 150, 'var(--acc)'], ['Pass', rating.pass, 30, 'var(--pass)']];
  const at = (angle, size) => [center[0] + Math.cos(angle * Math.PI / 180) * size, center[1] + Math.sin(angle * Math.PI / 180) * size];
  const points = list => list.map(p => p.map(v => v.toFixed(1)).join()).join(' ');
  return h('svg.triangle', { viewBox: '0 0 190 160', role: 'img', 'aria-label': corners.map(([n, v]) => `${n} ${v.toFixed(2)}`).join(', ') },
    [1, .5].map(s => h('polygon', { points: points(corners.map(c => at(c[2], 66 * s))), fill: s === 1 ? '#0003' : 'none', stroke: '#fff3' })),
    h('polygon', { points: points(corners.map(c => at(c[2], 66 * Math.min(1, Math.max(.04, c[1] / top))))), fill: '#ff1fff77', stroke: '#fff', 'stroke-width': 1.5, 'stroke-linejoin': 'round' }),
    corners.map(([name, value, angle, color], i) => {
      const [x, y] = at(angle, 66);
      return h('text', { x: i === 0 ? x : i === 1 ? 2 : 188, y: i === 0 ? y - 9 : y + 22, 'text-anchor': ['middle', 'start', 'end'][i], style: { fill: color } }, `${name} ${value.toFixed(2)}`);
    }));
}

/** The two ways to watch a play: BeatLeader's web replays, and HighSaber's own HyperViewer. */
/** Buttons that copy a link to a replay, which shows a card where it is pasted, and the code that puts the replay on another site. */
export function share(id) {
  const told = h('span.dim', { role: 'status' }), link = `${location.origin}/watch/${id}`;
  const code = `<iframe src="${location.origin}/embed/${id}" width="960" height="540" allow="fullscreen; autoplay" allowfullscreen style="border:0"></iframe>`;
  const copy = (text, done) => async () => { told.textContent = await navigator.clipboard.writeText(text).then(() => done, () => 'This browser didn\'t allow copying.'); };
  // Videos are made ahead. The one of a new play may still be on its way, and is made first when someone shares it
  const soon = 'Pasted now, Discord plays the song with its cover. To play the replay itself, wait about a minute before you paste it.';
  const said = { ready: 'Link copied. Pasted in Discord, the replay plays right there.', making: 'Link copied. Its video is being made. ' + soon, waiting: 'Link copied. Its video is next. ' + soon };
  const video = async () => {
    await copy(link, '')();
    if (told.textContent) return;
    let state = 'none';
    try { state = (await api(`/scores/${id}/clip`, { method: 'POST' })).state; } catch { state = (await api(`/scores/${id}/clip`).catch(() => ({ state: 'none' }))).state; }
    told.textContent = said[state] ?? 'Link copied. Pasted in Discord and elsewhere, it shows a card.';
    if (state !== 'making' && state !== 'waiting') return;
    const wait = setInterval(async () => {
      if (!told.isConnected) return clearInterval(wait);
      const now = (await api(`/scores/${id}/clip`).catch(() => ({ state }))).state;
      if (now === 'ready') { clearInterval(wait); told.textContent = 'The video is ready: paste the link now and the replay plays in Discord.'; }
      else if (now === 'failed') { clearInterval(wait); told.textContent = 'The video couldn\'t be made. The link still plays the song with its cover.'; }
      else told.textContent = said[now] ?? told.textContent;
    }, 10000);
  };
  return h('div.line.share', {}, h('button', { type: 'button', onclick: video }, 'Copy link'),
    h('button', { type: 'button', onclick: copy(code, 'Embed code copied. It shows the replay on another website.') }, 'Copy embed code'), told);
}

const viewers = [['replay', 'BeatLeader viewer', 'icons/beatleader-replay.svg'], ['watch', 'HyperViewer', 'icons/note.svg']];
/** BeatLeader's viewer can't do without the files of the map. */
export const viewersOf = hash => ofGame(hash) ? viewers.filter(([path]) => path === 'watch') : viewers;
/** Opens a play's replay straight from a list. */
export const playButton = s => h('span.watchit', {}, s.replay && viewersOf(s.hash).map(([path, name, icon]) => h('a', { href: `#/${path}/${s.id}`, title: `Watch in ${name}`, 'aria-label': `Watch the replay of ${s.song || s.hash}, ${s.playerName}, in ${name}` }, h('img', { src: icon, alt: '', width: 22, height: 22 }))));

export const go = (path, query) => { location.hash = path + '?' + new URLSearchParams(query); };
export const rank = r => h('span.rank' + (['', '.first', '.second', '.third'][r] ?? ''), {}, '#' + r);
/** Sends JSON. */
export const send = (path, method, body) => api(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });

export const mapCard = ({ map: m, players, more = '' }) => h('li.card', {}, cover(m.song.cover), h('div.about', {}, h('a.title', { href: mapLink(m) + more }, m.song.name || m.hash),
  h('span.dim', {}, [m.song.author, m.song.mapper && 'mapped by ' + m.song.mapper].filter(Boolean).join(', ')), h('div.tags', {}, starsTag(m.stars, m.state, m.was), typeTag(m), difficultyTag(m.difficulty, m.mode))),
  h('div.foot', {}, m.song.duration > 0 && h('span', {}, clock(m.song.duration)), players != null && h('span', {}, players === 0 ? 'Not played' : players === 1 ? '1 player' : players + ' players')));

export const playlistRow = (l, by) => h('li.row.listed', {}, cover(l.cover), h('div', {}, h('div.title', {}, h('a', { href: '#/playlist/' + l.id }, l.name)), h('div.sub', {}, [by && 'By ' + l.playerName, l.about].filter(Boolean).join(', '))), h('span.right.dim', {}, l.maps === 1 ? '1 map' : l.maps + ' maps'));

export const tabs = (options, chosen, href) => h('div.tabs', {}, options.map(([key, name]) => h('a', { href: href(key), 'aria-current': key === chosen && 'true' }, name)));

const endings = { failed: 'Failed', quit: 'Quit', restart: 'Restarted' };
/** A whole run that isn't the player's best. Like every attempt it only counts for them. */
export const lower = s => s.ending === 'lower';
export const ended = s => (endings[s.ending] ?? 'Failed') + (s.reached > 0 ? ` at ${Math.round(s.reached * 100)}%` : '');

export const result = s => s.failed && !lower(s) ? h('span.tag.wrong', { title: 'How much of the map was played' }, ended(s)) : s.state === 'ranked' ? h('span.tag.pp', {}, pp(s.pp)) : s.state === 'rated' ? h('span') : h('span.tag.dim', {}, s.state === 'pending' ? 'Rating…' : 'Unranked');

export const figure = (name, value) => h('div', {}, h('dt', {}, name), h('dd', {}, value));
