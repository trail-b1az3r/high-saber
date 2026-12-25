import { h, api, ago } from './ui.js';

const link = (address, text) => h('a', { href: address, target: '_blank', rel: 'noopener noreferrer' }, text);

/** Only admins see this, on their account page: requests from mods.mbs. to put a mod on Mods Before Sunday. Null when there is nothing to show. */
export async function modRequests() {
  let found;
  try { found = await api('/mbs/requests'); } catch { return null; }
  const status = h('p.wrong', { role: 'status', hidden: true });
  const answer = (r, body, row) => async () => {
    try { await api('/mbs/requests/' + r.id, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }); row.remove(); status.hidden = true; }
    catch (error) { status.hidden = false; status.textContent = error.message; }
  };
  const about = r => [
    h('div', {}, h('strong', {}, r.name), ` ${r.version} for Beat Saber ${r.game.split('_')[0]}, by ${r.author}`, h('span.dim', {}, ` (ID ${r.modId}, ${ago(r.at)})`)),
    h('p', {}, r.about),
    h('div.line', {}, link(r.download, 'The .qmod'), link(r.source, 'Source'), r.contact && h('span.dim', {}, 'Reach them: ' + r.contact)),
  ];
  const open = found.open.map(r => {
    const row = h('div.stack', {}, about(r));
    row.append(h('div.line', {}, h('button.primary', { onclick: answer(r, { approve: true }, row) }, 'Approve'), h('button', { onclick: answer(r, { approve: false }, row) }, 'Decline')));
    return row;
  });
  const approved = found.approved.map(r => {
    const row = h('div.line', {}, h('strong', {}, r.name), h('span', {}, `${r.version} for ${r.game.split('_')[0]}`), r.judgeName && h('span.dim', {}, 'approved by ' + r.judgeName));
    row.append(h('button', { 'aria-label': `Take off MBS: ${r.name}`, onclick: answer(r, { approve: false, withdraw: true }, row) }, 'Take off MBS'));
    return row;
  });
  return h('section.panel.stack', {}, h('h2', {}, 'Mods asked for on Mods Before Sunday'),
    h('p', {}, 'Makers ask for these at mods.mbs. An approved mod is in MBS\'s list and on that page for its version of Beat Saber. Check the file and its source before you approve it: MBS installs it on headsets as it is.'),
    open.length ? open : h('p.dim', {}, 'No request is waiting.'),
    approved.length > 0 && [h('h3', {}, 'On MBS now'), approved], status);
}
