// A mailbox for one address, on a page that only its owner can open. Mail is kept here and also forwarded to the owner's own inbox.
// The way in is the owner's account at HighSaber, or a link that is sent to their inbox and nowhere else, so there is no password here. See docs/HOSTING.md

const MINUTE = 60_000, DAY = 86_400_000;
const LINK_LASTS = 15 * MINUTE, SIGNED_IN = 30 * DAY, APP_SIGNED_IN = 365 * DAY, LINKS_A_DAY = 30;
/** How much of a mail is kept, and how many. All of it, with what is attached, is in the owner's own inbox. */
const LONGEST = 400_000, KEPT = 2000, PAGE = 50;
/** Whole mails are kept only if they couldn't be forwarded, in parts that fit into the database. */
const PART = 1_000_000, ORIGINALS = 100;
const COOKIE = '__Host-mail';

const escape = text => String(text ?? '').replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);
const secret = () => [...crypto.getRandomValues(new Uint8Array(32))].map(b => b.toString(16).padStart(2, '0')).join('');
const hashOf = async text => [...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text)))].map(b => b.toString(16).padStart(2, '0')).join('');
const cookieOf = request => new RegExp(`(?:^|; )${COOKIE}=([0-9a-f]{64})(?:;|$)`).exec(request.headers.get('Cookie') ?? '')?.[1];

/** Whether the whole mail is here, as it couldn't be forwarded. */
const WHOLE = 'EXISTS (SELECT 1 FROM originals WHERE mail = mails.id) AS whole';

/** Keeps the mails, the links that were sent and who is signed in. */
export class Box {
  constructor(state) {
    this.sql = state.storage.sql;
    this.sql.exec('CREATE TABLE IF NOT EXISTS mails (id INTEGER PRIMARY KEY AUTOINCREMENT, at INTEGER NOT NULL, sender TEXT NOT NULL, name TEXT NOT NULL, subject TEXT NOT NULL, text TEXT NOT NULL, html TEXT NOT NULL, files TEXT NOT NULL, seen INTEGER NOT NULL DEFAULT 0)');
    this.sql.exec('CREATE TABLE IF NOT EXISTS links (hash TEXT PRIMARY KEY, at INTEGER NOT NULL, used INTEGER NOT NULL DEFAULT 0)');
    this.sql.exec('CREATE TABLE IF NOT EXISTS sessions (hash TEXT PRIMARY KEY, until INTEGER NOT NULL)');
    this.sql.exec('CREATE TABLE IF NOT EXISTS originals (mail INTEGER NOT NULL, part INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY (mail, part))');
  }

  rows(query, ...values) { return [...this.sql.exec(query, ...values)]; }

  async fetch(request) {
    const id = +new URL(request.url).searchParams.get('original');
    if (id && request.method === 'PUT') { this.keepOriginal(id, await request.arrayBuffer()); return Response.json(null); }
    if (id) return new Response(new Blob(this.rows('SELECT data FROM originals WHERE mail = ? ORDER BY part', id).map(r => r.data)));
    const { does, ...what } = await request.json();
    return Response.json(await this[{ keep: 'keep', link: 'link', enter: 'enter', isIn: 'isIn', leave: 'leave', unsend: 'unsend', list: 'list', open: 'open', remove: 'remove' }[does]](what) ?? null);
  }

  keep({ sender, name, subject, text, html, files }) {
    const cut = v => String(v ?? '').slice(0, LONGEST), short = v => String(v ?? '').slice(0, 1000);
    const [{ id }] = this.rows('INSERT INTO mails (at, sender, name, subject, text, html, files) VALUES (?, ?, ?, ?, ?, ?, ?) RETURNING id', Date.now(), short(sender), short(name), short(subject), cut(text), cut(html), JSON.stringify((files ?? []).slice(0, 50).map(short)));
    this.sql.exec('DELETE FROM mails WHERE id <= ?', id - KEPT);
    this.sql.exec('DELETE FROM originals WHERE mail <= ?', id - KEPT);
    return id;
  }

  keepOriginal(id, data) {
    for (let part = 0; part * PART < data.byteLength; part++) this.sql.exec('INSERT OR REPLACE INTO originals (mail, part, data) VALUES (?, ?, ?)', id, part, data.slice(part * PART, (part + 1) * PART));
    this.sql.exec('DELETE FROM originals WHERE mail NOT IN (SELECT DISTINCT mail FROM originals ORDER BY mail DESC LIMIT ?)', ORIGINALS);
  }

  /** One a minute and not too many a day, or anybody could fill the owner's inbox. */
  link({ hash }) {
    const now = Date.now();
    this.sql.exec('DELETE FROM links WHERE at < ?', now - DAY);
    const [{ many, last }] = this.rows('SELECT COUNT(*) AS many, COALESCE(MAX(at), 0) AS last FROM links');
    if (now - last < MINUTE || many >= LINKS_A_DAY) return false;
    this.sql.exec('INSERT INTO links (hash, at) VALUES (?, ?)', hash, now);
    return true;
  }

  /** A link that couldn't be sent doesn't count. */
  unsend({ hash }) { this.sql.exec('DELETE FROM links WHERE hash = ?', hash); }

  /** Known: HighSaber said that this is the owner, or they are signed in already and add the app. */
  enter({ hash, session, known, app }) {
    const now = Date.now();
    if (!known && !this.rows('UPDATE links SET used = 1 WHERE hash = ? AND used = 0 AND at > ? RETURNING hash', hash, now - LINK_LASTS).length) return false;
    this.sql.exec('DELETE FROM sessions WHERE until < ?', now);
    this.sql.exec('INSERT INTO sessions (hash, until) VALUES (?, ?)', session, now + (app ? APP_SIGNED_IN : SIGNED_IN));
    return true;
  }

  isIn({ hash }) { return this.rows('SELECT 1 FROM sessions WHERE hash = ? AND until > ?', hash, Date.now()).length > 0; }
  leave({ hash }) { this.sql.exec('DELETE FROM sessions WHERE hash = ?', hash); }
  list({ page = 1, before = Number.MAX_SAFE_INTEGER, after = 0 }) {
    return this.rows(`SELECT id, at, sender, name, subject, seen, substr(text, 1, 160) AS start, ${WHOLE} FROM mails WHERE id < ? AND id > ? ORDER BY id DESC LIMIT ? OFFSET ?`, before, after, PAGE + 1, (page - 1) * PAGE);
  }
  open({ id }) { this.sql.exec('UPDATE mails SET seen = 1 WHERE id = ?', id); return this.rows(`SELECT *, ${WHOLE} FROM mails WHERE id = ?`, id)[0]; }
  remove({ id }) { this.sql.exec('DELETE FROM mails WHERE id = ?', id); this.sql.exec('DELETE FROM originals WHERE mail = ?', id); }
}

const STYLE = `
:root { color-scheme: dark; --ink: #f3f0f5; --dim: #aaa3b2; --magenta: #ff3df2; --panel: #1a171d; --raised: #28242d; --line: #37323e; }
* { box-sizing: border-box; }
body { margin: 0; background: #121014; color: var(--ink); font: 16px/1.5 system-ui, sans-serif; }
main { max-width: 860px; margin: 0 auto; padding: 24px 16px 64px; }
h1 { font-size: 26px; margin: 0; overflow-wrap: anywhere; }
a { color: inherit; }
.bar { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; justify-content: space-between; margin-bottom: 20px; }
.panel { background: var(--panel); border-radius: 14px; padding: 20px; }
.dim { color: var(--dim); }
ul { list-style: none; margin: 0; padding: 0; }
li a { display: grid; grid-template-columns: minmax(0, 200px) minmax(0, 1fr) auto; gap: 4px 16px; padding: 14px 20px; text-decoration: none; }
li + li { border-top: 1px solid var(--line); }
li a:hover { background: var(--raised); }
li span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.new { font-weight: 700; }
.new > span:first-child::before { content: ''; display: inline-block; width: 8px; height: 8px; margin-right: 8px; border-radius: 50%; background: var(--magenta); }
button, .button { font: inherit; font-weight: 600; color: var(--ink); background: var(--raised); border: 0; border-radius: 10px; padding: 10px 16px; cursor: pointer; text-decoration: none; }
button.primary, .button.primary { background: var(--magenta); color: #121014; }
:focus-visible { outline: 2px solid var(--magenta); outline-offset: 2px; }
form { display: inline; }
.choices { display: flex; flex-wrap: wrap; gap: 12px; margin-top: 16px; }
iframe { width: 100%; height: 70vh; border: 0; border-radius: 10px; background: #fff; }
pre { font: inherit; white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; }
@media (max-width: 600px) { li a { grid-template-columns: minmax(0, 1fr) auto; } li a span:nth-child(2) { grid-column: 1 / -1; grid-row: 2; } }`;

/** Nothing of a mail may run or load anything: no scripts, no pictures from elsewhere that tell the sender it was opened. */
// (The referrer goes to this page only. Without any, browsers would send its own forms from "null")
const HEADERS = {
  'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store', 'Referrer-Policy': 'same-origin', 'X-Content-Type-Options': 'nosniff', 'X-Robots-Tag': 'noindex',
  'Content-Security-Policy': "default-src 'none'; style-src 'unsafe-inline'; img-src data:; form-action 'self'; frame-ancestors 'none'; base-uri 'none'",
};
const APP = 'highsabermail';
const page = (title, content, status = 200, more = {}) => new Response(`<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>${escape(title)}</title><style>${STYLE}</style><main>${content}</main></html>`, { status, headers: { ...HEADERS, ...more } });
const message = (title, text, status = 200, more = '') => page(title, `<section class="panel"><h1>${escape(title)}</h1><p>${escape(text)}</p>${more}</section>`, status);
const goTo = (where, cookie) => new Response(null, { status: 303, headers: { Location: where, 'Cache-Control': 'no-store', ...(cookie && { 'Set-Cookie': cookie }) } });
const when = at => new Date(at).toLocaleString('en', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'America/Los_Angeles' });
const button = (action, label, kind = '') => `<form method="post" action="${action}"><button class="${kind}">${label}</button></form>`;

/** `parse` reads a raw mail. `env` has BOX, ADDRESS, FORWARD_TO and send(from, to, subject, text). */
export function mailbox(parse, send) {
  const box = async (env, does, what = {}) => (await env.BOX.get(env.BOX.idFromName('box')).fetch('https://box/', { method: 'POST', body: JSON.stringify({ does, ...what }) })).json();
  const stub = env => env.BOX.get(env.BOX.idFromName('box'));
  /** Asks HighSaber whether it gave this code to its owner. */
  const isOwner = async (env, key) => {
    if (!/^[0-9a-f]{64}$/.test(key ?? '')) return false;
    const answer = await fetch(`${env.HOME}/api/mailbox/check`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ key }), redirect: 'manual' }).catch(() => null);
    return answer?.status === 200 && (await answer.json().catch(() => null))?.owner === true;
  };
  /** What the app asks, with the key it got when it was connected. */
  const answerApp = async (env, request, url) => {
    const json = (body, status = 200) => Response.json(body, { status, headers: { 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' } });
    const key = /^Bearer ([0-9a-f]{64})$/.exec(request.headers.get('Authorization') ?? '')?.[1], hash = key && await hashOf(key);
    if (!hash || !await box(env, 'isIn', { hash })) return json({ error: 'Connect the app first.' }, 401);
    const id = /^\/api\/mails\/(\d{1,15})$/.exec(url.pathname)?.[1], number = name => { const v = url.searchParams.get(name); return /^\d{1,15}$/.test(v ?? '') ? { [name]: +v } : {}; };
    if (request.method === 'GET' && url.pathname === '/api/mails') { const mails = await box(env, 'list', { ...number('before'), ...number('after') }); return json({ address: env.ADDRESS, mails: mails.slice(0, PAGE).map(m => ({ ...m, seen: !!m.seen, whole: !!m.whole })), more: mails.length > PAGE }); }
    if (id && request.method === 'GET') { const mail = await box(env, 'open', { id: +id }); return mail ? json({ ...mail, seen: true, whole: !!mail.whole, files: JSON.parse(mail.files) }) : json({ error: 'This mail is gone.' }, 404); }
    if (id && request.method === 'DELETE') { await box(env, 'remove', { id: +id }); return json({}); }
    if (request.method === 'POST' && url.pathname === '/api/leave') { await box(env, 'leave', { hash }); return json({}); }
    return json({ error: 'There is nothing here.' }, 404);
  };
  return {
    async email(mail, env) {
      const raw = await new Response(mail.raw).arrayBuffer();
      const keep = async () => { const read = await parse(raw); return await box(env, 'keep', { ...read, sender: read.address || mail.from }); };
      // One of the two is enough. When neither works, the sender's server hears of it and tries again
      const [kept, sent] = await Promise.allSettled([keep(), mail.forward(env.FORWARD_TO)]);
      if (kept.status === 'fulfilled' && sent.status === 'rejected') await stub(env).fetch(`https://box/?original=${kept.value}`, { method: 'PUT', body: raw });
      if (kept.status === 'rejected') console.error('A mail could not be kept:', kept.reason);
      if (sent.status === 'rejected') console.error('A mail could not be forwarded:', sent.reason);
      if (kept.status === 'rejected' && sent.status === 'rejected') throw new Error('The mail could not be delivered.');
    },

    async fetch(request, env) {
      const url = new URL(request.url), post = request.method === 'POST';
      if (url.protocol === 'http:') return post ? message('Not possible', 'Open this page with https.', 403) : new Response(null, { status: 301, headers: { Location: 'https:' + url.href.slice(5) } });
      if (url.pathname.startsWith('/api/')) return answerApp(env, request, url);
      if (!post && request.method !== 'GET' && request.method !== 'HEAD') return message('Not possible', 'This page only opens and deletes mails.', 405);
      if (post && request.headers.get('Origin') !== url.origin) return message('Not possible', 'This came from another page.', 403);
      if (url.pathname === '/enter') {
        const code = url.searchParams.get('code');
        if (code && !post) {
          if (!await isOwner(env, code)) return message('That didn\'t work', 'HighSaber didn\'t confirm this sign-in. A code works once, for a minute.', 403, '<p><a class="button" href="/">Try again</a></p>');
          const session = secret();
          await box(env, 'enter', { known: true, session: await hashOf(session) });
          return goTo(/(?:^|; )__Host-next=app(?:;|$)/.test(request.headers.get('Cookie') ?? '') ? '/app' : '/', `${COOKIE}=${session}; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age=${SIGNED_IN / 1000}`);
        }
        const key = url.searchParams.get('key') ?? '';
        // A click is needed, as some inboxes open every link by themselves
        if (!post) return page('Sign in', `<section class="panel"><h1>Sign in</h1><p>Open the mailbox of ${escape(env.ADDRESS)} in this browser.</p>${button('/enter?key=' + encodeURIComponent(key), 'Open mailbox', 'primary')}</section>`);
        const session = secret();
        if (!/^[0-9a-f]{64}$/.test(key) || !await box(env, 'enter', { hash: await hashOf(key), session: await hashOf(session) })) return message('This link doesn\'t work any more', 'A link works once, for 15 minutes.', 403, '<p><a class="button" href="/">Get a new one</a></p>');
        return goTo('/', `${COOKIE}=${session}; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age=${SIGNED_IN / 1000}`);
      }
      const mine = cookieOf(request), hash = mine && await hashOf(mine);
      if (!hash || !await box(env, 'isIn', { hash })) {
        if (post && url.pathname === '/link') {
          const key = secret(), sent = await hashOf(key);
          if (!await box(env, 'link', { hash: sent })) return message('Wait a moment', 'A link was sent a short while ago. Look in the inbox, or try again in a minute.', 429);
          try { await send(env, `Sign in to ${env.ADDRESS}`, `Open this link to sign in to the mailbox of ${env.ADDRESS}:\n\n${url.origin}/enter?key=${key}\n\nIt works once, for 15 minutes. If you didn't ask for it, you can ignore this mail: nobody gets in without the link.`); }
          catch (e) {
            console.error('A sign-in link could not be sent:', e);
            await box(env, 'unsend', { hash: sent });
            return message('The mail didn\'t get through', 'The owner\'s inbox turned the sign-in link down. Sign in with HighSaber instead.', 502, '<p><a class="button" href="/">Back</a></p>');
          }
          return message('Look in your inbox', 'A sign-in link is on its way to the owner. It works once, for 15 minutes.');
        }
        return page('Mailbox', `<section class="panel"><h1>This mailbox is private</h1><p>Only its owner can open it.</p><div class="choices"><a class="button primary" href="${escape(env.HOME)}/api/mailbox">Sign in with HighSaber</a> ${button('/link', 'Mail me a link')}</div></section>`, url.pathname === '/' || url.pathname === '/app' ? 200 : 403, { 'Set-Cookie': `__Host-next=${url.pathname === '/app' ? 'app' : ''}; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age=${url.pathname === '/app' ? 600 : 0}` });
      }
      if (post && url.pathname === '/leave') { await box(env, 'leave', { hash }); return goTo('/', `${COOKIE}=; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age=0`); }
      if (url.pathname === '/app') {
        if (!post) return page('Connect the app', `<section class="panel"><h1>Connect the app</h1><p>The HighSaber Mail app on this iPhone can then read and delete the mails of ${escape(env.ADDRESS)} for a year.</p>${button('/app', 'Connect', 'primary')}</section>`, 200, { 'Content-Security-Policy': HEADERS['Content-Security-Policy'].replace("form-action 'self'", `form-action 'self' ${APP}:`) });
        const key = secret();
        await box(env, 'enter', { known: true, app: true, session: await hashOf(key) });
        return goTo(`${APP}://connected?key=${key}`);
      }
      const [, id, whole] = /^\/mail\/(\d{1,15})\/(original)$/.exec(url.pathname) ?? [];
      if (whole && !post) return new Response((await stub(env).fetch(`https://box/?original=${id}`)).body, { headers: { 'Content-Type': 'application/octet-stream', 'Content-Disposition': `attachment; filename="mail-${id}.eml"`, 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' } });
      return showMails(env, url, post, hash);
    },
  };
  async function showMails(env, url, post, hash) {
    const [, id, remove] = /^\/mail\/(\d{1,15})(\/delete)?$/.exec(url.pathname) ?? [];
    if (id && post && remove) { await box(env, 'remove', { id: +id }); return goTo('/'); }
    if (id && !post && !remove) {
      const mail = await box(env, 'open', { id: +id });
      if (!mail) return message('This mail is gone', 'It was deleted, or it never was there.', 404, '<p><a class="button" href="/">Back to all mails</a></p>');
      const files = JSON.parse(mail.files), inside = `<base target="_blank"><meta charset="utf-8">${mail.html}`;
      return page(mail.subject || 'No subject', `<div class="bar"><a class="button" href="/">All mails</a>${button(`/mail/${mail.id}/delete`, 'Delete')}</div><section class="panel"><h1>${escape(mail.subject || 'No subject')}</h1>
        <p>${escape(mail.name)} <span class="dim">${escape(mail.sender)}, ${escape(when(mail.at))}</span></p>${files.length ? `<p class="dim">Attached: ${escape(files.join(', '))}.${mail.whole ? '' : ' The files are in your other inbox.'}</p>` : ''}${mail.whole ? `<p>This mail couldn't be forwarded to your other inbox. <a href="/mail/${mail.id}/original">Download all of it</a></p>` : ''}
        ${mail.html ? `<iframe title="The mail" sandbox="allow-popups allow-popups-to-escape-sandbox" srcdoc="${escape(inside)}"></iframe>` : `<pre>${escape(mail.text)}</pre>`}</section>`);
    }
    if (url.pathname !== '/' || post) return message('There is nothing here', 'This address doesn\'t exist.', 404, '<p><a class="button" href="/">All mails</a></p>');
    const at = Math.min(1000, Math.max(1, Math.floor(+url.searchParams.get('page')) || 1)), mails = await box(env, 'list', { page: at });
    return page(env.ADDRESS, `<div class="bar"><h1>${escape(env.ADDRESS)}</h1>${button('/leave', 'Sign out')}</div>
      ${mails.length ? `<ul class="panel" style="padding:0;overflow:hidden">${mails.slice(0, PAGE).map(m => `<li><a href="/mail/${m.id}" class="${m.seen ? '' : 'new'}"><span>${escape(m.name || m.sender)}</span><span>${escape(m.subject || 'No subject')} <span class="dim">${escape(m.start)}</span></span><span class="dim">${escape(when(m.at))}</span></a></li>`).join('')}</ul>` : '<section class="panel"><p>No mails yet. New ones show up here.</p></section>'}
      <p class="bar">${at > 1 ? `<a class="button" href="/?page=${at - 1}">Newer</a>` : '<span></span>'}${mails.length > PAGE ? `<a class="button" href="/?page=${at + 1}">Older</a>` : ''}</p>`);
  }
}
