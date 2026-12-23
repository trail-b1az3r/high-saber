// Stands in front of the pages of a HighSaber that has two servers (docs/HOSTING.md). While neither of them is connected, Cloudflare answers with
// error 1033. When the other server is about to take over, visitors get a page that says so and until when. Otherwise they see Cloudflare's own error.

/** Cloudflare's status when no server is connected to the address. */
const GONE = 530;
/** For how long after the promised time the page still says that it is about to be done. */
const LATE = 120_000;

const seconds = n => n * 1000;
const wait = moves => ({ moving: moves.moving, seconds: moves.moving ? Math.max(0, Math.ceil((moves.until - Date.now()) / 1000)) : 0 });
const json = body => Response.json(body, { headers: { 'Cache-Control': 'no-store' } });

/** Remembers whether the other server is ready, and since when none is there. */
export class Moves {
  constructor(state) { this.storage = state.storage; }

  async fetch(request) {
    const { kind, host, ready, takes } = await request.json(), now = Date.now();
    if (kind === 'here') {
      await this.storage.put({ ready, takes });
      await this.storage.delete('since');
      return json({ moving: false });
    }
    let since = await this.storage.get('since');
    if (!since) {
      since = now;
      await this.storage.put({ since, host });
      await this.storage.setAlarm(now + seconds(15));
    }
    const until = since + seconds(await this.storage.get('takes') ?? 90);
    return json({ moving: await this.storage.get('ready') === true && now < until + LATE, until });
  }

  /** Looks for the end by itself, so the next time counts from its own start. */
  async alarm() {
    const since = await this.storage.get('since');
    if (!since) return;
    const { status, ...found } = await ask(await this.storage.get('host'));
    if (status !== GONE) {
      if (found.takes) await this.storage.put(found);
      await this.storage.delete('since');
    } else await this.storage.setAlarm(Date.now() + seconds(Date.now() - since < seconds(600) ? 15 : 300));
  }
}

/** What the server that leads says about the other one. Asked from here, it goes to the server and not through this program again. */
async function ask(host) {
  const answer = await fetch(`https://${host}/api/moving`, { cf: { cacheTtl: 0 } });
  const { ready, seconds: takes } = answer.ok ? await answer.json().catch(() => ({})) : {};
  return { status: answer.status, ready: ready === true, takes: Number(takes) || 0 };
}

async function tell(env, body) {
  const answer = await env.MOVES.get(env.MOVES.idFromName('highsaber')).fetch('https://moves/', { method: 'POST', body: JSON.stringify(body) });
  return answer.json();
}

let known = '', knownAt = 0;

export default {
  async fetch(request, env, context) {
    context.passThroughOnException();
    const { hostname, pathname } = new URL(request.url);
    if (pathname === '/moving') {
      const { status, ready, takes } = await ask(hostname);
      if (status === GONE) return json(wait(await tell(env, { kind: 'gone', host: hostname })));
      // The server asks every minute. Only news is written down
      const now = `${ready} ${takes}`;
      if (takes && (now !== known || Date.now() - knownAt > seconds(900))) { await tell(env, { kind: 'here', ready, takes }); known = now; knownAt = Date.now(); }
      return json({ moving: false, seconds: 0 });
    }
    const answer = await fetch(request);
    if (answer.status !== GONE) return answer;
    const moves = await tell(env, { kind: 'gone', host: hostname });
    if (!moves.moving) return answer;
    return new Response(page(wait(moves).seconds), { status: 503, headers: { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store', 'Retry-After': '10' } });
  },
};

const page = left => `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex">
<title>Changing server | HighSaber</title>
<style>
  :root { color-scheme: dark; }
  body { margin: 0; min-height: 100vh; display: grid; place-content: center; padding: 24px; box-sizing: border-box; background: #121014; color: #f3f0f5; font: 400 16px/1.5 Saira, system-ui, sans-serif; }
  main { max-width: 460px; }
  h1 { margin: 0 0 8px; font-size: 32px; line-height: 1.15; }
  p { margin: 0 0 20px; color: #aaa3b2; }
  strong { color: #f3f0f5; font-variant-numeric: tabular-nums; }
  .track { height: 6px; border-radius: 3px; background: #37323e; overflow: hidden; }
  .done { height: 100%; width: 0; background: #ff3df2; transition: width 1s linear; }
  @media (prefers-reduced-motion: reduce) { .done { transition: none; } }
</style>
</head>
<body>
<main>
<h1>Changing server</h1>
<p>HighSaber is moving to its other server. Your scores and replays are safe, and headsets send new ones a little later.</p>
<p role="status" id="left"></p>
<div class="track" aria-hidden="true"><div class="done" id="done"></div></div>
</main>
<script>
let end = Date.now() + ${left} * 1000;
const all = Math.max(90, ${left}), text = document.getElementById('left'), done = document.getElementById('done');
const at = () => new Date(end).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit', second: '2-digit' });
function show() {
  const left = Math.ceil((end - Date.now()) / 1000);
  text.innerHTML = left > 0 ? 'Back in about <strong>' + (left >= 60 ? Math.floor(left / 60) + ' min ' + left % 60 + ' s' : left + ' s') + '</strong>, at ' + at() + '.' : 'It should be back any moment. This page opens HighSaber by itself.';
  done.style.width = Math.min(100, Math.max(0, 100 - left / all * 100)) + '%';
}
async function look() {
  try {
    const answer = await fetch('/moving', { cache: 'no-store' }), now = await answer.json();
    if (!now.moving) { location.reload(); return; }
    end = Date.now() + now.seconds * 1000;
  } catch { }
}
show(); setInterval(show, 1000); setInterval(look, 5000);
</script>
</body>
</html>`;
