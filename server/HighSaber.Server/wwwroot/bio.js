// Bios: pages players make themselves, in a frame that can't reach the site, and the editor for them.
import { h, api, send, whole } from './ui.js';

const lowest = 60, highest = 1400;
const memory = { get: key => { try { return sessionStorage.getItem(key); } catch { return null; } }, set: (key, value) => { try { value ? sessionStorage.setItem(key, value) : sessionStorage.removeItem(key); } catch { } } };

/** The frame, with the last link somebody clicked in it below. A page that froze the browser waits for a click the next time. */
export function bioFrame(src, id) {
  const key = 'bio-' + id, frame = h('iframe.bioframe', { title: 'Bio', sandbox: 'allow-scripts', referrerpolicy: 'no-referrer', loading: 'lazy' }), leave = h('p.leaving', { role: 'status', hidden: true }), box = h('div.biobox', {});
  const done = () => memory.set(key, '');
  function hear(e) {
    if (!box.isConnected) return;
    if (e.source !== frame.contentWindow || typeof e.data !== 'object' || !e.data) return;
    const { bio, value } = e.data;
    if (bio === 'height' && Number.isFinite(value)) frame.style.height = Math.max(lowest, Math.min(highest, value)) + 'px';
    else if (bio === 'ready') done();
    else if (bio === 'link' && typeof value === 'string' && value.length < 2000) {
      let to; try { to = new URL(value); } catch { return; }
      if (!/^https?:$/.test(to.protocol)) return;
      leave.hidden = false;
      leave.replaceChildren('This link leaves HighSaber: ', h('a', { href: to.href, target: '_blank', rel: 'noopener noreferrer nofollow' }, 'Open ' + to.host));
    }
  }
  function load(address) {
    memory.set(key, 'loading');
    addEventListener('message', hear);
    addEventListener('pagehide', done, { once: true });
    const look = setInterval(() => { if (box.isConnected) return; clearInterval(look); removeEventListener('message', hear); removeEventListener('pagehide', done); done(); }, 1000);
    frame.src = address;
    box.replaceChildren(frame, leave);
  }
  if (!src) box.show = address => { if (frame.isConnected) frame.src = address; else load(address); };
  else if (memory.get(key)) box.replaceChildren(h('div.note', {}, h('span', {}, 'This bio didn\'t finish loading last time.'), h('button', { type: 'button', onclick: () => load(src) }, 'Show it anyway')));
  else load(src);
  return box;
}

/** On a profile, above the skills. Admins can take it away. */
export function bioPanel(who, mayRemove) {
  if (!who.bio) return null;
  const status = h('span.wrong', { role: 'status' });
  let sure = false;
  const remove = mayRemove && h('button', { type: 'button', onclick: async () => {
    if (!sure) { sure = true; remove.textContent = 'Yes, remove it'; return; }
    try { await api(`/players/${who.id}/bio`, { method: 'DELETE' }); panel.remove(); } catch (error) { status.textContent = error.message; }
  } }, 'Remove bio');
  const panel = h('section.main.biosection', {}, h('div.bar', {}, h('h2', {}, 'Bio'), remove, status), bioFrame(`/api/players/${who.id}/bio?v=${who.bio}`, who.id));
  return panel;
}

const parts = [['html', 'HTML', 20000, '<h1>Hello</h1>\n<p>I play tech maps.</p>'], ['css', 'CSS', 20000, 'h1 { color: #ff1fff; }'], ['js', 'JavaScript', 8000, 'document.querySelector(\'h1\').onclick = e => e.target.textContent = \'Hi!\';']];

/** Under Edit profile. */
export async function bioForm(me, state) {
  if (!state.mayHaveBio) return h('section.panel.stack', {}, h('h2', {}, 'Your bio'), h('p.dim', {}, `Your own page in HTML, CSS and JavaScript unlocks above ${whole(state.bioAbove)}pp.`));
  const saved = await api('/account/bio'), status = h('p', { role: 'status' }), preview = bioFrame(null, 'draft'), shown = h('div.stack.biopart', { hidden: true }, h('span.dim', {}, 'Preview'), preview);
  let version = Date.now();
  const fields = Object.fromEntries(parts.map(([key, name, most, sample]) => {
    const count = h('span.dim'), area = h('textarea.source', { name: key, maxlength: most, rows: 11, spellcheck: 'false', autocapitalize: 'off', autocomplete: 'off', placeholder: sample, 'aria-label': name, oninput: () => tell() }, saved[key] ?? '');
    const tell = () => { count.textContent = `${whole(area.value.length)} of ${whole(most)} characters`; };
    tell();
    return [key, { area, box: h('div.stack.biopart', { id: 'bio-' + key, role: 'tabpanel' }, area, count) }];
  }));
  const picks = parts.map(([key, name]) => h('button.pick', { type: 'button', role: 'tab', 'aria-controls': 'bio-' + key, onclick: () => choose(key) }, name));
  function choose(key) { parts.forEach(([other], i) => { fields[other].box.hidden = other !== key; picks[i].setAttribute('aria-selected', String(other === key)); }); }
  const page = () => Object.fromEntries(parts.map(([key]) => [key, fields[key].area.value]));
  const act = async (button, work, done) => {
    button.disabled = true; status.className = ''; status.textContent = '';
    try { await work(); status.textContent = done; } catch (error) { status.className = 'wrong'; status.textContent = error.message; }
    button.disabled = false;
  };
  const see = h('button', { type: 'button', onclick: () => act(see, async () => { await send('/account/bio/draft', 'PUT', page()); shown.hidden = false; preview.show('/api/account/bio/draft?v=' + ++version); }, '') }, 'Preview');
  const save = h('button.primary', { type: 'button', onclick: () => act(save, () => send('/account/bio', 'PUT', page()), 'Bio saved. It is on your profile now. Leave all three empty to remove it.') }, 'Save bio');
  choose('html');
  return h('section.panel.stack', {}, h('h2', {}, 'Your bio'), h('p.dim', {}, 'Your own page, above the skills on your profile.'),
    h('div.line', { role: 'tablist', 'aria-label': 'Parts of the bio' }, picks), Object.values(fields).map(f => f.box), h('div.line', {}, see, save, status), shown,
    h('details', {}, h('summary', {}, 'What works in a bio'), h('ul', {},
      h('li', {}, 'JavaScript can change your page and react to clicks. It can\'t load anything, open windows, save data, or see who is looking.'),
      h('li', {}, 'Scripts only go in the JavaScript part. Script tags and attributes such as onclick in the HTML do nothing.'),
      h('li', {}, 'Pictures work from Imgur, ImgBB, Tenor, Giphy, Discord, Steam, BeatSaver and BeatLeader, or as data: addresses.'),
      h('li', {}, 'Links ask before they leave HighSaber. Forms, videos and other sites in frames don\'t work.'))));
}
