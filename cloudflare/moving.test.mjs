import { test } from 'node:test';
import assert from 'node:assert/strict';
import worker, { Moves } from './moving.js';

/** Two servers behind Cloudflare, and Cloudflare's memory. */
function world() {
  const held = new Map(), site = { status: 200, moving: { ready: true, seconds: 90 }, now: 1_000_000 };
  const storage = {
    get: async k => held.get(k), delete: async k => held.delete(k), setAlarm: async at => { site.alarm = at; },
    put: async (k, v) => { for (const [name, value] of typeof k === 'string' ? [[k, v]] : Object.entries(k)) held.set(name, value); },
  };
  const moves = new Moves({ storage }), env = { MOVES: { idFromName: n => n, get: () => ({ fetch: (u, o) => moves.fetch(new Request(u, o)) }) } };
  globalThis.fetch = async what => {
    if (site.status !== 200) return new Response('error 1033', { status: site.status });
    return String(what.url ?? what).endsWith('/api/moving') ? Response.json(site.moving) : new Response('the site');
  };
  Date.now = () => site.now;
  const get = path => worker.fetch(new Request('https://example.com' + path), env, { passThroughOnException() { } });
  return { site, get, moves, later: s => { site.now += s * 1000; } };
}

test('pages go through while a server is there', async () => {
  const { get } = world(), answer = await get('/');
  assert.deepEqual([answer.status, await answer.text()], [200, 'the site']);
});

test('says when the other server will be there, and stops when it is', async () => {
  const { site, get, moves, later } = world();
  await get('/moving');
  later(3600); site.status = 530;
  const page = await get('/');
  assert.equal(page.status, 503);
  assert.match(await page.text(), /Changing server[^]*Date\.now\(\) \+ 90 \* 1000/);
  later(60);
  assert.deepEqual(await (await get('/moving')).json(), { moving: true, seconds: 30 });
  later(60);
  assert.deepEqual(await (await get('/moving')).json(), { moving: true, seconds: 0 });
  site.status = 200;
  assert.deepEqual(await (await get('/moving')).json(), { moving: false, seconds: 0 });
  // Also when nobody looked at its end, the next time starts anew
  await moves.alarm();
  later(3600); site.status = 530;
  assert.deepEqual(await (await get('/moving')).json(), { moving: true, seconds: 90 });
});

test('without another server, or when it never comes, Cloudflare\'s own error stays', async () => {
  const { site, get, later } = world();
  site.moving = { ready: false, seconds: 90 };
  await get('/moving'); site.status = 530;
  assert.deepEqual([(await get('/')).status, (await (await get('/moving')).json()).moving], [530, false]);
  const other = world();
  await other.get('/moving'); other.site.status = 530;
  assert.equal((await other.get('/')).status, 503);
  other.later(211);
  assert.equal((await other.get('/')).status, 530);
  later(1);
});

test('an ordinary HighSaber without a second server never says it', async () => {
  const { site, get } = world();
  globalThis.fetch = async () => new Response('', { status: site.status === 530 ? 530 : 404 });
  await get('/moving'); site.status = 530;
  assert.equal((await get('/')).status, 530);
});
