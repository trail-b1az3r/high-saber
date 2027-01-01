// HyperViewer: shows a replay or a map in the browser, with what Vivify maps bring in their bundles.
// ?score=12 plays a replay, ?map=hash&mode=Standard&difficulty=9 a map. &t=30 starts there. &renderer=webgl leaves WebGPU out.
import { Avatar } from './avatar.js';
import { Bases } from './bases.js';
import { Events } from './events.js';
import { Game } from './game.js';
import { openGpu } from './gpu.js';
import { follow, learn } from './human.js';
import { readInstinct } from './instinct.js';
import { Lights } from './lights.js';
import { mapFiles } from './load.js';
import { readMap } from './map.js';
import { facing, lens, rotate, times, viewFrom } from './math.js';
import { Numbers, numbersOf } from './numbers.js';
import { Ahead } from './ahead.js';
import { ready } from './picture.js';
import { posesAt, readReplay } from './replay.js';
import { scoreboard } from './play.js';
import { Qounters, clock } from './qounters.js';
import { Assets } from './scene.js';
import { Scenery } from './scenery.js';
import { Shapes } from './shapes.js';
import { Sound } from './sound.js';
import { Stage } from './stage.js';
import { Bundle } from './unity.js';
import { live, slerp } from './values.js';
import { Films } from './film.js';
import { canRender, render } from './render.js';
import { HEADSETS, headsetOf, loadHeadset } from './headsets.js';
import { loadEnvironment } from './arcviewer/environment.js';
import { colorsFor } from './stages.js';
import { openReplay } from '../replay.js';

// Filming: the server steps through the replay a picture at a time, for a video
const filming = new URLSearchParams(location.search).has('film');
// Rendering: the same, for a video made here
let filmTime = 0, rendering = false;
const $ = id => document.getElementById(id), query = new URLSearchParams(location.search), store = {
  // Private windows can refuse this
  get(name) { try { return localStorage.getItem('hyperviewer-' + name); } catch { return null; } },
  set(name, value) { try { localStorage.setItem('hyperviewer-' + name, value); } catch { /* Then it is asked again */ } },
};
const say = text => { $('message').textContent = text; };
const fail = error => { console.error(error); $('ask').hidden = $('progress').hidden = true; $('message').hidden = $('loading').hidden = false; say(error?.message ?? String(error)); };
const note = text => { $('note').textContent = text; $('note').hidden = !text; };
const breathe = () => new Promise(done => setTimeout(done));

async function ask(path) {
  const response = await fetch('/api' + path), body = await response.json().catch(() => null);
  if (!response.ok) throw new Error(body?.error ?? 'HighSaber can\'t be reached. Try again in a moment.');
  return body;
}

/** Everything that has to be downloaded. */
async function gather() {
  const id = /^\d+$/.test(query.get('score') ?? '') ? query.get('score') : null;
  let what = { hash: query.get('map') ?? '', mode: query.get('mode') ?? 'Standard', difficulty: query.get('difficulty') ?? '' }, score = null;
  if (id) { ({ score } = await ask('/scores/' + id)); what = score; }
  if (!what.hash) throw new Error('There is nothing to show. Open a replay or a map from HighSaber.');
  const where = `/maps/${encodeURIComponent(what.hash)}/${encodeURIComponent(what.mode)}/${encodeURIComponent(what.difficulty)}/scene`;
  const recording = async () => {
    const url = await openReplay(id);
    try { return readReplay(await (await fetch(url)).arrayBuffer()); } finally { URL.revokeObjectURL(url); }
  };
  // The server has to have the map first
  // Without what was learnt, the habits play on their own
  const numbers = name => fetch(new URL(name, import.meta.url)).then(r => r.ok ? r.arrayBuffer() : Promise.reject(new Error(String(r.status)))).then(readInstinct);
  // Players with much pp watch a larger network play
  if (!id) await Promise.all([ask('/habits').then(learn, () => {}), ask('/plus').then(r => r.plus, () => false).then(plus => plus ? numbers('instinct-plus.bin').catch(() => numbers('instinct.bin')) : numbers('instinct.bin')).then(follow).catch(e => console.warn('The preview is played by habit alone:', e))]);
  const scene = await ask(id ? `/scores/${id}/scene` : where), megabytes = v => (v / 1048576).toFixed(1);
  // Songs from the game aren't here. What the server read from the replay is enough to show the notes
  what.own = !/^[0-9a-f]{40}$/i.test(what.hash);
  const stub = new Map([['info.dat', async () => new TextEncoder().encode('{}')]]);
  const [files, replay] = await Promise.all([what.own ? stub : mapFiles(what.hash, (got, size) => { $('progress').value = size ? got / size : 0; say(`Downloading the map, ${megabytes(got)}${size ? ' of ' + megabytes(size) : ''} MB`); }), id ? recording() : null]);
  return { what, score, scene, files, replay };
}

async function build({ what, scene, files, replay }, renderer) {
  $('picture').replaceChildren(Object.assign(document.createElement('canvas'), { id: 'canvas' }));
  size($('canvas'));
  $('progress').removeAttribute('value');
  say('Reading the map…');
  await breathe();
  const gpu = await openGpu($('canvas'), renderer), stage = new Stage(gpu), shapes = new Shapes(gpu), map = await readMap(files, scene, { mode: what.mode, difficulty: what.difficulty }, replay);
  // ArcViewer's notes and walls. Without them, its own
  await shapes.arcviewer().catch(e => console.warn('ArcViewer\'s notes aren\'t here:', e));
  map.lights.colors = colorsFor(map.environment, map.lights.colors, scene.played);
  let assets = null;
  if (map.bundle && map.special) {
    say('Reading the map\'s own things…');
    await breathe();
    try { await ready(); assets = new Assets(new Bundle(await map.bundle()), gpu); } catch (error) { console.warn(error); map.problems.add('This map\'s own things can\'t be shown: ' + error.message); }
  }
  // Without its bundle, the map's prefabs and effects have nothing to show
  const custom = assets ? map.custom : { ...map.custom, customEvents: map.custom.customEvents?.filter(e => ['AnimateTrack', 'AssignPathAnimation', 'AssignTrackParent', 'AssignPlayerToTrack'].includes(e.t)) };
  const bases = new Bases(map.clock, map.lights.colors, replay), events = new Events(custom, map.clock, assets), game = new Game({ map, replay, shapes, events, assets, sabers: scene.sabers, tricks: scene.tricks }), lights = new Lights(map.lights, scene.played, map.bpm, map.environment), scenery = new Scenery(shapes, custom, events, lights, map.bare ? map.environment : null);
  // A map that brings its own scenery, or takes the game's away, stands alone
  const alone = map.bare || Boolean(assets) && !events.empty;
  const place = alone ? null : await loadEnvironment(gpu, shapes, map.environment, lights, map.hidden).catch(e => { console.warn('ArcViewer\'s environment isn\'t here:', e); return null; });
  if (assets) {
    const { wanted } = events;
    assets.depths.push(...events.depths);
    let since = performance.now();
    for (let i = 0; i < wanted.length; i++) {
      assets.warm(wanted[i]);
      if (performance.now() - since > 40) { $('progress').value = i / wanted.length; await breathe(); since = performance.now(); }
    }
  }
  stage.glow = assets && !events.empty ? 0 : .8;
  stage.ownGlow = stage.glow;
  stage.game = stage.glow > 0;
  stage.deep = Boolean(events?.deep);
  return { gpu, stage, bases, films: new Films(gpu), shapes, map, assets, events, game, lights, scenery, place, own: Boolean(assets) && !events.empty, canvas: gpu.canvas };
}

let detail = 1, realistic = false;
function size(canvas) {
  // Realistic: every pixel the screen has, up to twice the page's
  const sharp = Math.min(devicePixelRatio || 1, realistic ? 2 : 1.5) * detail, width = Math.max(2, Math.round($('picture').clientWidth * sharp)), height = Math.max(2, Math.round($('picture').clientHeight * sharp));
  if (canvas.width !== width || canvas.height !== height) { canvas.width = width; canvas.height = height; }
}

/** From the player's eyes, about as tall a view as a Quest's, so that what they saw of themselves looking down is in the picture: at 80 degrees the chest wasn't. */
let firstPersonFov = 90;

/** Where it is seen from. */
function eyeAt(kind, player, replay, time) {
  if (kind === 'behind') return { position: [0, 2.5, -2.6], rotation: facing([0, -.16, 1]), angle: 70 };
  if (kind === 'side') return { position: [3.2, 2.2, -1.4], rotation: facing([-.75, -.2, 1]), angle: 70 };
  if (!replay) return { ...player.at(time).head, angle: firstPersonFov };
  // A head shakes more than a screen can take, so this is where it was on average
  let position = [0, 0, 0], rotation = null;
  const steps = 9;
  for (let i = 0; i < steps; i++) { const { head } = posesAt(replay, time + (i / (steps - 1) - .5) * .24); position = position.map((v, k) => v + head.position[k] / steps); rotation = rotation ? slerp(rotation, head.rotation, 1 / (i + 1)) : head.rotation; }
  return { position, rotation: facing(rotate(rotation, [0, 0, 1])), angle: firstPersonFov };
}

const icons = { play: 'M7 4l13 8-13 8z', pause: 'M6 4h4v16H6zM14 4h4v16h-4z', full: 'M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5', back: 'M9 4v5H4M20 9h-5V4M15 20v-5h5M4 15h5v5' };

async function start() {
  const Context = window.AudioContext ?? window.webkitAudioContext, context = new Context(), known = store.get('lights');
  // A copied link can bring its own lights, as all of its settings. Settings that come with a link aren't kept for the next replay
  let calm = (query.get('lights') ?? known) === 'calm' && !filming;
  // The map is on its way while the question is on the screen
  const coming = gather();
  coming.catch(() => {});
  const running = await Promise.race([context.resume().then(() => context.state === 'running'), new Promise(done => setTimeout(done, 300, false))]).catch(() => false);
  if (!filming && (!known || !running)) {
    $('flashing').hidden = $('ask').querySelector('[value=calm]').hidden = Boolean(known);
    $('progress').hidden = $('message').hidden = true;
    $('ask').hidden = false;
    const answer = await new Promise(done => $('ask').addEventListener('click', e => { if (e.target.value) { context.resume(); done(e.target.value); } }));
    if (!known) { calm = answer === 'calm'; store.set('lights', calm ? 'calm' : 'all'); }
    $('ask').hidden = true;
    $('progress').hidden = $('message').hidden = false;
  }
  const got = await coming, { score, replay, files } = got;
  let shown = await build(got, query.get('renderer') ?? undefined);
  const { map, game } = shown, sound = new Sound(context, game.cuts), end = Math.max(0, ...game.objects.map(o => o.time)) + 2;
  // A replay's map files may not contain its song (especially official OST maps).
  // Ask HighSaber for the audio whenever the map bundle has no song, regardless of
  // whether its ID looks like a BeatSaver hash or a game-song ID.
  if (!map.song) map.song = async () => {
    const response = await fetch('/api/maps/' + encodeURIComponent(got.what.hash) + '/audio');
    if (!response.ok) {
      console.warn('HighSaber could not supply replay audio:', response.status, await response.text().catch(() => ''));
      return null;
    }
    const bytes = new Uint8Array(await response.arrayBuffer());
    if (!bytes.length) { console.warn('HighSaber supplied an empty replay audio file.'); return null; }
    return bytes;
  };
  say('Getting the song ready…');
  await breathe();
  const heard = await sound.load(await map.song?.(), end);
  const partial = got.what.own && !score ? 'Made from a recorded run, so walls and bombs aren\'t shown. ' : '';
  if (partial) note(partial + (heard ? '' : 'The song isn\'t on this HighSaber server.'));
  else if (!heard) note(got.what.own ? 'OST audio is not installed on this HighSaber server.' : 'This browser can\'t play the song of this map.');
  else if (calm && shown.own) note('This map brings its own scenery, which can still flash with calm lights.');
  else if (map.problems.size) note([...map.problems][0]);
  setTimeout(note, 8000, '');

  // ---- the page ----
  // Nobody played a preview: there it is what the made-up player would have got
  const played = replay ?? { notes: game.cutsMade, walls: [] }, qounters = new Qounters($, scoreboard(played), got.scene.pp, sound.length, score?.accuracy), numbers = new Numbers($('numbers'), numbersOf(played.notes));
  shown.bases.play(game, qounters, played.notes, sound.length);
  const mods = replay?.info.modifiers?.replaceAll(',', ' ');
  $('who').textContent = score ? `${score.playerName}, ${score.song}${mods ? ` · ${mods}` : ''}` : `${map.info._songName ?? map.info.song?.title ?? got.scene.song ?? 'Map'}, preview`;
  $('who').hidden = $('controls').hidden = false;
  // Shown on another site: a way to the replay on HighSaber, where there is more about it
  if (query.has('embed')) { $('home').href = `/#/${score ? 'score/' + score.id : 'maps'}`; $('home').hidden = false; }
  for (const id of ['hits', 'counters']) { $(id).checked = (query.get(id) ?? store.get(id)) !== 'off'; $(id).onchange = () => { store.set(id, $(id).checked ? 'on' : 'off'); $('qounters').hidden = !$('counters').checked; }; }
  $('qounters').hidden = !$('counters').checked;
  // A screen in the corner, from outside only: the notes that are coming, flat, or what the player saw
  const ahead = new Ahead($('ahead'), game);
  $('inset').value = query.get('corner') ?? store.get('corner') ?? 'none';
  if (!$('inset').value) $('inset').value = 'none';
  const corner = () => $('camera').value === 'player' ? 'none' : $('inset').value;
  const cornered = () => { $('cornered').hidden = $('camera').value === 'player'; const kind = corner(); $('cornerbox').hidden = kind === 'none'; document.body.classList.toggle('cornered', kind !== 'none'); $('cornerbox').classList.toggle('eyes', kind === 'eyes'); $('ahead').hidden = kind !== 'ahead'; if (kind !== 'ahead') ahead.clear(); };
  $('inset').onchange = () => { store.set('corner', $('inset').value); cornered(); };
  // Where the box is, as shares of the picture from its lower left corner
  const boxed = (box = $('cornerbox')) => { const all = $('picture').getBoundingClientRect(), r = box.getBoundingClientRect(), x = r.left + box.clientLeft - all.left, y = r.top + box.clientTop - all.top; return all.width && all.height ? [x / all.width, 1 - (y + box.clientHeight) / all.height, box.clientWidth / all.width, box.clientHeight / all.height] : null; };
  // Graphics: simple, or closer to the game with glow, film-like colours, game-like notes and walls, and full resolution. Advanced+ is realistic with avatars whose whole bodies have weight, jump and walk
  const graphics = () => { realistic = $('graphics').value !== 'simple'; shown.stage.realistic = realistic; shown.stage.glow = realistic ? Math.max(shown.stage.ownGlow, shown.own ? .4 : .8) : shown.stage.ownGlow; if (game.avatar && game.avatar.physics !== realistic) game.avatar.physics = realistic; if (game.avatar) game.avatar.advanced = $('graphics').value === 'advanced'; };
  $('graphics').value = query.get('graphics') ?? store.get('graphics') ?? 'simple';
  if (!$('graphics').value) $('graphics').value = 'simple';
  $('graphics').onchange = () => { store.set('graphics', $('graphics').value); graphics(); };
  graphics();
  // Mirrors draw much of the picture twice, so they are only there when wanted
  const mirrors = () => { shown.stage.mirrors = $('mirrors').checked; };
  $('mirrors').checked = (query.get('mirrors') ?? store.get('mirrors')) === 'on';
  $('mirrors').onchange = () => { store.set('mirrors', $('mirrors').checked ? 'on' : 'off'); mirrors(); };
  mirrors();
  // The headset is only downloaded once somebody looks from outside
  $('headset').append(...HEADSETS.map(([value, name]) => new Option(name, value)));
  $('headset').value = query.get('headset') ?? store.get('headset') ?? 'own';
  if (!$('headset').value) $('headset').value = 'own';
  // Avatars can be large, so they too wait for somebody who sees them. Signed-in viewers can put one of their own in place of the player's
  const mine = replay && score && !query.has('film') ? await fetch('/api/account/avatars').then(r => r.ok ? r.json() : [], () => []) : [];
  const { avatar: theirs, worn: noted } = got.scene;
  if (noted?.here) $('avatar').options[0].textContent = `The player's: ${noted.name}`;
  // The mod only notes which one it was. Without the file, at least its name
  if (noted && !noted.here) { const missing = new Option(`Worn: ${noted.name} (not uploaded)`, 'missing'); missing.disabled = true; $('avatar').options[0].after(missing); }
  if (!theirs) $('avatar').options[0].remove();
  $('avatar').append(...mine.map(one => new Option(`Yours: ${one.name}`, one.stamp)));
  $('self').hidden = $('dressed').hidden = !theirs && !noted && !mine.length;
  $('avatar').value = (['player', 'none'].includes(query.get('avatar')) ? query.get('avatar') : null) ?? store.get('avatar') ?? 'player';
  if (!$('avatar').value) $('avatar').value = theirs ? 'player' : 'none';
  $('avatar').onchange = () => { store.set('avatar', $('avatar').value); worn(); };
  // As in the game, the player sees their own avatar, chest and all, unless they turned it off
  $('within').checked = (query.get('within') ?? store.get('within')) !== 'off';
  $('torso').checked = (query.get('torso') ?? store.get('torso')) !== 'off';
  // The torso is a choice only for an avatar in first person
  const chest = () => { $('chest').hidden = $('self').hidden || !$('within').checked; };
  $('within').onchange = () => { store.set('within', $('within').checked ? 'on' : 'off'); chest(); worn(); };
  $('torso').onchange = () => { store.set('torso', $('torso').checked ? 'on' : 'off'); worn(); };
  chest();
  const dressed = chosen => {
    const { game, shapes } = shown;
    if (game.dressing?.chosen === chosen) return game.dressing.done;
    game.avatar?.free();
    game.avatar = null;
    const now = game.dressing = { chosen };
    return now.done = (async () => {
      note('Getting the avatar…');
      try {
        const response = await fetch(chosen === 'player' ? `/api/scores/${score.id}/avatar?v=${theirs}` : `/api/account/avatars/${chosen}`);
        if (!response.ok) throw new Error('The avatar can\'t be loaded.');
        const avatar = await Avatar.load(new Uint8Array(await response.arrayBuffer()), shapes);
        // Another one was chosen in the meantime
        if (game.dressing !== now) { avatar.free(); return; }
        avatar.physics = realistic;
        avatar.advanced = $('graphics').value === 'advanced';
        // Those of players with much pp know more about how people stand
        if (got.scene.plus) avatar.plus = await import('./plus.js').then(m => m.PLUS, e => { console.warn(e); return null; });
        if (game.dressing !== now) { avatar.free(); return; }
        avatar.walk(time => game.player.at(time), end);
        game.avatar = avatar;
        note('');
      } catch (error) { console.warn(error); if (game.dressing === now) { note('This avatar can\'t be shown.'); setTimeout(note, 5000, ''); } }
    })();
  };
  const worn = async () => {
    const { game, gpu } = shown, chosen = $('headset').value, name = chosen === 'none' ? null : chosen === 'own' ? headsetOf(replay?.info.headset, score?.hmd) : chosen;
    game.outside = $('camera').value !== 'player';
    // Nobody wears a headset over an avatar's face, unless it is asked for
    game.dressed = $('avatar').value !== 'none';
    game.within = $('within').checked;
    game.torso = $('torso').checked;
    if (game.dressed && (game.outside || game.within)) await dressed($('avatar').value);
    if (chosen === 'own' && game.dressed && game.avatar) { game.headset = game.wears = null; return; }
    if (!name) game.headset = game.wears = null;
    if (!name || !game.outside || game.wears === name) return;
    game.wears = name;
    try { const mesh = gpu.mesh(await loadHeadset(name)); if (game.wears === name) game.headset = mesh; } catch (e) { console.warn('The headset can\'t be shown:', e); }
  };
  $('headset').onchange = () => { store.set('headset', $('headset').value); worn(); };
  $('seek').max = sound.length;
  $('calm').checked = calm;
  $('volume').value = store.get('volume') ?? .7;
  $('camera').value = query.get('camera') ?? store.get('camera') ?? 'player';
  if (!$('camera').value) $('camera').value = 'player';
  const showFov = () => { $('fovControl').hidden = $('camera').value !== 'player'; };
  firstPersonFov = Math.max(60, Math.min(120, Number(query.get('fov') ?? store.get('fov') ?? 90) || 90));
  $('fov').value = firstPersonFov;
  $('fovValue').textContent = `${firstPersonFov}°`;
  $('fov').oninput = () => { firstPersonFov = +$('fov').value; $('fovValue').textContent = `${firstPersonFov}°`; store.set('fov', String(firstPersonFov)); };
  showFov();
  cornered();
  worn();
  sound.volume = +$('volume').value;
  const marks = () => {
    const canvas = $('marks'), sharp = devicePixelRatio || 1, width = canvas.width = Math.round(canvas.clientWidth * sharp), height = canvas.height = Math.round(canvas.clientHeight * sharp), c = canvas.getContext('2d');
    for (const n of replay?.notes ?? []) if (n.event !== 'good') { c.fillStyle = { miss: '#ff8b7a', bad: '#ffd76a', bomb: '#8fc7ff' }[n.event]; c.fillRect(Math.round((8 * sharp) + n.time / sound.length * (width - 16 * sharp)), 0, Math.max(1, 2 * sharp), height * .22); }
  };
  marks();
  const button = () => { $('play').setAttribute('aria-label', sound.playing ? 'Pause' : 'Play'); $('play').querySelector('path').setAttribute('d', sound.playing ? icons.pause : icons.play); };
  const toggle = async () => { if (sound.playing) sound.pause(); else await sound.play(); button(); wake(); };
  let quiet = 0;
  const wake = () => { document.body.classList.remove('quiet'); clearTimeout(quiet); quiet = setTimeout(() => { if (sound.playing) document.body.classList.add('quiet'); }, 2500); };
  for (const kind of ['pointermove', 'pointerdown', 'keydown']) addEventListener(kind, wake);
  $('play').onclick = toggle;
  // While the controls are hidden, a tap brings them back first
  let hidden = false;
  addEventListener('pointerdown', () => { hidden = document.body.classList.contains('quiet'); }, true);
  $('picture').onclick = () => { if (!hidden) toggle(); };
  $('seek').oninput = () => sound.seek(+$('seek').value);
  $('speed').onchange = () => sound.speed(+$('speed').value);
  $('camera').onchange = () => { store.set('camera', $('camera').value); showFov(); cornered(); worn(); };
  $('volume').oninput = () => { sound.volume = +$('volume').value; store.set('volume', $('volume').value); };
  $('calm').onchange = () => { calm = $('calm').checked; if (calm && shown.own) note('This map brings its own scenery, which can still flash with calm lights.'); else note(''); store.set('lights', calm ? 'calm' : 'all'); };
  // iPhones only give videos the whole screen. There HighSaber's page around this one makes it as big as the window
  const around = parent !== window, real = document.fullscreenEnabled ?? document.webkitFullscreenEnabled ?? false;
  let filled = false;
  const element = () => document.fullscreenElement ?? document.webkitFullscreenElement ?? null;
  const named = () => { const on = filled || Boolean(element()); document.documentElement.classList.toggle('whole', on); $('full').title = (on ? 'Leave full screen' : 'Full screen') + ' (F)'; $('full').setAttribute('aria-label', on ? 'Leave full screen' : 'Full screen'); $('full').querySelector('path').setAttribute('d', on ? icons.back : icons.full); };
  const fill = on => { if (!around) return; filled = on; parent.postMessage({ hyperviewer: 'fill', on }, location.origin); named(); };
  const full = async () => {
    if (filled) return fill(false);
    if (element()) return (document.exitFullscreen ?? document.webkitExitFullscreen).call(document);
    const root = document.documentElement;
    try { if (!real) throw new Error('No full screen here'); await (root.requestFullscreen ?? root.webkitRequestFullscreen).call(root); } catch { return fill(true); }
    // Phones are turned by themselves where that is possible
    if (matchMedia('(pointer: coarse)').matches) screen.orientation?.lock?.('landscape').catch(() => {});
  };
  $('full').hidden = !real && !around;
  $('full').onclick = full;
  named();
  for (const kind of ['fullscreenchange', 'webkitfullscreenchange']) document.addEventListener(kind, named);
  addEventListener('pointerdown', e => { if (!$('show').contains(e.target)) $('show').open = false; });
  addEventListener('resize', marks);
  addEventListener('keydown', e => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.code === 'Escape') { if ($('show').open) $('show').open = false; else if (filled) fill(false); return; }
    if (e.target.matches('select')) return;
    if (e.code === 'KeyF') return void full();
    if (e.target.matches('button, summary, input[type=checkbox]')) return;
    if (e.code === 'Space') { e.preventDefault(); toggle(); } else if (e.target.matches('input')) return;
    else if (e.code === 'ArrowLeft' || e.code === 'ArrowRight') sound.seek(sound.time + (e.code === 'ArrowLeft' ? -5 : 5));
  });
  // A page that isn't looked at shouldn't sing
  document.addEventListener('visibilitychange', () => { if (document.hidden) { sound.slept = true; if (sound.playing) sound.pause(); } button(); wake(); });
  addEventListener('pageshow', e => { if (e.persisted) { sound.slept = true; button(); wake(); } });
  sound.onstop = () => { button(); wake(); };

  // ---- every picture ----
  let before = 0, last = -1, slow = 0, seen = 0, busy = false;
  const draw = now => {
    if (busy) return;
    // The game of what is shown now: after the GPU stopped, the picture is made again with a game of its own
    const { stage, events, canvas, assets, gpu, game } = shown, time = filming || rendering ? filmTime : sound.time, delta = Math.min(.1, Math.max(0, time - (last < 0 ? time : last)));
    if (gpu.problem) return again();
    last = time;
    size(canvas);
    if (stage.fit()) events.forget();
    let eye = null;
    const picture = (time, beat, delta, now) => {
      live.time = time;
      const { things, blits, ...more } = events.update(beat, stage.painter);
      eye = game.carried(eyeAt($('camera').value, game.player, replay?.times.length ? replay : null, time), beat);
      game.eye = eye.position;
      // The player's own view in the corner: from inside, without the headset, with the avatar as first person has it
      let inset = null;
      const rect = now && corner() === 'eyes' ? boxed() : null;
      if (rect) {
        const own = game.carried(eyeAt('player', game.player, replay?.times.length ? replay : null, time), beat), outside = game.outside;
        inset = { eye: own, rect, before: () => { game.outside = false; game.eye = own.position; }, after: () => { game.outside = outside; game.eye = eye.position; } };
      }
      if (now) shown.films.show(things, sound.playing ? +$('speed').value : 0);
      // Calm: no effects over the whole picture, which is where the flashing is
      const effects = blits.filter(b => !calm || !b.to.includes('_Main')).map(b => ({ ...b, material: b.asset ? assets?.materialAt(b.asset) : null })).filter(b => b.material || !b.asset);
      // The first reflection probe that is shown, where it is now
      let probe = null;
      for (const thing of things) { const node = thing.nodes?.find(n => n.probe && n.seen); if (node) { const m = node.matrix, o = node.probe.offset; probe = { ...node.probe, id: thing, position: [m[12] + o[0], m[13] + o[1], m[14] + o[2]] }; break; } }
      shown.place?.at(time, calm);
      stage.draw(eye, time, delta, [0, 0, 0, 0], painter => {
        for (const thing of things) { painter.tracks = thing.tracks; painter.add(thing); }
        painter.tracks = [];
        shown.place?.add(painter);
        if (!shown.scenery.empty) shown.scenery.add(painter, time, beat, calm, shown.lights);
        shown.game.add(painter, time, beat, calm);
      }, { ...more, blits: effects, probe, things, place: shown.place, inset });
    };
    // Effects can show a moment from before again. That one is drawn first, also after a jump
    for (const beat of events.missed(map.clock.beat(time))) picture(map.clock.seconds(beat), beat, 0, false);
    picture(time, map.clock.beat(time), delta, true);
    sound.tick();
    if (document.activeElement !== $('seek') || sound.playing) $('seek').value = time;
    $('clock').textContent = `${clock(time)} / ${clock(sound.length)}`;
    if ($('counters').checked) qounters.show(time);
    if (corner() === 'ahead') ahead.draw(time);
    const see = $('hits').checked ? times(lens(eye.angle, canvas.width / canvas.height, .05, 5000), viewFrom(eye.position, eye.rotation)) : null;
    if (see) see.tall = .5 / Math.tan(eye.angle * Math.PI / 360);
    numbers.draw(time, see);
    if (sound.playing && time >= sound.length - .01) { sound.pause(); button(); wake(); }
    // Too much for this device: fewer pixels
    if (!filming && !rendering && before && now - before < 250) { slow += now - before; if (++seen === 90) { if (slow / seen > 26 && detail > .45) detail *= .8; seen = slow = 0; } }
    before = now;
  };
  // ---- a link to this moment, with these settings ----
  $('link').hidden = filming;
  $('link').onclick = async () => {
    const on = id => $(id).checked ? 'on' : 'off', settings = new URLSearchParams({ t: (Math.floor(sound.time * 10) / 10).toString(), camera: $('camera').value, speed: $('speed').value, graphics: $('graphics').value, lights: calm ? 'calm' : 'all', hits: on('hits'), counters: on('counters'), mirrors: on('mirrors'), headset: $('headset').value, fov: String(firstPersonFov), corner: $('inset').value });
    // Others can see the player's avatar or none, never the ones that are yours alone
    if (!$('dressed').hidden && ['player', 'none'].includes($('avatar').value)) { settings.set('avatar', $('avatar').value); settings.set('within', on('within')); settings.set('torso', on('torso')); }
    const link = score ? `${location.origin}/watch/${score.id}?${settings}` : `${location.origin}/hyperviewer/index.html?${new URLSearchParams({ map: query.get('map') ?? '', mode: query.get('mode') ?? '', difficulty: query.get('difficulty') ?? '' })}&${settings}`;
    const copied = await navigator.clipboard?.writeText(link).then(() => true, () => false);
    note(copied ? 'Link copied, with this moment and these settings.' : 'Copy this link: ' + link);
    setTimeout(note, copied ? 3000 : 15000, '');
  };

  // ---- videos of the replay ----
  $('video').hidden = !replay || filming || got.what.own;
  const made = (text, link) => { $('made').replaceChildren(text); if (link) { const a = document.createElement('a'); a.href = link.href; a.textContent = link.text; if (link.file) a.download = link.file; if (link.target) a.target = link.target; $('made').append(' ', a); } };
  const title = (score ? `${score.playerName} ${score.song}` : 'replay').replace(/[^\p{L}\p{N} _-]+/gu, '').trim().slice(0, 80) || 'replay';
  let stop = false, file = null;
  // One moment for a video. When the graphics card is taken away meanwhile, it is drawn again once there is a new one
  const filmed = async time => {
    for (let tries = 1; ; tries++) {
      for (let waits = 0; busy; waits++) { if (waits > 600) throw new Error('This device stopped drawing.'); await new Promise(done => setTimeout(done, 50)); }
      filmTime = time;
      const { gpu } = shown;
      draw(performance.now());
      if (busy) continue;
      try { return gpu.kept ? await gpu.read() : gpu.canvas; } catch (error) { if (tries > 3) throw error; gpu.problem ??= error.message; }
    }
  };
  $('here').onclick = async () => {
    if (rendering) { stop = true; return; }
    if (!canRender()) return made('This browser can\'t make videos. Chrome or Edge on a computer can.');
    const was = sound.time, first = replay.notes.length ? Math.min(...replay.notes.map(n => n.time)) : 0, from = Math.max(0, first - 2), to = Math.max(from + 1, Math.min(sound.length, replay.times.at(-1) ?? sound.length));
    sound.pause(); button();
    rendering = true; stop = false; $('here').textContent = 'Stop making the video'; $('server').disabled = true;
    try {
      shown.gpu.still?.(true);
      const video = await render({ picture: filmed, big: shown.canvas.width >= 1600, over: () => corner() === 'ahead' ? [{ canvas: $('ahead'), rect: boxed() }] : [], from, to, song: sound.song, stopped: () => stop, progress: share => made(`Making the video: ${Math.round(share * 100)}%. Keep this tab in front.`) });
      if (!video) made('Stopped.');
      else { if (file) URL.revokeObjectURL(file); file = URL.createObjectURL(video); made(`Done: 60 fps, ${(video.size / 1e6).toFixed(0)} MB.`, { href: file, text: 'Save the video', file: title + (video.type === 'video/mp4' ? '.mp4' : '.webm') }); $('made').querySelector('a').click(); }
    } catch (error) { console.warn(error); made('The video couldn\'t be made: ' + error.message); }
    finally { shown.gpu.still?.(false); rendering = false; $('here').textContent = 'Make a video on this device'; $('server').disabled = false; await sound.seek(was); }
  };
  // The server makes them for those signed in, as many a month as their pp allow
  const asked = async (method = 'GET') => { const r = await fetch(`/api/scores/${score.id}/clip`, { method }); const body = await r.json().catch(() => ({})); if (!r.ok) throw new Error(body.error ?? (r.status === 401 ? 'Sign in on HighSaber first.' : 'The server didn\'t answer.')); return body; };
  const left = renders => !renders ? '' : renders.month === null ? ' You have no limit.' : ` ${renders.left} of ${renders.month} left this month.`;
  // The page the server's video is watched and saved from, outside this frame. It is kept 6 hours
  const ready = `/artifact/${score?.id}`;
  if (score && replay && !filming) asked().then(({ state, whole, renders }) => {
    $('server').hidden = state === 'off';
    // The owner alone may have the server make copies in other formats
    if (renders?.month === null) for (const kind of ['av2', 'hevc']) fetch(`/api/scores/${score.id}/clip/${kind}`).then(r => r.ok ? r.json() : null, () => null).then(copy => { if (copy && copy.state !== 'off') { $(kind).hidden = false; if (copy.state === 'ready') made(`There is ${kind === 'av2' ? 'an AV2' : 'an HEVC'} copy.`, copyLink(kind)); } });
    if (state === 'ready' && whole) made('HighSaber has a video of it.', { href: ready, text: 'Open the video', target: '_top' });
    else if (renders) made(left(renders).trim());
  }, () => {});
  let watching = 0;
  $('server').onclick = async () => {
    try {
      const { state, whole, renders } = await asked('POST');
      if (state === 'ready' && whole) return made('Ready.' + left(renders), { href: ready, text: 'Open the video', target: '_top' });
      if (state === 'busy') return made('The server has many videos to make. Try again in a while, or make it on this device.');
      if (state === 'off') return made('This server can\'t make videos now. You can make it on this device.');
      made('The server is making it. It can take a while; you can leave this page.' + left(renders));
      clearInterval(watching);
      watching = setInterval(async () => {
        const now = await asked().catch(() => null);
        if (now?.state === 'ready' && now.whole) { clearInterval(watching); made('Ready.' + left(now.renders), { href: ready, text: 'Open the video', target: '_top' }); }
        else if (now?.state === 'failed') { clearInterval(watching); made('The server couldn\'t make it. You can make it on this device.'); }
      }, 15000);
    } catch (error) { made(error.message); }
  };

  // Copies for the owner, made from the whole video: AV2 by SVT-AV2, which is slow, and HEVC by x265. This only watches every minute
  const copies = {
    av2: { name: 'AV2', ending: 'av2.ivf', long: 'It can take most of a day', off: 'This server has no AV2 encoder.' },
    hevc: { name: 'HEVC', ending: 'hevc.mp4', long: 'It can take a while', off: 'This server can\'t make HEVC copies now.' },
  };
  const copyLink = kind => ({ href: `/clips/${score?.id}.${copies[kind].ending}`, text: `Save the ${copies[kind].name} copy`, file: `${score?.id}.${copies[kind].ending}` });
  const watchingCopy = {};
  for (const kind of Object.keys(copies)) $(kind).onclick = async () => {
    const { name, long, off } = copies[kind];
    try {
      const r = await fetch(`/api/scores/${score.id}/clip/${kind}`, { method: 'POST' }), body = await r.json().catch(() => ({}));
      if (!r.ok) return made(body.error ?? 'The server didn\'t answer.');
      if (body.state === 'ready') return made('Ready.', copyLink(kind));
      if (body.state === 'off') return made(off);
      made(`The server is making the ${name} copy, after the whole video. ${long}; you can leave this page.`);
      clearInterval(watchingCopy[kind]);
      watchingCopy[kind] = setInterval(async () => {
        const now = await fetch(`/api/scores/${score.id}/clip/${kind}`).then(r => r.json(), () => null);
        if (now?.state === 'ready') { clearInterval(watchingCopy[kind]); made('Ready.', copyLink(kind)); }
        else if (now?.state === 'failed') { clearInterval(watchingCopy[kind]); made(`The ${name} copy couldn't be made.`); }
      }, 60000);
    } catch (error) { made(error.message); }
  };

  let stops = [];
  const again = async () => {
    // The graphics card can be taken away: by a phone that shows something else, or when the driver restarts. Then all of it is made anew
    busy = true;
    console.warn(shown.gpu.name + ' stopped:', shown.gpu.problem);
    const from = sound.time, now = performance.now();
    stops = [...stops.filter(t => now - t < 30000), now];
    if (stops.length > 3) { sound.pause(); return fail(new Error('This device stops drawing again and again. Try simple graphics.')); }
    // Too much for it, perhaps
    if (stops.length > 1) detail *= .7;
    try { shown.films.free(); } catch { /* Gone with the rest */ }
    try { const next = await build({ ...got, files }, 'webgl'); next.map = map; next.bases.play(game, qounters, played.notes, sound.length); shown = next; graphics(); worn(); before = 0; } catch (error) { sound.pause(); return fail(error); }
    if (Math.abs(sound.time - from) > 5) await sound.seek(from);
    $('loading').hidden = true;
    busy = false;
  };
  // While a video is made, only its moments are drawn
  const loop = now => { try { if (!rendering) draw(now); } catch (error) { if (!shown.gpu.problem && !shown.gpu.gl?.isContextLost()) { sound.pause(); return fail(error); } shown.gpu.problem ??= error.message; } requestAnimationFrame(loop); };
  await sound.seek(+query.get('t') || 0);
  if ([...$('speed').options].some(o => o.value === query.get('speed'))) { $('speed').value = query.get('speed'); sound.speed(+$('speed').value); }
  $('loading').hidden = true;
  if (!filming) await sound.play().catch(() => {});
  button();
  wake();
  // For tests, which look at one moment after another
  window.hyperviewer = { sound, get shown() { return shown; }, draw: () => draw(0), lost: game.lost };
  if (filming) {
    // The server asks for each moment, and takes the picture once it is shown
    sound.pause();
    document.body.classList.add('filming');
    window.hyperviewer.film = t => { filmTime = t; draw(performance.now()); return new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))); };
    return;
  }
  requestAnimationFrame(loop);
}
start().catch(fail);
