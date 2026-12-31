// Keeps the mails with their files, what waits to be sent, the profile, the dataset of spam and scams, and who is signed in. See docs/HOSTING.md
import { parse as read, people } from './parse.js';
import { judge, settle, hostOf, linksOf, textOf, ENOUGH } from './judge.js';
import { publicLine } from './redact.js';
import { asHtml } from './letter.js';

const MINUTE = 60_000, DAY = 86_400_000;
const LINK_LASTS = 15 * MINUTE, LINKS_A_DAY = 30;
export const SIGNED_IN = 30 * DAY, APP_SIGNED_IN = 365 * DAY, PAGE = 50;
/** How much of a mail's text is kept, and how many mails. All of it is also in the owner's own inbox. */
const LONGEST = 400_000, KEPT = 2000;
/** Files are kept in parts that fit into the database, up to this much in all. Then those of the oldest mails go. */
const PART = 1_000_000, FILES = 1_000_000_000;
/** Whole mails are kept only if they couldn't be forwarded. */
const ORIGINALS = 100;
/** A mail may have 25 MiB, and files get a third longer in it. */
export const MOST_BYTES = 17_000_000;
const MOST_PEOPLE = 50, MOST_FILES = 30, PICTURE = 1_500_000;
/** When a helper takes a mail and doesn't come back, nobody knows whether it was sent. */
const TAKEN = 10 * MINUTE;
export const FOLDERS = ['inbox', 'sent', 'draft', 'spam', 'scam'];
const BAD = ['spam', 'scam'];
/** Pictures that every browser shows and that can't hold a program. */
const PICTURES = /^image\/(png|jpeg|gif|webp|avif)$/;

const random = () => [...crypto.getRandomValues(new Uint8Array(32))].map(b => b.toString(16).padStart(2, '0')).join('');
const WHOLE = 'EXISTS (SELECT 1 FROM originals WHERE mail = mails.id) AS whole';
const NEWER = {
  mails: { folder: "TEXT NOT NULL DEFAULT 'inbox'", people: "TEXT NOT NULL DEFAULT '{}'", messageId: "TEXT NOT NULL DEFAULT ''", refs: "TEXT NOT NULL DEFAULT '[]'", signs: "TEXT NOT NULL DEFAULT '[]'", points: "TEXT NOT NULL DEFAULT '[0,0]'", checks: "TEXT NOT NULL DEFAULT '{}'", state: "TEXT NOT NULL DEFAULT ''", taken: 'INTEGER NOT NULL DEFAULT 0', asked: 'INTEGER NOT NULL DEFAULT 1' },
  sessions: { helper: 'INTEGER NOT NULL DEFAULT 0', used: 'INTEGER NOT NULL DEFAULT 0', can: "TEXT NOT NULL DEFAULT ''" },
};
const DOES = new Set(['link', 'enter', 'isIn', 'leave', 'unsend', 'list', 'open', 'remove', 'move', 'again', 'counts', 'profile', 'work', 'done', 'data', 'mark', 'lines', 'helpers', 'dismiss', 'mails', 'copy', 'sync']);

export class Box {
  constructor(state, env, parse = read) {
    this.sql = state.storage.sql; this.parse = parse;
    this.address = env?.ADDRESS ?? '';
    for (const table of [
      'mails (id INTEGER PRIMARY KEY AUTOINCREMENT, at INTEGER NOT NULL, sender TEXT NOT NULL, name TEXT NOT NULL, subject TEXT NOT NULL, text TEXT NOT NULL, html TEXT NOT NULL, files TEXT NOT NULL, seen INTEGER NOT NULL DEFAULT 0)',
      'links (hash TEXT PRIMARY KEY, at INTEGER NOT NULL, used INTEGER NOT NULL DEFAULT 0)',
      'sessions (hash TEXT PRIMARY KEY, until INTEGER NOT NULL)',
      'originals (mail INTEGER NOT NULL, part INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY (mail, part))',
      'files (token TEXT PRIMARY KEY, mail INTEGER NOT NULL, n INTEGER NOT NULL, name TEXT NOT NULL, type TEXT NOT NULL, cid TEXT NOT NULL, size INTEGER NOT NULL)',
      'fileParts (token TEXT NOT NULL, part INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY (token, part))',
      'profile (name TEXT PRIMARY KEY, value TEXT NOT NULL)',
      'senders (address TEXT PRIMARY KEY, folder TEXT NOT NULL)',
      // For the owner's mail server: a number that goes up with every change, and the mails the owner deleted
      'turns (id INTEGER PRIMARY KEY, turn INTEGER NOT NULL)',
      'gone (mail INTEGER PRIMARY KEY)',
      // What was put right once
      'fixes (name TEXT PRIMARY KEY)',
      // state: waiting for the helper's model, ready to be looked at, or public. clean: its public line
      'bad (id INTEGER PRIMARY KEY AUTOINCREMENT, mail INTEGER UNIQUE, at INTEGER NOT NULL, label TEXT NOT NULL, chosen TEXT NOT NULL, sender TEXT NOT NULL, name TEXT NOT NULL, subject TEXT NOT NULL, text TEXT NOT NULL, links TEXT NOT NULL, signs TEXT NOT NULL, checks TEXT NOT NULL, files TEXT NOT NULL, state TEXT NOT NULL, clean TEXT NOT NULL)',
    ]) this.sql.exec(`CREATE TABLE IF NOT EXISTS ${table}`);
    this.sql.exec('CREATE INDEX IF NOT EXISTS filesOf ON files (mail, n)');
    // Columns that a mailbox from before doesn't have
    for (const [table, columns] of Object.entries(NEWER)) for (const [name, kind] of Object.entries(columns)) {
      try { this.rows(`SELECT ${name} FROM ${table} LIMIT 1`); continue; } catch { /* It isn't there yet */ }
      this.sql.exec(`ALTER TABLE ${table} ADD COLUMN ${name} ${kind}`);
    }
    this.sql.exec('CREATE INDEX IF NOT EXISTS mailsIn ON mails (folder, id)');
    if (this.rows("INSERT OR IGNORE INTO fixes (name) VALUES ('real senders') RETURNING name").length) this.bringBack();
  }

  rows(query, ...values) { return [...this.sql.exec(query, ...values)]; }

  async fetch(request) {
    const url = new URL(request.url), ask = name => url.searchParams.get(name);
    if (url.pathname === '/receive') return Response.json(this.receive(await request.arrayBuffer(), ask('from')));
    if (url.pathname === '/write') return Response.json(await this.write(await request.formData()));
    if (url.pathname === '/profile') return Response.json(await this.keepProfile(await request.formData()));
    if (url.pathname === '/original' && request.method === 'PUT') { this.keepOriginal(+ask('id'), await request.arrayBuffer()); return Response.json(null); }
    if (url.pathname === '/original') return new Response(new Blob(this.rows('SELECT data FROM originals WHERE mail = ? ORDER BY part', +ask('id')).map(r => r.data)));
    if (url.pathname === '/file') return this.file(ask('token'));
    const { does, ...what } = await request.json();
    if (!DOES.has(does)) return new Response(null, { status: 404 });
    return Response.json(await this[does](what) ?? null);
  }

  // ---- mails that come in ----

  receive(raw, from) {
    const mail = this.parse(raw), short = v => String(v ?? '').slice(0, 1000), sender = short(mail.address || from), files = (mail.files ?? []).slice(0, 50);
    const all = { ...mail, address: sender, name: mail.name ?? '', subject: mail.subject ?? '', text: mail.text ?? '', html: mail.html ?? '', files };
    const known = this.rows('SELECT folder FROM senders WHERE address = ?', sender.toLowerCase())[0]?.folder, found = judge(all, known);
    const id = this.add({ sender, name: short(mail.name), subject: short(mail.subject), text: all.text, html: all.html, names: files.map(f => short(f.name ?? f)), folder: found.folder, signs: found.signs, points: [found.scam, found.spam], checks: mail.checks ?? {}, messageId: short(mail.messageId), refs: mail.references ?? [], people: { to: mail.to ?? [], cc: mail.cc ?? [], replyTo: short(mail.replyTo) }, asked: known === 'inbox' || found.folder !== 'inbox' ? 1 : 0 });
    files.forEach((f, n) => { if (f.data?.length) this.keepFile(id, n, f); });
    if (BAD.includes(found.folder)) this.collect(id, 'rules');
    const old = this.rows("SELECT id FROM mails WHERE folder NOT IN ('sent', 'draft') ORDER BY id DESC LIMIT -1 OFFSET ?", KEPT);
    for (const o of old) this.drop(o);
    this.changed();
    return { id };
  }

  add({ sender, name, subject, text, html, names, folder, signs = [], points = [0, 0], checks = {}, messageId = '', refs = [], people = {}, state = '', asked = 1, seen = 0 }) {
    const cut = v => String(v ?? '').slice(0, LONGEST);
    return this.rows('INSERT INTO mails (at, sender, name, subject, text, html, files, folder, signs, points, checks, messageId, refs, people, state, asked, seen) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?) RETURNING id',
      Date.now(), sender, name, subject, cut(text), cut(html), JSON.stringify(names), folder, JSON.stringify(signs), JSON.stringify(points), JSON.stringify(checks), messageId, JSON.stringify(refs), JSON.stringify(people), state, asked, seen)[0].id;
  }

  keepFile(mail, n, { name, type, cid, data }) {
    const token = random();
    this.sql.exec('INSERT INTO files (token, mail, n, name, type, cid, size) VALUES (?, ?, ?, ?, ?, ?, ?)', token, mail, n, String(name).slice(0, 300), String(type || 'application/octet-stream').toLowerCase().slice(0, 200), String(cid ?? '').slice(0, 300), data.length);
    for (let part = 0; part * PART < data.length; part++) this.sql.exec('INSERT INTO fileParts (token, part, data) VALUES (?, ?, ?)', token, part, data.slice(part * PART, (part + 1) * PART));
    let [{ all }] = this.rows('SELECT COALESCE(SUM(size), 0) AS "all" FROM files');
    while (all > FILES) {
      const [oldest] = this.rows('SELECT token, size FROM files WHERE mail NOT IN (?, 0) ORDER BY mail LIMIT 1', mail);
      if (!oldest) break;
      this.dropFile(oldest.token); all -= oldest.size;
    }
  }
  dropFile(token) { this.sql.exec('DELETE FROM files WHERE token = ?', token); this.sql.exec('DELETE FROM fileParts WHERE token = ?', token); }
  filesOf(mail) { return this.rows('SELECT token, n, name, type, cid, size FROM files WHERE mail = ? ORDER BY n', mail).map(f => ({ ...f, picture: PICTURES.test(f.type) })); }
  dataOf(token) { return new Blob(this.rows('SELECT data FROM fileParts WHERE token = ? ORDER BY part', token).map(r => r.data)); }
  file(token) {
    const [file] = this.rows('SELECT name, type, size FROM files WHERE token = ?', token);
    return file ? new Response(this.dataOf(token), { headers: { 'Content-Type': PICTURES.test(file.type) ? file.type : 'application/octet-stream', 'X-Name': encodeURIComponent(file.name) } }) : new Response(null, { status: 404 });
  }

  keepOriginal(id, data) {
    for (let part = 0; part * PART < data.byteLength; part++) this.sql.exec('INSERT OR REPLACE INTO originals (mail, part, data) VALUES (?, ?, ?)', id, part, data.slice(part * PART, (part + 1) * PART));
    this.sql.exec('DELETE FROM originals WHERE mail NOT IN (SELECT DISTINCT mail FROM originals ORDER BY mail DESC LIMIT ?)', ORIGINALS);
  }

  list({ folder = 'inbox', page = 1, before = Number.MAX_SAFE_INTEGER, after = 0, search = '' }) {
    const like = `%${search.replace(/[\\%_]/g, '\\$&')}%`;
    return this.rows(`SELECT id, at, sender, name, subject, seen, folder, people, signs, state, taken, files, substr(text, 1, 160) AS start, substr(html, 1, 4000) AS startHtml, ${WHOLE} FROM mails WHERE folder = ? AND id < ? AND id > ? ${search ? "AND (subject LIKE ? ESCAPE '\\' OR name LIKE ? ESCAPE '\\' OR sender LIKE ? ESCAPE '\\' OR text LIKE ? ESCAPE '\\' OR people LIKE ? ESCAPE '\\')" : ''} ORDER BY id DESC LIMIT ? OFFSET ?`,
      folder, before, after, ...(search ? [like, like, like, like, like] : []), PAGE + 1, (page - 1) * PAGE).map(({ startHtml, ...m }) => this.shown({ ...m, start: m.start.trim() || textOf(startHtml).slice(0, 160) }));
  }
  /** What is a list or an object again, and what became of a mail that waits. */
  shown(m) {
    if (!m) return null;
    const lists = Object.fromEntries(['files', 'people', 'signs', 'points', 'checks', 'refs'].filter(k => k in m).map(k => [k, JSON.parse(m[k])]));
    return { ...m, ...lists, seen: !!m.seen, whole: !!m.whole, state: m.state === 'sending' && Date.now() - m.taken > TAKEN ? 'unsure' : m.state };
  }
  open({ id, look }) {
    if (!look && this.rows('UPDATE mails SET seen = 1 WHERE id = ? AND seen = 0 RETURNING id', id).length) this.changed();
    const mail = this.shown(this.rows(`SELECT *, ${WHOLE} FROM mails WHERE id = ?`, id)[0]);
    return mail && { ...mail, fine: mail.folder === 'inbox' && this.judgedNow(mail).fine, kept: this.filesOf(id), collected: this.rows('SELECT id, state FROM bad WHERE mail = ?', id)[0] ?? null };
  }
  /** The owner deletes it. The oldest ones, which only make room, may stay on the owner's mail server. */
  remove({ id }) {
    this.drop({ id });
    this.sql.exec('INSERT OR IGNORE INTO gone (mail) VALUES (?)', id);
    this.sql.exec('DELETE FROM gone WHERE mail NOT IN (SELECT mail FROM gone ORDER BY mail DESC LIMIT ?)', 2 * KEPT);
    this.changed();
  }
  drop({ id }) {
    for (const { token } of this.rows('SELECT token FROM files WHERE mail = ?', id)) this.dropFile(token);
    this.sql.exec('DELETE FROM mails WHERE id = ?', id); this.sql.exec('DELETE FROM originals WHERE mail = ?', id);
    this.sql.exec('UPDATE bad SET mail = NULL WHERE mail = ?', id);
  }
  counts() { return Object.fromEntries(this.rows("SELECT folder, COUNT(*) AS every, SUM(seen = 0) AS fresh FROM mails GROUP BY folder").map(r => [r.folder, r])); }

  /** The owner's word counts: for this mail, for the next ones of its sender, and for the dataset. */
  move({ id, to, learn = true }) {
    const [mail] = this.rows('SELECT sender, folder FROM mails WHERE id = ?', id);
    if (!mail || !['inbox', ...BAD].includes(to) || !['inbox', ...BAD].includes(mail.folder)) return false;
    this.sql.exec('UPDATE mails SET folder = ?, asked = 1 WHERE id = ?', to, id);
    this.changed();
    if (learn && mail.sender) this.sql.exec('INSERT OR REPLACE INTO senders (address, folder) VALUES (?, ?)', mail.sender.toLowerCase(), to);
    if (to === 'inbox') this.sql.exec('DELETE FROM bad WHERE mail = ?', id); else this.collect(id, learn ? 'owner' : 'mail server', to);
    return true;
  }

  /** What the rules say about a mail that is here already. */
  judgedNow(m) { return judge({ address: m.sender, name: m.name, subject: m.subject, text: m.text, html: m.html, files: m.files.map(name => ({ name })), checks: m.checks, replyTo: m.people.replyTo }, this.rows('SELECT folder FROM senders WHERE address = ?', m.sender.toLowerCase())[0]?.folder); }
  /** Mails to confirm an address used to end up as scams. What the owner put there stays. */
  bringBack() {
    for (const { id } of this.rows("SELECT m.id FROM mails m JOIN bad b ON b.mail = m.id WHERE m.folder = 'scam' AND b.chosen IN ('rules', 'model')")) {
      const mail = this.shown(this.rows('SELECT * FROM mails WHERE id = ?', id)[0]), now = this.judgedNow(mail);
      if (now.scam || now.spam || mail.checks.dmarc !== 'pass') continue;
      this.sql.exec("UPDATE mails SET folder = 'inbox', signs = '[]', points = '[0,0]' WHERE id = ?", id);
      this.sql.exec('DELETE FROM bad WHERE mail = ?', id);
      this.changed();
    }
  }

  // ---- the dataset of spam and scams ----

  collect(id, chosen, label) {
    const m = this.shown(this.rows('SELECT * FROM mails WHERE id = ?', id)[0]), text = m.text.trim() || textOf(m.html);
    if (this.rows('UPDATE bad SET label = ?, chosen = ? WHERE mail = ? RETURNING id', label ?? m.folder, chosen, id).length) return;
    this.sql.exec("INSERT INTO bad (mail, at, label, chosen, sender, name, subject, text, links, signs, checks, files, state, clean) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'waiting', '')",
      id, m.at, label ?? m.folder, chosen, m.sender, m.name, m.subject, text.slice(0, 100_000), JSON.stringify([...new Set(linksOf(m.html, m.text).map(l => hostOf(l.to)))].filter(Boolean)), JSON.stringify(m.signs), JSON.stringify(m.checks), JSON.stringify(this.filesOf(id).map(f => ({ name: f.name, type: f.type }))));
  }
  item(row) { return { ...row, ...Object.fromEntries(['links', 'signs', 'checks', 'files'].map(k => [k, JSON.parse(row[k])])), clean: row.clean ? JSON.parse(row.clean) : null }; }
  data({ page = 1, state = '' }) {
    const counts = Object.fromEntries(this.rows('SELECT state, COUNT(*) AS many FROM bad GROUP BY state').map(r => [r.state, r.many]));
    return { counts, items: this.rows(`SELECT * FROM bad ${state ? 'WHERE state = ?' : ''} ORDER BY id DESC LIMIT ? OFFSET ?`, ...(state ? [state] : []), PAGE + 1, (page - 1) * PAGE).map(r => this.item(r)) };
  }
  mark({ id, how }) {
    if (how === 'publish') this.sql.exec("UPDATE bad SET state = 'public', chosen = 'owner' WHERE id = ? AND state = 'ready'", id);
    if (how === 'withdraw') this.sql.exec("UPDATE bad SET state = 'ready' WHERE id = ? AND state = 'public'", id);
    if (how === 'redo') this.sql.exec("UPDATE bad SET state = 'waiting', clean = '' WHERE id = ?", id);
    if (how === 'remove') this.sql.exec('DELETE FROM bad WHERE id = ?', id);
    if (BAD.includes(how)) this.sql.exec('UPDATE bad SET label = ?, chosen = ? WHERE id = ?', how, 'owner', id);
  }
  /** The dataset as a file: the public lines, or for the owner everything as it came. */
  lines({ all, after = 0 }) {
    const rows = this.rows(`SELECT * FROM bad WHERE id > ? ${all ? '' : "AND state = 'public'"} ORDER BY id LIMIT 500`, after).map(r => this.item(r));
    return rows.map(r => all ? { id: r.id, at: new Date(r.at).toISOString(), label: r.label, labelled_by: r.chosen, sender: r.sender, sender_name: r.name, subject: r.subject, text: r.text, link_hosts: r.links, files: r.files, signs: r.signs, checks: r.checks, state: r.state }
      : { id: r.id, month: new Date(r.at).toISOString().slice(0, 7), label: r.label, ...r.clean, checks: r.checks });
  }

  // ---- writing ----

  /** Everything written becomes a draft first, so nothing is lost when something is wrong with it. */
  async write(form) {
    const text = name => String(form.get(name) ?? ''), now = Date.now(), line = v => v.replace(/[\r\n]+/g, ' ').trim();
    const about = +text('about') || 0, kind = text('kind'), [source] = about ? this.rows('SELECT messageId, refs FROM mails WHERE id = ?', about) : [], answers = source?.messageId && kind !== 'forward';
    const given = Object.fromEntries(['to', 'cc', 'bcc'].map(k => [k, people(line(text(k)), v => v)]));
    const [draft] = this.rows("SELECT id, refs FROM mails WHERE id = ? AND folder = 'draft'", +text('id') || 0), subject = line(text('subject')).slice(0, 900), words = text('text').replace(/\r\n?/g, '\n').slice(0, LONGEST);
    const refs = draft ? JSON.parse(draft.refs) : answers ? [...JSON.parse(source.refs), source.messageId].slice(-20) : [], { name } = this.profile();
    const id = draft?.id ?? this.add({ sender: this.address, name, subject, text: words, html: '', names: [], folder: 'draft', seen: 1, refs });
    this.sql.exec('UPDATE mails SET at = ?, subject = ?, text = ?, people = ? WHERE id = ?', now, subject, words, JSON.stringify(given), id);

    const wrong = [], kept = this.filesOf(id), out = new Set(form.getAll('drop'));
    for (const f of kept) if (out.has(f.token)) this.dropFile(f.token);
    let n = Math.max(-1, ...kept.map(f => f.n)) + 1, size = this.filesOf(id).reduce((all, f) => all + f.size, 0), many = this.filesOf(id).length;
    const attach = file => { if (size + file.data.length > MOST_BYTES || many >= MOST_FILES) { wrong.push(`"${file.name}" doesn't fit. All files together may have ${MOST_BYTES / 1e6} MB.`); return; } size += file.data.length; many++; this.keepFile(id, n++, file); };
    if (!draft && kind === 'forward' && form.get('with')) for (const f of this.filesOf(about)) attach({ ...f, data: new Uint8Array(await this.dataOf(f.token).arrayBuffer()) });
    for (const f of form.getAll('files')) if (typeof f !== 'string' && f.name && f.size) attach({ name: line(f.name), type: f.type, data: f.size > MOST_BYTES ? { length: f.size } : new Uint8Array(await f.arrayBuffer()) });
    this.sql.exec('UPDATE mails SET files = ? WHERE id = ?', JSON.stringify(this.filesOf(id).map(f => f.name)), id);
    if (text('do') !== 'send' || wrong.length) return { id, wrong };

    const all = [...given.to, ...given.cc, ...given.bcc], odd = all.filter(p => !/^[^\s@<>"(),:;[\]\\]+@[a-z0-9-]+(\.[a-z0-9-]+)+$/i.test(p.address));
    if (!all.length) wrong.push('Say who it is for.');
    if (odd.length) wrong.push(`This isn't an email address: ${odd.map(p => p.address).join(', ')}`);
    if (all.length > MOST_PEOPLE) wrong.push(`A mail can go to ${MOST_PEOPLE} people at most.`);
    if (!words.trim() && !subject && !many) wrong.push('The mail is empty.');
    if (wrong.length) return { id, wrong };
    // Later answers name this, so both sides see one conversation
    const messageId = `<${random().slice(0, 32)}@${this.address.split('@')[1] || 'localhost'}>`;
    this.sql.exec("UPDATE mails SET folder = 'sent', state = 'waiting', messageId = ?, html = ? WHERE id = ?", messageId, asHtml(words, this.filesOf(id), this.profile()), id);
    return { id, sent: true, wrong };
  }
  /** Again: only the owner can say so, as it may have arrived already. */
  again({ id }) { const mail = this.open({ id, look: true }); if (mail && ['failed', 'unsure'].includes(mail.state.split(':')[0])) this.sql.exec("UPDATE mails SET state = 'waiting' WHERE id = ?", id); }

  // ---- the profile ----

  profile() { return { name: '', signature: '', about: '', color: 'magenta', withPicture: false, picture: '', ...Object.fromEntries(this.rows('SELECT name, value FROM profile').map(r => [r.name, JSON.parse(r.value)])) }; }
  async keepProfile(form) {
    const set = (name, value) => this.sql.exec('INSERT OR REPLACE INTO profile (name, value) VALUES (?, ?)', name, JSON.stringify(value)), file = form.get('picture');
    for (const [name, most] of [['name', 60], ['about', 200], ['signature', 1000], ['color', 20]]) set(name, String(form.get(name) ?? '').replace(/\r\n?/g, '\n').replace(name === 'signature' ? /$^/ : /\n+/g, ' ').trim().slice(0, most));
    set('withPicture', !!form.get('withPicture'));
    const give = value => { const { picture } = this.profile(); if (picture) this.dropFile(picture); set('picture', value); };
    if (typeof file !== 'string' && file?.size) {
      if (!PICTURES.test(file.type) || file.size > PICTURE) return { wrong: [`Choose a PNG, JPEG, GIF, WebP or AVIF picture of up to ${PICTURE / 1e6} MB.`] };
      this.keepFile(0, 0, { name: file.name, type: file.type, data: new Uint8Array(await file.arrayBuffer()) });
      const [{ token }] = this.rows('SELECT token FROM files WHERE mail = 0 ORDER BY rowid DESC LIMIT 1');
      give(token);
    } else if (form.get('usual')) give('');
    return { wrong: [] };
  }

  // ---- the helper on the owner's own server: it sends mail and asks a model there ----

  /** `kind`: send or model. `can`: which of the two it is set up for. */
  work({ hash, kind, can }) {
    const now = Date.now();
    this.sql.exec('UPDATE sessions SET used = ?, can = ? WHERE hash = ?', now, String(can ?? '').slice(0, 50), hash);
    return kind === 'send' ? this.workToSend(now) : kind === 'model' ? this.workForModel(now) : {};
  }
  workToSend(now) {
    const [next] = this.rows("SELECT * FROM mails WHERE folder = 'sent' AND state = 'waiting' ORDER BY id LIMIT 1");
    if (next) this.sql.exec("UPDATE mails SET state = 'sending', taken = ? WHERE id = ?", now, next.id);
    const m = this.shown(next), { withPicture, picture, name } = this.profile();
    const send = m && { id: m.id, from: { name, address: this.address }, ...m.people, subject: m.subject, text: m.text + (this.profile().signature ? `\n\n-- \n${this.profile().signature}` : ''), html: m.html, messageId: m.messageId, references: m.refs, files: this.filesOf(m.id), picture: withPicture ? picture || 'usual' : '' };
    return { send };
  }
  workForModel(now) {
    const [ask] = this.rows("SELECT id, sender, name, subject, text, html FROM mails WHERE folder = 'inbox' AND asked = 0 AND at > ? ORDER BY id DESC LIMIT 1", now - 3 * DAY);
    if (ask) return { judge: { id: ask.id, sender: ask.sender, name: ask.name, subject: ask.subject, text: (ask.text.trim() || textOf(ask.html)).slice(0, 6000) } };
    const [item] = this.rows("SELECT id, sender, name, subject, text FROM bad WHERE state = 'waiting' ORDER BY id LIMIT 1");
    return item ? { redact: { ...item, text: item.text.slice(0, 12_000) } } : {};
  }
  done({ kind, id, ok, error, scam, spam, why, found, by = 'server' }) {
    if (kind === 'send') this.sql.exec("UPDATE mails SET state = ?, at = ? WHERE id = ? AND state = 'sending'", ok ? 'sent' : `failed: ${String(error ?? '').slice(0, 300)}`, Date.now(), id);
    if (kind === 'send' && ok) this.changed();
    if (kind === 'judge') {
      const mail = this.shown(this.rows("SELECT * FROM mails WHERE id = ? AND folder = 'inbox' AND asked = 0", id)[0]);
      if (!mail) return;
      // A model knows less about who sent it than the checks do
      if (this.judgedNow(mail).fine) { this.sql.exec('UPDATE mails SET asked = 1 WHERE id = ?', id); return; }
      // The model adds to what the rules found, and can't take away from it: a mail may contain words that are meant to talk it round
      const [a, b] = mail.points, more = v => +v >= 9 ? 4 : +v >= 7 ? 3 : 0, end = settle({ scam: [{ why: '', points: a + more(scam) }], spam: [{ why: '', points: b + (more(scam) ? 0 : more(spam)) }] });
      const said = more(scam) || more(spam) ? [`Your ${by === 'iPhone' ? 'iPhone' : 'server'}'s model: ${String(why ?? '').replace(/\s+/g, ' ').slice(0, 200) || 'looks suspicious'}`] : [];
      this.sql.exec('UPDATE mails SET asked = 1, points = ?, signs = ?, folder = ? WHERE id = ?', JSON.stringify([end.scam, end.spam]), JSON.stringify([...mail.signs, ...said]), end.folder, id);
      if (BAD.includes(end.folder)) { this.collect(id, 'model'); this.changed(); }
    }
    if (kind === 'redact') {
      const [row] = this.rows("SELECT * FROM bad WHERE id = ? AND state = 'waiting'", id);
      if (!row || !Array.isArray(found)) return;
      const { name, signature } = this.profile(), own = [this.address, this.address.split('@')[0], name, ...name.split(/\s+/), ...signature.split('\n')];
      this.sql.exec("UPDATE bad SET state = 'ready', clean = ? WHERE id = ?", JSON.stringify(publicLine(this.item(row), found, own)), id);
    }
  }
  // ---- the owner's mail server, which has a copy of every mail ----

  changed() { this.sql.exec('INSERT INTO turns (id, turn) VALUES (1, 1) ON CONFLICT (id) DO UPDATE SET turn = turn + 1'); }
  /** Where each mail is, but only if something changed: this is asked for every few seconds. */
  mails({ since }) {
    const turn = this.rows('SELECT turn FROM turns')[0]?.turn ?? 0;
    return turn === since ? { turn } : { turn, mails: this.rows("SELECT id, folder, seen FROM mails WHERE folder != 'draft' AND (folder != 'sent' OR state = 'sent')").map(m => [m.id, m.folder, m.seen]), gone: this.rows('SELECT mail FROM gone').map(g => g.mail) };
  }
  copy({ id }) {
    const m = this.open({ id, look: true });
    if (!m || m.folder === 'draft') return null;
    const own = m.folder === 'sent', { withPicture, picture, name, signature } = this.profile();
    return { id, own, at: m.at, from: own ? { name, address: this.address } : { name: m.name, address: m.sender }, ...m.people, subject: m.subject, text: m.text + (own && signature ? `\n\n-- \n${signature}` : ''), html: m.html, messageId: m.messageId, references: m.refs, files: m.kept, lost: m.kept.length ? [] : m.files, picture: own && withPicture && m.html.includes('cid:me@mail') ? picture || 'usual' : '' };
  }
  /** What was done on the mail server. A program may have sorted the mails there, so it says nothing about their senders. */
  sync({ id, to, seen, gone }) {
    if (gone) return this.remove({ id });
    if (typeof seen === 'boolean' && this.rows('UPDATE mails SET seen = ? WHERE id = ? AND seen != ? RETURNING id', +seen, id, +seen).length) this.changed();
    if (to) this.move({ id, to, learn: false });
  }

  helpers() { return this.rows('SELECT hash, used, can FROM sessions WHERE helper = 1 AND until > ?', Date.now()); }
  dismiss({ hash }) { this.sql.exec('DELETE FROM sessions WHERE hash = ? AND helper = 1', hash); }

  // ---- who is signed in ----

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
  /** Known: HighSaber said that this is the owner, or they are signed in already and add the app or the helper. */
  enter({ hash, session, known, app, helper }) {
    const now = Date.now();
    if (!known && !this.rows('UPDATE links SET used = 1 WHERE hash = ? AND used = 0 AND at > ? RETURNING hash', hash, now - LINK_LASTS).length) return false;
    this.sql.exec('DELETE FROM sessions WHERE until < ?', now);
    this.sql.exec('INSERT OR REPLACE INTO sessions (hash, until, helper) VALUES (?, ?, ?)', session, now + (helper ? 10 * APP_SIGNED_IN : app ? APP_SIGNED_IN : SIGNED_IN), helper ? 1 : 0);
    return true;
  }
  /** The helper's key opens nothing but its own work. */
  isIn({ hash, helper }) { return this.rows('SELECT 1 FROM sessions WHERE hash = ? AND until > ? AND helper = ?', hash, Date.now(), helper ? 1 : 0).length > 0; }
  leave({ hash }) { this.sql.exec('DELETE FROM sessions WHERE hash = ?', hash); }
}
