// Where event managers make events and news
import { h, api, send, cover, difficultyName, message, whole } from './ui.js';
import { suggest, songLook, fits } from './suggest.js';

const post = 'post', event = 'event', order = ['Easy', 'Normal', 'Hard', 'Expert', 'ExpertPlus'];
const easyFirst = (a, b) => (a.mode !== 'Standard') - (b.mode !== 'Standard') || a.mode.localeCompare(b.mode) || order.indexOf(a.difficulty) - order.indexOf(b.difficulty);
const day = seconds => new Date(seconds * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric' });
/** For a field with a date and a time, which knows no time zones. */
const local = seconds => { const at = new Date(seconds * 1000); return new Date(at - at.getTimezoneOffset() * 60000).toISOString().slice(0, 16); };

/** The middle of a PNG or WebP as a small PNG, which every headset can show. */
async function small(file, most) {
  if (!['image/png', 'image/webp'].includes(file.type)) throw new Error('Choose a PNG or WebP picture.');
  const picture = await createImageBitmap(file).catch(() => { throw new Error('This picture is damaged.'); });
  const side = Math.min(most, picture.width, picture.height), scale = side / Math.min(picture.width, picture.height), canvas = Object.assign(document.createElement('canvas'), { width: side, height: side }), draw = canvas.getContext('2d');
  draw.imageSmoothingQuality = 'high';
  draw.drawImage(picture, (side - picture.width * scale) / 2, (side - picture.height * scale) / 2, picture.width * scale, picture.height * scale);
  return { shown: canvas.toDataURL('image/png'), side, file: await new Promise(done => canvas.toBlob(done, 'image/png')) };
}

/** Up to so many maps, each with the difficulties that count. */
function mapPicker(old, most) {
  const maps = new Map(), list = h('ul.rows', {}), count = h('span.dim'), status = h('p', { role: 'status' });
  const key = d => d.mode + ' ' + d.difficulty, modes = m => new Set(m.difficulties.map(d => d.mode)).size > 1;
  function show() {
    count.textContent = `${maps.size} of ${most} maps`;
    list.replaceChildren(...[...maps.values()].map(m => {
      const boxes = m.difficulties.map(d => h('button.pick', { type: 'button', 'aria-pressed': String(m.chosen.has(key(d))), title: d.points === 'none' ? 'Can\'t be measured, so it gives no points' : null, onclick: e => {
        m.chosen.has(key(d)) ? m.chosen.delete(key(d)) : m.chosen.add(key(d));
        e.currentTarget.setAttribute('aria-pressed', String(m.chosen.has(key(d)))); tell();
      } }, difficultyName(d.difficulty) + (d.mode === 'Standard' && !modes(m) ? '' : ' ' + d.mode)));
      const none = h('span.wrong', { role: 'status' });
      function tell() { none.textContent = m.chosen.size ? '' : 'Choose at least one difficulty.'; }
      const all = h('button', { type: 'button', onclick: () => { m.difficulties.forEach(d => m.chosen.add(key(d))); boxes.forEach(b => b.setAttribute('aria-pressed', 'true')); tell(); } }, 'All');
      tell();
      return h('li.row.picked', {}, cover(m.song?.cover), h('div', {}, h('div.title', {}, m.song?.name || m.hash), h('div.line', { role: 'group', 'aria-label': 'Difficulties of ' + (m.song?.name || m.hash) }, boxes, m.difficulties.length > 1 && all, none)),
        h('button', { type: 'button', 'aria-label': 'Remove ' + (m.song?.name || m.hash), onclick: () => { maps.delete(m.hash); show(); field.focus(); } }, 'Remove'));
    }));
  }
  /** Hash, link or code. The hardest difficulty is chosen, or the ones an event has already. */
  async function add(of, chosen) {
    if (!of) return;
    status.className = ''; status.textContent = 'Looking up the map…';
    try {
      const { song, difficulties } = await api('/made/map?' + new URLSearchParams({ of }));
      if (maps.has(song.hash)) { status.textContent = `${song.name} is already in the list.`; return; }
      if (maps.size >= most) throw new Error(`An event has room for ${most} maps.`);
      difficulties.sort(easyFirst);
      const standard = difficulties.filter(d => d.mode === 'Standard');
      maps.set(song.hash, { hash: song.hash, song, difficulties, chosen: new Set(chosen ?? [key((standard.length ? standard : difficulties).at(-1))]) });
      field.value = ''; status.textContent = `${song.name} is added.`;
      show();
    } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
  }
  const field = h('input', { type: 'search', 'aria-label': 'Add a map', placeholder: 'Song, mapper, BeatSaver link or code', onkeydown: e => { if (e.key === 'Enter' && !e.defaultPrevented) { e.preventDefault(); add(field.value.trim()); } } });
  const box = h('div.field', {}, field);
  suggest(field, async text => /^https?:/.test(text) ? [] : (await fits(text)).maps.map(m => ({ look: songLook(m.song), choose: () => add(m.hash) })));
  // What an event has already is there at once. Its other difficulties come when it is opened to be changed
  for (const m of old ?? []) maps.set(m.hash, { hash: m.hash, song: m.song, difficulties: m.chosen, chosen: new Set(m.chosen.map(key)) });
  show();
  (async () => {
    for (const m of old ?? []) {
      const found = await api('/made/map?' + new URLSearchParams({ of: m.hash })).catch(() => null), here = maps.get(m.hash);
      if (!found || !here) continue;
      const known = new Set(found.difficulties.map(key));
      here.difficulties = [...found.difficulties, ...here.difficulties.filter(d => !known.has(key(d)))].sort(easyFirst);
      show();
    }
  })();
  return { box: h('div.stack.wide', {}, h('div.bar', {}, h('h3', {}, 'Maps'), count), h('p.dim', {}, 'They don\'t need to be ranked. Press a difficulty to add or remove it.'), h('div.line.finder', {}, box, h('button', { type: 'button', onclick: () => add(field.value.trim()) }, 'Add map')), status, list),
    chosen() {
      if (!maps.size) throw new Error('Add at least one map.');
      for (const m of maps.values()) if (!m.chosen.size) throw new Error(`Choose a difficulty of ${m.song?.name || 'every map'}, or remove it.`);
      return [...maps.values()].flatMap(m => m.difficulties.filter(d => m.chosen.has(key(d))).map(d => ({ hash: m.hash, mode: d.mode, difficulty: d.difficulty })));
    } };
}

function form(state, old, done) {
  let kind = old?.kind ?? post, picture = old?.picture ? { shown: old.picture } : null, changed = false;
  const now = Date.now() / 1000, begun = old?.kind === event && old.at <= now, over = old?.kind === event && old.ends <= now;
  const status = h('p', { role: 'status' }), title = h('input', { name: 'title', required: true, maxlength: state.longestTitle, autocomplete: 'off', value: old?.title ?? '' });
  const count = h('span.dim'), text = h('textarea', { name: 'text', rows: 4, oninput: () => tell() }, old?.text ?? '');
  const starts = h('input', { type: 'datetime-local', name: 'starts', min: local(now), value: old && !begun ? local(old.at) : null });
  const maps = mapPicker(old?.kind === event ? old.maps : null, state.mostMaps);
  const longest = () => kind === event ? state.longestAbout : state.longestPost;
  const tell = () => { count.textContent = `${whole(text.value.length)} of ${whole(longest())} characters`; count.className = text.value.length > longest() ? 'wrong' : 'dim'; };

  const image = h('img', { alt: '', width: 96, height: 96 }), without = h('p.dim'), problem = h('p.wrong', { role: 'status' });
  const file = h('input', { type: 'file', accept: 'image/png,image/webp', hidden: true, onchange: async () => {
    problem.textContent = '';
    try { if (file.files[0]) { picture = await small(file.files[0], state.side); changed = true; } } catch (error) { problem.textContent = error.message; }
    file.value = ''; show();
  } });
  const remove = h('button', { type: 'button', onclick: () => { picture = null; changed = true; show(); } }, 'Remove picture');
  const eventPart = h('div.stack.wide', {}, over ? h('p.dim', {}, 'This event is over, so its maps and dates stay as they are.') : [begun ? h('p.dim', {}, `Started on ${day(old.at)}. It ends on ${day(old.ends)}.`) : h('label', {}, 'Starts, in your time', starts, h('span.dim', {}, `Leave it empty to start now. It stays open for ${state.days} days.`)), maps.box]);
  const kinds = [[post, 'News'], [event, 'Event']].map(([key, name]) => h('button.pick', { type: 'button', 'data-kind': key, onclick: () => { kind = key; show(); } }, name));
  const publish = h('button.primary', {}, old ? 'Save changes' : 'Publish');
  function show() {
    kinds.forEach(k => k.setAttribute('aria-pressed', String(k.dataset.kind === kind)));
    eventPart.hidden = kind !== event; image.hidden = remove.hidden = !picture; without.hidden = !!picture;
    if (picture) image.src = picture.shown;
    without.textContent = kind === event ? 'Without a picture, the covers of its hardest maps are put together.' : 'Without a picture, it gets a shape with one more point than the last post.';
    tell();
  }
  show();
  return h('form.panel.stack.make', { onsubmit: async e => {
    e.preventDefault(); publish.disabled = true; status.className = ''; status.textContent = 'Saving…';
    try {
      if (text.value.length > longest()) throw new Error(`Keep the description to ${whole(longest())} characters.`);
      const wish = { kind, title: title.value, text: text.value, ...kind === event && !over ? { starts: starts.value ? Math.floor(new Date(starts.value) / 1000) : null, maps: maps.chosen() } : {} };
      const saved = await send(old ? '/made/' + old.id : '/made', old ? 'PUT' : 'POST', wish);
      let bad = null;
      if (changed) try { await (picture ? api(`/made/${saved.id}/picture`, { method: 'PUT', body: picture.file }) : api(`/made/${saved.id}/picture`, { method: 'DELETE' })); } catch (error) { bad = error.message; }
      done(kind, saved, old, bad);
    } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    publish.disabled = false;
  } }, h('h2', {}, old ? `Change ${old.title}` : 'Make something new'), !old && h('div.line', { role: 'group', 'aria-label': 'What to make' }, kinds),
    h('label', {}, 'Title', title), h('label', {}, 'Description', text, count),
    h('div.stack', {}, h('h3', {}, 'Picture'), without, h('div.line', {}, image, h('button', { type: 'button', onclick: () => file.click() }, 'Choose a picture'), remove, file), h('p.dim', {}, `PNG or WebP. The middle is kept, ${state.side} pixels wide and high.`), problem),
    eventPart, h('div.line', {}, publish, old && h('a.button', { href: '#/make' }, 'Cancel'), status));
}

export async function make(query) {
  const state = await api('/made'), all = [...state.events, ...state.posts], wanted = query.get('edit'), old = all.find(m => String(m.id) === wanted), note = query.get('done');
  const again = to => { const there = '#/make' + to; if (location.hash === there) dispatchEvent(new HashChangeEvent('hashchange')); else location.hash = there; };
  const row = m => {
    let sure = false;
    const status = h('span.wrong', { role: 'status' }), remove = h('button', { type: 'button', onclick: async () => {
      if (!sure) { sure = true; remove.textContent = m.kind === event ? 'Yes, delete it and its ranking' : 'Yes, delete it'; return; }
      try { await api('/made/' + m.id, { method: 'DELETE' }); again(''); } catch (error) { status.textContent = error.message; }
    } }, 'Delete');
    const image = m.picture || (m.kind === event ? `/api/events/${m.slug}/picture` : 'logo.webp');
    return h('li.row.madeby', {}, h('img.cover', { src: image, alt: '', loading: 'lazy', onerror: e => { if (!e.target.src.endsWith('/logo.webp')) e.target.src = 'logo.webp'; } }), h('div', {}, h('div.title', {}, m.kind === event ? h('a', { href: '#/event/' + m.slug }, m.title) : m.title),
      h('div.sub', {}, m.kind === event ? `${day(m.at)} to ${day(m.ends)}, ${m.maps.length === 1 ? '1 map' : m.maps.length + ' maps'}, by ${m.by}` : `${day(m.at)}, by ${m.by}`)), h('div.line.edits', {}, h('a.button', { href: '#/make?edit=' + m.id }, 'Edit'), remove, status));
  };
  const list = (name, items, none) => h('section.main', {}, h('h2', {}, name), items.length ? h('ul.rows', {}, items.map(row)) : message(none));
  const finished = (kind, saved, before, bad) => {
    sessionStorage.setItem('made', bad ? `It is saved, but without the picture: ${bad}` : before ? 'Your changes are saved.' : kind === event ? 'The event is on the website and in the game\'s menu.' : 'The post is in the game\'s menu.');
    again('?done=' + saved.id);
  };
  const said = note && sessionStorage.getItem('made'); sessionStorage.removeItem('made');
  return { title: 'Events and news', content: [h('div.bar', {}, h('h1', {}, 'Events and news'), h('a.button', { href: '#/events' }, 'See all events')), said && h('p.saved', { role: 'status' }, said),
    wanted && !old ? message('This isn\'t here any more', 'Somebody has deleted it.') : form(state, old, finished),
    !old && list('Events made here', state.events, 'No events made here yet'), !old && list('News made here', state.posts, 'No news made here yet')] };
}
