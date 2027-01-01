// This month's batch, what is played right now, events and news. And the page that connects a Discord account
import { h, api, ago, whole, cover, difficultyName, starsTag, difficultyTag, mapCard, message, send } from './ui.js';
import { until } from './community.js';

/** A tall card that leads somewhere, with covers that float over its edge. */
const portal = (kind, title, line, href, covers, picture, onclick) => h('a.portal.' + kind, { href, ...onclick && { onclick } }, h('span.floating', { 'aria-hidden': 'true' }, [...new Set(covers)].slice(0, 5).map(cover), covers.length === 0 && picture && h('img.cover', { src: picture, alt: '' })), h('strong', {}, title), h('span', {}, line));

/** One song of a batch with all its difficulties. */
const songCard = ({ song, votes, difficulties }) => h('li.card', {}, cover(song.cover), h('div.about', {}, h('strong.title', {}, song.name || song.hash),
  h('span.dim', {}, [song.author, song.mapper && 'mapped by ' + song.mapper].filter(Boolean).join(', ')),
  h('div.each', {}, difficulties.map(d => {
    const inside = [difficultyTag(d.difficulty, d.mode), d.state === 'pending' ? h('span.dim', {}, 'Being rated') : starsTag(d.stars, d.state)];
    return d.here ? h('a.onegrade', { href: `#/map/${song.hash}/${encodeURIComponent(d.mode)}/${d.difficulty}`, 'aria-label': `${song.name}, ${difficultyName(d.difficulty)}` }, inside) : h('span.onegrade', {}, inside);
  }))), votes > 0 && h('div.foot', {}, h('span', {}, votes === 1 ? '1 request' : whole(votes) + ' requests')));

/** News and events side by side. They move only when somebody moves them. */
function carousel(items) {
  const track = h('ul.reel', { tabindex: 0, 'aria-label': 'News and events' }, items.map(i => h('li', {}, i.picture && h('img', { src: i.picture, alt: '', loading: 'lazy' }),
    h('div', {}, h('h3', {}, i.kind === 'event' ? h('a', { href: '#/event/' + i.id }, i.title) : i.title), i.text && h('p', {}, i.text), h('p.dim', {}, i.kind === 'event' ? i.when : ago(i.at))))));
  const dots = items.map((_, n) => h('button', { type: 'button', 'aria-label': `Show ${n + 1} of ${items.length}`, onclick: () => show(n) }));
  const at = () => Math.round(track.scrollLeft / Math.max(1, track.clientWidth));
  const show = n => track.scrollTo({ left: Math.min(items.length - 1, Math.max(0, n)) * track.clientWidth, behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
  const back = h('button', { type: 'button', onclick: () => show(at() - 1) }, 'Back'), next = h('button', { type: 'button', onclick: () => show(at() + 1) }, 'Next');
  const mark = () => { dots.forEach((d, n) => n === at() ? d.setAttribute('aria-current', 'true') : d.removeAttribute('aria-current')); back.disabled = at() === 0; next.disabled = at() === items.length - 1; };
  track.addEventListener('scroll', mark, { passive: true });
  mark();
  return h('section.carousel', {}, h('div.bar', {}, h('h2', {}, 'News and events')), track, items.length > 1 && h('div.turn', {}, back, h('div.dots', {}, dots), next));
}

export async function discover(query) {
  const wanted = query.get('batch');
  const [found, events, { news }] = await Promise.all([api('/discover' + (wanted ? '?batch=' + encodeURIComponent(wanted) : '')), api('/events'), api('/news')]);
  const { batch, batches, next, trending } = found, event = events.find(e => e.state !== 'over') ?? events[0], newest = batches[0]?.number ?? 0;
  const coversOf = maps => maps.map(m => m.song.cover), pictures = Object.fromEntries(events.map(e => [e.id, e.picture]));
  const old = batch && batch.number !== newest;
  const title = !batch ? 'This batch' : old ? `Batch #${batch.number}` : `This batch #${batch.number}`;
  const items = news.map(n => ({ ...n, picture: n.kind === 'event' ? pictures[n.id] : n.picture, when: n.ends * 1000 < Date.now() ? 'This event is over' : n.starts * 1000 > Date.now() ? until(n.starts, 'Starts in ') : until(n.ends, 'Ends in ') }));
  return { title: old ? title : 'Discover', content: [
    h('header.portals', {}, h('h1', {}, 'Discover'),
      portal('batch', batch ? `Batch #${newest}` : 'Batch #1', until(next, 'Next batch in '), '#/discover', batch ? coversOf(batch.songs) : [], null, old ? undefined : e => { e.preventDefault(); document.querySelector('.thisbatch').scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' }); }),
      trending.length > 0 && portal('trending', 'Trending', 'Most players in 30 days', '#/maps?sort=played', coversOf(trending.map(t => t.map))),
      event && portal('fest', event.name, event.state === 'over' ? 'The last event' : event.state === 'soon' ? until(event.starts, 'Starts in ') : until(event.ends, 'Ends in '), '#/event/' + event.id, coversOf(event.maps), event.picture)),
    h('div.ways', {}, h('a.button', { href: '#/maps' }, 'All maps'), h('a.button', { href: '#/events' }, 'Events'), h('a.button', { href: '#/playlists' }, 'Playlists'), h('a.button', { href: '#/request' }, 'Requested maps')),
    h('section.main.thisbatch', {}, h('div.bar', {}, h('h2', {}, title), batch && h('span.dim', {}, `${batch.name}, ${batch.songs.length === 1 ? '1 song' : batch.songs.length + ' songs'}`),
      batches.length > 1 && h('label.which', {}, 'Batch', h('select', { onchange: e => { location.hash = '/discover?batch=' + e.target.value; } }, batches.map(b => h('option', { value: b.number, selected: b.number === batch.number }, `#${b.number}, ${b.name}`))))),
      batch && !batch.rated && h('p.dim', { role: 'status' }, 'These maps are being rated. Their stars show up here as they are done.'),
      !batch ? message('The first batch is on its way', until(next, 'It comes in ') + '. Approved requests are ranked together then.', h('a.button.primary', { href: '#/request' }, 'Requested maps'))
        : batch.songs.length ? h('ul.cards', {}, batch.songs.map(songCard)) : message('No maps in this batch', 'None of the requests were approved in time.', h('a.button.primary', { href: '#/request' }, 'Request a map'))),
    trending.length > 0 && h('section.main', {}, h('div.bar', {}, h('h2', {}, 'Trending'), h('a.more', { href: '#/maps?sort=played' }, 'Most played')), h('ul.cards', {}, trending.slice(0, 6).map(mapCard))),
    items.length > 0 && carousel(items),
    h('section.panel.offer', {}, h('div', {}, h('h2', {}, 'Got something to share?'), h('p', {}, 'Ask for a map you miss, or put your favourites together for everybody.')), h('div.line', {}, h('a.button.primary', { href: '#/request' }, 'Request a map'), h('a.button', { href: '#/playlists' }, 'Make a playlist'))),
    found.bot && h('section.panel.offer', {}, h('div', {}, h('h2', {}, 'HighSaber on Discord'), h('p', {}, 'The bot shows ranks, scores, replays and what changes among the clans.')), h('a.button', { href: found.bot, rel: 'noopener' }, 'Add to your server')),
  ] };
}

/** Where the link of /login leads. Nothing is connected until the player says so. */
export async function discordLogin(code) {
  const title = 'Connect Discord', head = h('h1', {}, title), { player } = await api('/account');
  if (!player) return { title, content: [head, message('Sign in to connect your player', 'Then open the link from Discord again.', h('a.button.primary', { href: '#/signin' }, 'Sign in'))] };
  const { discord, before } = await api('/discord/login?code=' + code), status = h('p', { role: 'status' });
  const button = h('button.primary', { onclick: async () => {
    button.disabled = true; status.className = '';
    try { await send('/discord/login', 'POST', { code }); button.remove(); status.textContent = `Connected. The bot knows ${discord} as ${player.name} now. You can close this page.`; }
    catch (error) { status.className = 'wrong'; status.textContent = error.message; button.disabled = false; }
  } }, 'Connect');
  return { title, content: [head, h('section.panel.stack', {}, h('p', {}, 'Is the Discord account ', h('strong', {}, discord), ' yours? Connect it only if you typed /login there yourself.'),
    h('p', {}, 'The bot then shows ', h('strong', {}, player.name), ' as the player of this account.', before && ` It replaces ${before}.`), button, status)] };
}

/** On the account page, once there is something to disconnect. */
export function discordForm(state) {
  if (!state.discord) return null;
  const status = h('p', { role: 'status' }), button = h('button', { onclick: async () => {
    button.disabled = true;
    try { await api('/discord/login', { method: 'DELETE' }); button.remove(); status.textContent = 'Disconnected.'; } catch (error) { status.textContent = error.message; button.disabled = false; }
  } }, 'Disconnect');
  return h('section.panel.stack', {}, h('h2', {}, 'Discord'), h('div.line', {}, h('span', {}, `Connected to ${state.discord}`), button), status);
}
