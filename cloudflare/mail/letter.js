// Turns what was typed into the HTML of a mail: links, **bold**, quotes, pictures and cards for videos. Also finds what a mail that came in can show as a player.

export const escape = text => String(text ?? '').replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);

/** Pages that can be shown inside a mail: how their address becomes a player. Only these are ever loaded, and only after a click. */
const PLAYERS = [
  ['YouTube', /^https?:\/\/(?:(?:www\.|m\.|music\.)?youtube\.com\/(?:watch\?(?:[^#\s]*&)?v=|shorts\/|live\/|embed\/)|youtu\.be\/)([\w-]{11})(?![\w-])/, id => `https://www.youtube-nocookie.com/embed/${id}`],
  ['Vimeo', /^https?:\/\/(?:www\.)?vimeo\.com\/(\d{5,12})\b/, id => `https://player.vimeo.com/video/${id}`],
  ['Spotify', /^https?:\/\/open\.spotify\.com\/(?:intl-\w+\/)?((?:track|album|playlist|episode|show|artist)\/[A-Za-z0-9]{22})\b/, id => `https://open.spotify.com/embed/${id}`],
];
export const PLAYER_HOSTS = 'https://www.youtube-nocookie.com https://player.vimeo.com https://open.spotify.com';
export function playerOf(link) {
  for (const [name, form, player] of PLAYERS) { const id = form.exec(link)?.[1], address = id && player(id); if (address) return { name, id, address, link }; }
  return null;
}
export const playersOf = links => links.map(playerOf).filter((p, i, all) => p && all.findIndex(o => o?.address === p.address) === i).slice(0, 5);

const inline = text => {
  let out = '', at = 0;
  for (const m of text.matchAll(/https?:\/\/[^\s<>"]+[^\s<>".,;:!?)\]']/g)) { out += marks(text.slice(at, m.index)) + `<a href="${escape(m[0])}" style="color:#a3128f">${escape(m[0])}</a>`; at = m.index + m[0].length; }
  return out + marks(text.slice(at));
};
const marks = text => escape(text).replace(/\*\*(?=\S)(.+?)(?<=\S)\*\*/g, '<b>$1</b>').replace(/(?<![\w_])_(?=\S)(.+?)(?<=\S)_(?![\w_])/g, '<i>$1</i>');

/** Mail programs run no players, so a video is its picture with a link. */
const card = p => `<p><a href="${escape(p.link)}" style="display:inline-block;color:#121014;text-decoration:none;border:1px solid #d8d3dd;border-radius:10px;overflow:hidden">${p.name === 'YouTube' ? `<img src="https://i.ytimg.com/vi/${p.id}/hqdefault.jpg" alt="" width="320" style="display:block;width:320px;max-width:100%">` : ''}<span style="display:block;padding:10px 14px">▶ Open on ${p.name}</span></a></p>`;

export const cidOf = file => `file-${file.token.slice(0, 16)}@mail`;
/** `files`: those that are pictures are shown under the text. The profile's signature comes last. */
export function asHtml(text, files, profile) {
  const parts = [];
  let quote = [];
  const endQuote = () => { if (quote.length) parts.push(`<blockquote style="margin:0 0 1em;padding-left:12px;border-left:3px solid #d8d3dd;color:#5d5664">${quote.map(inline).join('<br>')}</blockquote>`); quote = []; };
  for (const block of text.split(/\n{2,}/)) {
    let lines = [];
    const end = () => { if (lines.length) parts.push(`<p>${lines.map(inline).join('<br>')}</p>`); lines = []; };
    for (const line of block.split('\n')) {
      if (/^>/.test(line)) { end(); quote.push(line.replace(/^> ?/, '')); continue; }
      endQuote();
      const player = playerOf(line.trim());
      if (player && !/\s/.test(line.trim())) { end(); parts.push(card(player)); } else lines.push(line);
    }
    end(); endQuote();
  }
  for (const f of files.filter(f => f.picture)) parts.push(`<p><img src="cid:${cidOf(f)}" alt="${escape(f.name)}" style="max-width:100%"></p>`);
  if (profile.signature || profile.withPicture) parts.push(`<table role="presentation" style="margin-top:24px;border-top:1px solid #d8d3dd"><tr>${profile.withPicture ? '<td style="padding:12px 12px 0 0"><img src="cid:me@mail" alt="" width="56" height="56" style="border-radius:50%"></td>' : ''}<td style="padding-top:12px;color:#5d5664">${escape(profile.signature).replace(/\n/g, '<br>')}</td></tr></table>`);
  return `<div style="font:16px/1.5 system-ui,-apple-system,'Segoe UI',sans-serif;color:#121014">${parts.join('\n')}</div>`;
}
