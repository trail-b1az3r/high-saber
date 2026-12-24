import { test } from 'node:test';
import assert from 'node:assert/strict';
import { DatabaseSync } from 'node:sqlite';
import { Box, mailbox } from './box.js';
import { parse } from './parse.js';

const HOME = 'https://mail.example.com';

/** A mailbox whose clock can be moved, with what it sent and forwarded. */
function world() {
  const base = new DatabaseSync(':memory:'), sent = [], forwarded = [], site = { now: 1_700_000_000_000, inbox: true };
  const box = new Box({ storage: { sql: { exec: (query, ...values) => base.prepare(query).all(...values.map(v => v instanceof ArrayBuffer ? new Uint8Array(v) : v)) } } });
  const env = { ADDRESS: 'me@example.com', HOME: 'https://example.com', FORWARD_TO: 'own@example.org', BOX: { idFromName: n => n, get: () => ({ fetch: (u, o) => box.fetch(new Request(u, o)) }) } };
  const worker = mailbox(async raw => JSON.parse(new TextDecoder().decode(raw)), async (_, subject, text) => { if (!site.inbox) throw new Error('refused'); sent.push(text); });
  Date.now = () => site.now;
  const ask = (path, { post, cookie, bearer, method = post ? 'POST' : 'GET', origin = HOME } = {}) => worker.fetch(new Request(HOME + path, { method, headers: { ...(bearer && { Authorization: 'Bearer ' + bearer }), ...(cookie && { Cookie: cookie }), ...(post && { Origin: origin }) } }), env);
  const receive = mail => worker.email({ from: 'a@b.c', raw: new Response(JSON.stringify(mail)).body, forward: async to => { if (!site.inbox) throw new Error('not verified'); forwarded.push(to); } }, env);
  const signIn = async () => { await ask('/link', { post: true }); return (await ask(/\/enter\?key=\w+/.exec(sent.at(-1))[0], { post: true })).headers.get('Set-Cookie').split(';')[0]; };
  return { site, ask, receive, sent, forwarded, signIn };
}

test('nobody sees a mail without the link from the owner\'s inbox', async () => {
  const { ask, receive, sent } = world();
  await receive({ address: 'x@y.z', name: 'Xena', subject: 'Top secret', text: 'hello' });
  for (const path of ['/', '/mail/1', '/?page=1']) assert.doesNotMatch(await (await ask(path)).text(), /Top secret|Xena/);
  assert.doesNotMatch(await (await ask('/', { cookie: '__Host-mail=' + '0'.repeat(64) })).text(), /Top secret/);
  assert.equal((await ask('/mail/1/delete', { post: true })).status, 403);
  // The link is in the mail only, never in the answer
  const answer = await (await ask('/link', { post: true })).text();
  assert.equal(sent.length, 1);
  assert.doesNotMatch(answer, /key=/);
  assert.equal((await ask('/enter?key=' + 'a'.repeat(64), { post: true })).status, 403);
});

test('a link works once, needs a click, and ends', async () => {
  const { site, ask, sent } = world();
  await ask('/link', { post: true });
  const link = /\/enter\?key=\w+/.exec(sent[0])[0];
  assert.equal((await ask(link)).headers.get('Set-Cookie'), null);
  assert.equal((await ask(link, { post: true, origin: 'https://evil.example' })).status, 403);
  assert.match((await ask(link, { post: true })).headers.get('Set-Cookie'), /^__Host-mail=\w{64}; Path=\/; Secure; HttpOnly/);
  assert.equal((await ask(link, { post: true })).status, 403);
  assert.equal((await ask('/link', { post: true })).status, 429);
  site.now += 61_000;
  await ask('/link', { post: true });
  site.now += 16 * 60_000;
  assert.equal((await ask(/\/enter\?key=\w+/.exec(sent[1])[0], { post: true })).status, 403);
});

test('mails are kept, forwarded, shown without running anything, and deleted', async () => {
  const { ask, receive, forwarded, signIn } = world();
  await receive({ address: 'x@y.z', name: '<b>Xena', subject: '<script>1</script>', html: '<p onclick="x">Hi "you"</p><script>alert(1)</script>', files: ['a.pdf'] });
  assert.deepEqual(forwarded, ['own@example.org']);
  const cookie = await signIn(), list = await (await ask('/', { cookie })).text();
  assert.match(list, /class="new"/);
  assert.doesNotMatch(list, /<script|<b>/);
  const open = await ask('/mail/1', { cookie }), text = await open.text();
  assert.match(open.headers.get('Content-Security-Policy'), /default-src 'none'/);
  assert.match(text, /sandbox="allow-popups allow-popups-to-escape-sandbox" srcdoc="/);
  assert.match(text, /Attached: a\.pdf/);
  assert.doesNotMatch(text, /<script|<p onclick/);
  assert.doesNotMatch(await (await ask('/', { cookie })).text(), /class="new"/);
  assert.equal((await ask('/mail/1/delete', { cookie, post: true })).status, 303);
  assert.equal((await ask('/mail/1', { cookie })).status, 404);
  await ask('/leave', { cookie, post: true });
  assert.match(await (await ask('/', { cookie })).text(), /This mailbox is private/);
});

test('a mail that can\'t be forwarded is still kept, and signing in ends after 30 days', async () => {
  const { site, ask, receive, signIn } = world();
  site.inbox = false;
  await receive({ subject: 'Kept anyway', text: 'x' });
  // The link can't be sent either, and doesn't count then
  assert.equal((await ask('/link', { post: true })).status, 502);
  site.inbox = true;
  const cookie = await signIn();
  assert.match(await (await ask('/', { cookie })).text(), /Kept anyway/);
  assert.match(await (await ask('/mail/1', { cookie })).text(), /couldn't be forwarded/);
  assert.deepEqual(JSON.parse(await (await ask('/mail/1/original', { cookie })).text()), { subject: 'Kept anyway', text: 'x' });
  assert.equal((await ask('/mail/1/original')).status, 403);
  site.now += 31 * 86_400_000;
  assert.doesNotMatch(await (await ask('/', { cookie })).text(), /Kept anyway/);
});

test('mails are read in every usual form', () => {
  const bytes = text => new TextEncoder().encode(text.replaceAll('\n', '\r\n'));
  const plain = parse(bytes('From: "Doe, Jo" <jo@example.com>\nSubject: =?utf-8?q?caf=C3=A9_?=\n =?utf-8?B?4pyT?=\n\nHi é'));
  assert.deepEqual(plain, { text: 'Hi é', html: '', files: [], subject: 'café ✓', name: 'Doe, Jo', address: 'jo@example.com' });
  const nested = parse(bytes(`From: a@b.c
Content-Type: multipart/mixed; boundary="out er"

ignored
--out er
Content-Type: multipart/alternative; boundary=in

--in
Content-Type: text/plain; charset=iso-8859-1
Content-Transfer-Encoding: quoted-printable

long =
line =E9
--in
Content-Type: text/html; charset=utf-8
Content-Transfer-Encoding: base64

PGI+4pyT
PC9iPg==
--in--
--out er
Content-Type: application/zip
Content-Disposition: attachment; filename*=utf-8''caf%C3%A9.zip

AAAA
--out er--
ignored too`));
  assert.deepEqual([nested.text, nested.html, nested.files, nested.address], ['long line é', '<b>✓</b>', ['café.zip'], 'a@b.c']);
  // Damaged ones don't break it
  for (const odd of ['', '\n', 'From', 'Content-Type: multipart/mixed; boundary=x\n\n--x', 'Content-Type: text/html; charset=nope\nContent-Transfer-Encoding: base64\n\n!!!']) assert.equal(typeof parse(bytes(odd)).text, 'string');
});

test('HighSaber lets its owner in, and the app gets a key of its own', async () => {
  const { ask, receive } = world(), good = 'b'.repeat(64), before = globalThis.fetch, asked = [];
  globalThis.fetch = async (address, { body }) => { asked.push(address); return JSON.parse(body).key === good ? Response.json({ owner: true }) : Response.json({ error: 'x' }, { status: 403 }); };
  try {
    await receive({ subject: 'One', text: 'x' });
    assert.equal((await ask('/enter?code=' + 'c'.repeat(64))).status, 403);
    assert.equal((await ask('/enter?code=' + good + '&x')).headers.get('Location'), '/');
    const home = await ask('/enter?code=' + good, { cookie: '__Host-next=app' });
    assert.equal(home.headers.get('Location'), '/app');
    assert.ok(asked.every(a => a === 'https://example.com/api/mailbox/check'));
    const cookie = home.headers.get('Set-Cookie').split(';')[0];
    // Neither without being signed in nor from another page
    assert.equal((await ask('/app', { post: true })).headers.get('Location'), null);
    assert.equal((await ask('/app', { post: true, cookie, origin: 'https://evil.example' })).status, 403);
    const key = /^highsabermail:\/\/connected\?key=(\w{64})$/.exec((await ask('/app', { post: true, cookie })).headers.get('Location'))[1];
    const app = (path, method = 'GET', given = key) => ask(path, { method, bearer: given });
    assert.equal((await app('/api/mails', 'GET', 'd'.repeat(64))).status, 401);
    assert.equal((await ask('/api/mails', { cookie })).status, 401);
    await receive({ subject: 'Two', text: 'y', files: ['a.pdf'] });
    const list = await (await app('/api/mails?after=1')).json();
    assert.deepEqual([list.address, list.more, list.mails.map(m => [m.id, m.subject, m.seen, m.whole])], ['me@example.com', false, [[2, 'Two', false, false]]]);
    assert.deepEqual((await (await app('/api/mails/2')).json()).files, ['a.pdf']);
    assert.equal((await app('/api/mails/2', 'DELETE')).status, 200);
    assert.equal((await app('/api/mails/2')).status, 404);
    await app('/api/leave', 'POST');
    assert.equal((await app('/api/mails')).status, 401);
  } finally { globalThis.fetch = before; }
});
