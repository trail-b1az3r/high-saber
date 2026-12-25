import { combine, fileOf, newestFirst, newestOnSite, problemWith, search, usualVersion } from './list.js';

// The HighSaber server that Mods Before Sunday is part of: it keeps the requests, and knows the approved mods and its own
const HOME = document.querySelector('meta[name="home"]').content;
const LISTS = 'https://mods.bsquest.xyz', CORE = 'https://raw.githubusercontent.com/QuestPackageManager/bs-coremods/main/core_mods.json';
const VIVIFY = 'trail-b1az3r/vivify-quest';

const $ = id => document.getElementById(id);
const picker = $('game'), formGame = $('request-game'), list = $('mods'), told = $('told'), find = $('find');
let rows = [], core = {}, loading = 0;

function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(props)) if (value != null && value !== false) key === 'text' ? node.textContent = value : node.setAttribute(key, value);
  node.append(...children.flat().filter(c => c != null && c !== false));
  return node;
}

async function json(url) {
  const response = await fetch(url);
  if (!response.ok) throw new Error(`${new URL(url).host} answered ${response.status}`);
  return response.json();
}

/** GitHub answers 60 times an hour, so an answer is kept for 10 minutes, and an older one is used when GitHub refuses. */
async function kept(url) {
  const key = 'kept ' + url;
  let old = null;
  try { old = JSON.parse(sessionStorage.getItem(key) ?? 'null'); } catch { /* asked for again */ }
  if (old && Date.now() - old.at < 600_000) return old.body;
  try {
    const body = await json(url);
    try { sessionStorage.setItem(key, JSON.stringify({ at: Date.now(), body })); } catch { /* asked for each time */ }
    return body;
  } catch (error) { if (old) return old.body; throw error; }
}

const entry = (id, name, author, description, source, version, download) => ({ [id]: { [version]: { id, name, author, description, source, version, download, cover: null } } });

/** Vivify, Replay4Vivify and HighSaber, as Mods Before Sunday adds them (mbs/mbf-site/src/OwnMods.ts). */
async function ownMods(game, missing) {
  const mods = {};
  // The same mod can come from two places, such as Replay4Vivify: all versions are kept, and the page shows the newest
  const add = found => { for (const [id, versions] of Object.entries(found)) mods[id] = { ...mods[id], ...versions }; };
  await Promise.all([
    kept(`https://api.github.com/repos/${VIVIFY}/releases/latest`).then(release => {
      const vivify = fileOf(release.assets, 'Vivify', game), replay = fileOf(release.assets, 'Replay4Vivify', game);
      if (vivify) add(entry('vivify', 'Vivify', 'Rayla', 'Shows Vivify maps with their own models, effects and custom notes on Quest.', `https://github.com/${VIVIFY}`, vivify.version, vivify.url));
      if (replay) add(entry('replay4vivify', 'Replay4Vivify', 'GRFN, changed by trail-b1az3r', 'Records your plays, plays them back with Vivify effects and renders them as videos.', `https://github.com/${VIVIFY}`, replay.version, replay.url));
    }, () => missing.push('Vivify')),
    json(`${HOME}/api/downloads`).then(({ open, files }) => {
      if (!open) return;
      const highsaber = newestOnSite(files, 'HighSaber', game, HOME);
      if (highsaber) add(entry('highsaber', 'HighSaber', 'HighSaber', 'A leaderboard with its own pp, where players choose what gets ranked, with replays.', 'https://github.com/trail-b1az3r/high-saber', highsaber.version, highsaber.url));
      // A newer Replay4Vivify than Vivify's release can be on the site
      const replay = newestOnSite(files, 'Replay4Vivify', game, HOME);
      if (replay) add(entry('replay4vivify', 'Replay4Vivify', 'GRFN, changed by trail-b1az3r', 'Records your plays, plays them back with Vivify effects and renders them as videos.', `https://github.com/${VIVIFY}`, replay.version, replay.url));
    }, () => missing.push('HighSaber')),
  ]);
  return mods;
}

async function load() {
  const game = picker.value, mine = ++loading, missing = [];
  list.replaceChildren(el('p', { class: 'dim', text: 'Loading the mods…' }));
  const trimmed = game.split('_')[0];
  const [gameList, globalList, own, requested] = await Promise.all([
    json(`${LISTS}/${encodeURIComponent(game)}.json`).catch(() => { missing.push('ModsBeforeFriday\'s list'); return {}; }),
    json(`${LISTS}/global.json`).catch(() => ({})),
    ownMods(trimmed, missing),
    json(`${HOME}/api/mbs/mods`).catch(() => { missing.push('approved requests'); return {}; }),
  ]);
  if (mine !== loading) return;
  const approved = Object.entries(requested).filter(([version]) => version.split('_')[0] === trimmed).map(([, mods]) => mods);
  rows = combine([{ mods: globalList, kind: 'global' }, { mods: gameList, kind: 'game' }, { mods: own, kind: 'highsaber' }, ...approved.map(mods => ({ mods, kind: 'requested' }))],
    (core[game]?.mods ?? []).map(m => m.id));
  told.textContent = missing.length ? `Couldn't load ${missing.join(', ')}. Try again in a few minutes.` : '';
  show();
}

const tags = { core: 'Core: MBS installs it by itself', global: 'For every version', highsaber: 'HighSaber', requested: 'Added on request' };

function show() {
  const found = search(rows, find.value);
  $('count').textContent = `${found.length} of ${rows.length} mods`;
  if (!found.length) { list.replaceChildren(el('p', { class: 'dim', text: rows.length ? 'No mod matches. Try fewer words.' : 'No mods for this version.' })); return; }
  list.replaceChildren(...found.map(m => el('li', { class: 'mod' },
    m.cover ? el('img', { src: m.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : el('div', { class: 'blank', 'aria-hidden': 'true' }),
    el('div', {},
      el('h3', {}, m.name, ' ', el('span', { class: 'dim', text: m.version })),
      m.author && el('p', { class: 'dim', text: 'by ' + m.author }),
      m.description && el('p', { text: m.description }),
      el('p', { class: 'line' }, tags[m.kind] && el('span', { class: 'tag', text: tags[m.kind] }), m.source && el('a', { href: m.source, rel: 'noopener noreferrer', target: '_blank', text: 'Source' })),
    ))));
}

async function start() {
  try { core = await json(CORE); } catch { core = {}; }
  const versions = newestFirst(Object.keys(core));
  if (!versions.length) { told.textContent = 'The versions of Beat Saber couldn\'t be loaded. Try again in a few minutes.'; return; }
  const usual = usualVersion(versions);
  for (const select of [picker, formGame]) select.replaceChildren(...versions.map(v => el('option', { value: v, text: v.split('_')[0] + (v === versions[0] ? ' (newest)' : '') })));
  picker.value = formGame.value = usual;
  picker.addEventListener('change', () => { formGame.value = picker.value; load(); });
  find.addEventListener('input', show);
  await load();
}

const form = $('request'), sent = $('sent');
form.addEventListener('submit', async event => {
  event.preventDefault();
  const data = Object.fromEntries([...new FormData(form)].map(([key, value]) => [key, String(value).trim()]));
  const problem = problemWith(data);
  sent.textContent = problem ?? 'Sending…';
  if (problem) return;
  const button = form.querySelector('button');
  button.disabled = true;
  try {
    // As plain text, so that the browser sends it to the server straight away, without asking it first
    const response = await fetch(`${HOME}/api/mbs/requests`, { method: 'POST', headers: { 'Content-Type': 'text/plain' }, body: JSON.stringify(data) });
    const answer = await response.json().catch(() => ({}));
    if (!response.ok) { sent.textContent = answer.error ?? `That didn't work (${response.status}). Try again later.`; return; }
    form.reset();
    formGame.value = picker.value;
    sent.textContent = 'Thanks. The admins of Mods Before Sunday will look at it. Once they approve it, the mod is in MBS\'s list and on this page.';
  } catch {
    sent.textContent = 'The server couldn\'t be reached. Try again later.';
  } finally {
    button.disabled = false;
  }
});

start();
