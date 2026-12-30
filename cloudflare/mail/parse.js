// Reads a mail: who it is from and to, the subject, the text, the HTML, the files in it, and what the mail server that took it says about its sender.

const DEEPEST = 10, MOST_PARTS = 200;
export const bytesOf = text => { const bytes = new Uint8Array(text.length); for (let i = 0; i < text.length; i++) bytes[i] = text.charCodeAt(i); return bytes; };
const base64 = text => { try { return bytesOf(atob(text.replace(/[^A-Za-z0-9+/]+/g, ''))); } catch { return new Uint8Array(); } };
const hex = text => text.replace(/=([0-9A-Fa-f]{2})/g, (_, code) => String.fromCharCode(parseInt(code, 16)));
const read = (bytes, charset) => { try { return new TextDecoder(charset || 'utf-8').decode(bytes); } catch { return new TextDecoder().decode(bytes); } };

/** Words like =?utf-8?q?caf=C3=A9?= in a header. A header with plain UTF-8 in it is read too. */
export const words = text => read(bytesOf(String(text ?? '')), 'utf-8').replace(/(\?=)\s+(?==\?)/g, '$1').replace(/=\?([^?*]+)(?:\*[^?]*)?\?([bq])\?([^?]*)\?=/gi, (_, charset, kind, inside) =>
  read(/b/i.test(kind) ? base64(inside) : bytesOf(hex(inside.replaceAll('_', ' '))), charset));

function headersOf(text) {
  const found = new Map();
  for (const line of text.replace(/\r?\n[ \t]+/g, ' ').split(/\r?\n/)) { const at = line.indexOf(':'), name = line.slice(0, at).trim().toLowerCase(); if (at > 0 && !found.has(name)) found.set(name, line.slice(at + 1).trim()); }
  return found;
}

/** A value of a header like boundary="x", also in the form filename*=utf-8''x */
function valueOf(header, name) {
  const [, charset, long] = new RegExp(`;\\s*${name}\\*=([^';]*)'[^';]*'([^;\\s]+)`, 'i').exec(header) ?? [];
  if (long) return read(bytesOf(hex(long.replaceAll('%', '='))), charset);
  const [, quoted, bare] = new RegExp(`;\\s*${name}=(?:"((?:[^"\\\\]|\\\\.)*)"|([^;\\s]+))`, 'i').exec(header) ?? [];
  return words(quoted?.replace(/\\(.)/g, '$1') ?? bare);
}

/** `Jo <jo@example.com>, "Doe, Al" <al@example.com>` as names and addresses. `decode` reads the words of a header. */
export function people(text, decode = words) {
  const list = [];
  for (const one of String(text ?? '').match(/(?:"(?:[^"\\]|\\.)*"|<[^<>]*>|[^,;"<]|["<])+/g) ?? []) {
    const [, name, address] = /^(.*?)<([^<>]*)>\s*$/s.exec(one) ?? [null, '', one];
    if (address.trim()) list.push({ name: decode(name.trim().replace(/^"(.*)"$/s, '$1').replace(/\\(.)/g, '$1')), address: address.trim() });
  }
  return list;
}

function readPart(raw, mail, depth) {
  // A part may have no headers at all, and starts with the empty line then
  const gap = /^\r?\n|\r?\n\r?\n/.exec(raw), headers = headersOf(gap ? raw.slice(0, gap.index) : raw), body = gap ? raw.slice(gap.index + gap[0].length) : '';
  const type = headers.get('content-type') ?? 'text/plain', kind = type.split(';')[0].trim().toLowerCase(), placed = headers.get('content-disposition') ?? '', edge = valueOf(type, 'boundary');
  if (kind.startsWith('multipart/') && edge && depth < DEEPEST) {
    // What is before the first edge and after the last isn't part of the mail
    const parts = ('\n' + body).split('\n--' + edge);
    for (const part of parts.slice(1, MOST_PARTS)) { if (part.startsWith('--')) break; readPart(part.replace(/^[ \t]*\r?\n/, '').replace(/\r$/, ''), mail, depth + 1); }
    return headers;
  }
  const how = (headers.get('content-transfer-encoding') ?? '').toLowerCase();
  const bytes = () => how === 'base64' ? base64(body) : bytesOf(how === 'quoted-printable' ? hex(body.replace(/=[ \t]*\r?\n/g, '')) : body);
  const file = valueOf(placed, 'filename') || valueOf(type, 'name');
  if (file || /^attachment/i.test(placed) || !/^text\/(plain|html)$/.test(kind)) {
    mail.files.push({ name: file || kind, type: kind, cid: (headers.get('content-id') ?? '').replace(/^<|>$/g, ''), data: bytes() });
    return headers;
  }
  const as = kind === 'text/html' ? 'html' : 'text';
  mail[as] += (mail[as] && '\n') + read(bytes(), valueOf(type, 'charset'));
  return headers;
}

/** What Cloudflare found out about the sender. Only the first such header is its own: the sender could have written those below. */
function checksOf(header) {
  if (!/^mx\.cloudflare\.net\b/i.test(header ?? '')) return {};
  const found = {};
  for (const name of ['spf', 'dkim', 'dmarc']) { const all = [...header.matchAll(new RegExp(`\\b${name}=(\\w+)`, 'gi'))].map(m => m[1].toLowerCase()); if (all.length) found[name] = all.includes('pass') ? 'pass' : all[0]; }
  return found;
}

export function parse(raw) {
  // One character for each byte, so that every part can be read in its own alphabet
  const mail = { text: '', html: '', files: [] }, headers = readPart(new TextDecoder('latin1').decode(raw).replace(/^(\r?\n)+/, ''), mail, 0), from = headers.get('from') ?? '';
  const [sender] = people(from), last = name => (headers.get(name) ?? '').match(/<[^<>\s]+>/g) ?? [];
  return {
    ...mail, subject: words(headers.get('subject')), name: sender?.name ?? '', address: sender?.address ?? '', to: people(headers.get('to')), cc: people(headers.get('cc')), replyTo: people(headers.get('reply-to'))[0]?.address ?? '',
    messageId: last('message-id')[0] ?? '', references: last('references').slice(-20), checks: checksOf(headers.get('authentication-results')), list: headers.has('list-unsubscribe'),
  };
}
