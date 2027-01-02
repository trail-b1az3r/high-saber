// Events, playlists, the mod's page and accounts with a password
import { h, api, whole, percent, pp, ago, starsTag, typeTag, difficultyTag, cover, mapLink, message, pages, avatar, badge, mapCard, playlistRow, rank, go, send } from './ui.js';

const dayOf = seconds => new Date(seconds * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long' });
const momentOf = seconds => new Date(seconds * 1000).toLocaleString('en', { weekday: 'long', day: 'numeric', month: 'long', hour: 'numeric', minute: '2-digit' });

/** The time until then in its two largest units. */
function left(seconds) {
  const s = Math.max(0, Math.floor(seconds - Date.now() / 1000)), parts = [[Math.floor(s / 86400), 'day'], [Math.floor(s / 3600) % 24, 'hour'], [Math.floor(s / 60) % 60, 'minute'], [s % 60, 'second']];
  const first = Math.min(2, Math.max(0, parts.findIndex(([n]) => n > 0) < 0 ? 2 : parts.findIndex(([n]) => n > 0)));
  return parts.slice(first, first + 2).map(([n, unit]) => `${n} ${unit}${n === 1 ? '' : 's'}`).join(' ');
}

/** The same as text. */
export const until = (seconds, before) => before + left(seconds);

/** Counts down on the page. Stops by itself when it is gone. */
function countdown(event, over) {
  const at = event.state === 'soon' ? event.starts : event.ends, show = h('strong.until', { role: 'timer' }, left(at));
  let seen = false;
  const timer = setInterval(() => {
    if (show.isConnected) seen = true;
    if (!show.isConnected && seen) { clearInterval(timer); return; }
    show.textContent = left(at);
    if (at <= Date.now() / 1000) { clearInterval(timer); if (show.isConnected) over?.(); }
  }, 1000);
  return h('p.when', {}, event.state === 'soon' ? 'Starts in ' : 'Ends in ', show);
}

/** Behind the name the covers of some of its maps, and beside it the chosen picture. */
const covers = e => [h('div.covers', { 'aria-hidden': 'true' }, [...new Set(e.maps.map(m => m.song.cover))].slice(0, 10).map(cover)), e.picture && h('img.poster', { src: e.picture, alt: '' })];

/** On the first page, while an event is on or comes next. */
export const eventBand = event => event && event.state !== 'over' && h('section.event', {}, covers(event),
  h('div', {}, h('h2', {}, h('a', { href: '#/event/' + event.id }, event.name)), countdown(event)),
  h('a.button.primary', { href: '#/event/' + event.id }, event.state === 'soon' ? 'See the maps' : 'See the ranking'));

const ordinal = n => n + (['th', 'st', 'nd', 'rd'][n] ?? 'th');
/** A medal with the place on it, or a star for taking part. */
export const medal = place => h('svg.medal' + (place ? '.of' + place : ''), { viewBox: '0 0 24 30', 'aria-hidden': 'true' }, h('path', { d: 'M5 0h5l2 5 2-5h5l-4 11H9z' }), h('circle', { cx: 12, cy: 19, r: 10 }),
  place ? h('text', { x: 12, y: 24, 'text-anchor': 'middle' }, place) : h('polygon', { points: '12,12 13.9,16.4 18.7,16.8 15,19.9 16.1,24.6 12,22.1 7.900,24.600 9,19.900 5.300,16.800 10.100,16.400' }));

/** What a player got at events, on their page. */
export const awards = all => all?.length > 0 && h('section.main', {}, h('h2', {}, 'Events'), h('ul.awards', {}, all.map(a => h('li', {}, medal(a.rank), h('div', {}, h('a', { href: '#/event/' + a.event }, a.name), h('span.dim', {}, a.rank ? ordinal(a.rank) + ' place' : 'Took part'))))));

export async function events() {
  const [all, { roles }] = await Promise.all([api('/events'), api('/account')]), states = { on: 'On now', soon: 'Coming up', over: 'Over' };
  return { title: 'Events', content: [h('div.bar', {}, h('h1', {}, 'Events'), roles?.manager && h('a.button.primary', { href: '#/make' }, 'Make an event or news')), all.length === 0 && message('No events yet', 'The next one shows up here.'),
    ...Object.entries(states).map(([state, name]) => all.some(e => e.state === state) && h('section.main', {}, h('h2', {}, name), all.filter(e => e.state === state).map(e => state === 'over'
      ? h('section.event', {}, covers(e), h('div', {}, h('h2', {}, h('a', { href: '#/event/' + e.id }, e.name)), h('p.when', {}, `${dayOf(e.starts)} to ${dayOf(e.ends)}`)), h('a.button', { href: '#/event/' + e.id }, 'See the ranking')) : eventBand(e))))] };
}

export async function event(id) {
  const { event: e, ranking, looks, badges } = await api('/events/' + encodeURIComponent(id));
  return { title: e.name, content: [
    h('section.event.open', {}, covers(e), h('div', {}, h('h1', {}, e.name), h('p.about', {}, e.about), e.state === 'over' ? h('p.when', {}, 'This event is over.') : countdown(e, () => dispatchEvent(new HashChangeEvent('hashchange'))),
      h('p.dim', {}, `${momentOf(e.starts)} to ${momentOf(e.ends)}, your time`),
      e.state !== 'over' && h('p.dim', {}, 'Runs on its maps go on the event\'s own leaderboard. One that beats your best replaces it when the event ends.')), h('a.button', { href: `/api/events/${encodeURIComponent(e.id)}/file`, download: true }, 'Download playlist')),
    h('section.main', {}, h('div.bar', {}, h('h2', {}, 'Ranking'), h('span.dim', {}, e.state === 'over' ? 'The final places' : 'Places 1 to 5 win an award. Everyone who clears a map gets the event\'s badge.')), ranking.length ? h('ul.rows', {}, ranking.map(r => h('li.row.place', {}, e.state === 'over' && r.rank <= 5 ? h('span.won', { role: 'img', 'aria-label': ordinal(r.rank) + ' place' }, medal(r.rank)) : rank(r.rank), avatar(r.player, r.name, looks[r.player]), h('div', {}, h('div.title', {}, h('a', { href: '#/player/' + r.player }, r.name), badge(badges[r.player])), h('div.sub', {}, `${r.cleared} of ${e.maps.length} maps`)),
      h('span.right.extra', {}, percent(r.accuracy)), h('span.tag.pp', {}, pp(r.pp)))))
      : message(e.state === 'soon' ? 'The ranking opens with the event' : e.state === 'on' ? 'Nobody has cleared a map yet' : 'Nobody took part', e.state === 'soon' ? 'Runs you set before it starts don\'t count.' : e.state === 'on' ? 'The first clear takes rank 1.' : null)),
    h('section.main', {}, h('h2', {}, 'Maps'), h('ul.cards', {}, e.maps.map(m => mapCard({ map: m, more: e.state === 'over' ? '' : '?kind=event' })))),
  ] };
}

// ---- playlists ----

function locked(from, have) {
  return h('section.panel.stack', {}, h('h2', {}, 'Make your own'), h('p', {}, `Making playlists unlocks at ${whole(from)}pp.${have == null ? '' : ` You have ${whole(Math.floor(have))}pp.`}`),
    have == null ? h('a.button.primary', { href: '#/signin' }, 'Sign in') : h('progress', { max: from, value: Math.min(have, from), 'aria-label': `${whole(Math.floor(have))} of ${whole(from)}pp` }));
}

/** Name and description. Save gets both. */
function listForm(label, list, save) {
  const status = h('p', { role: 'status' }), button = h('button.primary', {}, label), name = h('input', { name: 'name', required: true, maxlength: 60, autocomplete: 'off', value: list?.name ?? '' }), about = h('textarea', { name: 'about', maxlength: 300, rows: 2 }, list?.about ?? '');
  return h('form', { onsubmit: async e => {
    e.preventDefault(); button.disabled = true; status.className = ''; status.textContent = '';
    try { await save({ name: name.value, about: about.value }, status); } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    button.disabled = false;
  } }, h('label', {}, 'Name', name), h('label', {}, 'Description', about), h('div.line', {}, button, status));
}

export async function playlists(query) {
  const at = +(query.get('page') ?? 1), [{ player: me }, latest] = await Promise.all([api('/account'), api('/playlists?page=' + at)]);
  const mine = me ? (await api('/playlists?player=' + me.id)).playlists : [], unlocked = me && latest.pp >= latest.from;
  return { title: 'Playlists', content: h('div.split', {},
    h('div.main', {}, h('h1', {}, 'Playlists'), mine.length > 0 && h('section.main', {}, h('h2', {}, 'Yours'), h('ul.rows', {}, mine.map(l => playlistRow(l)))),
      h('section.main', {}, h('h2', {}, 'From players'), latest.playlists.length ? h('ul.rows', {}, latest.playlists.map(l => playlistRow(l, true))) : message('No playlists yet', 'Players\' playlists show up here once they have maps.')),
      (latest.more || at > 1) && h('div.pages', {}, h('button', { disabled: at <= 1, onclick: () => go('/playlists', { page: at - 1 }) }, 'Previous'), h('button', { disabled: !latest.more, onclick: () => go('/playlists', { page: at + 1 }) }, 'Next'))),
    h('aside', {}, unlocked ? h('section.panel', {}, h('h2', {}, 'New playlist'), listForm('Create playlist', null, async wish => { location.hash = '/playlist/' + (await send('/playlists', 'POST', wish)).id; })) : locked(latest.from, me && latest.pp))) };
}

export async function playlist(id) {
  const { list, maps, mine, mayChange } = await api('/playlists/' + id), status = h('p', { role: 'status' }), rows = h('ul.rows');
  const refs = () => maps.map(m => ({ hash: m.hash, mode: m.mode, difficulty: m.difficulty }));
  // One change after the other, so that a slow one can't undo a later one
  let last = Promise.resolve();
  const save = () => { last = last.then(async () => {
    try { await send('/playlists/' + id, 'PUT', { maps: refs() }); status.className = ''; status.textContent = 'Saved.'; }
    catch (error) { status.className = 'wrong'; status.textContent = error.message; }
  }); };
  const move = (i, to) => { const [one] = maps.splice(i, 1); if (to != null) maps.splice(to, 0, one); show(); save(); };
  const count = h('span.dim');
  function show() {
    count.textContent = maps.length === 1 ? '1 map' : maps.length + ' maps';
    rows.replaceChildren(...maps.map((m, i) => h('li.row.listed', {}, cover(m.song.cover), h('div', {}, h('div.title', {}, h('a', { href: mapLink(m) }, m.song.name || m.hash)), h('div.sub', {}, [m.song.author, m.song.mapper && 'Mapper: ' + m.song.mapper].filter(Boolean).join(', '))), h('div.line.end', {}, starsTag(m.stars, m.state), typeTag(m), difficultyTag(m.difficulty, m.mode)),
      mayChange && h('div.line.end.edits', {}, h('button', { disabled: i === 0, 'aria-label': `Move ${m.song.name} up`, onclick: () => move(i, i - 1) }, 'Up'), h('button', { disabled: i === maps.length - 1, 'aria-label': `Move ${m.song.name} down`, onclick: () => move(i, i + 1) }, 'Down'), h('button', { 'aria-label': `Remove ${m.song.name}`, onclick: () => move(i) }, 'Remove')))));
    empty.hidden = maps.length > 0;
  }
  const empty = message('No maps yet', mine ? 'Open a ranked map and choose this playlist under Add to playlist.' : null, mine && h('a.button', { href: '#/maps' }, 'Browse maps'));
  let sure = false;
  const remove = h('button', { onclick: async () => {
    if (!sure) { sure = true; remove.textContent = 'Yes, delete it'; return; }
    try { await api('/playlists/' + id, { method: 'DELETE' }); location.hash = '/playlists'; } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
  } }, 'Delete playlist');
  const title = h('h1', {}, list.name), about = h('p', {}, list.about);
  show();
  return { title: list.name, content: [h('div.bar', {}, title, h('a.button.primary', { href: `/api/playlists/${id}/file`, download: true }, 'Download playlist')), about,
    h('div.line', {}, h('span.dim', {}, 'By '), h('a', { href: '#/player/' + list.player }, list.playerName), count, h('span.dim', {}, 'changed ' + ago(list.changed)), status), rows, empty,
    mayChange && h('details.panel', {}, h('summary', {}, 'Name and description'), listForm('Save', list, async (wish, told) => { await send('/playlists/' + id, 'PUT', wish); title.textContent = wish.name.trim(); about.textContent = wish.about; told.textContent = 'Saved.'; })), mine && h('div.pages', {}, remove)] };
}

/** On the page of a map, for those who can make playlists. */
export function addToPlaylist(m) {
  const box = h('div.stack.adding', { hidden: true });
  (async () => {
    const { player: me } = await api('/account');
    if (!me) return;
    const { playlists: mine, from, pp: have } = await api('/playlists?player=' + me.id);
    if (have < from) return;
    const status = h('p.dim', { role: 'status' }), pick = h('select', { 'aria-label': 'Add to playlist', onchange: async () => {
      const id = pick.value, name = pick.selectedOptions[0].textContent;
      pick.disabled = true; status.className = 'dim';
      try {
        if (id === 'new') { location.hash = '/playlists'; return; }
        const { maps } = await api('/playlists/' + id), one = { hash: m.hash, mode: m.mode, difficulty: m.difficulty };
        if (maps.some(x => x.hash === m.hash && x.mode === m.mode && x.difficulty === m.difficulty)) status.textContent = `It is in ${name} already.`;
        else { await send('/playlists/' + id, 'PUT', { maps: [...maps.map(x => ({ hash: x.hash, mode: x.mode, difficulty: x.difficulty })), one] }); status.textContent = `Added to ${name}.`; }
      } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
      pick.disabled = false; pick.value = '';
    } }, h('option', { value: '' }, 'Add to playlist'), mine.map(l => h('option', { value: l.id }, l.name)), h('option', { value: 'new' }, 'New playlist…'));
    box.append(pick, status); box.hidden = false;
  })().catch(() => {});
  return box;
}

// ---- the mod ----

const megabytes = size => (size / 1048576).toFixed(1) + ' MB';
const timesOf = f => ` · ${(f.downloads ?? 0).toLocaleString()} download${f.downloads === 1 ? '' : 's'}`;
export async function getMod() {
  const { from, open, files, pcFiles = [] } = await api('/downloads');
  const version = f => /1\.\d\d\.\d+/.exec(f.name)?.[0] ?? '', kinds = [['HighSaber', 'Leaderboards, replays and your PP in the song menu.', f => f.name.startsWith('HighSaber')], ['Better Song Search', 'Finds and downloads songs, with filters for HighSaber\'s ranked maps and for artists.', f => f.name.startsWith('BetterSongSearch')],
    ['Vivify', 'Shows Vivify maps with their own scenery, effects and shaders. Install one of the two: Lite leaves out the newer features.', f => f.name.startsWith('Vivify-'), f => f.name.startsWith('Vivify-Lite') ? 'Vivify Lite' : 'Vivify', 'https://github.com/trail-b1az3r/vivify-quest'],
    ['Replay4Vivify', 'Records your plays as BSRP replays, plays them back in the game with Vivify effects, and renders them as videos in H264, HEVC, AV1 or VP9.', f => f.name.startsWith('Replay4Vivify')]].filter(([, , mine]) => files.some(mine));
  return { title: 'Get the mod', content: [h('h1', {}, 'Get the mod'),
    from && h('p', {}, `The mod can be downloaded from ${momentOf(from)}.`, open && h('span.dim', {}, ' Until then only admins see these files.')),
    h('section.panel.stack', {}, h('h2', {}, 'Mods Before Sunday'), h('p', {}, 'The easiest way: mods Beat Saber and installs these mods and many others from your browser. Plug your Quest into a computer and open it in Chrome or Edge, or in Firefox with an extension.'),
      h('div.line', {}, h('a.button.primary', { href: '/mbs/', target: '_blank', rel: 'noopener' }, 'Open Mods Before Sunday'))),
    h('section.panel.stack', {}, h('h2', {}, 'HighSaber for PC'), h('p', {}, 'Alpha test builds for Beat Saber 1.40.8 and 1.45.3, open to everyone. The parts that work inside the game have not been tried in it yet, so expect bugs. Needs BSIPA, BeatSaberMarkupLanguage, SiraUtil and LeaderboardCore. Extract the ZIP into your Beat Saber installation folder.'),
      pcFiles.length ? pcFiles.map(f => h('div.line', {}, h('a.button.primary', { href: '/api/downloads/pc/' + encodeURIComponent(f.name), download: true }, 'Beat Saber PC ' + version(f)), h('span.dim', {}, megabytes(f.size) + timesOf(f))))
        : h('p.dim', {}, 'PC builds have not been published to the server yet.')),
    files.length === 0 ? message('No files yet', 'The mod for Quest shows up here.') : h('div.two', {}, kinds.map(([name, about, mine, called, source]) => h('section.panel.stack', {}, h('h2', {}, name), h('p', {}, about),
      files.filter(mine).map(f => [f, `${called ? called(f) + ' for' : 'For'} Beat Saber ${version(f)}`]).map(([f, label]) => h('div.line', {}, open ? h('a.button.primary', { href: '/api/downloads/' + encodeURIComponent(f.name), download: true }, label) : h('span', {}, label), h('span.dim', {}, megabytes(f.size) + timesOf(f)))), source && h('p', {}, h('a', { href: source, target: '_blank', rel: 'noopener' }, 'Source code and licenses'))))),
    h('section.panel', {}, h('h2', {}, 'Install a file on a Quest'), h('ol', {}, h('li', {}, 'Your Beat Saber must be version 1.47.0, 1.45.3, 1.40.8 or 1.40.6 and already modded. Pick the file for your version.'), h('li', {}, 'Open your mod manager, such as ', h('a', { href: '/mbs/', target: '_blank', rel: 'noopener' }, 'Mods Before Sunday'), ', and upload the file there.'), h('li', {}, 'Start the game, press HighSaber in the left menu and link the headset.')), h('div.line', {}, h('a.button', { href: '#/link' }, 'Link headset'))),
  ] };
}

// ---- accounts with a password ----

export function passwordForms(done, mails) {
  const form = (label, path, fresh) => {
    const status = h('p.wrong', { role: 'status' }), button = h('button' + (fresh ? '.primary' : ''), {}, label);
    const name = h('input', { name: 'username', required: true, maxlength: fresh ? 36 : 100, autocomplete: 'username' }), password = h('input', { type: 'password', name: 'password', required: true, minlength: fresh ? 10 : null, maxlength: 200, autocomplete: fresh ? 'new-password' : 'current-password' });
    return h('form', { onsubmit: async e => {
      e.preventDefault(); button.disabled = true; status.textContent = '';
      try { await send(path, 'POST', { name: name.value, password: password.value }); await done(); }
      catch (error) { status.textContent = error.message; }
      button.disabled = false;
    } }, h('label', {}, mails && !fresh ? 'Name or email' : 'Name', name), h('label', {}, fresh ? 'Password, at least 10 characters' : 'Password', password), button, status);
  };
  return h('div.two', {}, h('section.panel', {}, h('h2', {}, 'Create an account'), form('Create account', '/account/signup', true), h('p.dim', {}, 'New accounts can send fewer scores per hour, and their replays aren\'t kept, until they pass 1,700pp or connect Steam or BeatLeader. ' + (mails ? 'Keep your password safe: only accounts with an email can get a new one.' : 'There is no email, so nobody can reset a lost password: keep it safe.'))),
    h('section.panel', {}, h('h2', {}, 'Sign in with a password'), form('Sign in', '/account/signin', false), mails && h('div.line', {}, h('a.button', { href: '#/forgot' }, 'I forgot my password'))));
}

/** A form of one page: what it asks for, and what it says when that worked. */
function askForm(label, inputs, act) {
  const status = h('p', { role: 'status' }), button = h('button.primary', {}, label);
  return h('form.panel.stack.ask', { onsubmit: async e => {
    e.preventDefault(); button.disabled = true; status.className = ''; status.textContent = '';
    try { status.textContent = await act() ?? ''; } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    button.disabled = false;
  } }, inputs, h('div.line', {}, button), status);
}

export async function forgot() {
  const address = h('input', { type: 'email', name: 'email', required: true, maxlength: 254, autocomplete: 'email' });
  return { title: 'Forgotten password', content: [h('h1', {}, 'Choose a new password'), askForm('Send the link', [h('p', {}, 'If this email belongs to an account, a link to choose a new password goes there. It works for an hour.'), h('label', {}, 'Email', address)],
    async () => { await send('/account/email/forgot', 'POST', { address: address.value }); return 'If an account has this email, the link is on its way. Look in the spam folder too.'; })] };
}

export function newPassword(done) {
  return async key => {
    const password = h('input', { type: 'password', name: 'password', required: true, minlength: 10, maxlength: 200, autocomplete: 'new-password' });
    return { title: 'New password', content: [h('h1', {}, 'Choose a new password'), askForm('Save and sign in', [h('label', {}, 'New password, at least 10 characters', password), h('p.dim', {}, 'Other browsers are signed out.')],
      async () => { await send('/account/email/password', 'POST', { key, password: password.value }); await done(); })] };
  };
}

export async function confirmEmail(key) {
  return { title: 'Confirm your email', content: [h('h1', {}, 'Confirm your email'), askForm('Confirm', [h('p', {}, 'After this you can sign in with your email, and get a new password if you forget yours.')],
    async () => { await send('/account/email/confirm', 'POST', { key }); return 'Confirmed. You can sign in with it now.'; })] };
}

/** Where a player adds, changes or removes their email. */
export function emailForm(state) {
  if (!state.mails || (!state.email && !state.mayHaveEmail)) return null;
  let has = state.email;
  const address = h('input', { type: 'email', name: 'email', required: true, maxlength: 254, autocomplete: 'email' }), password = h('input', { type: 'password', name: 'password', required: true, autocomplete: 'current-password' }), status = h('p', { role: 'status' }), button = h('button', {}, 'Send the link');
  const act = async (what, done) => { status.className = ''; status.textContent = ''; try { await what(); status.textContent = done; return true; } catch (error) { status.className = 'wrong'; status.textContent = error.message; } };
  const shown = h('div.line', { hidden: !has }, h('span', {}, has ?? ''), h('button', { type: 'button', onclick: async () => { if (await act(() => send('/account/email', 'DELETE', {}), 'Removed.')) { has = null; shown.hidden = true; } } }, 'Remove'));
  return h('section.panel.stack', {}, h('h2', {}, 'Your email'), h('p.dim', {}, 'To sign in with, and to get a new password if you forget yours. Nobody else sees it.'), shown,
    state.mayHaveEmail && h('form.stack', { onsubmit: async e => {
      e.preventDefault(); button.disabled = true;
      if (await act(() => send('/account/email', 'PUT', { address: address.value, password: password.value }), 'A link is on its way. Open it to confirm this email.')) password.value = '';
      button.disabled = false;
    } }, h('label', {}, has ? 'New email' : 'Email', address), state.password && h('label', {}, 'Your password', password), h('div.line', {}, button)), status);
}

export function changePassword() {
  const status = h('p', { role: 'status' }), old = h('input', { type: 'password', name: 'old', required: true, autocomplete: 'current-password' }), next = h('input', { type: 'password', name: 'new', required: true, minlength: 10, maxlength: 200, autocomplete: 'new-password' }), button = h('button', {}, 'Change password');
  return h('details', {}, h('summary', {}, 'Change password'), h('form.below', { onsubmit: async e => {
    e.preventDefault(); button.disabled = true; status.className = ''; status.textContent = '';
    try { await send('/account/password', 'PUT', { old: old.value, password: next.value }); old.value = next.value = ''; status.textContent = 'Changed. Other browsers are signed out.'; }
    catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    button.disabled = false;
  } }, h('label', {}, 'Old password', old), h('label', {}, 'New password, at least 10 characters', next), button, status));
}

/** Asks twice: a click first, then the username, a backslash and the password. */
export function deleteAccount(me, state, done) {
  const day = new Date(state.batch * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric' }), steam = state.connected.steam, example = state.password ? me.name + '\\your password' : me.name;
  const status = h('p.wrong', { role: 'status' }), typed = h('input', { type: state.password ? 'password' : 'text', required: true, autocomplete: 'off', spellcheck: 'false' }), button = h('button.danger', {}, 'Delete my account');
  const seen = h('input', { type: 'checkbox', onchange: () => { typed.type = seen.checked ? 'text' : 'password'; } });
  const close = () => { form.hidden = true; first.hidden = false; typed.value = status.textContent = ''; };
  const form = h('form', { hidden: true, onsubmit: async e => {
    e.preventDefault(); button.disabled = true; status.textContent = '';
    try { await send('/account/delete', 'POST', { typed: typed.value }); return await done(); } catch (error) { status.textContent = error.message; }
    button.disabled = false;
  } }, h('label', {}, state.password ? 'Your username, a backslash and your password' : 'Your username', typed), h('p.dim', {}, 'Like this: ', h('code', {}, example)),
    state.password && h('label.check', {}, seen, h('span', {}, 'Show what I type')), status, h('div.line', {}, button, h('button', { type: 'button', onclick: close }, 'Keep my account')));
  const first = h('button.danger', { type: 'button', onclick: () => { first.hidden = true; form.hidden = false; typed.focus(); } }, 'Delete account');
  return h('section.panel.stack', {}, h('h2', {}, 'Delete account'),
    h('p', {}, `You are signed out everywhere and your name changes to UNKNOWN right away. Your scores stay under that name. Your replays, pictures, bio, presets and playlists are deleted with the next batch on ${day}.`),
    h('p', {}, steam ? `Until ${day}, you can get your account back by signing in with Steam. After that it's gone for good.` : 'You can\'t get it back: only accounts connected to Steam can be recovered, until the next batch. Yours isn\'t connected.'),
    first, form);
}
