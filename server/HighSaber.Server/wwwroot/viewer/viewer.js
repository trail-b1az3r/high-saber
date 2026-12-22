// Starts ArcViewer inside HighSaber. Needs the names Unity's loader and ArcViewer's scripts look for.
'use strict';
const loading = document.getElementById('loading'), progress = document.getElementById('progress'), message = document.getElementById('message');
const fail = text => { progress.hidden = true; message.textContent = text; loading.hidden = false; };

const id = /^\d+$/.test(new URLSearchParams(location.search).get('score') ?? '') ? new URLSearchParams(location.search).get('score') : null;
const score = id && window.fetch(`/api/scores/${id}`).then(r => r.ok ? r.json() : null).then(found => found?.score).catch(() => null);

// ArcViewer asks BeatLeader who played and which leaderboard it is. Here HighSaber knows both, and nobody else is asked
const beatLeader = 'https://api.beatleader.com/', network = window.fetch.bind(window);
const reply = body => new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } });
window.fetch = async (request, options) => {
  const url = String(request?.url ?? request), own = await score;
  if (!own || !url.startsWith(beatLeader)) return network(request, options);
  if (url.startsWith(beatLeader + 'player/')) return reply({ id: String(own.playerId), // Its text understands tags like <size>, so a name mustn't have any
    name: own.playerName.replaceAll('<', '‹'), avatar: beatLeader + 'avatar' });
  if (url.startsWith(beatLeader + 'leaderboards/hash/')) return reply({ leaderboards: [{ id: 'highsaber', difficulty: { difficultyName: own.difficulty, modeName: own.mode } }] });
  if (url === beatLeader + 'avatar') return new Response(await picture(own), { headers: { 'Content-Type': 'image/png' } });
  return network(request, options);
};
// The player's picture, or the first letter of the name
async function picture({ playerId, playerName: name }) {
  const canvas = Object.assign(document.createElement('canvas'), { width: 128, height: 128 }), c = canvas.getContext('2d');
  const own = await network(`/api/players/${playerId}/picture`).then(r => r.ok ? r.blob() : null).then(b => b && createImageBitmap(b)).catch(() => null);
  if (own) {
    const side = Math.min(own.width, own.height);
    c.drawImage(own, (own.width - side) / 2, (own.height - side) / 2, side, side, 0, 0, 128, 128);
    return new Promise(done => canvas.toBlob(done));
  }
  c.fillStyle = '#4a3a8c'; c.fillRect(0, 0, 128, 128);
  c.fillStyle = '#f1eeff'; c.font = '700 76px Saira, sans-serif'; c.textAlign = 'center'; c.textBaseline = 'middle'; c.fillText([...name.trim()][0]?.toUpperCase() ?? '?', 64, 70);
  return new Promise(done => canvas.toBlob(done));
}

// The same for its links and its Share button, which would lead to pages that don't know this score
const watch = text => {
  if (typeof text !== 'string' || !id || !text.startsWith('https://allpoland.github.io/ArcViewer/')) return text;
  const at = new URL(text).searchParams.get('t');
  return `${location.origin}/#/watch/${id}${at ? '?t=' + encodeURIComponent(at) : ''}`;
};
const setData = DataTransfer.prototype.setData; DataTransfer.prototype.setData = function (type, text) { return setData.call(this, type, watch(text)); };
if (navigator.clipboard) { const write = navigator.clipboard.writeText.bind(navigator.clipboard); navigator.clipboard.writeText = text => write(watch(text)); }
let known = null; score?.then(found => { known = found; });
const openPage = window.open.bind(window);
window.open = (url, ...rest) => {
  if (known && String(url).startsWith('https://beatleader.com/u/')) url = '/#/player/' + known.playerId;
  else if (known && String(url).startsWith('https://beatleader.com/leaderboard/')) url = `/#/map/${known.hash}/${known.mode}/${known.difficulty}`;
  return openPage(url, ...rest);
};

// Also read by ArcViewer, which decodes the song itself on Safari
var isSafari = /^((?!chrome|android).)*safari/i.test(navigator.userAgent);
var gameInstance = null;
// Called by ArcViewer's fullscreen button
function ToggleFullscreen() {
  if (!document.fullscreenEnabled) return;
  if (document.fullscreenElement) document.exitFullscreen(); else document.documentElement.requestFullscreen({ keyboardLock: 'browser' }).catch(() => {});
}
addEventListener('keydown', e => { if (e.code === 'F11') { e.preventDefault(); ToggleFullscreen(); } });
document.addEventListener('fullscreenchange', () => { if (!document.fullscreenElement) gameInstance?.SendMessage('FullScreenButton', 'UpdateButton', 0); });

// ArcViewer keeps its settings in this browser. It asks about flashing lights once: this tells whether that was answered, and how
function lights() {
  const unknown = { answered: false, calm: false };
  return new Promise(done => {
    const open = indexedDB.open('/idbfs');
    open.onerror = () => done(unknown);
    // Nothing there yet. Unity has to make it itself
    open.onupgradeneeded = () => { open.transaction.abort(); done(unknown); };
    open.onsuccess = () => {
      const db = open.result, finish = found => { db.close(); done(found); };
      if (!db.objectStoreNames.contains('FILE_DATA')) return finish(unknown);
      const cursor = db.transaction('FILE_DATA').objectStore('FILE_DATA').openCursor();
      cursor.onerror = () => finish(unknown);
      cursor.onsuccess = () => {
        const at = cursor.result;
        if (!at) return finish(unknown);
        if (String(at.key).endsWith('/PlayerPrefs') && at.value.contents) {
          // Each name is followed by a mark for whole numbers and the number
          const text = String.fromCharCode(...at.value.contents), set = /staticlights\xfe([\0-\xff])/.exec(text);
          return finish({ answered: text.includes('staticlightswarningacknowledged'), calm: set?.[1] === '\x01' });
        }
        at.continue();
      };
    };
  }).catch(() => ({ answered: false, calm: false }));
}

/** Whether sound may start without another tap. iPhones want one in this very page. */
async function canPlay() {
  const Sound = window.AudioContext ?? window.webkitAudioContext;
  if (!Sound) return true;
  const sound = new Sound();
  await Promise.race([sound.resume().catch(() => {}), new Promise(done => setTimeout(done, 400))]);
  const running = sound.state === 'running';
  sound.close();
  return running;
}

/** Waits for a tap. The answer is "calm" for no flashing lights. */
function ask(first) {
  const box = document.getElementById('ask');
  document.getElementById('flashing').hidden = document.getElementById('calm').hidden = !first;
  progress.hidden = message.hidden = true; box.hidden = false;
  return new Promise(done => box.addEventListener('click', e => {
    if (!e.target.value) return;
    progress.hidden = message.hidden = false; box.hidden = true; done(e.target.value);
  }));
}

async function start() {
  if (typeof createUnityInstance !== 'function') return fail('The replay viewer isn\'t there yet. Reload this page in a minute.');
  const before = await lights(), first = !before.answered, choice = first || !await canPlay() ? await ask(first) : 'watch';
  try {
    gameInstance = await createUnityInstance(document.getElementById('unity-canvas'), {
      dataUrl: 'Build/ArcViewer.data', frameworkUrl: 'Build/ArcViewer.framework.js', codeUrl: 'Build/ArcViewer.wasm', streamingAssetsUrl: 'StreamingAssets',
      companyName: 'AllPolanDev', productName: 'ArcViewer', productVersion: '0.8.1',
      // Problems in one replay shouldn't take the page over with a dialog
      showBanner: (text, kind) => kind === 'error' ? fail(text) : console.warn(text),
    }, value => { progress.value = value; });
  } catch (error) { return fail('The replay viewer could not start: ' + error); }
  if (first) {
    // The question was answered here, so ArcViewer's own window and the note after it can go
    // The switch for calm lights is in that window, so it has to be open first
    gameInstance.SendMessage('StaticLightsWarningPanel', 'ShowPanel');
    if ((choice === 'calm') !== before.calm) gameInstance.SendMessage('StaticLightsToggle', 'InternalToggle');
    gameInstance.SendMessage('StaticLightsWarningPanel', 'ClosePanel');
    gameInstance.SendMessage('DialogueBox(Clone)', 'Close');
  }
  loading.hidden = true; window.focus();
}
start();
