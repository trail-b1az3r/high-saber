// What the page shows, without the page: which versions of the game, which mods for one of them, and what the form sends.
// Mods Before Sunday puts the same mods together in mbs/mbf-site/src/components/ModRepoBrowser.tsx and OwnMods.ts.

/** Versions such as 1.40.8_7379 or 1.2.3-beta.1, as numbers to compare. */
function parts(version) {
  const [main, rest = ''] = String(version).split(/[_-](.*)/s);
  return { numbers: main.split('.').map(n => parseInt(n, 10) || 0), rest };
}

/** Below 0 when a comes before b. A test build such as 1.2.3-beta comes before 1.2.3. */
export function compareVersions(a, b) {
  const x = parts(a), y = parts(b);
  for (let i = 0; i < Math.max(x.numbers.length, y.numbers.length); i++) {
    const d = (x.numbers[i] ?? 0) - (y.numbers[i] ?? 0);
    if (d !== 0) return d;
  }
  if (x.rest === y.rest) return 0;
  // Builds of the game: 1.40.8_7379 after 1.40.8. Test versions of mods: 1.2.3-beta before 1.2.3
  const isBuild = /^\d+$/.test(x.rest || y.rest);
  if (!x.rest) return isBuild ? -1 : 1;
  if (!y.rest) return isBuild ? 1 : -1;
  return x.rest < y.rest ? -1 : 1;
}

/** The newest first. */
export const newestFirst = versions => [...versions].sort((a, b) => compareVersions(b, a));

/** The version that HighSaber's mods are made for, when the game offers it. Otherwise the newest. */
export function usualVersion(versions, usual = '1.40.8') {
  const sorted = newestFirst(versions);
  return sorted.find(v => v.split('_')[0] === usual) ?? sorted[0] ?? null;
}

// The version of the game a file is for. Files of Vivify that don't name one are for 1.40.8.
const gameOf = file => /-bs(\d+\.\d+\.\d+)/.exec(file)?.[1] ?? '1.40.8';

/** The newest full (not Lite) file of a mod in a release on GitHub, for one version of the game. */
export function fileOf(assets, prefix, game) {
  const found = [];
  for (const { name, browser_download_url } of assets) {
    const match = new RegExp(`^${prefix}(-Lite)?(?:-Dev)?-v(\\d+\\.\\d+\\.\\d+)(?:-(.+))?\\.qmod$`).exec(name);
    if (match && !match[1] && gameOf(name) === game) found.push({ version: match[2], url: browser_download_url });
  }
  return found.sort((a, b) => compareVersions(b.version, a.version))[0] ?? null;
}

/** The newest file of a mod on the HighSaber server, whose names look like HighSaber-0.1.30-1.40.8.qmod. */
export function newestOnSite(files, prefix, game, home) {
  let newest = null;
  for (const { name } of files) {
    const match = new RegExp(`^${prefix}-(\\d+\\.\\d+\\.\\d+)-(\\d+\\.\\d+\\.\\d+)\\.qmod$`).exec(name);
    if (match && match[2] === game && (!newest || compareVersions(match[1], newest.version) > 0)) newest = { version: match[1], url: `${home}/api/downloads/${encodeURIComponent(name)}` };
  }
  return newest;
}

/**
 * One row for each mod: its newest version. Lists: { mods, kind } with mods as ModsBeforeFriday has them, by ID and then version.
 * A later list wins over an earlier one for the same ID when its version is as new or newer. Core: the IDs that MBS puts on by itself.
 */
export function combine(lists, core = []) {
  const rows = new Map(), cores = new Set(core.map(id => id.toLowerCase()));
  for (const { mods, kind } of lists) {
    for (const [id, versions] of Object.entries(mods ?? {})) {
      for (const mod of Object.values(versions ?? {})) {
        if (!mod || typeof mod.version !== 'string') continue;
        const key = id.toLowerCase(), had = rows.get(key);
        if (had && compareVersions(mod.version, had.version) < 0) continue;
        rows.set(key, {
          id, name: String(mod.name || id), version: mod.version, author: String(mod.author ?? ''), description: String(mod.description ?? ''),
          source: safeLink(mod.source), download: safeLink(mod.download), cover: safeLink(mod.cover), kind: cores.has(key) ? 'core' : kind,
        });
      }
    }
  }
  const order = { core: 0, highsaber: 1, requested: 2, game: 3, global: 3 };
  return [...rows.values()].sort((a, b) => (order[a.kind] ?? 3) - (order[b.kind] ?? 3) || a.name.localeCompare(b.name, 'en', { sensitivity: 'base' }));
}

/** Only links that open a web page: a list could hold any text. */
export function safeLink(link) {
  try { const url = new URL(link); return url.protocol === 'https:' || url.protocol === 'http:' ? url.href : null; }
  catch { return null; }
}

/** The rows whose name, ID, author or description have all the words. */
export function search(rows, text) {
  const words = text.toLowerCase().split(/\s+/).filter(Boolean);
  return words.length ? rows.filter(r => { const all = `${r.name} ${r.id} ${r.author} ${r.description}`.toLowerCase(); return words.every(w => all.includes(w)); }) : rows;
}

const https = (link, qmod) => { try { const url = new URL(link); return url.protocol === 'https:' && !url.username && !url.password && (!qmod || url.pathname.toLowerCase().endsWith('.qmod')); } catch { return false; } };

/** What is wrong with the form, as the HighSaber server would say it (ModRequests.cs), or null. */
export function problemWith(f) {
  const plain = (text, most, needed = true) => typeof text === 'string' && (text.length > 0 || !needed) && text.length <= most && !/[\u0000-\u001f\u007f-\u009f]/.test(text);
  return !plain(f.name, 60) ? 'Give the mod\'s name, with up to 60 characters.'
    : !/^[A-Za-z0-9_.\-]{1,60}$/.test(f.id) ? 'Give the mod\'s ID as in its mod.json, such as CustomAvatars: letters, digits, dots, dashes and _.'
    : !/^\d{1,4}\.\d{1,4}\.\d{1,4}(-[0-9A-Za-z.\-]{1,30})?$/.test(f.version) ? 'Give the version as in its mod.json, such as 1.2.3.'
    : !/^\d{1,4}\.\d{1,4}\.\d{1,4}(_\d{1,15})?$/.test(f.game) ? 'Choose the version of Beat Saber that the mod is for.'
    : f.download.length > 500 || !https(f.download, true) ? 'Give an https link to the .qmod file.'
    : f.source.length > 500 || !https(f.source) ? 'Give an https link to the mod\'s source or page.'
    : !plain(f.author, 60) ? 'Give the author\'s name, with up to 60 characters.'
    : !plain(f.about, 300) ? 'Say what the mod does, in up to 300 characters.'
    : !plain(f.contact, 100, false) ? 'The way to reach you can have up to 100 characters.'
    : null;
}
