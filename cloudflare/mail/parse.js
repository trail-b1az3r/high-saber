// Reads the parts of a mail that the mailbox shows: who it is from, the subject, the text, the HTML and the names of the files.

const DEEPEST = 10;
const bytesOf = text => Uint8Array.from(text, c => c.charCodeAt(0) & 255);
const base64 = text => { try { return bytesOf(atob(text.replace(/[^A-Za-z0-9+/]/g, ''))); } catch { return new Uint8Array(); } };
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

function readPart(raw, mail, depth) {
  const gap = /\r?\n\r?\n/.exec(raw), headers = headersOf(gap ? raw.slice(0, gap.index) : raw), body = gap ? raw.slice(gap.index + gap[0].length) : '';
  const type = headers.get('content-type') ?? 'text/plain', kind = type.split(';')[0].trim().toLowerCase(), placed = headers.get('content-disposition') ?? '', edge = valueOf(type, 'boundary');
  if (kind.startsWith('multipart/') && edge && depth < DEEPEST) {
    // What is before the first edge and after the last isn't part of the mail
    const parts = ('\n' + body).split('\n--' + edge);
    for (const part of parts.slice(1)) { if (part.startsWith('--')) break; readPart(part.replace(/^[ \t]*\r?\n/, '').replace(/\r$/, ''), mail, depth + 1); }
    return headers;
  }
  const file = valueOf(placed, 'filename') || valueOf(type, 'name');
  if (file || /^attachment/i.test(placed) || !/^text\/(plain|html)$/.test(kind)) { mail.files.push(file || kind); return headers; }
  const how = (headers.get('content-transfer-encoding') ?? '').toLowerCase();
  const bytes = how === 'base64' ? base64(body) : bytesOf(how === 'quoted-printable' ? hex(body.replace(/=[ \t]*\r?\n/g, '')) : body);
  const as = kind === 'text/html' ? 'html' : 'text';
  mail[as] += (mail[as] && '\n') + read(bytes, valueOf(type, 'charset'));
  return headers;
}

export function parse(raw) {
  // One character for each byte, so that every part can be read in its own alphabet
  const mail = { text: '', html: '', files: [] }, headers = readPart(new TextDecoder('latin1').decode(raw).replace(/^(\r?\n)+/, ''), mail, 0), from = headers.get('from') ?? '';
  const [, name, address] = /^(.*?)<([^<>]*)>\s*$/.exec(from) ?? [null, '', from];
  return { ...mail, subject: words(headers.get('subject')), name: words(name.trim().replace(/^"(.*)"$/, '$1').replace(/\\(.)/g, '$1')), address: address.trim() };
}
