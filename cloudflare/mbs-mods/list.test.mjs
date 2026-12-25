import { test } from 'node:test';
import assert from 'node:assert/strict';
import { combine, compareVersions, fileOf, newestFirst, newestOnSite, problemWith, safeLink, search, usualVersion } from './public/list.js';

test('versions of the game and of mods are in order', () => {
  assert.deepEqual(newestFirst(['1.40.8_7379', '1.45.3_30054', '1.13.0', '1.40.4_5283', '1.26.2']), ['1.45.3_30054', '1.40.8_7379', '1.40.4_5283', '1.26.2', '1.13.0']);
  assert.ok(compareVersions('1.2.3-beta', '1.2.3') < 0);
  assert.ok(compareVersions('1.10.0', '1.9.9') > 0);
  assert.equal(usualVersion(['1.45.3_30054', '1.40.8_7379']), '1.40.8_7379');
  assert.equal(usualVersion(['1.45.3_30054', '1.37.0_9064817954']), '1.45.3_30054');
});

test('the newest version of each mod is shown once, and core mods first', () => {
  const rows = combine([
    { kind: 'global', mods: { SongCore: { '1.0.0': { name: 'SongCore', version: '1.0.0' } } } },
    { kind: 'game', mods: { songcore: { '1.1.0': { name: 'SongCore', version: '1.1.0' }, '0.9.0': { name: 'SongCore', version: '0.9.0' } }, Zed: { '2.0.0': { name: 'Zed', version: '2.0.0', source: 'javascript:alert(1)' } } } },
    { kind: 'requested', mods: { Zed: { '1.0.0': { name: 'Zed', version: '1.0.0' } }, Cool: { '1.0.0': { name: 'Cool', version: '1.0.0', source: 'https://github.com/a/b' } } } },
  ], ['SongCore']);
  assert.deepEqual(rows.map(r => [r.name, r.version, r.kind]), [['SongCore', '1.1.0', 'core'], ['Cool', '1.0.0', 'requested'], ['Zed', '2.0.0', 'game']]);
  assert.equal(rows[2].source, null);
  assert.equal(rows[1].source, 'https://github.com/a/b');
  assert.deepEqual(search(rows, 'cool').map(r => r.name), ['Cool']);
  assert.equal(safeLink('data:text/html,hi'), null);
});

test('HighSaber\'s own files are found like MBS finds them', () => {
  const assets = [{ name: 'Vivify-v1.2.0.qmod', browser_download_url: 'https://x/a' }, { name: 'Vivify-Lite-v1.3.0.qmod', browser_download_url: 'https://x/b' }, { name: 'Vivify-v1.1.0-bs1.37.0.qmod', browser_download_url: 'https://x/c' }];
  assert.deepEqual(fileOf(assets, 'Vivify', '1.40.8'), { version: '1.2.0', url: 'https://x/a' });
  assert.deepEqual(fileOf(assets, 'Vivify', '1.37.0'), { version: '1.1.0', url: 'https://x/c' });
  assert.deepEqual(newestOnSite([{ name: 'HighSaber-0.1.9-1.40.8.qmod' }, { name: 'HighSaber-0.1.30-1.40.8.qmod' }], 'HighSaber', '1.40.8', 'https://h'), { version: '0.1.30', url: 'https://h/api/downloads/HighSaber-0.1.30-1.40.8.qmod' });
});

test('the form says what is wrong before it sends', () => {
  const good = { name: 'Cool', id: 'Cool', version: '1.0.0', game: '1.40.8_7379', download: 'https://x.example/Cool.qmod', source: 'https://x.example', author: 'Ann', about: 'Cool.', contact: '' };
  assert.equal(problemWith(good), null);
  assert.match(problemWith({ ...good, download: 'https://x.example/Cool.zip' }), /\.qmod/);
  assert.match(problemWith({ ...good, id: 'two words' }), /ID/);
  assert.match(problemWith({ ...good, about: '' }), /what the mod does/);
});

test('a newer Replay4Vivify from the site wins over the one in Vivify\'s release', () => {
  const own = { replay4vivify: { '0.5.4': { name: 'Replay4Vivify', version: '0.5.4' }, '0.6.0': { name: 'Replay4Vivify', version: '0.6.0' } } };
  assert.equal(combine([{ mods: own, kind: 'highsaber' }])[0].version, '0.6.0');
});
