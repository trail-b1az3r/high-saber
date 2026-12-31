// The pages of the mailbox, which only its owner can open, what the iPhone app and the helper ask for, and the public dataset.
// The way in is the owner's account at HighSaber, or a link that is sent to their inbox and nowhere else, so there is no password here. See docs/HOSTING.md
import { FOLDERS, MOST_BYTES, PAGE, SIGNED_IN } from './box.js';
import { escape, playersOf, PLAYER_HOSTS } from './letter.js';
import { linksOf, textOf } from './judge.js';
import { COLORS, styleOf } from './style.js';

const COOKIE = '__Host-mail', APP = 'highsabermail';
const secret = () => [...crypto.getRandomValues(new Uint8Array(32))].map(b => b.toString(16).padStart(2, '0')).join('');
const hashOf = async text => [...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text)))].map(b => b.toString(16).padStart(2, '0')).join('');
const cookieOf = request => new RegExp(`(?:^|; )${COOKIE}=([0-9a-f]{64})(?:;|$)`).exec(request.headers.get('Cookie') ?? '')?.[1];

/** Nothing of a mail may run or load anything: no scripts, and pictures from elsewhere, which tell the sender that it was opened, only when asked for. */
// (The referrer goes to this page only. Without any, browsers would send its own forms from "null")
const policy = (pictures = '', frames = '', forms = '') => `default-src 'none'; style-src 'unsafe-inline'; img-src data: ${pictures}; ${frames && `frame-src ${frames}; `}form-action 'self'${forms}; frame-ancestors 'none'; base-uri 'none'`;
const HEADERS = { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store', 'Referrer-Policy': 'same-origin', 'X-Content-Type-Options': 'nosniff', 'X-Robots-Tag': 'noindex', 'Content-Security-Policy': policy("'self'") };
const PRIVATE = { 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff', 'X-Robots-Tag': 'noindex' };
const page = (title, content, status = 200, more = {}, color = '', wide = false) => new Response(`<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>${escape(title)}</title><style>${styleOf(color)}</style><main${wide ? ' class="wide"' : ''}>${content}</main></html>`, { status, headers: { ...HEADERS, ...more } });
const message = (title, text, status = 200, more = '') => page(title, `<section class="panel"><h1>${escape(title)}</h1><p>${escape(text)}</p>${more}</section>`, status);
const goTo = (where, cookie) => new Response(null, { status: 303, headers: { Location: where, 'Cache-Control': 'no-store', ...(cookie && { 'Set-Cookie': cookie }) } });
const when = at => new Date(at).toLocaleString('en', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'America/Los_Angeles' });
const button = (action, label, kind = '') => `<form method="post" action="${action}"><button class="${kind}">${label}</button></form>`;
const sizeOf = bytes => bytes < 1e6 ? `${Math.max(1, Math.round(bytes / 1000))} KB` : `${(bytes / 1e6).toFixed(1)} MB`;
const ago = at => { const s = Math.round((Date.now() - at) / 1000); return s < 120 ? `${s} seconds ago` : s < 7200 ? `${Math.round(s / 60)} minutes ago` : s < 172_800 ? `${Math.round(s / 3600)} hours ago` : `${Math.round(s / 86_400)} days ago`; };
const NAMES = { inbox: 'Inbox', sent: 'Sent', draft: 'Drafts', spam: 'Spam', scam: 'Scams' };
const person = p => p.name ? `${/[",<>@]/.test(p.name) ? JSON.stringify(p.name) : p.name} <${p.address}>` : p.address;
const line = list => (list ?? []).map(person).join(', ');
const back = '<p><a class="button" href="/">Back to all mails</a></p>';
const wrongs = list => list.length ? `<div class="note scam" role="alert">${list.map(w => `<p>${escape(w)}</p>`).join('')}</div>` : '';

/** What stands in a new mail that answers this one, or passes it on. `kind`: reply, all or forward. */
function answerTo(env, mail, kind) {
  const said = (mail.text.trim() || textOf(mail.html)).slice(0, 50_000), start = kind === 'forward' ? 'Fwd: ' : 'Re: ', me = env.ADDRESS.toLowerCase(), others = list => (list ?? []).filter(p => p.address.toLowerCase() !== me);
  const subject = (kind === 'forward' ? /^(fwd?|wg):/i : /^(re|aw):/i).test(mail.subject) ? mail.subject : start + mail.subject;
  if (kind === 'forward') return { to: '', cc: '', subject, text: `\n\n---------- Forwarded mail ----------\nFrom: ${person({ name: mail.name, address: mail.sender })}\nDate: ${when(mail.at)}\nSubject: ${mail.subject}\n${mail.people.to?.length ? `To: ${line(mail.people.to)}\n` : ''}\n${said}` };
  const from = { name: mail.name, address: mail.people.replyTo || mail.sender }, all = kind === 'all';
  return { to: line([from, ...(all ? others(mail.people.to) : [])]), cc: all ? line(others(mail.people.cc)) : '', subject, text: `\n\nOn ${when(mail.at)}, ${mail.name || mail.sender} wrote:\n${said.split('\n').map(l => '> ' + l).join('\n')}` };
}

/** `send` mails the owner a sign-in link, `usual` is the picture until they choose another. `env` has BOX, ADDRESS, FORWARD_TO and HOME. */
export function mailbox(send, usual = new Uint8Array()) {
  const stub = env => env.BOX.get(env.BOX.idFromName('box'));
  const box = async (env, does, what = {}) => (await stub(env).fetch('https://box/', { method: 'POST', body: JSON.stringify({ does, ...what }) })).json();
  /** A form goes to the box as it came, as files can be large. */
  const pass = async (env, path, request) => (await stub(env).fetch('https://box/' + path, { method: 'POST', headers: { 'Content-Type': request.headers.get('Content-Type') ?? '' }, body: request.body, duplex: 'half' })).json();
  const ownFile = async (env, token, name) => {
    if (token === 'usual') return new Response(usual, { headers: { ...PRIVATE, 'Content-Type': 'image/gif' } });
    const file = await stub(env).fetch('https://box/file?token=' + token);
    if (!file.ok) return new Response('This file is gone.', { status: 404, headers: PRIVATE });
    const type = file.headers.get('Content-Type');
    return new Response(file.body, { headers: { ...PRIVATE, 'Content-Type': type, 'Content-Security-Policy': "default-src 'none'; sandbox", ...((name || !type.startsWith('image/')) && { 'Content-Disposition': `attachment; filename*=UTF-8''${file.headers.get('X-Name').replace(/['()*]/g, c => '%' + c.charCodeAt(0).toString(16))}` }) } });
  };
  /** Asks HighSaber whether it gave this code to its owner. */
  const isOwner = async (env, key) => {
    if (!/^[0-9a-f]{64}$/.test(key ?? '')) return false;
    const answer = await fetch(`${env.HOME}/api/mailbox/check`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ key }), redirect: 'manual' }).catch(() => null);
    return answer?.status === 200 && (await answer.json().catch(() => null))?.owner === true;
  };
  const json = (body, status = 200) => Response.json(body, { status, headers: { 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' } });
  const bearer = async request => { const key = /^Bearer ([0-9a-f]{64})$/.exec(request.headers.get('Authorization') ?? '')?.[1]; return key && await hashOf(key); };
  /** What the app asks, with the key it got when it was connected. */
  const answerApp = async (env, request, url) => {
    const hash = await bearer(request);
    if (!hash || !await box(env, 'isIn', { hash })) return json({ error: 'Connect the app first.' }, 401);
    const id = /^\/api\/mails\/(\d{1,15})$/.exec(url.pathname)?.[1], number = name => { const v = url.searchParams.get(name); return /^\d{1,15}$/.test(v ?? '') ? { [name]: +v } : {}; };
    if (request.method === 'GET' && url.pathname === '/api/mails') { const folder = url.searchParams.get('folder'), mails = await box(env, 'list', { ...number('before'), ...number('after'), ...(FOLDERS.includes(folder) && { folder }) }); return json({ address: env.ADDRESS, mails: mails.slice(0, PAGE).map(({ id, at, sender, name, subject, seen, start, whole, folder }) => ({ id, at, sender, name, subject, seen, start, whole, folder })), more: mails.length > PAGE }); }
    if (id && request.method === 'GET') { const look = url.searchParams.has('look'), mail = await box(env, 'open', { id: +id, look }); return mail ? json({ ...mail, seen: mail.seen || !look }) : json({ error: 'This mail is gone.' }, 404); }
    if (id && request.method === 'DELETE') { await box(env, 'remove', { id: +id }); return json({}); }
    // What the app writes, sorts and judges with the model of the iPhone
    const [, of, does] = /^\/api\/mails\/(\d{1,15})\/(answer|move|judge)$/.exec(url.pathname) ?? [], token = /^\/api\/files\/([0-9a-f]{64}|usual)$/.exec(url.pathname)?.[1];
    if (request.method === 'GET' && token) return ownFile(env, token);
    if (request.method === 'GET' && does === 'answer') { const mail = await box(env, 'open', { id: +of, look: true }), kind = url.searchParams.get('kind'); return mail ? json(answerTo(env, mail, ['all', 'forward'].includes(kind) ? kind : 'reply')) : json({ error: 'This mail is gone.' }, 404); }
    if (request.method === 'POST' && does) {
      const { to, why, scam, spam } = await request.json().catch(() => ({}));
      if (does === 'move') return await box(env, 'move', { id: +of, to }) ? json({}) : json({ error: 'This mail can\'t be moved there.' }, 400);
      if (does === 'judge') { await box(env, 'done', { kind: 'judge', id: +of, scam, spam, why, by: 'iPhone' }); const mail = await box(env, 'open', { id: +of, look: true }); return mail ? json({ folder: mail.folder, fine: mail.fine }) : json({ error: 'This mail is gone.' }, 404); }
    }
    if (request.method === 'POST' && url.pathname === '/api/write') { const { id, sent, wrong } = await pass(env, 'write', request); return wrong.length ? json({ error: wrong.join(' '), id }, 400) : json({ id, sent: !!sent }); }
    if (request.method === 'POST' && url.pathname === '/api/leave') { await box(env, 'leave', { hash }); return json({}); }
    return json({ error: 'There is nothing here.' }, 404);
  };
  /** What the helper on the owner's server asks: the next thing to do, the files for it, and what came of it. */
  const answerHelper = async (env, request, url) => {
    const hash = await bearer(request);
    if (!hash || !await box(env, 'isIn', { hash, helper: true })) return json({ error: 'The owner has to allow this helper first.' }, 401);
    if (request.method === 'GET' && url.pathname === '/helper/work') return json(await box(env, 'work', { hash, kind: url.searchParams.get('kind'), can: url.searchParams.get('can') }));
    const token = /^\/helper\/file\/([0-9a-f]{64}|usual)$/.exec(url.pathname)?.[1];
    if (request.method === 'GET' && token) return ownFile(env, token, true);
    if (request.method === 'POST' && url.pathname === '/helper/done') { const { kind, id, ok, error, scam, spam, why, found } = await request.json().catch(() => ({})); await box(env, 'done', { kind, id: +id, ok: ok === true, error, scam, spam, why, found }); return json({}); }
    // For the owner's mail server
    if (request.method === 'GET' && url.pathname === '/helper/mails') return json(await box(env, 'mails', { since: +(url.searchParams.get('since') ?? -1) }));
    const id = +(/^\/helper\/mail\/(\d{1,15})$/.exec(url.pathname)?.[1] ?? 0);
    if (request.method === 'GET' && id) { const mail = await box(env, 'copy', { id }); return mail ? json(mail) : json({ error: 'This mail is gone.' }, 404); }
    if (request.method === 'POST' && id) { const { to, seen, gone } = await request.json().catch(() => ({})); await box(env, 'sync', { id, to, seen, gone: gone === true }); return json({}); }
    return json({ error: 'There is nothing here.' }, 404);
  };
  /** One mail a line. The public one has only what the owner let out. */
  const dataset = (env, all) => {
    let after = 0;
    return new Response(new ReadableStream({ async pull(stream) {
      const lines = await box(env, 'lines', { all, after });
      if (!lines.length) return stream.close();
      after = lines.at(-1).id;
      stream.enqueue(new TextEncoder().encode(lines.map(l => JSON.stringify(l) + '\n').join('')));
    } }), { headers: { 'Content-Type': 'application/x-ndjson; charset=utf-8', 'X-Content-Type-Options': 'nosniff', 'Content-Disposition': `attachment; filename="${all ? 'spam-and-scams-private' : 'spam-and-scams'}.jsonl"`, ...(all ? PRIVATE : { 'Cache-Control': 'public, max-age=300', 'Access-Control-Allow-Origin': '*' }) } });
  };

  return {
    async email(mail, env) {
      const raw = await new Response(mail.raw).arrayBuffer();
      const keep = async () => { const answer = await stub(env).fetch('https://box/receive?from=' + encodeURIComponent(mail.from), { method: 'POST', body: raw }); if (!answer.ok) throw new Error('The box answered ' + answer.status); return (await answer.json()).id; };
      // One of the two is enough. When neither works, the sender's server hears of it and tries again
      const [kept, sent] = await Promise.allSettled([keep(), mail.forward(env.FORWARD_TO)]);
      if (kept.status === 'fulfilled' && sent.status === 'rejected') await stub(env).fetch(`https://box/original?id=${kept.value}`, { method: 'PUT', body: raw });
      if (kept.status === 'rejected') console.error('A mail could not be kept:', kept.reason);
      if (sent.status === 'rejected') console.error('A mail could not be forwarded:', sent.reason);
      if (kept.status === 'rejected' && sent.status === 'rejected') throw new Error('The mail could not be delivered.');
    },

    async fetch(request, env) {
      const url = new URL(request.url), post = request.method === 'POST', path = url.pathname;
      if (url.protocol === 'http:') return post ? message('Not possible', 'Open this page with https.', 403) : new Response(null, { status: 301, headers: { Location: 'https:' + url.href.slice(5) } });
      if (path.startsWith('/api/')) return answerApp(env, request, url);
      if (path.startsWith('/helper/')) return answerHelper(env, request, url);
      if (!post && request.method !== 'GET' && request.method !== 'HEAD') return message('Not possible', 'This page doesn\'t do that.', 405);
      if (post && request.headers.get('Origin') !== url.origin) return message('Not possible', 'This came from another page.', 403);
      if (!post && path === '/dataset.jsonl') return dataset(env, false);
      if (!post && path === '/dataset') return publicPage(env);
      // A picture's address can't be guessed. It has to do without the cookie, as mails are shown in a frame that has none
      const picture = /^\/picture\/([0-9a-f]{64})$/.exec(path)?.[1];
      if (picture && !post) return ownFile(env, picture);
      if (path === '/enter') return enter(env, request, url, post);
      const mine = cookieOf(request), hash = mine && await hashOf(mine);
      if (!hash || !await box(env, 'isIn', { hash })) return outside(env, url, post);
      if (post && path === '/leave') { await box(env, 'leave', { hash }); return goTo('/', `${COOKIE}=; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age=0`); }
      if (path === '/app') {
        if (!post) return page('Connect the app', `<section class="panel"><h1>Connect the app</h1><p>The HighSaber Mail app on this iPhone can then read, sort, write and delete the mails of ${escape(env.ADDRESS)} for a year.</p>${button('/app', 'Connect', 'primary')}</section>`, 200, { 'Content-Security-Policy': policy('', '', ` ${APP}:`) });
        const key = secret();
        await box(env, 'enter', { known: true, app: true, session: await hashOf(key) });
        return goTo(`${APP}://connected?key=${key}`);
      }
      return inside(env, request, url, post);
    },
  };

  async function enter(env, request, url, post) {
    const code = url.searchParams.get('code'), signIn = session => `${COOKIE}=${session}; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age=${SIGNED_IN / 1000}`;
    if (code && !post) {
      if (!await isOwner(env, code)) return message('That didn\'t work', 'HighSaber didn\'t confirm this sign-in. A code works once, for a minute.', 403, '<p><a class="button" href="/">Try again</a></p>');
      const session = secret(), next = /(?:^|; )__Host-next=(app|helper-[0-9a-f]{64})(?:;|$)/.exec(request.headers.get('Cookie') ?? '')?.[1];
      await box(env, 'enter', { known: true, session: await hashOf(session) });
      return goTo(next ? `/${next.replace('helper-', 'helper?key=')}` : '/', signIn(session));
    }
    const key = url.searchParams.get('key') ?? '';
    // A click is needed, as some inboxes open every link by themselves
    if (!post) return page('Sign in', `<section class="panel"><h1>Sign in</h1><p>Open the mailbox of ${escape(env.ADDRESS)} in this browser.</p>${button('/enter?key=' + encodeURIComponent(key), 'Open mailbox', 'primary')}</section>`);
    const session = secret();
    if (!/^[0-9a-f]{64}$/.test(key) || !await box(env, 'enter', { hash: await hashOf(key), session: await hashOf(session) })) return message('This link doesn\'t work any more', 'A link works once, for 15 minutes.', 403, '<p><a class="button" href="/">Get a new one</a></p>');
    return goTo('/', signIn(session));
  }

  async function outside(env, url, post) {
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
    const helper = url.pathname === '/helper' && /^[0-9a-f]{64}$/.exec(url.searchParams.get('key') ?? '')?.[0], next = url.pathname === '/app' ? 'app' : helper ? `helper-${helper}` : '';
    return page('Mailbox', `<section class="panel"><h1>This mailbox is private</h1><p>Only its owner can open it.</p><div class="choices"><a class="button primary" href="${escape(env.HOME)}/api/mailbox">Sign in with HighSaber</a> ${button('/link', 'Mail me a link')}</div></section>`, url.pathname === '/' || next ? 200 : 403, { 'Set-Cookie': `__Host-next=${next}; Path=/; Secure; HttpOnly; SameSite=Lax; Max-Age=${next ? 600 : 0}` });
  }

  async function publicPage(env) {
    const { counts } = await box(env, 'data', {}), many = counts.public ?? 0;
    return page('Spam and scam mails', `<section class="panel"><h1>Spam and scam mails</h1><p>${many === 1 ? 'One real mail' : many ? `${many} real mails` : 'Real mails'} that came to one mailbox, for training and testing filters. What is private, such as names, addresses, phone numbers and codes, was taken out by a model and by fixed rules, and the owner looked at each mail before it was added.</p>
      <p>Each line is one mail as JSON: <code>label</code> (spam or scam), <code>subject</code>, <code>text</code>, <code>sender_domain</code>, <code>link_hosts</code>, <code>file_types</code>, <code>signs</code> (why it was sorted out), <code>checks</code> (SPF, DKIM, DMARC) and <code>month</code>.</p>
      <p class="dim">Links are written like example[.]com so that nobody opens one by accident. Don't visit them.</p>
      ${many ? '<div class="choices"><a class="button primary" href="/dataset.jsonl">Download the dataset</a></div>' : '<p>Nothing has been added yet.</p>'}</section>`, 200, { 'Cache-Control': 'public, max-age=300' });
  }

  async function inside(env, request, url, post) {
    const path = url.pathname, read = !post && /^\/mail\/(\d{1,15})$/.exec(path)?.[1], opened = read && await box(env, 'open', { id: +read });
    const [profile, counts] = post ? [null, null] : await Promise.all([box(env, 'profile'), box(env, 'counts')]);
    /** A page beside the list of folders. */
    const show = (title, place, content, status = 200, more = {}) => page(title, `<nav aria-label="Mailbox"><a class="me" href="/profile"><img class="face" src="${profile.picture ? `/picture/${profile.picture}` : '/picture'}" alt=""><span>${profile.name ? `<b>${escape(profile.name)}</b>` : ''}<span class="dim">${escape(env.ADDRESS)}</span>${profile.about ? `<br><span class="dim">${escape(profile.about)}</span>` : ''}</span></a>
      <a class="button primary" href="/write">Write</a>${FOLDERS.map(f => `<a class="place" href="${f === 'inbox' ? '/' : `/?folder=${f}`}"${place === f ? ' aria-current="page"' : ''}>${NAMES[f]}${f === 'draft' ? counts[f]?.every ? `<span class="dim">${counts[f].every}</span>` : '' : counts[f]?.fresh ? `<span class="many">${counts[f].fresh}</span>` : ''}</a>`).join('')}
      <a class="place" href="/data"${place === 'data' ? ' aria-current="page"' : ''}>Dataset</a><a class="place" href="/profile"${place === 'profile' ? ' aria-current="page"' : ''}>Profile</a></nav><div>${content}</div>`, status, more, profile.color, true);
    const gone = () => show('This mail is gone', '', `<section class="panel"><h1>This mail is gone</h1><p>It was deleted, or it never was there.</p>${back}</section>`, 404);

    if (!post && path === '/picture') return ownFile(env, 'usual');
    const file = /^\/file\/([0-9a-f]{64})$/.exec(path)?.[1];
    if (file && !post) return ownFile(env, file, true);
    const original = /^\/mail\/(\d{1,15})\/original$/.exec(path)?.[1];
    if (original && !post) return new Response((await stub(env).fetch(`https://box/original?id=${original}`)).body, { headers: { ...PRIVATE, 'Content-Type': 'application/octet-stream', 'Content-Disposition': `attachment; filename="mail-${original}.eml"` } });
    if (path === '/helper') return allowHelper(env, url, post, show);
    if (path === '/profile') {
      if (!post) return showProfile(env, profile, show, url);
      const dismiss = url.searchParams.get('dismiss');
      if (dismiss) { await box(env, 'dismiss', { hash: dismiss }); return goTo('/profile'); }
      const { wrong } = await pass(env, 'profile', request);
      return goTo(wrong.length ? '/profile?wrong=picture' : '/profile?saved');
    }
    if (path === '/data/private.jsonl' && !post) return dataset(env, true);
    const [, item, how] = /^\/data\/(\d{1,15})\/(publish|withdraw|redo|remove|spam|scam)$/.exec(path) ?? [];
    if (item && post) { await box(env, 'mark', { id: +item, how }); const from = url.searchParams.get('from'); return goTo(`/data${/^(waiting|ready|public)$/.test(from) ? `?state=${from}` : ''}`); }
    if (path === '/data' && !post) return showData(env, url, show);
    if (path === '/write') {
      if (post) {
        const { id, sent, wrong } = await pass(env, 'write', request);
        if (sent) return goTo('/?folder=sent');
        return goTo(`/write?draft=${id}${wrong.length ? '&wrong=' + encodeURIComponent(JSON.stringify(wrong)) : '&saved'}`);
      }
      return showWriter(env, url, show, gone);
    }
    const [, id, act] = /^\/mail\/(\d{1,15})(?:\/(delete|spam|scam|inbox|again))?$/.exec(path) ?? [];
    if (id && post && act) {
      const mail = await box(env, 'open', { id: +id, look: true }), folder = mail?.folder ?? 'inbox', list = folder === 'inbox' ? '/' : `/?folder=${folder}`;
      if (act === 'delete') await box(env, 'remove', { id: +id });
      else if (act === 'again') await box(env, 'again', { id: +id });
      else await box(env, 'move', { id: +id, to: act });
      return goTo(act === 'inbox' ? `/mail/${id}` : list);
    }
    if (read) return opened ? showMail(env, url, opened, show) : gone();
    if (path !== '/' || post) return post ? message('There is nothing here', 'This address doesn\'t exist.', 404, back) : show('There is nothing here', '', `<section class="panel"><h1>There is nothing here</h1><p>This address doesn't exist.</p>${back}</section>`, 404);
    return showList(env, url, show);
  }

  async function showList(env, url, show) {
    const asked = url.searchParams.get('folder'), folder = FOLDERS.includes(asked) ? asked : 'inbox', search = (url.searchParams.get('q') ?? '').trim().slice(0, 100), at = Math.min(1000, Math.max(1, Math.floor(+url.searchParams.get('page')) || 1));
    const mails = await box(env, 'list', { folder, page: at, search }), own = folder === 'sent' || folder === 'draft', go = to => '/?' + new URLSearchParams({ ...(folder !== 'inbox' && { folder }), ...(search && { q: search }), page: to }).toString().replace(/&/g, '&amp;');
    const empty = search ? `Nothing here matches "${search}".` : { inbox: 'No mails yet. New ones show up here.', sent: 'Nothing sent yet.', draft: 'No drafts.', spam: 'No spam. Mails that look like it are put here by themselves.', scam: 'No scams. Mails that try to trick you are put here by themselves.' }[folder];
    const state = m => m.state === 'waiting' || m.state === 'sending' ? ' <span class="dim">(on its way)</span>' : m.state.startsWith('failed') || m.state === 'unsure' ? ' <span class="wrong">(not sent)</span>' : '';
    return show(NAMES[folder], folder, `<div class="bar"><h1>${NAMES[folder]}</h1><form method="get" action="/" role="search">${folder !== 'inbox' ? `<input type="hidden" name="folder" value="${folder}">` : ''}<input type="search" name="q" value="${escape(search)}" placeholder="Search" aria-label="Search in ${NAMES[folder]}"></form>${folder === 'inbox' ? button('/leave', 'Sign out') : ''}</div>
      ${mails.length ? `<ul class="panel mails">${mails.slice(0, PAGE).map(m => `<li><a href="${folder === 'draft' ? `/write?draft=${m.id}` : `/mail/${m.id}`}" class="${m.seen ? '' : 'new'}"><span>${own ? escape(['to', 'cc', 'bcc'].flatMap(k => m.people[k] ?? []).map(p => p.name || p.address).join(', ') || 'Nobody yet') : escape(m.name || m.sender)}</span><span>${escape(m.subject || 'No subject')}${state(m)} <span class="dim">${escape(m.start)}</span></span><span class="dim">${escape(when(m.at))}</span></a></li>`).join('')}</ul>` : `<section class="panel"><p>${escape(empty)}</p></section>`}
      <p class="bar" style="margin-top:20px">${at > 1 ? `<a class="button" href="${go(at - 1)}">Newer</a>` : '<span></span>'}${mails.length > PAGE ? `<a class="button" href="${go(at + 1)}">Older</a>` : ''}</p>`);
  }

  async function showMail(env, url, mail, show) {
    const own = mail.folder === 'sent', bad = mail.folder === 'spam' || mail.folder === 'scam', title = mail.subject || 'No subject';
    // Pictures that belong to the mail are here. All others would tell its sender that it was opened
    let html = mail.html;
    for (const f of mail.kept) if (f.cid && f.picture) html = html.replaceAll(new RegExp(`cid:${f.cid.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`, 'gi'), `${url.origin}/picture/${f.token}`);
    if (own) for (const f of mail.kept) html = html.replaceAll(`cid:file-${f.token.slice(0, 16)}@mail`, `${url.origin}/picture/${f.token}`);
    if (own) { const { picture } = await box(env, 'profile'); if (picture) html = html.replaceAll('cid:me@mail', `${url.origin}/picture/${picture}`); }
    const elsewhere = /<img\b[^>]*\bsrc\s*=\s*["']?\s*https?:|url\(\s*["']?\s*https?:|\bbackground\s*=\s*["']?https?:/i.test(html.replaceAll(url.origin + '/picture/', '')), pictures = url.searchParams.has('pictures'), players = bad ? [] : playersOf(linksOf(mail.html, mail.text).map(l => l.to)), play = url.searchParams.has('players') && players.length > 0;
    const also = extra => `/mail/${mail.id}?${new URLSearchParams([...(pictures ? [['pictures', '']] : []), ...(play ? [['players', '']] : []), [extra, '']])}`.replace(/&/g, '&amp;');
    const attached = mail.kept.filter(f => !f.cid || !mail.html.includes('cid:' + f.cid)), names = mail.kept.length ? [] : mail.files, [scam = 0] = mail.points, state = mail.state.split(':')[0];
    const signs = mail.signs.length ? `<ul>${mail.signs.map(s => `<li>${escape(s)}</li>`).join('')}</ul>` : '';
    const checks = Object.entries(mail.checks).map(([k, v]) => `${k.toUpperCase()} ${v}`).join(', ');
    return show(title, mail.folder, `<div class="bar"><div class="choices" style="margin:0">${own ? '' : `<a class="button${bad ? '' : ' primary'}" href="/write?reply=${mail.id}">Reply</a><a class="button" href="/write?all=${mail.id}">Reply to all</a>`}<a class="button" href="/write?forward=${mail.id}">Forward</a></div>
      <div class="choices" style="margin:0">${own ? '' : bad ? button(`/mail/${mail.id}/inbox`, mail.folder === 'spam' ? 'Not spam' : 'Not a scam') : button(`/mail/${mail.id}/spam`, 'Spam') + button(`/mail/${mail.id}/scam`, 'Scam')}${mail.folder === 'spam' ? button(`/mail/${mail.id}/scam`, 'Scam') : mail.folder === 'scam' ? button(`/mail/${mail.id}/spam`, 'Spam') : ''}${button(`/mail/${mail.id}/delete`, 'Delete')}</div></div>
      <article class="panel"><h1>${escape(title)}</h1>
        <p>${escape(mail.name)} <span class="dim">${escape(mail.sender)}, ${escape(when(mail.at))}</span>${['to', 'cc', 'bcc'].filter(k => mail.people[k]?.length).map(k => `<br><span class="dim">${{ to: 'To', cc: 'CC', bcc: 'BCC' }[k]}: ${escape(line(mail.people[k]))}</span>`).join('')}</p>
        ${bad ? `<div class="note ${mail.folder}"><p><b>${mail.folder === 'scam' ? 'This looks like a scam.' : 'This looks like spam.'}</b>${mail.folder === 'scam' ? ' Don\'t open its links or files, and don\'t answer it.' : ''}</p>${signs}${checks ? `<p class="dim">Checks of the sender: ${escape(checks)}</p>` : ''}</div>` : !own && scam >= 3 ? `<div class="note spam"><p><b>Be careful with this mail.</b></p>${signs}</div>` : ''}
        ${state === 'waiting' || state === 'sending' ? '<div class="note"><p>On its way. Your server sends it as soon as it can.</p></div>' : ''}
        ${state === 'failed' ? `<div class="note scam"><p><b>It couldn't be sent.</b> ${escape(mail.state.slice(8))}</p>${button(`/mail/${mail.id}/again`, 'Try again')}</div>` : state === 'unsure' ? `<div class="note spam"><p><b>It may not have been sent.</b> Your server took this mail and never said what became of it. If you send it again, it could arrive twice.</p>${button(`/mail/${mail.id}/again`, 'Send again')}</div>` : ''}
        ${attached.length ? `<div class="files">${attached.map(f => `<a href="/file/${f.token}">${f.picture && !bad ? `<img src="/picture/${f.token}" alt="" loading="lazy">` : ''}<span>${escape(f.name)} <span class="dim">${sizeOf(f.size)}</span></span></a>`).join('')}</div>` : ''}
        ${names.length ? `<p class="dim">Attached: ${escape(names.join(', '))}.${mail.whole || own ? '' : ' The files are in your other inbox.'}</p>` : ''}${mail.whole ? `<p>This mail couldn't be forwarded to your other inbox. <a href="/mail/${mail.id}/original">Download all of it</a></p>` : ''}
        ${elsewhere && !pictures ? `<div class="note"><p>Pictures from elsewhere are hidden, as they tell the sender that you opened the mail.</p><a class="button" href="${also('pictures')}">Show pictures</a></div>` : ''}
        ${mail.html ? `<iframe title="The mail" sandbox="allow-popups allow-popups-to-escape-sandbox" srcdoc="${escape(`<base target="_blank"><meta charset="utf-8"><meta name="referrer" content="no-referrer">${html}`)}"></iframe>` : `<pre>${escape(mail.text)}</pre>`}
        ${play ? players.map(p => `<iframe class="player" title="${p.name}" src="${escape(p.address)}" sandbox="allow-scripts allow-same-origin allow-popups allow-presentation" allow="fullscreen; encrypted-media; picture-in-picture" referrerpolicy="strict-origin-when-cross-origin" allowfullscreen></iframe>`).join('') : players.length ? `<div class="note"><p>${players.length === 1 ? `This mail links to ${players[0].name}.` : `This mail links to ${players.length} things that can play here.`}</p><a class="button" href="${also('players')}">Play here</a></div>` : ''}</article>`,
    200, { 'Content-Security-Policy': policy(`'self' ${url.origin}${pictures ? ' https:' : ''}`, play ? PLAYER_HOSTS : '') });
  }

  async function showWriter(env, url, show, gone) {
    const ask = name => +url.searchParams.get(name) || 0, about = ask('reply') || ask('all') || ask('forward'), kind = ask('forward') ? 'forward' : ask('all') ? 'all' : 'reply', of = ask('draft') || about;
    const mail = of ? await box(env, 'open', { id: of, look: true }) : null, draft = ask('draft') ? mail : null;
    if (of && (!mail || ask('draft') && mail.folder !== 'draft')) return gone();
    let to = '', cc = '', bcc = '', subject = '', text = '';
    if (draft) { ({ subject, text } = draft); [to, cc, bcc] = ['to', 'cc', 'bcc'].map(k => line(draft.people[k])); }
    else if (mail) ({ to, cc, subject, text } = answerTo(env, mail, kind));
    let wrong = []; try { wrong = JSON.parse(url.searchParams.get('wrong') ?? '[]').map(String).slice(0, 10); } catch { /* Somebody changed the address */ }
    const helpers = await box(env, 'helpers'), files = draft?.kept ?? [], bring = kind === 'forward' && about ? mail.kept : [], title = draft || !mail ? 'Write a mail' : kind === 'forward' ? 'Forward' : 'Reply';
    return show(title, draft ? 'draft' : '', `<div class="bar"><h1>${title}</h1>${draft ? button(`/mail/${draft.id}/delete`, 'Delete draft') : ''}</div>${wrongs(wrong)}${url.searchParams.has('saved') ? '<div class="note" role="status"><p>Saved as a draft.</p></div>' : ''}
      ${helpers.some(h => h.can.includes('send')) ? '' : '<div class="note spam"><p>No server sends your mails yet, so this one would wait. <a href="/profile#helper">Set it up</a></p></div>'}
      ${mail && !draft && (mail.folder === 'scam' || mail.folder === 'spam') && kind !== 'forward' ? `<div class="note scam"><p><b>This mail was sorted out as ${mail.folder === 'scam' ? 'a scam' : 'spam'}.</b> An answer shows its sender that somebody reads your address.</p></div>` : ''}
      <section class="panel"><form class="fields" method="post" action="/write" enctype="multipart/form-data">
        ${draft ? `<input type="hidden" name="id" value="${draft.id}">` : about ? `<input type="hidden" name="about" value="${about}"><input type="hidden" name="kind" value="${kind}">` : ''}
        <label>To<input name="to" value="${escape(to)}" autocomplete="off" placeholder="name@example.com, another@example.com"></label>
        <div class="two"><label>CC<input name="cc" value="${escape(cc)}" autocomplete="off"></label><label>BCC<input name="bcc" value="${escape(bcc)}" autocomplete="off"></label></div>
        <label>Subject<input name="subject" value="${escape(subject)}" maxlength="900"></label>
        <label>Mail<textarea name="text">${'\n' + escape(text)}</textarea><span class="dim">**bold**, _italic_ and links work. A YouTube, Vimeo or Spotify link on its own line becomes a card. Pictures you add are shown in the mail.</span></label>
        ${bring.length ? `<label class="pick"><input type="checkbox" name="with" value="1" checked>Send its files along: ${escape(bring.map(f => f.name).join(', '))}</label>` : ''}
        ${files.length ? `<fieldset><legend>Files (tick those to take out)</legend>${files.map(f => `<label class="pick"><input type="checkbox" name="drop" value="${f.token}">${escape(f.name)} <span class="dim">${sizeOf(f.size)}</span></label>`).join('')}</fieldset>` : ''}
        <label>Add files or pictures<input type="file" name="files" multiple><span class="dim">Up to ${MOST_BYTES / 1e6} MB in all.</span></label>
        <div class="choices" style="margin:0"><button class="primary" name="do" value="send">Send</button><button name="do" value="save">Save draft</button></div></form></section>`, wrong.length ? 400 : 200);
  }

  async function showProfile(env, profile, show, url) {
    const helpers = await box(env, 'helpers');
    return show('Profile', 'profile', `<div class="bar"><h1>Profile</h1></div>${url.searchParams.has('wrong') ? wrongs(['This picture can\'t be used. Choose a PNG, JPEG, GIF, WebP or AVIF picture of up to 1.5 MB.']) : url.searchParams.has('saved') ? '<div class="note" role="status"><p>Saved.</p></div>' : ''}
      <section class="panel"><form class="fields" method="post" action="/profile" enctype="multipart/form-data">
        <div class="row" style="align-items:center"><img class="face" src="${profile.picture ? `/picture/${profile.picture}` : '/picture'}" alt="Your picture"><label>New picture<input type="file" name="picture" accept="image/png,image/jpeg,image/gif,image/webp,image/avif"></label></div>
        ${profile.picture ? '<label class="pick"><input type="checkbox" name="usual" value="1">Go back to the first picture</label>' : ''}
        <label>Name<input name="name" value="${escape(profile.name)}" maxlength="60"><span class="dim">Shown to the people you write to.</span></label>
        <label>About you<input name="about" value="${escape(profile.about)}" maxlength="200"><span class="dim">Only shown here, under your address.</span></label>
        <label>Signature<textarea class="short" name="signature" maxlength="1000">${escape(profile.signature)}</textarea><span class="dim">Comes under every mail you send.</span></label>
        <label class="pick"><input type="checkbox" name="withPicture" value="1"${profile.withPicture ? ' checked' : ''}>Show my picture beside the signature</label>
        <fieldset><legend>Color</legend><div class="row">${Object.entries(COLORS).map(([name, color]) => `<label class="pick"><input type="radio" name="color" value="${name}"${(COLORS[profile.color] ? profile.color : 'magenta') === name ? ' checked' : ''}><span class="dot" style="background:${color}"></span>${name[0].toUpperCase() + name.slice(1)}</label>`).join('')}</div></fieldset>
        <div><button class="primary">Save</button></div></form></section>
      <section class="panel" id="helper"><h2>Your server</h2>${helpers.length ? helpers.map(h => `<div class="bar" style="margin:0 0 12px"><span>${h.used ? Date.now() - h.used < 180_000 ? 'Connected. ' : '<span class="wrong">Not answering. </span>' : 'Allowed, but it hasn\'t asked for anything yet. '}${h.used ? `<span class="dim">Last here ${ago(h.used)}.</span>${h.can.includes('send') ? '' : ' <span class="wrong">It can\'t send yet: run its <code>smtp</code> command.</span>'}${h.can.includes('model') ? '' : ' <span class="wrong">Its model doesn\'t answer.</span>'}${h.can.includes('imap') ? ' Your mails are on its mail server too.' : ''}` : ''}</span>${button(`/profile?dismiss=${h.hash}`, 'Disconnect')}</div>`).join('') : '<p>Nothing is connected. A small program on your own server sends your mails and runs the model that finds scams and takes private things out of the dataset.</p><p class="dim">How to set it up is in docs/HOSTING.md, under Email.</p>'}</section>`);
  }

  async function allowHelper(env, url, post, show) {
    const key = /^[0-9a-f]{64}$/.exec(url.searchParams.get('key') ?? '')?.[0];
    if (!key) return message('This link isn\'t complete', 'Start the helper\'s setup again and open the whole link.', 400, back);
    if (post) { await box(env, 'enter', { known: true, helper: true, session: key }); return goTo('/profile#helper'); }
    return show('Connect a server', 'profile', `<section class="panel"><h1>Connect a server</h1><p>Only go on if you just started the setup on your own server and it shows this code:</p><p><code>${key.slice(0, 4)} ${key.slice(4, 8)}</code></p><p>It can then send mails as ${escape(env.ADDRESS)}, read all your mails, and move and delete them if you set up its mail server (IMAP).</p>${button('/helper?key=' + key, 'Connect', 'primary')}</section>`);
  }

  async function showData(env, url, show) {
    const asked = url.searchParams.get('state'), state = /^(waiting|ready|public)$/.test(asked) ? asked : '', at = Math.max(1, Math.floor(+url.searchParams.get('page')) || 1), { counts, items } = await box(env, 'data', { page: at, state }), from = state ? `?from=${state}` : '';
    const tabs = [['', 'All'], ['ready', `To look at (${counts.ready ?? 0})`], ['public', `Public (${counts.public ?? 0})`], ['waiting', `Being redacted (${counts.waiting ?? 0})`]], go = to => '/data?' + new URLSearchParams({ ...(state && { state }), page: to }).toString().replace(/&/g, '&amp;');
    return show('Dataset', 'data', `<div class="bar"><h1>Dataset</h1><div class="choices" style="margin:0"><a class="button" href="/data/private.jsonl">Download private</a><a class="button" href="/dataset">Public page</a></div></div>
      <p>Every mail in Spam and Scams is added here. The private file has them as they came. Before one can be public, a model on your server takes out what is private, and you look at the result.</p>
      <div class="choices" style="margin:0 0 20px">${tabs.map(([s, name]) => `<a class="button${s === state ? ' primary' : ''}"${s === state ? ' aria-current="page"' : ''} href="/data${s ? `?state=${s}` : ''}">${name}</a>`).join('')}</div>
      ${items.slice(0, PAGE).map(i => { const to = how => `/data/${i.id}/${how}${from}`; return `<article class="panel"><div class="bar" style="margin-bottom:12px"><h2 style="margin:0">${escape(i.clean?.subject || (i.clean ? 'No subject' : i.subject) || 'No subject')}</h2><span class="dim">${i.label === 'scam' ? 'Scam' : 'Spam'}, ${i.chosen === 'owner' ? 'said by you' : i.chosen === 'model' ? 'found by the model' : 'found by the rules'}, ${{ waiting: 'being redacted', ready: 'not public', public: 'public' }[i.state]}</span></div>
        ${i.clean ? `<p class="dim">From ${escape(i.clean.sender_name)} at ${escape(i.clean.sender_domain)}${i.clean.link_hosts.length ? `. Links to ${escape(i.clean.link_hosts.join(', '))}` : ''}${i.clean.file_types.length ? `. Files: ${escape(i.clean.file_types.join(', '))}` : ''}</p><pre class="long" tabindex="0">${escape(i.clean.text)}</pre>${i.clean.signs.length ? `<p class="dim" style="margin-top:12px">${escape(i.clean.signs.join('. '))}</p>` : ''}` : '<p>Waits for the model on your server.</p>'}
        <div class="choices">${i.state === 'ready' ? button(to('publish'), 'Make public', 'primary') : i.state === 'public' ? button(to('withdraw'), 'Take back') : ''}${i.state === 'ready' ? button(to('redo'), 'Redact again') : ''}${button(to(i.label === 'scam' ? 'spam' : 'scam'), i.label === 'scam' ? 'It\'s spam, not a scam' : 'It\'s a scam, not spam')}${button(to('remove'), 'Take out')}${i.mail ? `<a class="button" href="/mail/${i.mail}">Open the mail</a>` : ''}</div></article>`; }).join('') || `<section class="panel"><p>${state ? 'Nothing here.' : 'Nothing yet. Spam and scams are added by themselves as they come in.'}</p></section>`}
      <p class="bar" style="margin-top:20px">${at > 1 ? `<a class="button" href="${go(at - 1)}">Newer</a>` : '<span></span>'}${items.length > PAGE ? `<a class="button" href="${go(at + 1)}">Older</a>` : ''}</p>`);
  }
}
