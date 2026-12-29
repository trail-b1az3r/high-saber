// Clans: the list, one clan, and the map of who holds which ranked map.
import { h, api, send, whole, percent, pp, avatar, badge, rank, cover, difficultyTag, difficultyName, starsTag, mapLink, message, go } from './ui.js';

const eyeColor = '#9b4dff';
const orb = () => h('img.orb', { src: '/eyes.webp', alt: '', width: 72, height: 72 });

/** The five skills as the points of a pentagram. A share of 40% or more reaches the tip. */
function pentagram(skills, color) {
  const names = [['acc', 'Acc'], ['tech', 'Tech'], ['stamina', 'Stamina'], ['reading', 'Reading'], ['pass', 'Pass']];
  const at = (i, r) => [160 + Math.cos((i * 72 - 90) * Math.PI / 180) * r, 130 + Math.sin((i * 72 - 90) * Math.PI / 180) * r];
  const points = list => list.map(p => p.map(v => v.toFixed(1)).join()).join(' ');
  const share = key => skills[key].share;
  return h('svg.pentagram', { viewBox: '0 0 320 250', role: 'img', 'aria-label': names.map(([k, n]) => `${n} ${Math.round(share(k) * 100)}%`).join(', ') },
    h('polygon', { points: points(names.map((_, i) => at(i, 92))), fill: 'none', stroke: '#fff3' }),
    h('polygon', { points: points([0, 2, 4, 1, 3].map(i => at(i, 92))), fill: 'none', stroke: '#fff3' }),
    h('polygon', { points: points(names.map(([k], i) => at(i, 92 * Math.min(1, Math.max(.04, share(k) / .4))))), fill: color, 'fill-opacity': .45, stroke: color, 'stroke-width': 2, 'stroke-linejoin': 'round' }),
    names.map(([k, n], i) => { const [x, y] = at(i, 108); return h('text', { x: x.toFixed(1), y: (y + 4).toFixed(1), 'text-anchor': i === 0 ? 'middle' : i < 3 ? 'start' : 'end' }, `${n} ${Math.round(share(k) * 100)}%`); }));
}

const plain = color => /^#[0-9a-f]{6}$/.test(color ?? '') ? color : '#b93aff';
/** Dark or light letters, whichever can be read on the clan's colour. */
const inkOn = color => { const [r, g, b] = [1, 3, 5].map(i => (parseInt(plain(color).slice(i, i + 2), 16) / 255) ** 2.2); return r * .2126 + g * .7152 + b * .0722 > .18 ? '#160f2e' : '#fff'; };
export const clanTag = c => h('a.tag.clan', { href: '#/clan/' + c.id, title: c.name, style: { background: plain(c.color), color: inkOn(c.color) } }, c.tag);
const eyesTag = () => h('a.tag.clan', { href: '#/eyes', title: 'THE ALL SEEING EYE', style: { background: eyeColor, color: inkOn(eyeColor) } }, 'EYES');
export const clanTags = (clans, eyes) => clans?.length || eyes ? h('span.clantags', {}, eyes && eyesTag(), clans?.slice(0, 2).map(clanTag)) : null;
const emblem = c => c.picture ? h('span.avatar' + (c.outline ? '' : '.bare'), { vars: { '--shade': plain(c.color) } }, h('img', { src: `/api/clans/${c.id}/picture?v=${c.picture}`, alt: '' })) : h('span.avatar.letters' + (c.outline ? '' : '.bare'), { 'aria-hidden': 'true', vars: { '--shade': plain(c.color) } }, h('b', {}, c.tag));
const members = n => n === 1 ? '1 player' : whole(n) + ' players', maps = n => n === 1 ? '1 map' : whole(n) + ' maps';

/** Runs an action of a button and shows what went wrong next to it. */
const act = (label, action, kind = 'button') => {
  const wrong = h('span.wrong', { role: 'status' });
  const button = h(kind, { type: 'button', onclick: async () => {
    button.disabled = true; wrong.textContent = '';
    try { await action(); } catch (error) { wrong.textContent = error.message; button.disabled = false; }
  } }, label);
  return h('span.line', {}, button, wrong);
};
const again = () => dispatchEvent(new HashChangeEvent('hashchange'));

/** For the leader of a clan, on somebody else's page. */
export async function inviteButton(lead, player) {
  const d = await api('/clans/' + lead).catch(() => null);
  if (!d?.leads || d.players.some(p => p.id === player)) return null;
  const wait = d.waits?.find(w => w.id === player), put = () => api(`/clans/${lead}/players/${player}`, { method: 'PUT' });
  const invited = () => h('span.line', {}, h('span.dim', {}, `Invited to ${d.clan.tag}`), act('Take back', async () => { await api(`/clans/${lead}/players/${player}`, { method: 'DELETE' }); place.replaceChildren(invite()); }));
  const invite = () => act(`Invite to ${d.clan.tag}`, async () => { await put(); place.replaceChildren(invited()); });
  const place = h('span', {}, !wait ? invite() : wait.invited ? invited() : act(`Let into ${d.clan.tag}`, async () => { await put(); again(); }, 'button.primary'));
  return place;
}

export async function clans() {
  const [all, state] = await Promise.all([api('/clans'), api('/account')]), invited = state.invitations ?? [];
  return { title: 'Clans', content: [
    h('div.bar', {}, h('h1', {}, 'Clans'), h('a.button', { href: '#/clans/map' }, 'Clan map'), state.player && !state.leads && h('a.button.primary', { href: '#/clans/new' }, 'Start a clan')),
    h('p.dim.lead', {}, 'Each ranked map belongs to the clan whose members\' scores on it are worth the most PP together.'),
    h('a.panel.eyescard', { href: '#/eyes' }, orb(), h('div', {}, h('strong', {}, 'THE ALL SEEING EYE'), h('p.dim', {}, 'The council. Rank admins, admins, the owner and special badge holders.'))),
    invited.length > 0 && h('section.panel', {}, h('h2', {}, invited.length === 1 ? 'You are invited' : 'Your invitations'), h('ul.rows', {}, invited.map(c => h('li.row.waits', {}, h('span', {}, clanTag(c)), h('div.line', {}, act('Join', async () => { await api(`/clans/${c.id}/join`, { method: 'POST' }); location.hash = '/clan/' + c.id; }, 'button.primary'), act('Turn down', async () => { await api(`/clans/${c.id}/players/${state.player.id}`, { method: 'DELETE' }); again(); })))))),
    all.length ? h('div.table', {}, h('div.row.clanrow.head', {}, h('span', {}, 'Rank'), h('span'), h('span', {}, 'Clan'), h('span.right.extra', {}, 'Players'), h('span.right.extra', {}, 'Average accuracy'), h('span.right', {}, 'Maps held'), h('span.right', {}, 'PP')),
      h('ul.rows', {}, all.map(c => h('li.row.clanrow', {}, rank(c.rank), emblem(c), h('div', {}, h('div.title', {}, h('a', { href: '#/clan/' + c.id }, c.name)), h('div.sub', {}, c.tag)),
        h('span.right.extra', {}, whole(c.players)), h('span.right.extra', {}, c.averageAccuracy ? percent(c.averageAccuracy) : '–'), h('strong.right', {}, whole(c.captured)), h('span.tag.pp', {}, pp(c.pp))))))
      : message('No clans yet', 'Start the first one and invite the people you play with.', state.player ? h('a.button.primary', { href: '#/clans/new' }, 'Start a clan') : h('a.button.primary', { href: '#/signin' }, 'Sign in')),
  ] };
}

const discordLink = d => 'https://discord.gg/' + d.invite;
/** The clan's server on Discord: its icon, and a click goes there. */
const discordBadge = c => c.discord && h('a.discord', { href: discordLink(c.discord), target: '_blank', rel: 'noopener noreferrer', title: 'Open the Discord server' },
  c.discord.hasIcon ? h('img', { src: `/api/clans/${c.id}/discord?v=${c.discord.at}`, alt: '', width: 32, height: 32 }) : h('b', { 'aria-hidden': 'true' }, c.discord.name.slice(0, 1).toUpperCase()), h('span', {}, h('strong', {}, c.discord.name), h('small', {}, 'Discord server')));

/** For a new clan, or to change one. */
function clanForm(clan, save) {
  const field = (name, label, props) => { const input = h(props.rows ? 'textarea' : 'input', { name, ...props }, ...props.rows ? [clan?.[name] ?? ''] : []); if (!props.rows && clan) input.value = clan[name]; return [input, h('label', {}, label, input)]; };
  const [tag, tagRow] = field('tag', 'Tag, 2 to 4 characters', { required: true, minlength: 2, maxlength: 4, autocomplete: 'off' }), [name, nameRow] = field('name', 'Name', { required: true, minlength: 2, maxlength: 25, autocomplete: 'off' });
  const [color, colorRow] = field('color', 'Colour', { type: 'color' }), [about, aboutRow] = field('about', 'What the clan is about', { rows: 3, maxlength: 300 });
  const outline = clan && h('input', { type: 'checkbox', checked: clan.outline });
  if (!clan) color.value = '#8c5cff';
  // Links to anything but Discord go away right after typing them
  const dropped = h('p.dim.kept', { role: 'status' }), [discord, discordRow] = field('discord', 'Discord server, optional', { type: 'url', placeholder: 'https://discord.gg/...', maxlength: 200, autocomplete: 'off' });
  discord.type = 'text'; discord.value = clan?.discord ? discordLink(clan.discord) : '';
  const check = () => { const other = discord.value.trim() && !/^(https?:\/\/)?(www\.)?(discord\.gg|discord(app)?\.com\/invite)\/[a-z0-9-]{2,64}\/?([?#].*)?$/i.test(discord.value.trim()); if (other) discord.value = ''; dropped.textContent = other ? 'Only invites to a Discord server are kept.' : ''; };
  discord.addEventListener('change', check);
  const status = h('p', { role: 'status' }), button = h('button.primary', {}, clan ? 'Save clan' : 'Start clan');
  return h('form', { onsubmit: async e => {
    e.preventDefault(); check(); button.disabled = true; status.className = ''; status.textContent = '';
    try { await save({ tag: tag.value, name: name.value, color: color.value, about: about.value, discord: discord.value, ...clan && { outline: outline.checked } }); } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    button.disabled = false;
  } }, nameRow, tagRow, h('p.dim', {}, clan ? 'The letters and digits stay. You can change capitals, spaces and _ - & $.' : 'Letters and digits, and of other characters _ - & $. Choose well: later only capitals, spaces and these signs can change.'), colorRow, outline && h('label.check', {}, outline, 'Outline around the picture'), aboutRow, h('p.dim', {}, 'Links in the text are removed, except to Discord.'), discordRow, dropped, h('div.line', {}, button, status));
}

export async function newClan() {
  const state = await api('/account');
  if (!state.player) { location.replace('#/signin'); return { content: null }; }
  return { title: 'Start a clan', content: [h('h1', {}, 'Start a clan'), h('section.panel', {}, h('p.dim', {}, 'You lead it. You can add a picture and invite players next.'), clanForm(null, async wish => { const { id } = await send('/clans', 'POST', wish); location.hash = '/clan/' + id; }))] };
}

const mapRow = (m, end, sub) => h('li.row.held', {}, cover(m.song.cover), h('div', {}, h('div.title', {}, h('a', { href: mapLink(m) }, m.song.name || m.hash)), h('div.sub', {}, sub ?? [m.song.author, m.song.mapper].filter(Boolean).join(', '))), difficultyTag(m.difficulty, m.mode), starsTag(m.stars, m.state), end && h('span.right.extra', {}, end));

export async function clan(id) {
  const [d, state, everyone] = await Promise.all([api('/clans/' + id), api('/account'), api('/players')]), c = d.clan, me = state.player;
  const join = !me || d.member ? null : d.waiting === 'invited' ? act('Join clan', async () => { await api(`/clans/${id}/join`, { method: 'POST' }); again(); }, 'button.primary')
    : d.waiting === 'asked' ? h('span.tag.dim', {}, 'You asked to join') : act('Ask to join', async () => { await api(`/clans/${id}/join`, { method: 'POST' }); again(); }, 'button.primary');
  const leave = d.member && !d.leads && act('Leave clan', async () => { if (!confirm(`Leave ${c.name}?`)) throw new Error(''); await api(`/clans/${id}/players/${me.id}`, { method: 'DELETE' }); again(); });
  return { title: c.name, content: [
    h('section.profile', { vars: { '--shade': plain(c.color) } }, h('div.hero', {}, emblem(c), h('div.what', {}, h('h1', {}, c.name), c.about && h('p.bio', {}, c.about), discordBadge(c),
      h('div.line', {}, clanTag(c), h('span.tag', {}, 'Rank #' + c.rank), h('span.dim', {}, 'Led by ', h('a', { href: '#/player/' + c.leader }, c.leaderName)), join, leave))),
      h('div.stats', {}, h('p.big', {}, pp(c.pp)), h('dl.figures', {}, [['Maps held', `${whole(c.captured)} of ${whole(d.ranked)}`], ['Players', whole(c.players)], ['Average accuracy', c.averageAccuracy ? percent(c.averageAccuracy) : '–']].map(([k, v]) => h('div', {}, h('dt', {}, k), h('dd', {}, v)))))),
    d.leads && leaderPanel(d, everyone),
    h('section.panel', {}, h('h2', {}, 'Skills'), pentagram(d.skills, plain(c.color))),
    h('div.two', {}, h('section.main', {}, h('h2', {}, 'Players'), h('ul.rows', {}, d.players.map((p, i) => h('li.row.member', {}, rank(i + 1), avatar(p.id, p.name, p.look), h('div.title', {}, h('a', { href: '#/player/' + p.id }, p.name), badge(p.badge)), h('span.tag.pp', {}, pp(p.pp)))))),
      h('section.main', {}, h('div.bar', {}, h('h2', {}, 'Within reach'), h('a.more', { href: '#/clans/map?clan=' + id }, 'Show on the clan map')), d.near.length ? h('ul.rows', {}, d.near.slice(0, 8).map(n => mapRow(n.map, null, n.missing > 0 ? `${pp(n.missing)} missing` : 'Even, any improvement takes it'))) : h('p.dim', {}, 'Maps show up here once members have played some that another clan holds.'))),
    h('section.main', {}, h('h2', {}, 'Maps held'), d.captured.length ? h('ul.rows', {}, d.captured.map(n => mapRow(n.map, pp(n.pp)))) : message('No maps held yet', 'A clear on a ranked map no other clan has played is enough to take it.')),
    d.mayDelete && h('div.pages', {}, act('Delete clan', async () => { if (!confirm(`Delete ${c.name}? This can't be undone. Players keep their scores.`)) throw new Error(''); await api('/clans/' + id, { method: 'DELETE' }); location.hash = '/clans'; })),
  ] };
}

function leaderPanel(d, everyone) {
  const c = d.clan, inside = new Set(d.players.map(p => p.id)), put = (path, body) => api(`/clans/${c.id}${path}`, { method: 'PUT', ...body });
  const list = h('datalist', { id: 'names' }, everyone.filter(p => !inside.has(p.id)).map(p => h('option', { value: p.name }))), who = h('input', { list: 'names', placeholder: 'Player name', 'aria-label': 'Player to invite' });
  const others = d.players.filter(p => p.id !== c.leader), chosen = h('select', { 'aria-label': 'Player' }, others.map(p => h('option', { value: p.id }, p.name)));
  const file = h('input', { type: 'file', accept: 'image/*', hidden: true, onchange: async () => {
    try {
      const picture = await createImageBitmap(file.files[0]), canvas = Object.assign(document.createElement('canvas'), { width: 256, height: 256 }), scale = 256 / Math.min(picture.width, picture.height), draw = canvas.getContext('2d');
      draw.fillStyle = '#1b1226'; draw.fillRect(0, 0, 256, 256); draw.drawImage(picture, (256 - picture.width * scale) / 2, (256 - picture.height * scale) / 2, picture.width * scale, picture.height * scale);
      await put('/picture', { headers: { 'Content-Type': 'image/jpeg' }, body: await new Promise(done => canvas.toBlob(done, 'image/jpeg', .88)) }); again();
    } catch (error) { failed.textContent = error.message || 'This file isn\'t a picture this browser can open.'; }
  } }), failed = h('span.wrong', { role: 'status' });
  const waits = (d.waits ?? []).filter(w => !w.invited), sent = (d.waits ?? []).filter(w => w.invited);
  return h('details.panel', { open: waits.length > 0 }, h('summary', {}, waits.length ? `Lead the clan (${waits.length === 1 ? '1 player asks' : waits.length + ' players ask'} to join)` : 'Lead the clan'), h('div.two.below', {},
    h('div.stack', {}, waits.length > 0 && h('ul.rows', {}, waits.map(w => h('li.row.waits', {}, h('a', { href: '#/player/' + w.id }, w.name), h('div.line', {}, act('Let in', async () => { await put('/players/' + w.id); again(); }, 'button.primary'), act('Turn down', async () => { await api(`/clans/${c.id}/players/${w.id}`, { method: 'DELETE' }); again(); }))))),
      h('div.line', {}, who, list, act('Invite', async () => { const p = everyone.find(p => p.name.toLowerCase() === who.value.trim().toLowerCase()); if (!p) throw new Error('There is no player with this name.'); await put('/players/' + p.id); again(); })),
      sent.length > 0 && h('p.dim', {}, 'Invited: ' + sent.map(w => w.name).join(', ') + '.'),
      others.length > 0 && h('div.line', {}, chosen, act('Remove', async () => { if (!confirm(`Remove ${chosen.selectedOptions[0].text}?`)) throw new Error(''); await api(`/clans/${c.id}/players/${chosen.value}`, { method: 'DELETE' }); again(); }), act('Make leader', async () => { if (!confirm(`Hand ${c.name} over to ${chosen.selectedOptions[0].text}?`)) throw new Error(''); await put('/leader/' + chosen.value); again(); })),
      h('div.line', {}, h('button', { type: 'button', onclick: () => file.click() }, c.picture ? 'Change picture' : 'Add a picture'), file, failed)),
    clanForm(c, async wish => { await send('/clans/' + c.id, 'PUT', wish); again(); })));
}

/** Who has how much of one map, on its page. */
export function standing(s) {
  if (!s?.clans?.length) return null;
  const most = s.clans[0].pp;
  return h('section.panel', {}, h('h2', {}, s.holder ? `Held by ${s.clans.find(c => c.id === s.holder)?.name ?? 'a clan'}` : 'Contested'), h('ul.standing', {}, s.clans.map(c => h('li', {}, clanTag(c), h('span.track', {}, h('i', { style: { width: Math.max(2, c.pp / most * 100) + '%', background: plain(c.color) } })), h('strong', {}, pp(c.pp))))));
}

// ---- The All Seeing Eye ----

export async function eyes() {
  const d = await api('/eyes');
  return { title: d.name, content: [
    h('section.panel.eyescard', {}, orb(), h('div', {}, h('h1', {}, d.name), h('p.dim', {}, `${d.tag}. ${whole(d.held)} of ${whole(d.ranked)} ranked maps held by its members.`), h('a.more', { href: '#/clans/map' }, 'Show on the clan map'))),
    h('div.two', {}, h('section.main', {}, h('h2', {}, 'Members'), h('ul.rows', {}, d.players.map((p, i) => h('li.row.member', {}, rank(i + 1), avatar(p.id, p.name, p.look), h('div.title', {}, h('a', { href: '#/player/' + p.id }, p.name), badge(p.badge)), h('span.tag.pp', {}, pp(p.pp)))))),
      h('section.panel', {}, h('h2', {}, 'Skills'), pentagram(d.skills, eyeColor))),
  ] };
}

// ---- the clan map ----

const Space = 15;
/** Dots in a sunflower, so that a clan's land is round and grows with every map it takes. The strongest are in the middle. */
const place = i => { const r = Space * Math.sqrt(i + .5), a = i * 2.39996323; return [r * Math.cos(a), r * Math.sin(a)]; };
/** The largest in the middle, each next one as near to it as it fits. */
function layout(groups) {
  const done = [];
  for (const g of [...groups].sort((a, b) => b.maps.length - a.maps.length)) {
    g.r = Space * Math.sqrt(g.maps.length) + 16;
    let at = [0, 0];
    for (let t = 0; done.some(o => Math.hypot(o.x - at[0], o.y - at[1]) < o.r + g.r + 14); t += .12) at = [t * 9 * Math.cos(t) * 1.35, t * 9 * Math.sin(t)];
    [g.x, g.y] = at; done.push(g);
  }
  return done;
}

/** Where the dots of an eye go: the first four ring the pupil, the others draw the two lids. */
function eyeShape(n, w) {
  const iris = Math.min(4, n), lids = n - iris;
  return Array.from({ length: n }, (_, i) => {
    if (i < iris) { const a = i / iris * 2 * Math.PI; return [Math.cos(a) * w * .16, Math.sin(a) * w * .16]; }
    const t = (i - iris) / lids * 2, x = t < 1 ? -w / 2 + t * w : w / 2 - (t - 1) * w;
    return [x, (t < 1 ? -1 : 1) * w * .3 * (1 - (2 * x / w) ** 2)];
  });
}

export async function clanMap(query) {
  const d = await api('/clans/map'), only = +query.get('clan'), by = new Map(d.clans.map(c => [c.id, c])), mapBy = new Map(d.maps.map(m => [m.id, m]));
  const names = c => c ? c.name : 'Contested', color = c => c ? plain(c.color) : '#8a7a9c';
  // 0 to 1: half from pp against the best dot here, half from accuracy between 70% and 100%
  const plays = [...d.maps.map(m => m.play), ...d.eyes.flatMap(e => e.dots.map(x => x.play))].filter(Boolean), most = Math.max(1, ...plays.map(p => p.pp));
  const strength = p => p ? (p.pp / most + Math.min(1, Math.max(0, (p.accuracy - .7) / .3))) / 2 : 0;
  const size = p => (2.5 + 5 * strength(p)).toFixed(1), shade = p => (.35 + .65 * strength(p)).toFixed(2);

  const groups = new Map();
  for (const m of d.maps.filter(m => m.clans.length).sort((a, b) => strength(b.play) - strength(a.play))) { const key = m.holder ?? 0; if (!groups.has(key)) groups.set(key, { clan: by.get(key), maps: [] }); groups.get(key).maps.push(m); }
  // A clan of somebody on the map gets land even while it holds nothing, so that the lines have somewhere to go
  for (const id of new Set(Object.values(d.players).flatMap(p => p.clans))) if (by.has(id) && !groups.has(id)) groups.set(id, { clan: by.get(id), maps: [] });
  const lands = layout(groups.values());
  if (!lands.length && !d.eyes.length) return { title: 'Clan map', content: [h('h1', {}, 'Clan map'), message('No map is held yet', 'Once clan members have PP on ranked maps, their land shows up here.', h('a.button.primary', { href: '#/clans' }, 'See the clans'))] };

  // The eyes stand on a ring around all the lands, wide enough that no two touch
  const inner = Math.max(60, ...lands.map(l => Math.hypot(l.x, l.y) + l.r));
  const eyes = d.eyes.map(e => ({ ...e, w: Math.max(100, e.dots.length * 8) }));
  const widest = Math.max(100, ...eyes.map(e => e.w));
  const ring = Math.max(inner + widest / 2 + 40, eyes.reduce((sum, e) => sum + e.w + 30, 0) / (2 * Math.PI));
  eyes.forEach((e, i) => { const a = i / eyes.length * 2 * Math.PI - Math.PI / 2; e.x = ring * Math.cos(a); e.y = ring * Math.sin(a); });

  const reach = (eyes.length ? ring + widest / 2 : inner) + 30;
  const full = { x: -reach, y: -reach, w: 2 * reach, h: 2 * reach }, focus = lands.find(l => l.clan?.id === only);
  let view = focus ? { x: focus.x - focus.r * 1.6, y: focus.y - focus.r * 1.6, w: focus.r * 3.2, h: focus.r * 3.2 } : { ...full };

  const found = [], mark = (entry, attributes) => h('circle.dot', { ...attributes, 'data-at': found.push(entry) - 1 });
  const lines = h('g.links');
  const eyeName = e => d.players[e.player]?.name ?? 'A member';
  const svg = h('svg.lands', { role: 'img', 'aria-label': [...lands.map(l => `${names(l.clan)}: ${maps(l.maps.length)}`), ...eyes.map(e => `Eye of ${eyeName(e)}: ${maps(e.dots.length)}`)].join(', ') },
    lands.map(l => h('g', { transform: `translate(${l.x.toFixed(1)} ${l.y.toFixed(1)})`, opacity: focus && l !== focus ? .45 : null }, h('circle.land', { r: l.r, fill: color(l.clan), 'fill-opacity': .1, stroke: color(l.clan), 'stroke-opacity': .7, 'stroke-width': 1.5, 'stroke-dasharray': l.clan ? null : '5 5' }),
      l.maps.map((m, k) => { const [x, y] = place(k); return mark({ map: m, play: m.play, x: l.x + x, y: l.y + y }, { cx: x.toFixed(1), cy: y.toFixed(1), r: size(m.play), fill: color(l.clan), 'fill-opacity': shade(m.play) }); }))),
    eyes.map(e => { const at = eyeShape(e.dots.length, e.w); return h('g', { transform: `translate(${e.x.toFixed(1)} ${e.y.toFixed(1)})` },
      h('circle', { r: e.w * .07, fill: plain(e.color), 'fill-opacity': .8 }),
      e.dots.map((dot, k) => { const [x, y] = at[k], lender = dot.from && d.players[dot.from]?.clans[0];
        return mark({ map: mapBy.get(dot.map), play: dot.play, x: e.x + x, y: e.y + y, from: dot.from }, { cx: x.toFixed(1), cy: y.toFixed(1), r: size(dot.play), fill: plain(e.color), 'fill-opacity': shade(dot.play), stroke: dot.from ? color(by.get(lender) ?? { color: '#ffffff' }) : null, 'stroke-width': dot.from ? 1.5 : null }); })); }),
    lines,
    lands.map(l => h('text', { x: l.x, y: l.y - l.r + 2, 'text-anchor': 'middle', 'font-size': Math.max(9, Math.min(22, l.r * .28)) }, l.clan ? l.clan.tag : 'Contested')),
    eyes.map(e => h('text', { x: e.x, y: e.y + e.w * .3 + 24, 'text-anchor': 'middle', 'font-size': 14 }, eyeName(e))));

  const show = () => { svg.setAttribute('viewBox', [view.x, view.y, view.w, view.h].join(' ')); placeCard(); };
  const zoom = (by, cx = view.x + view.w / 2, cy = view.y + view.h / 2) => { const w = Math.min(full.w * 1.2, Math.max(40, view.w * by)), s = w / view.w; view = { x: cx - (cx - view.x) * s, y: cy - (cy - view.y) * s, w, h: view.h * s }; show(); };
  const inMap = e => { const p = new DOMPoint(e.clientX, e.clientY).matrixTransform(svg.getScreenCTM().inverse()); return [p.x, p.y]; };
  const dotAt = e => e.target.dataset?.at != null ? { entry: found[e.target.dataset.at], dot: e.target } : null;

  // The score of the tapped dot, on the map beside it
  const detail = h('div.dotcard', { role: 'status', hidden: true }), stage = h('div.stage', {}, svg, detail);
  let at = null;
  function placeCard() {
    const matrix = at && svg.getScreenCTM();
    if (!matrix) return;
    const spot = new DOMPoint(at.x, at.y).matrixTransform(matrix), box = stage.getBoundingClientRect(), x = spot.x - box.left, y = spot.y - box.top;
    const w = detail.offsetWidth, tall = detail.offsetHeight, above = y - tall - 14, below = y + 14;
    // Away from where the lines go, when there is room
    const up = above >= 6 && (!at.linesUp || below + tall > box.height - 6);
    detail.style.left = Math.max(6, Math.min(box.width - w - 6, x - w / 2)) + 'px';
    detail.style.top = Math.max(6, Math.min(box.height - tall - 6, up ? above : below)) + 'px';
  }
  const close = () => { at = null; detail.hidden = true; lit?.classList.remove('lit'); lines.replaceChildren(); };
  let lit = null;
  const pick = ({ entry, dot }) => {
    lit?.classList.remove('lit'); lit = dot; dot.classList.add('lit');
    const { map: m, play, x, y } = entry, who = play && d.players[play.player];
    at = { x, y };
    detail.hidden = false;
    // Lines to the player's other clans that have land here
    const others = who ? lands.filter(l => l.clan && who.clans.includes(l.clan.id) && ('from' in entry || l.clan.id !== m.holder)) : [];
    at.linesUp = others.reduce((sum, l) => sum + l.y - y, 0) < 0;
    lines.replaceChildren(...others.map(l => h('line', { x1: x, y1: y, x2: l.x, y2: l.y, stroke: color(l.clan), 'stroke-width': 2, 'vector-effect': 'non-scaling-stroke' })));
    detail.replaceChildren(...[
      h('button.shut', { type: 'button', 'aria-label': 'Close', onclick: close }, '×'),
      h('div.line', {}, cover(m.cover), h('div', {}, h('div.title', {}, h('a', { href: mapLink(m) }, m.song || m.hash)), h('div.sub', {}, `${difficultyName(m.difficulty)}, ${m.stars.toFixed(2)}★`))),
      who && h('div.line', {}, avatar(play.player, who.name, who.look), h('a', { href: '#/player/' + play.player }, who.name), who.clans.map(id => by.get(id)).filter(Boolean).map(clanTag)),
      play ? h('p', {}, `Rank #${play.rank}, score ${whole(play.score)}, ${percent(play.accuracy)}, ${pp(play.pp)}`) : h('p.dim', {}, 'No score to show.'),
      entry.from && h('p.dim', {}, `Lent to this eye by ${who?.name ?? 'another member'}.`),
    ].filter(Boolean));
    placeCard();
  };

  let from = null, moved = false;
  const fingers = new Map();
  /** How far apart two fingers are, and the point between them. */
  const pinch = () => { const [a, b] = fingers.values(); return { apart: Math.max(1, Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY)), clientX: (a.clientX + b.clientX) / 2, clientY: (a.clientY + b.clientY) / 2 }; };
  const lift = e => { fingers.delete(e.pointerId); from = null; };
  svg.addEventListener('wheel', e => { e.preventDefault(); zoom(e.deltaY > 0 ? 1.18 : 1 / 1.18, ...inMap(e)); }, { passive: false });
  svg.addEventListener('pointerdown', e => {
    // A first finger starts afresh, in case the end of an earlier touch never arrived
    if (e.isPrimary) fingers.clear();
    fingers.set(e.pointerId, e);
    if (fingers.size === 1) { from = inMap(e); moved = false; return; }
    moved = true; from = null;
    for (const id of fingers.keys()) svg.setPointerCapture(id);
  });
  svg.addEventListener('pointermove', e => {
    if (!fingers.has(e.pointerId)) return;
    const before = fingers.size === 2 && pinch();
    fingers.set(e.pointerId, e);
    if (before) {
      const now = pinch(), [x0, y0] = inMap(before), [x1, y1] = inMap(now);
      view.x += x0 - x1; view.y += y0 - y1;
      return zoom(before.apart / now.apart, x0, y0);
    }
    if (!from) return;
    const [x, y] = inMap(e);
    if (!moved && Math.hypot(x - from[0], y - from[1]) < view.w / 150) return;
    if (!moved) { moved = true; svg.setPointerCapture(e.pointerId); }
    view.x += from[0] - x; view.y += from[1] - y; show();
  });
  svg.addEventListener('pointerup', e => { const hit = !moved && dotAt(e); lift(e); if (hit) pick(hit); });
  svg.addEventListener('pointercancel', lift);
  show();
  return { title: 'Clan map', content: [
    h('div.bar', {}, h('h1', {}, 'Clan map'), h('span.dim', {}, `${whole(d.maps.filter(m => m.clans.length).length)} of ${whole(d.ranked)} ranked maps played by clans`), h('a.button', { href: '#/clans' }, 'All clans')),
    h('section.panel.world', {}, stage, h('div.under', {}, h('p.dim', {}, 'Each dot is a ranked map. It is larger and brighter the more PP and accuracy its player has. Tap one for details.'), h('div.zoom', { role: 'group', 'aria-label': 'Zoom' }, h('button', { type: 'button', 'aria-label': 'Closer', onclick: () => zoom(1 / 1.4) }, '+'), h('button', { type: 'button', 'aria-label': 'Further away', onclick: () => zoom(1.4) }, '−'), h('button', { type: 'button', onclick: () => { view = { ...full }; show(); } }, 'Whole map')))),
    h('ul.keys.line', {}, lands.map(l => h('li.chip', {}, h('i', { style: { background: color(l.clan) } }), l.clan ? h('a', { href: '#/clan/' + l.clan.id }, l.clan.name) : 'Contested, nobody is ahead', h('strong', {}, whole(l.maps.length)))),
      h('li.chip', {}, h('i', { style: { background: eyeColor } }), h('a', { href: '#/eyes' }, 'THE ALL SEEING EYE'), h('strong', {}, whole(eyes.length)))),
  ] };
}
