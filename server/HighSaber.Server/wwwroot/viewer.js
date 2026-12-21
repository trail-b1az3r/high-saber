import * as T from './vendor/three.js';
import { h, clock, percent } from './ui.js';

// The replay is in the game's space: x right, y up, z forward. Three.js looks along -z, so z and the turns are mirrored.
const LANE = .6, ROWS = [.85, 1.4, 1.9], AHEAD = 1.6, FRAME = 22, TRAIL = 12;
const rowHeight = y => y <= 0 ? ROWS[0] + y * .6 : y >= 2 ? ROWS[2] + (y - 2) * .6 : ROWS[Math.floor(y)] + (y % 1) * (ROWS[Math.floor(y) + 1] - ROWS[Math.floor(y)]);
const laneX = x => (x - 1.5) * LANE;
const turns = [Math.PI, 0, -Math.PI / 2, Math.PI / 2, -Math.PI * 3 / 4, Math.PI * 3 / 4, -Math.PI / 4, Math.PI / 4, 0]; // Arrow turned from "down"
const lastBefore = (list, t, time = e => e.t) => { let a = 0, b = list.length; while (a < b) { const m = (a + b) >> 1; time(list[m]) <= t ? a = m + 1 : b = m; } return a - 1; };
const rgb = c => new T.Color(c[0], c[1], c[2]);

export function createViewer({ score, graph }, play, scene) {
  const lights = scene?.lights ?? { colors: {}, basic: [], boost: [], groups: [] }, colors = {
    left: [.78, .08, .08], right: [.16, .56, .82], envLeft: [.85, .09, .09], envRight: [.19, .68, 1], wall: [1, .19, .19], ...lights.colors,
  };
  colors.envLeftBoost ??= colors.envLeft; colors.envRightBoost ??= colors.envRight;
  const frames = play.frames, count = frames.length / FRAME, timeOf = i => frames[i * FRAME], end = timeOf(count - 1);
  const objects = prepare(play, scene?.objects), njs = scene?.objects.njs || 16;

  // ---- page ----
  const canvas = h('canvas'), accuracyText = h('div.big'), comboText = h('div'), timeText = h('span.time'), seek = h('input', { type: 'range', min: 0, max: end, step: .01, value: 0, 'aria-label': 'Position in the song' });
  const playButton = h('button.primary', { onclick: () => toggle() }, 'Play'), view = h('select', { 'aria-label': 'Camera', onchange: () => resetView() }, [['behind', 'Behind'], ['eyes', 'Player\'s eyes'], ['free', 'Free camera']].map(([v, n]) => h('option', { value: v }, n)));
  const speed = h('select', { 'aria-label': 'Speed', onchange: () => { anchor(); audio.playbackRate = +speed.value; } }, [.25, .5, .75, 1, 1.5].map(v => h('option', { value: v, selected: v === 1 }, v + '×')));
  const showLights = h('input', { type: 'checkbox', checked: true });
  const audio = h('audio', { src: `/api/maps/${encodeURIComponent(score.hash)}/audio`, preload: 'auto' });
  const songSpeed = score.modifiers.includes('SF') ? 1.5 : score.modifiers.includes('FS') ? 1.2 : score.modifiers.includes('SS') ? .85 : 1;
  const element = h('section.viewer', { 'aria-label': 'Replay' }, canvas, audio,
    h('div.hud', {}, h('div', {}, h('a', { href: '#/score/' + score.id }, h('strong', {}, score.song)), h('div', {}, score.playerName), !scene && h('div', {}, 'The map isn\'t available, so lights and walls are missing.')), h('div.right', {}, accuracyText, comboText)),
    h('div.controls', {}, h('div.seek', {}, objects.notes.filter(n => n.result > 0).map(n => h('i', { style: { left: n.hit / end * 100 + '%' } })), seek),
      h('div.buttons', {}, playButton, timeText, h('label.inline', {}, showLights, 'Lights'), view, speed)));

  // ---- time: the song when it plays, else the page's clock ----
  let now = 0, playing = false, startedAt = 0, startedFrom = 0, hasAudio = true;
  audio.addEventListener('error', () => { hasAudio = false; });
  const rate = () => +speed.value * songSpeed;
  const anchor = () => { startedAt = performance.now(); startedFrom = now; };
  function toggle(on = !playing) {
    playing = on; playButton.textContent = on ? 'Pause' : 'Play';
    if (on && now >= end - .05) now = 0;
    anchor();
    if (!hasAudio) return;
    audio.playbackRate = rate();
    if (on) { audio.currentTime = Math.max(0, now); audio.play().catch(e => { if (e.name !== 'AbortError') hasAudio = false; }); } else audio.pause();
  }
  function moveTo(t) { now = Math.max(0, Math.min(end, t)); anchor(); if (hasAudio && audio.readyState > 0) audio.currentTime = now; }
  seek.addEventListener('input', () => moveTo(+seek.value));
  const keys = e => {
    if (['INPUT', 'SELECT', 'BUTTON', 'A'].includes(e.target.tagName) && e.key === ' ' || e.target === seek || e.target.tagName === 'SELECT') return;
    if (e.key === ' ') toggle(); else if (e.key === 'ArrowLeft') moveTo(now - 5); else if (e.key === 'ArrowRight') moveTo(now + 5); else return;
    e.preventDefault();
  };
  addEventListener('keydown', keys);

  // ---- scene ----
  const renderer = new T.WebGLRenderer({ canvas, antialias: true }), world = new T.Scene(), camera = new T.PerspectiveCamera(65, 1, .05, 220), orbit = new T.OrbitControls(camera, canvas);
  renderer.setPixelRatio(Math.min(devicePixelRatio, 2)); renderer.setClearColor(0x05040b);
  world.fog = new T.Fog(0x05040b, 30, 130);
  world.add(new T.AmbientLight(0xffffff, 1.6)); const sun = new T.DirectionalLight(0xffffff, 1.6); sun.position.set(-2, 6, 6); world.add(sun);
  const floor = new T.Mesh(new T.BoxGeometry(3, .1, 90), new T.MeshLambertMaterial({ color: 0x14101f })); floor.position.set(0, -.06, -44); world.add(floor);
  const platform = new T.Mesh(new T.BoxGeometry(3.2, .1, 2), new T.MeshLambertMaterial({ color: 0x1d1730 })); platform.position.y = -.05; world.add(platform);
  function resetView() {
    orbit.enabled = view.value !== 'eyes'; camera.fov = view.value === 'eyes' ? 90 : 65; camera.updateProjectionMatrix(); camera.up.set(0, 1, 0);
    camera.position.set(view.value === 'free' ? 2.4 : 0, view.value === 'free' ? 2.2 : 2.3, view.value === 'free' ? 2.2 : 3); orbit.target.set(0, 1.2, -4); orbit.update();
  }

  const pool = make => { const items = []; let used = 0; return { next() { if (used === items.length) { const item = make(); world.add(item); items.push(item); } const item = items[used++]; item.visible = true; return item; }, start() { used = 0; }, finish() { for (let i = used; i < items.length; i++) items[i].visible = false; } }; };
  const cube = new T.BoxGeometry(.44, .44, .44), edges = new T.EdgesGeometry(cube), arrowShape = new T.Shape([[-.15, .15], [.15, .15], [0, .02]].map(([x, y]) => ({ x, y }))), arrow = new T.ShapeGeometry(arrowShape), dot = new T.CircleGeometry(.08, 20);
  const notes = pool(() => {
    const group = new T.Group(), body = new T.Mesh(cube, new T.MeshLambertMaterial({ transparent: true })), mark = new T.Mesh(arrow, new T.MeshBasicMaterial({ color: 0xffffff, side: T.DoubleSide })), outline = new T.LineSegments(edges, new T.LineBasicMaterial({ color: 0xffffff, transparent: true, opacity: .25 }));
    mark.position.z = .225; group.add(body, mark, outline); group.userData = { body, mark }; return group;
  });
  const links = pool(() => new T.Mesh(new T.BoxGeometry(.4, .1, .4), new T.MeshLambertMaterial()));
  const bombs = pool(() => new T.Mesh(new T.IcosahedronGeometry(.2, 0), new T.MeshLambertMaterial({ color: 0x55506a, flatShading: true })));
  const unit = new T.BoxGeometry(1, 1, 1), unitEdges = new T.EdgesGeometry(unit);
  const walls = pool(() => { const mesh = new T.Mesh(unit, new T.MeshBasicMaterial({ transparent: true, opacity: .16, depthWrite: false })); mesh.add(new T.LineSegments(unitEdges, new T.LineBasicMaterial())); return mesh; });
  const arcs = pool(() => new T.Line(new T.BufferGeometry(), new T.LineBasicMaterial({ transparent: true, opacity: .7 })));

  const sabers = ['left', 'right'].map(name => {
    const color = rgb(colors[name]), group = new T.Group(), blade = new T.Mesh(new T.CylinderGeometry(.014, .014, .9, 10), new T.MeshBasicMaterial({ color: color.clone().lerp(new T.Color(1, 1, 1), .45) })), shine = new T.Mesh(new T.CylinderGeometry(.035, .035, .9, 10), new T.MeshBasicMaterial({ color, transparent: true, opacity: .35, blending: T.AdditiveBlending, depthWrite: false })), handle = new T.Mesh(new T.CylinderGeometry(.02, .02, .2, 10), new T.MeshLambertMaterial({ color: 0x777788 }));
    for (const part of [blade, shine]) { part.rotation.x = Math.PI / 2; part.position.z = -.55; } handle.rotation.x = Math.PI / 2; group.add(blade, shine, handle); world.add(group);
    const geometry = new T.BufferGeometry(), points = new Float32Array(TRAIL * 6), shades = new Float32Array(TRAIL * 6), index = [];
    for (let i = 0; i < TRAIL; i++) { const f = (1 - i / (TRAIL - 1)) * .55; for (const k of [0, 3]) color.clone().multiplyScalar(k ? f : f * .2).toArray(shades, i * 6 + k); if (i) { const a = i * 2 - 2; index.push(a, a + 1, a + 2, a + 1, a + 3, a + 2); } }
    geometry.setAttribute('position', new T.BufferAttribute(points, 3)); geometry.setAttribute('color', new T.BufferAttribute(shades, 3)); geometry.setIndex(index);
    const trail = new T.Mesh(geometry, new T.MeshBasicMaterial({ vertexColors: true, transparent: true, blending: T.AdditiveBlending, side: T.DoubleSide, depthWrite: false })); trail.frustumCulled = false; world.add(trail);
    return { group, points, geometry };
  });
  const head = new T.Group(); { const mask = new T.Mesh(new T.BoxGeometry(.2, .1, .1), new T.MeshLambertMaterial({ color: 0xdfe0ea })); mask.position.z = -.08; head.add(mask); world.add(head); }

  const stage = createStage(world, lights, colors);

  const from = new T.Vector3(), to = new T.Vector3(), q0 = new T.Quaternion(), q1 = new T.Quaternion();
  // Part 0 is the head, 1 the left saber, 2 the right one
  function pose(part, t, position, rotation) {
    let a = 0, b = count - 1; while (a < b) { const m = (a + b + 1) >> 1; timeOf(m) <= t ? a = m : b = m - 1; }
    const next = Math.min(a + 1, count - 1), length = timeOf(next) - timeOf(a), k = length > 0 ? Math.max(0, Math.min(1, (t - timeOf(a)) / length)) : 0;
    const read = (i, p, q) => { const o = i * FRAME + 1 + part * 7; p.set(frames[o], frames[o + 1], -frames[o + 2]); q.set(-frames[o + 3], -frames[o + 4], frames[o + 5], frames[o + 6]); };
    read(a, from, q0); read(next, to, q1); position.lerpVectors(from, to, k); rotation.slerpQuaternions(q0, q1, k).normalize();
  }

  const tip = new T.Vector3(), at = new T.Vector3(), turn = new T.Quaternion();
  function draw() {
    for (const p of [notes, links, bombs, walls, arcs]) p.start();
    const depth = t => -(t - now) * njs - .9;
    for (let i = Math.max(0, lastBefore(objects.notes, now - 1)); i < objects.notes.length && objects.notes[i].t < now + AHEAD; i++) {
      const n = objects.notes[i], gone = n.result !== 2 && now >= n.hit; // Cut: gone. Missed: flies on
      if (gone || n.t < now - .45 && n.result !== 0) continue;
      const mesh = notes.next(), { body, mark } = mesh.userData, missed = n.result > 0 && now >= n.t;
      mesh.position.set(laneX(n.x), rowHeight(n.y), depth(n.t)); mesh.rotation.z = turns[n.d] + (n.a || 0) * Math.PI / 180;
      body.material.color.copy(rgb(n.color ?? colors[n.c === 0 ? 'left' : 'right'])).multiplyScalar(missed ? .3 : 1); mark.geometry = n.d === 8 ? dot : arrow;
    }
    for (const n of objects.links) if (n.t > now - .02 && n.t < now + AHEAD) { const m = links.next(); m.position.set(laneX(n.x), rowHeight(n.y), depth(n.t)); m.rotation.z = n.turn; m.material.color.copy(rgb(n.color ?? colors[n.c === 0 ? 'left' : 'right'])); }
    for (const n of objects.bombs) if (n.t > now - .15 && n.t < now + AHEAD) bombs.next().position.set(laneX(n.x), rowHeight(n.y), depth(n.t));
    for (const w of objects.walls) if (w.t + w.dur > now - .2 && w.t < now + AHEAD) {
      const m = walls.next(), long = Math.max(.05, Math.min(w.dur, now + AHEAD - w.t) * njs); m.scale.set(Math.max(.02, w.w * LANE), Math.max(.02, w.h * LANE), long);
      m.position.set((w.x - 2 + w.w / 2) * LANE, w.y * LANE + w.h * LANE / 2 + .1, depth(w.t) - long / 2); const c = rgb(w.color ?? colors.wall); m.material.color.copy(c); m.children[0].material.color.copy(c);
    }
    for (const a of objects.arcs) if (a.tt > now && a.t < now + AHEAD) {
      const line = arcs.next(), way = (d, s) => d === 8 ? [0, 0] : [Math.sin(turns[d]) * s, -Math.cos(turns[d]) * s], [hx, hy] = way(a.d, a.m * 1.2), [tx, ty] = way(a.td, a.tm * 1.2);
      const x0 = laneX(a.x), y0 = rowHeight(a.y), x1 = laneX(a.tx), y1 = rowHeight(a.ty), z0 = depth(a.t), z1 = depth(a.tt);
      line.geometry.setFromPoints(new T.CubicBezierCurve3(new T.Vector3(x0, y0, z0), new T.Vector3(x0 + hx, y0 + hy, z0 + (z1 - z0) / 3), new T.Vector3(x1 - tx, y1 - ty, z0 + (z1 - z0) * 2 / 3), new T.Vector3(x1, y1, z1)).getPoints(24)); line.frustumCulled = false; line.material.color.copy(rgb(a.color ?? colors[a.c === 0 ? 'left' : 'right']));
    }
    for (const p of [notes, links, bombs, walls, arcs]) p.finish();

    pose(0, now, head.position, head.quaternion); head.visible = view.value !== 'eyes';
    if (view.value === 'eyes') { camera.position.copy(head.position); camera.quaternion.copy(head.quaternion); }
    sabers.forEach((s, i) => {
      pose(i + 1, now, s.group.position, s.group.quaternion);
      for (let j = 0; j < TRAIL; j++) { pose(i + 1, now - j * .011, at, turn); tip.set(0, 0, -.35).applyQuaternion(turn).add(at).toArray(s.points, j * 6); tip.set(0, 0, -1).applyQuaternion(turn).add(at).toArray(s.points, j * 6 + 3); }
      s.geometry.attributes.position.needsUpdate = true;
    });
    stage.update(now, showLights.checked);
    const second = Math.max(0, Math.min((graph?.length ?? 1) - 1, Math.floor(now))), passed = lastBefore(objects.byHit, now, n => n.hit);
    accuracyText.textContent = passed < 0 ? percent(1) : percent(graph?.[second] || 1); comboText.textContent = passed < 0 ? '0 combo' : `${objects.byHit[passed].combo} combo`;
    timeText.textContent = `${clock(now)} / ${clock(end)}`; if (document.activeElement !== seek || playing) seek.value = now; seek.setAttribute('aria-valuetext', clock(now));
  }

  const resize = new ResizeObserver(() => { const { clientWidth: w, clientHeight: height } = element; if (!w || !height) return; renderer.setSize(w, height, false); camera.aspect = w / height; camera.updateProjectionMatrix(); });
  resize.observe(element); resetView();
  renderer.setAnimationLoop(() => {
    if (playing) {
      const clockTime = startedFrom + (performance.now() - startedAt) / 1000 * rate();
      // The song's own clock moves in steps: follow it only when it's really off
      if (hasAudio && !audio.paused && audio.readyState > 2 && Math.abs(audio.currentTime - clockTime) > .06) { now = audio.currentTime; anchor(); } else now = clockTime;
      if (now >= end) { now = end; toggle(false); }
    }
    draw(); if (orbit.enabled) orbit.update(); renderer.render(world, camera);
  });
  // For tests and links to a moment
  element.moveTo = moveTo;
  return { element, close() { removeEventListener('keydown', keys); audio.pause(); audio.removeAttribute('src'); renderer.setAnimationLoop(null); resize.disconnect(); orbit.dispose(); world.traverse(o => { o.geometry?.dispose(); o.material?.dispose?.(); }); renderer.dispose(); } };
}

/** The map's objects with what the player did to them. Without the map, the replay's own notes. */
function prepare(play, map) {
  const flip = play.leftHanded, mirror = [0, 1, 3, 2, 5, 4, 7, 6, 8], lane = x => flip ? 3 - x : x, side = c => flip ? 1 - c : c, way = d => flip ? mirror[d] : d;
  const note = n => ({ ...n, x: lane(n.x), c: side(n.c), d: way(n.d), a: flip ? -(n.a || 0) : n.a });
  const events = play.notes.filter(n => n.k !== 3).sort((a, b) => a.t - b.t);
  let notes, links = [];
  if (map) {
    notes = map.notes.map(note);
    links = map.chains.flatMap(c => { const n = note(c), tx = lane(c.tx); return Array.from({ length: Math.max(0, c.n - 1) }, (_, i) => { const k = (i + 1) / (c.n - 1) * c.s; return { t: c.t + (c.tt - c.t) * k, x: n.x + (tx - n.x) * k, y: c.y + (c.ty - c.y) * k, c: n.c, turn: turns[n.d], color: c.color }; }); });
    // The nearest event of the same colour, in order
    for (const color of [0, 1]) {
      const mine = events.filter(e => e.c === color); let j = 0;
      for (const n of notes.filter(n => n.c === color)) {
        while (j < mine.length && mine[j].t < n.t - .25) j++;
        let best = -1; for (let i = j; i < mine.length && mine[i].t < n.t + .5; i++) if (!mine[i].used && Math.round(n.x) === mine[i].x && Math.round(n.y) === mine[i].y) { best = i; break; }
        if (best < 0) for (let i = j; i < mine.length && mine[i].t < n.t + .2; i++) if (!mine[i].used) { best = i; break; }
        const e = mine[best]; if (e) e.used = true; n.result = e ? e.k : 0; n.hit = e ? e.t : n.t;
      }
    }
  } else notes = events.map(e => ({ t: e.t, x: e.x, y: e.y, c: e.c, d: e.d, a: 0, result: e.k, hit: e.t }));
  notes.sort((a, b) => a.t - b.t);
  const byHit = play.notes.map(e => ({ hit: e.t, ok: e.k === 0 })).sort((a, b) => a.hit - b.hit); let combo = 0; for (const e of byHit) e.combo = combo = e.ok ? combo + 1 : 0;
  return { notes, links, byHit, bombs: (map?.bombs ?? []).map(b => ({ ...b, x: lane(b.x) })), walls: (map?.walls ?? []).map(w => ({ ...w, x: flip ? 4 - w.x - w.w : w.x })), arcs: (map?.arcs ?? []).map(a => ({ ...note(a), tx: lane(a.tx), td: way(a.td) })) };
}

/** Lights on a neutral stage: each classic light and each v3/v4 group gets its own row of beams. */
function createStage(world, show, colors) {
  const box = new T.BoxGeometry(1, 1, 1), beams = [], spinning = [], rings = new T.Group(); world.add(rings);
  function beam(parent, long, width, place) {
    const core = new T.Mesh(box, new T.MeshBasicMaterial({ transparent: true, blending: T.AdditiveBlending, depthWrite: false, fog: false })), halo = new T.Mesh(box, core.material.clone()), group = new T.Group();
    core.scale.set(width, long, width); halo.scale.set(width * 4, long, width * 4); group.add(core, halo); place(group); parent.add(group);
    const made = { group, core, halo, base: group.rotation.clone(), home: group.position.clone() }; beams.push(made); return made;
  }
  const paint = (b, c, brightness) => {
    b.group.visible = brightness > .004; if (!b.group.visible) return;
    const strong = Math.min(brightness, 2.5), white = Math.max(0, Math.min(.75, brightness * .5));
    b.core.material.color.setRGB(c[0] + (1 - c[0]) * white, c[1] + (1 - c[1]) * white, c[2] + (1 - c[2]) * white); b.core.material.opacity = Math.min(1, strong); b.halo.material.color.setRGB(c[0], c[1], c[2]); b.halo.material.opacity = Math.min(.5, strong * .2);
  };
  const boosted = t => { const i = lastBefore(show.boost, t); return i >= 0 && show.boost[i].on; };

  // ---- classic lights: 0 back, 1 rings, 2 and 3 side lasers, 4 road. Extra types share the places ----
  const types = [...new Set(show.basic.filter(e => ![8, 9, 12, 13, 14, 15, 16, 17].includes(e.type)).map(e => e.type))];
  const classic = types.map(type => {
    const events = show.basic.filter(e => e.type === type), ids = [...new Set(events.flatMap(e => e.ids ?? []))].sort((a, b) => a - b), size = Math.max({ 0: 6, 1: 12, 4: 4 }[type] ?? 5, Math.min(48, ids.length)), slots = Array.from({ length: size }, (_, i) => i);
    const made = slots.map(i => {
      const k = size > 1 ? i / (size - 1) : .5, mirror = i % 2 ? 1 : -1, pair = Math.floor(i / 2) / Math.max(1, (size >> 1) - 1);
      if (type === 0) return beam(world, 26, .12, g => { g.position.set((k - .5) * 26, 9, -52); g.rotation.z = (k - .5) * -.9; });
      if (type === 1) return beam(rings, 5, .1, g => { const a = i / size * Math.PI * 2; g.position.set(Math.cos(a) * 8, Math.sin(a) * 8 + 2, -20 - (i % 4) * 7); g.rotation.z = a; });
      if (type === 4) return beam(world, 60, .05, g => { g.position.set(mirror * (1.55 + pair * 2), 0, -31); g.rotation.x = Math.PI / 2; });
      const s = [2, 6, 10].includes(type) ? -1 : 1, item = beam(world, 34, .07, g => { g.position.set(s * (5 + (type > 5 ? 3 : 0)), 0, -10 - k * 26); g.rotation.z = -s * (.35 + k * .3); }); item.core.position.y = item.halo.position.y = 17; spinning.push({ item, left: s < 0, k, s }); return item;
    });
    // Per light: the events that reach it. A light id beyond the row shares a light
    const lists = slots.map(i => events.filter(e => !e.ids || e.ids.some(id => ids.indexOf(id) % size === i)));
    return { made, lists };
  });
  const speeds = [12, 13].map(type => { let turned = 0, last = null; return show.basic.filter(e => e.type === type).map(e => { if (last) turned += (e.t - last.t) * last.v; last = { t: e.t, v: (e.speed ?? e.value) * .35 }; return { t: e.t, v: last.v, turned }; }); });
  const spins = show.basic.filter(e => e.type === 8);
  const base = (e, boost) => e.color ?? (e.value >= 9 ? [1, 1, 1] : colors[(e.value >= 5 ? 'envLeft' : 'envRight') + (boost ? 'Boost' : '')]);
  const mix = (a, b, k) => [0, 1, 2].map(i => a[i] + (b[i] - a[i]) * k);
  function classicState(list, t, boost) {
    const i = lastBefore(list, t); if (i < 0) return null; const e = list[i], age = t - e.t;
    if (e.gradient && age <= e.gradient.duration) return [mix(e.gradient.start, e.gradient.end, e.gradient.duration > 0 ? age / e.gradient.duration : 1), 1];
    const next = list[i + 1], toNext = next && [4, 8, 12].includes(next.value), kind = (e.value - 1) % 4, alpha = x => x.color?.[3] ?? 1;
    if (e.value === 0 && !toNext) return null;
    let color = e.value === 0 ? base(next, boost) : base(e, boost), power = e.value === 0 ? 0 : (e.f ?? 1) * alpha(e);
    if (e.value > 0 && kind === 1) power *= 1 + .4 * Math.max(0, 1 - age / .6); else if (e.value > 0 && kind === 2) power *= 1.4 * Math.max(0, 1 - age / 1.5);
    else if (toNext) { const k = age / Math.max(.001, next.t - e.t); color = mix(color, base(next, boost), k); power += ((next.f ?? 1) * alpha(next) - power) * k; }
    return [color, power];
  }

  // ---- v3 and v4 groups ----
  const ease = (kind, k) => kind <= 0 ? k : kind === 1 ? k * k : kind === 2 ? k * (2 - k) : kind === 3 ? (k < .5 ? 2 * k * k : 1 - 2 * (1 - k) ** 2) : k * k * (3 - 2 * k);
  const groupIds = [...new Set(show.groups.map(g => g.group))].sort((a, b) => a - b);
  const groups = groupIds.map((id, order) => {
    const own = show.groups.filter(g => g.group === id), size = Math.min(24, Math.max(8, ...own.flatMap(g => g.boxes.map(b => b.filter.type === 2 ? b.filter.p0 + 1 : 0))));
    const s = order % 2 ? 1 : -1, tier = Math.floor(order / 2) % 4, back = Math.floor(order / 8), made = Array.from({ length: size }, (_, i) => beam(world, 4 + tier * 1.5, .09, g => { g.position.set(s * (3.4 + tier * 2.6), .6 + tier * 1.3, -4 - back * 3 - i * 34 / size); g.rotation.z = -s * (.2 + tier * .15); }));
    // Every light's own timeline, box by box
    const lines = { color: made.map(() => []), rotation: made.map(() => [[], [], []]), translation: made.map(() => [[], [], []]), fx: made.map(() => []) };
    for (const g of own) for (const b of g.boxes) {
      const chosen = filterLights(b.filter, size), last = Math.max(1, chosen.length - 1);
      chosen.forEach((light, n) => b.events.forEach((e, k) => {
        const delay = b.delayType === 2 ? b.delay * n : b.delay * n / chosen.length, spread = k === 0 && !b.spreadFirst ? 0 : b.spreadType === 2 ? b.spread * n : b.spread * n / last, sign = b.flip ? -1 : 1;
        const item = { ...e, t: e.t + delay, v: (e.v + spread) * (g.kind === 'rotation' || g.kind === 'translation' ? sign : 1) }, line = lines[g.kind][light]; (g.kind === 'rotation' || g.kind === 'translation' ? line[Math.min(2, b.axis)] : line).push(item);
      }));
    }
    for (const line of [...lines.color, ...lines.fx, ...lines.rotation.flat(), ...lines.translation.flat()]) {
      line.sort((a, b) => a.t - b.t); line.forEach((e, i) => { if (e.extend && i) { e.v = line[i - 1].v; e.color = line[i - 1].color; } });
    }
    return { made, lines, lit: own.some(g => g.kind === 'color') };
  });
  function valueAt(line, t, turn) {
    const i = lastBefore(line, t); if (i < 0) return 0; const e = line[i], next = line[i + 1];
    if (!next || next.ease < 0 || next.extend) return e.v;
    let change = next.v - e.v; if (turn) { change = ((change % 360) + 540) % 360 - 180; if (next.direction === 1) change = ((change % 360) + 360) % 360 + 360 * next.loops; else if (next.direction === 2) change = -((((-change) % 360) + 360) % 360) - 360 * next.loops; else change += Math.sign(change || 1) * 360 * next.loops; }
    return e.v + change * ease(next.ease, (t - e.t) / Math.max(.001, next.t - e.t));
  }
  const groupColor = (e, boost) => e.color === 2 ? [1, 1, 1] : colors[(e.color === 0 ? 'envLeft' : 'envRight') + (boost ? 'Boost' : '')];

  return { update(t, on) {
    if (!on) { for (const b of beams) b.group.visible = false; return; }
    const boost = boosted(t);
    for (const { made, lists } of classic) made.forEach((b, i) => { const state = classicState(lists[i], t, boost); paint(b, state?.[0] ?? [0, 0, 0], state?.[1] ?? 0); });
    for (const { item, left, k, s } of spinning) { const list = speeds[left ? 0 : 1], i = lastBefore(list, t), turned = i < 0 ? 0 : list[i].turned + (t - list[i].t) * list[i].v; item.group.rotation.set(Math.sin(turned + k * 2) * .5, 0, item.base.z + Math.sin(turned * 1.3 + k * 5) * .35 * s); }
    const spin = lastBefore(spins, t); let angle = 0; if (spin >= 0) angle = (spin + 1 - Math.exp(-(t - spins[spin].t) * 3)) * Math.PI / 4; rings.position.y = 2; rings.rotation.z = angle; 
    for (const g of groups) g.made.forEach((b, i) => {
      const line = g.lines.color[i], at = lastBefore(line, t), [rx, ry, rz] = g.lines.rotation[i].map(l => valueAt(l, t, true) * Math.PI / 180), [mx, my, mz] = g.lines.translation[i].map(l => valueAt(l, t));
      b.group.rotation.set(b.base.x + rx, b.base.y + ry, b.base.z + rz); b.group.position.set(b.home.x + mx, b.home.y + my, b.home.z + mz);
      if (at < 0) { paint(b, [1, 1, 1], g.lit ? 0 : Math.min(1, Math.abs(valueAt(g.lines.fx[i], t)) / 100)); return; }
      const e = line[at], next = line[at + 1]; let color = groupColor(e, boost), power = e.v;
      if (next && next.ease >= 0 && !next.extend) { const k = ease(next.ease, (t - e.t) / Math.max(.001, next.t - e.t)); color = mix(color, groupColor(next, boost), k); power += (next.v - power) * k; }
      // Strobe: flashes a beat. Without the tempo here, a second stands for two beats
      if (e.strobe > 0 && ((t - e.t) * e.strobe * 2) % 1 >= .5) power = e.strobeV;
      paint(b, color, power);
    });
  } };
}

function filterLights(f, size) {
  let list = Array.from({ length: size }, (_, i) => i); if (f.reverse) list.reverse();
  if (f.type === 2) { const step = Math.max(1, f.p1); list = list.filter((_, i) => i >= f.p0 && (i - f.p0) % step === 0); if (f.p1 === 0) list = list.slice(0, 1); }
  else { const parts = Math.max(1, f.p0), each = Math.ceil(size / parts), start = f.p1 * each; list = list.slice(start, start + each); if (!list.length) list = [f.p1 % size]; }
  return f.limit > 0 && f.limit < 1 ? list.slice(0, Math.max(1, Math.round(list.length * f.limit))) : list;
}
