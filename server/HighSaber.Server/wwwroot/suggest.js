// A list of what fits, under a text field while somebody types. Used by the search on top and to pick maps for an event
import { h, api, cover, avatar } from './ui.js';

let count = 0;

/**
 * find(text) gives [{ group, look, choose }]: look is what stands in the list, choose runs when it is picked.
 * Without a pick, Enter does what the field's form does.
 */
export function suggest(input, find) {
  const id = 'suggest-' + ++count, list = h('div.suggest', { id, role: 'listbox', 'aria-label': 'Suggestions', hidden: true });
  let shown = [], at = -1, asked = 0, timer;
  for (const [key, value] of Object.entries({ role: 'combobox', autocomplete: 'off', 'aria-autocomplete': 'list', 'aria-expanded': 'false', 'aria-controls': id })) input.setAttribute(key, value);
  input.after(list);

  const close = () => { clearTimeout(timer); asked++; list.hidden = true; shown = []; mark(-1); input.setAttribute('aria-expanded', 'false'); };
  function mark(next) {
    at = next;
    list.querySelectorAll('[role=option]').forEach((option, i) => { option.setAttribute('aria-selected', String(i === at)); if (i === at) option.scrollIntoView({ block: 'nearest' }); });
    if (at < 0) input.removeAttribute('aria-activedescendant'); else input.setAttribute('aria-activedescendant', `${id}-${at}`);
  }
  const pick = one => { close(); one.choose(); };
  async function look() {
    const mine = ++asked, text = input.value.trim();
    if (!text) { close(); return; }
    const found = await find(text).catch(() => []);
    // Something newer was typed, or the field was left meanwhile
    if (mine !== asked || document.activeElement !== input) return;
    if (!found.length) { close(); return; }
    shown = found;
    list.replaceChildren(...found.flatMap((one, i) => [one.group !== found[i - 1]?.group && one.group && h('div.group', { role: 'presentation' }, one.group),
      h('div.option', { id: `${id}-${i}`, role: 'option', 'aria-selected': 'false', onclick: () => pick(one) }, one.look)]).filter(Boolean));
    list.hidden = false; list.scrollTop = 0; mark(-1);
    input.setAttribute('aria-expanded', 'true');
  }
  // Or a click would take the focus from the field, which closes the list before it is picked
  list.addEventListener('pointerdown', e => { if (e.pointerType === 'mouse') e.preventDefault(); });
  input.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(look, 130); });
  input.addEventListener('focus', () => { if (input.value.trim()) look(); });
  input.addEventListener('blur', () => setTimeout(() => { if (document.activeElement !== input) close(); }, 150));
  input.addEventListener('keydown', e => {
    if (e.key === 'Escape' && !list.hidden) { e.preventDefault(); close(); }
    else if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && shown.length) { e.preventDefault(); mark(e.key === 'ArrowDown' ? (at + 1 > shown.length - 1 ? -1 : at + 1) : at < 0 ? shown.length - 1 : at - 1); }
    else if (e.key === 'Enter' && at >= 0) { e.preventDefault(); pick(shown[at]); }
  });
  input.form?.addEventListener('submit', close);
  return { close };
}

export const songLook = (song, more) => [cover(song.cover), h('span.words', {}, h('span.name', {}, song.name || song.hash), h('span.dim', {}, [song.author, song.mapper && 'mapped by ' + song.mapper].filter(Boolean).join(', '))), more];
export const playerLook = p => [avatar(p.id, p.name, p.look), h('span.words', {}, h('span.name', {}, p.name))];
export const fits = text => api('/suggest?' + new URLSearchParams({ text }));
