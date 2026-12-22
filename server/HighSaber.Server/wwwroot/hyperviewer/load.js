// Gets a map into the browser. Its files are kept, so the next replay on the same map starts at once.
import { unzip } from './unpack.js';

const STORE = 'hyperviewer-maps-2', OLD = 'hyperviewer-maps-1';
const KEEP = 12;

async function shelf() {
  // Not there in private windows of some browsers. The viewer works without
  try { caches.delete(OLD).catch(() => {}); return await caches.open(STORE); } catch { return null; }
}

async function download(response, progress) {
  const size = +response.headers.get('Content-Length') || 0, parts = [];
  let got = 0;
  for (const reader = response.body.getReader(); ;) {
    const { done, value } = await reader.read();
    if (done) break;
    parts.push(value);
    progress(got += value.length, size);
  }
  if (size && !response.headers.get('Content-Encoding') && got !== size) throw new Error('The download was cut off. Try again.');
  const all = new Uint8Array(got);
  let at = 0;
  for (const part of parts) { all.set(part, at); at += part.length; }
  return all;
}

/** The files of a map: name in small letters → function that gives its bytes. */
export async function mapFiles(hash, progress = () => {}) {
  const url = `/api/maps/${encodeURIComponent(hash.toLowerCase())}/files.zip?v=2`, kept = await shelf(), found = await kept?.match(url);
  if (found) {
    try { return unzip(new Uint8Array(await found.arrayBuffer())); } catch { await kept.delete(url); }
  }
  const response = await fetch(url);
  if (!response.ok) throw new Error((await response.json().catch(() => null))?.error ?? 'The map couldn\'t be downloaded.');
  const bytes = await download(response, progress), files = unzip(bytes);
  if (response.headers.get('Cache-Control')?.includes('no-store')) return files;
  try {
    // The oldest go first
    const keys = await kept?.keys() ?? [];
    for (const old of keys.slice(0, Math.max(0, keys.length - KEEP + 1))) await kept.delete(old);
    await kept?.put(url, new Response(bytes, { headers: { 'Content-Type': 'application/zip' } }));
  } catch { /* No room. It is downloaded again next time */ }
  return files;
}

/** JSON as maps have it, which can start with a byte order mark. */
export async function json(files, name) {
  const file = name && files.get(name.split(/[\\/]/).at(-1).toLowerCase());
  return file ? JSON.parse(new TextDecoder().decode(await file())) : null;
}
