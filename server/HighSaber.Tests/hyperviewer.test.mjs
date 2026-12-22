import test from 'node:test';
import assert from 'node:assert/strict';
const from = name => import(`../HighSaber.Server/wwwroot/hyperviewer/${name}.js`);
const { chosen, fromGroups } = await from('groups'), { match, mirror, pointsOf, scoreboard } = await from('play'), { Points, Tracks } = await from('values'), { Clock } = await from('events');

const near = (a, b) => a.forEach((v, i) => assert.ok(Math.abs(v - b[i]) < 1e-6, `${a} is not ${b}`));
const good = (id, time, cut = {}) => ({ id, time, spawn: time, event: 'good', cut: { before: 1, after: 1, distance: 0, ...cut } });

test('light filters choose the lights they mean', () => {
  const f = more => ({ type: 1, p0: 1, p1: 0, reverse: false, limit: 0, ...more });
  assert.deepEqual(chosen(f(), 4), [0, 1, 2, 3]);
  assert.deepEqual(chosen(f({ p0: 2, p1: 1 }), 8), [4, 5, 6, 7]);
  assert.deepEqual(chosen(f({ type: 2, p0: 1, p1: 3 }), 8), [1, 4, 7]);
  assert.deepEqual(chosen(f({ reverse: true, limit: .5 }), 4), [3, 2]);
});

test('light groups play on lights of their own', () => {
  const box = events => ({ filter: { type: 1, p0: 1, p1: 0, limit: 0 }, delay: 0, spread: 0, events });
  const { lines } = fromGroups({ groups: [
    { group: 3, kind: 'color', t: 2, boxes: [box([{ t: 2, v: .8, color: 1, ease: -1 }, { t: 3, v: .5, color: 0, ease: 0 }])] },
    { group: 9, kind: 'color', t: 2, boxes: [box([{ t: 2, v: 1, color: 2, ease: -1, strobe: 2, strobeV: 0 }, { t: 3, v: 0, color: 2, ease: -1 }])] }] }, 60);
  // Blue on, then a move to red
  for (const line of lines[4]) assert.deepEqual(line.map(e => [e.t, e.value, e.f]), [[2, 1, .8], [3, 8, .5]]);
  for (const line of lines[1]) assert.deepEqual(line.map(e => [e.t, e.value, e.f]), [[2, 9, 1], [2.25, 9, 0], [2.5, 9, 1], [2.75, 9, 0], [3, 9, 0]]);
});

test('a replay finds its notes, also when two come at once', () => {
  const note = (time, x, y, side, way) => ({ kind: 'note', time, x, y, side, way, cut: { x, y, c: side, d: way } });
  const objects = [note(1, 1, 0, 0, 1), note(1, 2, 0, 1, 1), note(2, 1, 0, 0, 0), { kind: 'bomb', time: 2, x: 1, y: 0, cut: { x: 1, y: 0 } }];
  const replay = { notes: [good(32011, 1), good(31001, 1.01), { id: 31000, time: 2.2, spawn: 2, event: 'miss' }] };
  assert.equal(match(objects, replay), 0);
  assert.deepEqual(objects.map(o => o.hit?.id), [31001, 32011, 31000, undefined]);
  mirror(objects);
  assert.deepEqual([objects[0].x, objects[0].side, objects[0].way], [2, 1, 1]);
});

test('points and combo are the game\'s', () => {
  assert.deepEqual(pointsOf(good(30001, 1, { before: .5, distance: .15 })), { points: 35 + 30 + 8, most: 115 });
  assert.deepEqual(pointsOf(good(70001, 1)), { points: 20, most: 20 });
  const board = scoreboard({ walls: [], notes: [good(30001, 1), good(30001, 2), good(30001, 3), { id: 30001, time: 4, spawn: 4, event: 'miss' }] });
  assert.deepEqual(board.map(b => [b.score, b.most, b.combo]), [[115, 115, 1], [345, 345, 2], [575, 575, 3], [575, 805, 0]]);
  assert.deepEqual([board[2].cuts, board[2].sum, board[2].level, board[2].broken], [[3, 0], [345, 0], 2, false]);
  assert.deepEqual([board[3].level, board[3].broken], [1, true]);
});

test('hit scores and counters say what was cut', async () => {
  const { numbersOf } = await from('numbers'), { ppAt, rankOf } = await from('qounters'), { cutsOf } = await from('play'), { Autoplay } = await from('human');
  const cut = good(30001, 2, { before: 1, after: 1, distance: 0, point: [1, 1, 1] });
  assert.deepEqual(numbersOf([{ id: 31000, time: 3, event: 'miss' }, cut]).map(n => [n.time, n.text]), [[2, '115'], [3, 'Miss']]);
  assert.deepEqual([1, .9, .8999, .1].map(rankOf), ['SSS', 'SS', 'S', 'E']);
  assert.deepEqual([-1, 0, .25, 1, 2].map(v => ppAt([0, 10, 30], v)), [0, 0, 5, 30, 30]);
  const notes = Array.from({ length: 40 }, (_, i) => ({ time: 1 + i * .4, side: 1, spot: [.3, 1.2, 1.05], way: [0, i % 2 ? 1 : -1], kind: 1 })), made = cutsOf(new Autoplay(notes), notes).map(n => pointsOf(n).points);
  assert.ok(Math.min(...made) > 70 && Math.max(...made) > 105, made.join());
});

test('animations follow their points, tracks and tempo changes', () => {
  near(new Points([[0, 0, 0, 0], [2, 4, 6, 1]], 3).at(.5), [1, 2, 3]);
  const tracks = new Tracks([{ b: 4, t: 'AnimateTrack', d: { track: 'a', duration: 2, dissolve: [[1, 0], [0, 1]] } }]);
  assert.equal(tracks.value('a', 'dissolve', 3), null);
  near(tracks.value('a', 'dissolve', 5), [.5]);
  const clock = new Clock(60, [{ b: 2, m: 120 }]);
  assert.equal(clock.seconds(4), 3);
  assert.equal(clock.beat(3), 4);
});

test('the player of a preview cuts every note and moves like a person', async () => {
  const { Autoplay } = await import('../HighSaber.Server/wwwroot/hyperviewer/human.js'), { rotate } = await import('../HighSaber.Server/wwwroot/hyperviewer/math.js');
  const notes = [];
  for (let i = 0; i < 80; i++) for (const side of [0, 1]) notes.push({ time: 2 + i * (i < 40 ? .4 : .2) + (i < 40 ? 0 : 8), side, spot: [(side ? .3 : -.3) + (i % 3 ? 0 : side ? .6 : -.6), 1.2 + i % 3 * .3, 1.05], way: i % 7 === 0 ? null : [0, i % 2 ? 1 : -1] });
  notes.sort((a, b) => a.time - b.time);
  const walls = [{ from: 40, to: 41, left: -.6, right: .6, low: .1 }, { from: 45, to: 46, left: -1.2, right: 1.2, low: 1.3 }], player = new Autoplay(notes, walls), hand = n => n.side ? 'right' : 'left';
  const tip = (time, name) => { const p = player.at(time)[name], r = rotate(p.rotation, [0, 0, 1]); return p.position.map((v, i) => v + r[i]); }, apart = (a, b) => Math.hypot(...a.map((v, i) => v - b[i]));
  for (const n of notes) {
    const pose = player.at(n.time), p = pose[hand(n)], blade = rotate(p.rotation, [0, 0, 1]), to = n.spot.map((v, i) => v + (i === 2 ? pose.head.position[2] : 0) - p.position[i]), along = to.reduce((sum, v, i) => sum + v * blade[i], 0);
    assert.ok(along < 1 && apart(to, blade.map(v => v * along)) < .08, `the note at ${n.time}`);
  }
  // Whips through the note, slow where it turns, and never jumps
  const speed = (time, name) => apart(tip(time + .002, name), tip(time - .002, name)) / .004, middle = list => list.sort((a, b) => a - b)[list.length >> 1];
  assert.ok(middle(notes.map(n => speed(n.time, hand(n)))) > 20);
  for (let t = 0; t < 47; t += .005) for (const name of ['left', 'right']) assert.ok(speed(t, name) < 75 && Math.abs(speed(t + .005, name) - speed(t, name)) < 25, `${name} at ${t}`);
  // The way there and the way back aren't one flat line, and the saber never stops dead where it turns
  const bows = [], slowest = [], right = notes.filter(n => n.side);
  for (let i = 1; i < right.length; i++) {
    const { time } = right[i], points = [-.08, -.04, .04, .08].map(d => rotate(player.at(time + d).right.rotation, [0, 0, 1])), [a, b, c, d] = points, line = [d[0] - a[0], d[1] - a[1]], far = Math.hypot(...line);
    bows.push(Math.max(...[b, c].map(p => Math.abs((p[0] - a[0]) * line[1] - (p[1] - a[1]) * line[0]) / far)));
    if (time - right[i - 1].time < .5) slowest.push(Math.min(...Array.from({ length: 21 }, (_, k) => speed(right[i - 1].time + (time - right[i - 1].time) * k / 20, 'right'))));
  }
  assert.ok(middle(bows) > .06, `bow ${middle(bows)}`);
  assert.ok(middle(slowest) > 1.5, `slowest ${middle(slowest)}`);
  // Beside the first wall and under the second
  assert.ok(Math.abs(player.at(40.5).head.position[0]) > .75);
  assert.ok(player.at(45.5).head.position[1] < 1.2);
  assert.ok(Math.abs(player.at(43).head.position[1] - 1.7) < .1);
  // Between two cuts a saber stays out where it is needed next, however long the break. It doesn't go back to the middle
  for (const gap of [.45, .7, 1, 2, 5]) {
    const slow = new Autoplay([[0, -1], [0, 1], [0, -1], [1, 0], [0, 1], [0, 1]].map((way, i) => ({ time: 1 + i * gap, side: 1, spot: [.3, 1.2, 1.05], way })));
    for (let i = 0; i < 5; i++) for (let t = .13; t <= gap - .13; t += .02) {
      const [, , ahead] = rotate(slow.at(1 + i * gap + t).right.rotation, [0, 0, 1]);
      assert.ok(Math.acos(ahead) > .75, `${gap} s apart, ${t.toFixed(2)} s after cut ${i}: ${Math.acos(ahead).toFixed(2)}`);
    }
  }
  assert.deepEqual(new Autoplay(notes, walls).at(12.34), player.at(12.34));
  assert.ok(new Autoplay([]).at(3).left.position.every(Number.isFinite));
});

test('a ReeSabers blade gets its rings, jumps and the player\'s colour', async () => {
  const { curveAt, paintOf, ringsOf } = await from('sabers');
  assert.deepEqual([-1, 0, .25, .5, 2].map(t => curveAt([0, 1, .5, 3, 1, 3], 1, t)[0]), [1, 1, 2, 3, 3]);
  const part = { kind: 'blade', own: true, size: [0, 1, .02], shape: [0, 1, .5, 1, .5, .5, 1, .5], colors: [0, 1, 0, 0, .5], alpha: [0, 1] };
  const rings = ringsOf(part, [0, .5, 1]);
  assert.deepEqual(rings.map(r => [r.z, r.radius]), [[0, .02], [.5, .02], [.5, .01], [1, .01]]);
  // The red of the preset turned into the blue of the saber, half solid
  assert.equal(rings[0].color[0], 0);
  assert.ok(rings[0].color[2] > .99 && rings[0].color[1] > .1 && rings[0].color[3] === .5);
  // White stays white
  assert.deepEqual(paintOf({ ...part, colors: [0, 1, 1, 1, 1] }, [0, .5, 1], 0).map(v => +v.toFixed(3)), [1, 1, 1, 1]);
});
