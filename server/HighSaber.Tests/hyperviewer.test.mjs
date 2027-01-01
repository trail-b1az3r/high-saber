import test from 'node:test';
import assert from 'node:assert/strict';
const from = name => import(`../HighSaber.Server/wwwroot/hyperviewer/${name}.js`);
const { chosen, fromGroups } = await from('groups'), { match, mirror, pointsOf, scoreboard } = await from('play'), { Points, Tracks } = await from('values'), { Clock } = await from('events');

// Other numbers for the player of previews can be tried with HABITS=file
if (process.env.HABITS) (await from('human')).learn(JSON.parse(await (await import('node:fs/promises')).readFile(process.env.HABITS, 'utf8')));
// As the viewer does for previews
const bytes = await (await import('node:fs/promises')).readFile(new URL('../HighSaber.Server/wwwroot/hyperviewer/instinct.bin', import.meta.url)), learnt = (await from('instinct')).readInstinct(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length));
if (process.env.INSTINCT !== 'no') (await from('human')).follow(learnt);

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
  assert.deepEqual(board.map(b => b.perfect), [true, true, true, false]);
  // One cut short of 115 ends SSS for the rest of the run
  const short = scoreboard({ walls: [], notes: [good(30001, 1), good(30001, 2, { before: .9 }), good(30001, 3)] });
  assert.deepEqual(short.map(b => b.perfect), [true, false, false]);
});

test('hit scores and counters say what was cut', async () => {
  const { numbersOf } = await from('numbers'), { ppAt, rankOf } = await from('qounters'), { cutsOf } = await from('play'), { Autoplay } = await from('human');
  const cut = good(30001, 2, { before: 1, after: 1, distance: 0, point: [1, 1, 1] });
  assert.deepEqual(numbersOf([{ id: 31000, time: 3, event: 'miss' }, cut]).map(n => [n.time, n.text]), [[2, '115'], [3, 'Miss']]);
  assert.deepEqual([1.001, 1, .98, .95, .9, .8999, .84, .1].map(share => rankOf(share)), ['SSS+', 'SS+', 'SS+', 'SS+', 'SS', 'S+', 'S', 'E']);
  // SSS only while every note got 115; before the first note it is SS at 100%
  assert.deepEqual([rankOf(1, false, false), rankOf(1, true), rankOf(.999, false), rankOf(1.04, true)], ['SS', 'SSS', 'SS+', 'SSS+']);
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
  // Up and ready to cut down before the first note, not in the middle, and so is a hand with nothing to cut
  const up = (pose, name) => rotate(pose[name].rotation, [0, 0, 1])[1];
  for (const name of ['left', 'right']) for (const t of [0, .8, 1.4]) assert.ok(up(player.at(t), name) > .5, `${name} at ${t}: ${up(player.at(t), name).toFixed(2)}`);
  assert.ok(up(new Autoplay(notes.filter(n => n.side)).at(5), 'left') > .5);
  // In a long break it soon gets ready for the next cut and waits there
  const waits = new Autoplay([1, 6].map(time => ({ time, side: 1, spot: [.3, 1.2, 1.05], way: [0, -1] })));
  for (const t of [2.2, 4, 5.5]) assert.ok(up(waits.at(t), 'right') > .4, `waiting at ${t}: ${up(waits.at(t), 'right').toFixed(2)}`);
  assert.deepEqual(new Autoplay(notes, walls).at(12.34), player.at(12.34));
  assert.ok(new Autoplay([]).at(3).left.position.every(Number.isFinite));
});

test('a network of three layers and 56,000 numbers plays along between the cuts', async () => {
  const { Autoplay, follow } = await from('human'), { INPUTS, OUTPUTS, think } = await from('instinct');
  assert.equal(learnt.layers.length, 3);
  assert.equal(learnt.layers.reduce((sum, l) => sum + l.weights.length + l.biases.length, 0), 56000);
  assert.ok(learnt.layers.every(l => [...l.weights, ...l.biases].every(Number.isFinite)) && learnt.amounts.every(v => v >= 0 && v < 2));
  assert.equal(think(learnt, new Float32Array(INPUTS)).length, 2 * OUTPUTS);
  const notes = Array.from({ length: 20 }, (_, i) => [0, 1].map(side => ({ time: 1 + i * .8, side, spot: [side ? .3 : -.3, 1.2, 1.05], way: [0, i % 2 ? 1 : -1] }))).flat();
  try {
    follow(null); const habit = new Autoplay(notes);
    follow(learnt); const both = new Autoplay(notes);
    const apart = (t, name) => Math.hypot(...both.at(t)[name].position.map((v, i) => v - habit.at(t)[name].position[i]));
    // No say when a note is cut, and some in between
    for (const n of notes) assert.ok(apart(n.time, n.side ? 'right' : 'left') < 1e-9, `the cut at ${n.time}`);
    assert.ok(Array.from({ length: 18 }, (_, i) => apart(1.4 + i * .8, 'right')).filter(v => v > .01).length > 12);
  } finally { follow(learnt); }
});

test('for players with much pp, a network of 154,000 numbers plays each map as one real person, within what arms can do', async () => {
  const { Autoplay, follow } = await from('human'), { INPUTS, OUTPUTS, readInstinct, think } = await from('instinct'), { rotate } = await from('math');
  const file = await (await import('node:fs/promises')).readFile(new URL('../HighSaber.Server/wwwroot/hyperviewer/instinct-plus.bin', import.meta.url)), net = readInstinct(file.buffer.slice(file.byteOffset, file.byteOffset + file.length));
  assert.deepEqual([net.layers.length, net.layers.reduce((sum, l) => sum + l.weights.length + l.biases.length, 0), net.layers[0].from - INPUTS], [4, 154000, 16]);
  assert.ok(net.styles.length === 16 && net.styles.flatMap(s => [...s]).every(Number.isFinite) && net.amounts.every(v => v >= 0 && v < 2));
  assert.equal(think(net, new Float32Array(net.layers[0].from)).length, 2 * OUTPUTS);
  const map = later => Array.from({ length: 30 }, (_, i) => [0, 1].map(side => ({ time: later + 1 + i * .7, side, spot: [side ? .3 : -.3, i % 3 * .3 + .9, 1.05], way: [0, i % 2 ? 1 : -1] }))).flat();
  try {
    follow(null); const habit = new Autoplay(map(0));
    follow(net); const one = new Autoplay(map(0)), again = new Autoplay(map(0));
    for (const n of map(0)) assert.ok(Math.hypot(...one.at(n.time)[n.side ? 'right' : 'left'].position.map((v, i) => v - habit.at(n.time)[n.side ? 'right' : 'left'].position[i])) < 1e-9, `the cut at ${n.time}`);
    assert.deepEqual(one.at(7.77), again.at(7.77));
    // Both hands play in the same style
    const [left, right] = one.hands.map(h => [...h.instinct.told.slice(INPUTS)]);
    assert.deepEqual(left, right);
    for (let t = 1; t < 21; t += .03) { const p = one.at(t); for (const hand of [p.left, p.right]) assert.ok([...hand.position, ...rotate(hand.rotation, [0, 0, 1])].every(Number.isFinite) && Math.hypot(...hand.position.map((v, i) => v - p.head.position[i])) < 1.15, `an arm's length at ${t}`); }
  } finally { follow(learnt); }
});

test('the player of a preview waits somewhere else every time, and never holds still', async () => {
  const { Autoplay } = await from('human'), { rotate } = await from('math'), apart = (a, b) => Math.hypot(...a.map((v, i) => v - b[i])), blade = p => rotate(p.rotation, [0, 0, 1]);
  const middle = list => list.sort((a, b) => a - b)[list.length >> 1], cut = time => ({ time, side: 1, spot: [.3, 1.2, 1.05], way: [0, -1] }), of = (count, gap, first = 1) => Array.from({ length: count }, (_, i) => cut(first + i * gap));
  // The same cut again and again, with long breaks: the same place on paper
  const player = new Autoplay(of(12, 4)), waits = Array.from({ length: 11 }, (_, i) => player.at(1 + i * 4 + 2).right), pairs = waits.slice(1).map((p, i) => [p, waits[i]]);
  assert.ok(middle(pairs.map(([a, b]) => apart(a.position, b.position))) > .04, 'the hand');
  assert.ok(middle(pairs.map(([a, b]) => apart(blade(a), blade(b)))) > .1, 'the blade');
  // Also while it waits, before the first note, and with nothing to cut at all
  const moved = (p, name, from, to) => { let far = 0; for (let t = from; t < to; t += .1) far += apart(blade(p.at(t)[name]), blade(p.at(t + .1)[name])); return far / (to - from); };
  assert.ok(middle(waits.map((_, i) => moved(player, 'right', 2.5 + i * 4, 4 + i * 4))) > .1, 'while it waits');
  assert.ok(moved(new Autoplay(of(3, 1, 12)), 'right', 1, 10) > .1 && moved(player, 'left', 1, 40) > .1, 'with nothing to cut yet, or at all');
  // Another map, other places
  const other = new Autoplay(of(13, 4));
  assert.ok(middle(waits.map((p, i) => apart(p.position, other.at(1 + i * 4 + 2).right.position))) > .02, 'another map');
  // Going back for the same cut again
  const again = new Autoplay(of(24, .5)), backs = Array.from({ length: 23 }, (_, i) => again.at(1.36 + i * .5).right);
  assert.ok(middle(backs.slice(1).map((p, i) => apart(p.position, backs[i].position))) > .08 && middle(backs.slice(1).map((p, i) => apart(blade(p), blade(backs[i])))) > .25, 'the same cut again');
  // After bombs too
  const reset = new Autoplay(of(12, .9), [], Array.from({ length: 11 }, (_, i) => ({ time: 1.45 + i * .9, spot: [.3, .86, 1.05], speed: 17 }))), after = Array.from({ length: 11 }, (_, i) => reset.at(1.45 + i * .9).right);
  assert.ok(middle(after.slice(1).map((p, i) => apart(p.position, after[i].position))) > .03, 'after bombs');
});

test('the player of a preview keeps the blades off bombs, and cuts the same way again after a reset', async () => {
  const { Autoplay } = await from('human'), { rotate } = await from('math');
  const apart = (player, { time, spot, speed }, name) => Math.min(...Array.from({ length: 12 }, (_, i) => {
    const t = time + Math.min(.25, 1.5 / speed) * i / 11, { position, rotation } = player.at(t)[name], blade = rotate(rotation, [0, 0, 1]), to = [spot[0] - position[0], spot[1] - position[1], spot[2] + player.at(time).head.position[2] - (t - time) * speed - position[2]], along = Math.max(.05, Math.min(1, to.reduce((sum, v, k) => sum + v * blade[k], 0)));
    return Math.hypot(...to.map((v, k) => v - blade[k] * along));
  }));
  for (const [what, up, gap, dots] of [['bottom', -1, .6, false], ['bottom', -1, .4, false], ['bottom', -1, .6, true], ['top', 1, .6, false], ['top', 1, .45, true]]) for (const sides of [[0], [1], [0, 1]]) {
    const notes = [], bombs = [];
    for (let i = 0; i < 12; i++) for (const side of sides) {
      const x = side ? .3 : -.3;
      notes.push({ time: 2 + i * gap, side, spot: [x, up < 0 ? .86 : 1.91, 1.05], way: dots && i ? null : [0, up] });
      bombs.push({ time: 2 + (i + .5) * gap, spot: [x, up < 0 ? .86 : 1.91, 1.05], speed: 17 });
    }
    const player = new Autoplay(notes, [], bombs), label = `${what} ${gap} ${dots ? 'dots ' : ''}${sides}`;
    for (const b of bombs) for (const name of ['left', 'right']) assert.ok(apart(player, b, name) > .17, `${label}: ${name} is ${apart(player, b, name).toFixed(2)} from the bomb at ${b.time.toFixed(2)}`);
    for (const n of notes) {
      const name = n.side ? 'right' : 'left', a = rotate(player.at(n.time - .01)[name].rotation, [0, 0, 1]), b = rotate(player.at(n.time + .01)[name].rotation, [0, 0, 1]), { head, [name]: hand } = player.at(n.time), blade = rotate(hand.rotation, [0, 0, 1]), to = n.spot.map((v, k) => v + (k === 2 ? head.position[2] : 0) - hand.position[k]), along = to.reduce((sum, v, k) => sum + v * blade[k], 0);
      assert.ok((b[1] - a[1]) * up > .1, `${label}: the cut at ${n.time.toFixed(2)} goes the wrong way`);
      assert.ok(Math.hypot(...to.map((v, k) => v - blade[k] * along)) < .08, `${label}: the note at ${n.time.toFixed(2)}`);
    }
    for (let t = 1; t < 2 + 12 * gap; t += .01) for (const name of ['left', 'right']) { const a = rotate(player.at(t)[name].rotation, [0, 0, 1]), b = rotate(player.at(t + .004)[name].rotation, [0, 0, 1]); assert.ok(Math.hypot(...a.map((v, k) => v - b[k])) / .004 < 70, `${label}: ${name} jumps at ${t.toFixed(2)}`); }
  }
});

test('the player of a preview shakes the saber through notes that are too close to swing at', async () => {
  const { Autoplay } = await from('human'), { rotate } = await from('math');
  for (const [apart, ways] of [[.008, () => null], [.026, () => null], [.026, i => [0, i % 2 ? 1 : -1]], [.04, () => [0, -1]]]) {
    const notes = Array.from({ length: Math.round(4 / apart) }, (_, i) => [0, 1].map(side => ({ time: 1 + i * apart, side, spot: [side ? .9 : -.9, side ? .86 : 1.9, 1.05], way: ways(i) }))).flat(), player = new Autoplay(notes);
    for (const name of ['left', 'right']) {
      const tip = t => { const { position, rotation } = player.at(t)[name], r = rotate(rotation, [0, 0, 1]); return position.map((v, i) => v + r[i]); }, speed = t => Math.hypot(...tip(t + .002).map((v, i) => v - tip(t - .002)[i])) / .004;
      let turns = 0;
      for (let t = 1, before = 0; t < 5; t += .005) {
        const now = tip(t + .005)[1] - tip(t)[1];
        if (now * before < 0) turns++;
        if (now) before = now;
        assert.ok(speed(t) < 75 && Math.abs(speed(t + .005) - speed(t)) < 25, `${apart}: ${name} jerks at ${t.toFixed(3)}`);
      }
      assert.ok(turns > 20 && turns < 100, `${apart}: ${name} turns ${turns} times`);
    }
  }
});

test('the player of a preview holds the sabers up and away while bombs go past', async () => {
  const { Autoplay } = await from('human'), { rotate } = await from('math');
  // Bombs from side to side at the bottom, one lane after the other
  const notes = [0, 1, 2, 3, 4, 5].flatMap(i => [0, 1].map(side => ({ time: 1 + i * 1.4, side, spot: [side ? .3 : -.3, .86, 1.05], way: [0, -1] })));
  const bombs = [0, 1, 2, 3, 4].flatMap(i => [0, 1, 2, 3].flatMap(lane => [0, .04].map(late => ({ time: 1.45 + i * 1.4 + lane * .1 + late, spot: [(lane - 1.5) * .6, .86, 1.05], speed: 17 }))));
  const player = new Autoplay(notes, [], bombs);
  for (const { time, spot, speed } of bombs) for (const name of ['left', 'right']) for (let i = 0; i <= 12; i++) {
    const t = time + 1.5 / speed * i / 12, pose = player.at(t), { position, rotation } = pose[name], blade = rotate(rotation, [0, 0, 1]), to = [spot[0] - position[0], spot[1] - position[1], spot[2] + pose.head.position[2] - (t - time) * speed - position[2]], along = Math.max(0, Math.min(1, to.reduce((s, v, k) => s + v * blade[k], 0)));
    assert.ok(Math.hypot(...to.map((v, k) => v - blade[k] * along)) > .3, `${name} at ${t.toFixed(2)}`);
  }
  for (let t = 1; t < 9; t += .005) for (const name of ['left', 'right']) { const [a, b] = [t, t + .004].map(u => { const p = player.at(u)[name], r = rotate(p.rotation, [0, 0, 1]); return p.position.map((v, i) => v + r[i]); }); assert.ok(Math.hypot(...a.map((v, i) => v - b[i])) / .004 < 75, `${name} jumps at ${t.toFixed(2)}`); }
});

test('the head of a preview turns to the notes, goes through gaps and faces the way the map turns', async () => {
  const { Autoplay, Facing } = await from('human'), { rotate } = await from('math');
  const notes = Array.from({ length: 40 }, (_, i) => ({ time: 1 + i * .5, side: i % 2, spot: [i % 2 ? .3 : -.3, 1.3, 1.05], way: [0, i % 4 < 2 ? 1 : -1], seen: i < 20 ? [[.5, .8, 0]] : [[.5, -.8, 0]] }));
  const ahead = (player, t) => { const f = rotate(player.at(t).head.rotation, [0, 0, 1]); return Math.atan2(f[0], f[2]); }, player = new Autoplay(notes);
  assert.ok(ahead(player, 5) > .4 && ahead(player, 17) < -.4);
  // A window to the right at chest height: down and across at once
  const gap = [{ left: -3, right: -.1, low: 0, high: 3 }, { left: .7, right: 3, low: 0, high: 3 }, { left: -.1, right: .7, low: 0, high: .9 }, { left: -.1, right: .7, low: 1.6, high: 3 }].map(w => ({ from: 9, to: 9.1, ...w }));
  const { position: [x, y] } = new Autoplay(notes, gap).at(9.05).head;
  assert.ok(x > .05 && x < .55 && y > 1.05 && y < 1.45, `${x} ${y}`);
  const turned = new Autoplay(notes, [], [], new Facing([{ time: 1, angle: 0 }, { time: 10, angle: Math.PI / 2 }]));
  assert.ok(Math.abs(ahead(turned, 9) - ahead(player, 9)) < .01 && Math.abs(ahead(turned, 10) - ahead(player, 10) - Math.PI / 2) < .01);
  assert.ok(turned.at(10).left.position[2] > 0);
});

test('shapes that bundles only name are Unity\'s, with their fronts outside', async () => {
  const { primitive } = await from('primitives');
  for (const [id, extent] of [[10202, [.5, .5, .5]], [10206, [.5, 1, .5]], [10207, [.5, .5, .5]], [10208, [.5, 1, .5]], [10209, [5, 0, 5]], [10210, [.5, .5, 0]]]) {
    const { attributes, indices } = primitive({ m_FileID: 1, m_PathID: BigInt(id) }), p = attributes.get('in_POSITION0').data, n = attributes.get('in_NORMAL0').data, at = (list, i) => [...list.slice(i * 3, i * 3 + 3)];
    near(extent.map((_, k) => Math.max(...p.filter((_, i) => i % 3 === k))), extent);
    for (let i = 0; i < indices.length; i += 3) {
      const [a, b, c] = [0, 1, 2].map(k => at(p, indices[i + k])), x = b.map((v, k) => v - a[k]), y = c.map((v, k) => v - a[k]), out = [0, 1, 2].map(k => at(n, indices[i + k])).reduce((s, v) => s.map((q, k) => q + v[k]));
      assert.ok((x[1] * y[2] - x[2] * y[1]) * out[0] + (x[2] * y[0] - x[0] * y[2]) * out[1] + (x[0] * y[1] - x[1] * y[0]) * out[2] > 0, `${id}, triangle ${i / 3}`);
    }
  }
  assert.equal(primitive({ m_FileID: 0, m_PathID: 10207n }), null);
});

test('pictures packed for Windows are unpacked', async () => {
  const { readFile } = await import('node:fs/promises'), { bc, ready } = await from('picture');
  await ready(await readFile(new URL('../HighSaber.Server/wwwroot/hyperviewer/bcdec/unpack.wasm', import.meta.url)));
  // Red and blue as 565, and the first row in blue
  const block = Uint8Array.of(0x00, 0xF8, 0x1F, 0x00, 0x55, 0, 0, 0), made = bc(1, block, 4, 4);
  assert.deepEqual([...made.slice(0, 4), ...made.slice(16, 20)], [0, 0, 255, 255, 255, 0, 0, 255]);
});

test('a DirectX shader becomes one for the browser', async () => {
  const { translate } = await from('dxbc');
  const words = (...list) => new Uint8Array(Uint32Array.from(list).buffer), text = t => new TextEncoder().encode(t), join = (...list) => Uint8Array.from(list.flatMap(p => [...p]));
  const signature = (name, element, system) => { const label = text(element.padEnd(Math.ceil((element.length + 1) / 4) * 4, '\0')); return [name, join(words(1, 8, 32, 0, system, 3, 0, 0x0F0F), label)]; };
  const file = (...chunks) => {
    let at = 32 + chunks.length * 4;
    const starts = chunks.map(([, data]) => { const start = at; at += 8 + data.length; return start; });
    return join(text('DXBC'), words(0, 0, 0, 0, 1, at, chunks.length, ...starts), ...chunks.map(([name, data]) => join(text(name), words(data.length), data)));
  };
  const program = (kind, ...body) => ['SHDR', words(kind << 16 | 0x40, body.length + 2, ...body)], o0 = [0x001020F2, 0], v0 = [0x00101E46, 0];
  const vertex = file(signature('ISGN', 'POSITION', 0), signature('OSGN', 'SV_POSITION', 1), program(1, 0x0300005F, 0x001010F2, 0, 0x04000067, ...o0, 1, 0x05000036, ...o0, ...v0, 0x0100003E));
  const fragment = file(signature('ISGN', 'SV_POSITION', 1), signature('OSGN', 'SV_TARGET', 0), program(0, 0x03000065, ...o0, 0x08000036, ...o0, 0x00004002, 0x3F000000, 0, 0, 0x3F800000, 0x0100003E));
  const made = translate({ code: vertex, buffers: new Map(), textures: new Map() }, { code: fragment, buffers: new Map(), textures: new Map() }, ['in_POSITION0']);
  assert.match(made, /in vec4 in_POSITION0;/);
  assert.match(made, /gl_Position = vec4\(place\.x, -place\.y/);
  assert.match(made, /o0\.xyzw = ivec4\(1056964608, 0, 0, 1065353216\);/);
  assert.match(made, /SV_Target0 = intBitsToFloat\(o0\)/);
  assert.throws(() => translate({ code: vertex.slice(4) }, { code: fragment }, []), /DirectX/);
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

test('a crunched picture becomes blocks of ETC2', async () => {
  const { uncrunch } = await from('crunch'), { etc2 } = await from('picture');
  // Written by hand: one colour, one pattern, one block of 4×4. Each list of codes knows just two symbols, 0 as "0" and 1 as "1"
  let bits = '';
  const put = (v, n) => { bits += v.toString(2).padStart(n, '0'); }, bytes = () => { const out = Uint8Array.from(bits.padEnd(Math.ceil(bits.length / 8) * 8, '0').match(/.{8}/g), b => parseInt(b, 2)); bits = ''; return out; };
  // `symbols`: two that are used, out of `count`. Code lengths: 0 and 1 (as symbols 0 and 1), told with codes of one bit each
  const codes = (count, symbols) => { put(count, 14); put(20, 5); for (const s of [17, 18, 19, 20, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15]) put(s < 2 ? 1 : 0, 3); for (let i = 0; i < count; i++) put(symbols.includes(i) ? 1 : 0, 1); };
  for (let i = 0; i < 3; i++) codes(2, [0, 1]);
  const tables = bytes();
  // Red 31, green 0, blue 0, change 0
  codes(32, [0, 31]); put(0b1000, 4);
  const colors = bytes();
  // All points the brightest: 3 and 3 are 15
  codes(16, [0, 15]); put(0b11111111, 8);
  const patterns = bytes();
  put(0, 8 * 4);
  const level = bytes(), head = new Uint8Array(74), view = new DataView(head.buffer), parts = [tables, colors, patterns, level], starts = [];
  parts.reduce((at, p) => { starts.push(at); return at + p.length; }, 74);
  view.setUint16(0, 0x4878); view.setUint16(12, 4); view.setUint16(14, 4); head[16] = 1; head[17] = 1;
  const three = (at, v) => { head[at] = v >> 16; view.setUint16(at + 1, v & 0xFFFF); };
  for (const [at, i] of [[33, 1], [41, 2]]) { three(at, starts[i]); three(at + 3, parts[i].length); view.setUint16(at + 6, 1); }
  view.setUint16(65, tables.length); three(67, starts[0]); view.setUint32(70, starts[3]);
  const [block] = uncrunch(Uint8Array.from([head, ...parts].flatMap(p => [...p])), false);
  assert.equal(block.length, 8);
  // 8 is the bright end of the first row of ETC2's changes
  const points = etc2(block, 4, 4, false);
  for (let i = 0; i < 64; i += 4) assert.deepEqual([...points.slice(i, i + 4)], [255, 8, 8, 255]);
  assert.throws(() => uncrunch(new Uint8Array(100), false), /damaged/);
});

test('an animation can swap sprites', async () => {
  const { Clip } = await from('clip');
  const numbers = new Float32Array([0, 0, 0, 0, 0, 0, 0, .5, 0, 0, 0, 0, 0, 1]), words = new Uint32Array(numbers.buffer);
  words[1] = 1; words[2] = 0; words[8] = 1; words[9] = 0;
  const clip = new Clip({ m_MuscleClip: { m_StartTime: 0, m_StopTime: 1, m_LoopTime: true, m_Clip: { data: { m_StreamedClip: { curveCount: 1, data: words }, m_DenseClip: { m_CurveCount: 0 }, m_ConstantClip: { data: [] } } } }, m_ClipBindingConstant: { genericBindings: [{ path: 0, attribute: 0, typeID: 212, isPPtrCurve: 1 }], pptrCurveMapping: ['one', 'two'] } });
  assert.equal(clip.bindings[0].swaps, true);
  assert.deepEqual([.2, .7].map(t => clip.swapped[Math.round(clip.value(0, t))]), ['one', 'two']);
});

test('an environment turns its rings, zooms them and moves its lasers as the map says', async () => {
  const { chance, environmentFor, laserSpins, ringAngle, ringTurns, ringZooms } = await from('arcviewer/environment'), { blend } = await from('lights');
  const rules = { speed: 2, amount: 90, prop: 1, most: 5, angle: 0, step: 3 };
  const turns = ringTurns([{ t: 1, rotation: 90, step: 10, prop: 1, speed: 5, direction: 0 }, { t: 100, rotation: 45, step: 0, speed: 5, direction: 1 }], rules);
  near([ringAngle(turns, rules, 0, .9), ringAngle(turns, rules, 2, .9), ringAngle(turns, rules, 0, 90), ringAngle(turns, rules, 3, 90), ringAngle(turns, rules, 3, 200)], [0, 6, 90, 120, 45]);
  assert.ok(ringAngle(turns, rules, 9, 1.1) === 27 && ringAngle(turns, rules, 0, 1.1) > 0, 'the last ring begins later');
  const plain = ringTurns([{ t: 0 }, { t: 1 }], rules);
  assert.deepEqual(plain, ringTurns([{ t: 0 }, { t: 1 }], rules), 'the same each time');
  assert.ok(Math.abs(plain[0].to) === 90 && Math.abs(plain[0].step) <= 5);
  const zoom = ringZooms([{ t: 1 }, { t: 100 }, { t: 200, step: 7 }], { StartRingZoomParity: 0, CloseZoomStep: 2, FarZoomStep: 5, ZoomSpeed: 5 });
  near([zoom(0), zoom(90), zoom(190), zoom(300)], [2, 5, 2, 7]);

  const set = { RotatingLaserCount: 4, RandomizeRotatingLasers: 0, RotatingLaserStep: 0 };
  const own = laserSpins([{ t: 0, value: 1, direction: 1 }, { t: 2, value: 0, speed: 3, lock: true, direction: 0 }, { t: 3, value: 0 }], [], set), moved = (from, to) => own(0, 0, to) - own(0, 0, from);
  near([moved(0, 1), moved(2, 2.5), own(0, 0, 9)], [-20, 30, 0]);
  near([own(0, 1, 2) - own(0, 1, 2 - 1e-9)], [0]);
  const both = laserSpins([{ t: 1, value: 3 }], [{ t: 1, value: 3 }], { ...set, RandomizeRotatingLasers: 1 });
  near([both(0, 2, 5)], [both(1, 2, 5)]);

  assert.deepEqual(['TriangleEnvironment', 'CrabRaveEnvironment', 'WeaveEnvironment', undefined, 'constructor'].map(environmentFor), ['Triangle', 'Monstercat', 'Default', 'Default', 'Default']);
  assert.ok([...Array(50).keys()].every(i => chance(i, 3) >= 0 && chance(i, 3) < 1));
  near(blend([1, 0, 0], [0, 1, 0], .5), [.5, .5, 0]);
  near(blend([1, 0, 0], [0, 1, 0], .5, true), [1, 1, 0]);
});

test('every environment is complete', async () => {
  const { readFile, access } = await import('node:fs/promises'), at = name => new URL(`../HighSaber.Server/wwwroot/hyperviewer/arcviewer/environments/${name}`, import.meta.url), read = async name => JSON.parse(await readFile(at(name + '.json')));
  const { environmentFor } = await from('arcviewer/environment'), { meshes, looks } = await read('shared');
  for (const name of ['Default', 'Origins', 'Triangle', 'Nice', 'BigMirror', 'Dragons', 'KDA', 'Monstercat', 'Panic', 'Timbaland', 'FitBeat', 'LinkinPark', 'Kaleidoscope']) {
    assert.equal(environmentFor(name + 'Environment'), name);
    const { frames, items, rules } = await read(name);
    frames.forEach((f, i) => assert.ok(f.on < i && f.before.length === 12, name));
    for (const i of items) assert.ok(i.on < frames.length && i.m.length === 12 && looks[i.look] && (['cube', 'quad'].includes(i.shape) || meshes[i.shape]), `${name}: ${i.shape}, ${i.look}`);
    assert.ok(items.some(i => i.glow) && rules.FogAttenuation > 0, name);
  }
  for (const look of Object.values(looks)) for (const picture of [look.picture, look.bump, look.gloss]) if (picture) await access(at(picture[0] + '.webp'));
});

test('a map\'s own shapes keep their places, materials and lights', async () => {
  const { isBare, piecesOf } = await from('scenery'), { Lights } = await from('lights'), { Events } = await from('events'), { shapeOf } = await from('primitives');
  const [cube, lamp] = piecesOf({ materials: { shine: { shader: 'OpaqueLight', color: [1, 0, 0] } }, environment: [{ geometry: { type: 'Cube', material: { shader: 'Standard', track: 'm' } }, position: [1, 2, 3], track: 'a' }, { geometry: { type: 'Quad', material: 'shine' }, components: { ILightWithId: { type: 4, lightID: 7 } } }, { id: 'Spectrograms', active: false }, null] });
  assert.deepEqual([cube.position, cube.tint, cube.tracks, cube.lit, lamp.color, lamp.lit], [[1, 2, 3], 'm', ['a'], false, [1, 0, 0], true]);
  const lights = new Lights({ basic: [{ t: 1, type: 4, value: 1, f: 1, ids: [7], gradient: { duration: 2, start: [0, 0, 0, 1], end: [1, 0, 1, 1] } }, { t: 1, type: 4, value: 1, f: 1, ids: [8] }] }, {}, 120), line = lights.lineOf(lamp.light, lamp.id);
  assert.equal(line.length, 1);
  assert.equal(lights.show(line, .5), null);
  near(lights.show(line, 2, true), [.5, 0, .5, .5]);
  const events = new Events({ customEvents: [{ b: 4, t: 'AnimateTrack', d: { track: 'a', position: [5, 5, 5] } }] }, new Clock(60), null);
  near([...events.placed(cube.tracks, 0, cube)].slice(12, 15), [1, 2, 3]);
  near([...events.placed(cube.tracks, 5, cube)].slice(12, 15), [5, 5, 5]);
  assert.ok(isBare([{ id: 'Environment', lookupMethod: 'Contains', active: false }]) && !isBare([{ id: 'Spectrograms', active: false }]));
  assert.ok(shapeOf('Triangle').indices.length === 6 && shapeOf('Nothing') === null);
});

test('models of a preset stand in for notes, and are cut like them', async () => {
  const { Dress, planeIn } = await from('sabers'), { place, point } = await from('math');
  const made = [], shapes = { model: (mesh, grown, turned) => { made.push([grown, turned]); return { count: 3 }; }, solid: (...how) => how, layer: (...how) => ['glass', ...how] };
  const part = (more, solid = 1) => ({ kind: 'model', way: [[0, 0, -.2, 0, 0, 0, .5, .5, .5, 0, 0, 0]], size: [], shape: [], colors: [0, 1, 0, 0, 0], alpha: [0, solid], own: true, side: 2, order: 2500, model: { mesh: 0, grown: .01, turned: false, solid: solid === 1, covers: true, ...more } });
  const flat = { points: [0, 0, 0, 1, 0, 0, 0, 1, 0] }, dress = new Dress(shapes, [part(), part({ mesh: 5 }), part({}, .4)], [flat], [0, 0, 1]), drawn = [];
  dress.show((...what) => drawn.push(what), place([0, 1, 5], [0, 0, 0, 1], [1, 1, 1]), 0, [0, 0, 1], .25, [0, 0, 1, .1]);
  assert.deepEqual([drawn.length, made.length, drawn[0][0], drawn[1][0][0]], [2, 1, [0, 2500, true, true], 'glass']);
  // Whole, it is drawn as before
  dress.show((...what) => drawn.push(what), place([0, 1, 5], [0, 0, 0, 1], [1, 1, 1]), 0, [0, 0, 1]);
  assert.deepEqual(drawn[2][0], [0, 2500, true]);
  near([...drawn[0][2]].slice(12, 15), [0, 1, 4.8]);
  near(drawn[0][3].get('_Color'), [0, 0, 1, 0]);
  const way = place([0, 0, -.2], [0, 0, 0, 1], [.5, .5, .5]), inside = planeIn(way, [0, 0, 1, .1]), p = [.3, .1, .6], out = point(way, p);
  near([inside[2] * p[2] + inside[3]], [out[2] + .1]);
});

test('a thrown saber is where the recording saw it, and back in the hand after', async () => {
  const { trickAt } = await import('../HighSaber.Server/wwwroot/hyperviewer/replay.js');
  const half = Math.SQRT1_2, stretches = [{ t: [1, 2], p: [0, 1, 0, 0, 0, 0, 1, 2, 1, 4, 0, half, 0, half] }, { t: [5, 6], p: [0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1] }];
  assert.equal(trickAt(stretches, .5), null);
  assert.equal(trickAt(stretches, 3), null);
  const middle = trickAt(stretches, 1.5);
  assert.deepEqual(middle.position, [1, 1, 2]);
  assert.ok(Math.abs(Math.hypot(...middle.rotation) - 1) < 1e-9);
  assert.ok(Math.abs(middle.rotation[1] - Math.sin(Math.PI / 8)) < .02);
  assert.deepEqual(trickAt(stretches, 5.5).position, [0, 0, 0]);
  assert.equal(trickAt(null, 1), null);
});

test('a trail follows the hand with the size, colours and picture of its preset', async () => {
  const { Trail, columnsOf, sheetAt } = await from('sabers');
  // Two pictures side by side and two rows, two a second, from the top left one
  const at = [0, .5, 1, 1.5, 2].map(t => sheetAt([4, 2, 2, .5], t));
  near(at[0], [2, 2, 0, .5]);
  assert.equal(new Set(at.slice(0, 4).map(String)).size, 4);
  assert.deepEqual(at[4], at[0]);

  const band = { faces: false, mix: 0, shape: [0, 1, 1, 1], colors: [0, 1, 1, 1, 1, .5, 1, 1, 1, 1], alpha: [0, 0, 1, 1], picture: { file: 'a', place: [1, 1, 0, 0], moves: [2, 0], sheet: [1, 1, 1, 0] }, opacity: null };
  assert.deepEqual(columnsOf(band), [0, .5, 1]);
  const shapes = { band: (pieces, across) => ({ points: new Float32Array((pieces + 1) * across.length * 3), tints: new Float32Array((pieces + 1) * across.length * 4), save() {} }), trail: (...what) => what, picture: file => ({ file, now: null }) };
  const part = { kind: 'trail', order: 0, size: [.5, .2, 1], shape: [0, 1, 1, 0], colors: [0, 1, 1, 1, 1, 1, 1, 1, 1, 1], alpha: [0, 1], own: false, way: [], turns: [], band };
  const trail = new Trail(shapes, part, [1, 1, 1], { a: 'b64' });
  assert.equal(trail.paint[2].file, 'b64');
  let put;
  // Until its picture is there it would be a sheet of light
  trail.show((...what) => put = what, 3, t => ({ position: [t, 0, 0], rotation: [0, 0, 0, 1] }), [0, 0, -5]);
  assert.equal(put, undefined);
  trail.needs.forEach(p => { if (p) p.now = {}; });
  trail.show((...what) => put = what, 3, t => ({ position: [t, 0, 0], rotation: [0, 0, 0, 1] }), [0, 0, -5]);
  const points = trail.mesh.points, last = points.length - 9;
  // Begins at the hand's place now, from the tip down by its width, and ends half a second behind with nothing left of it
  near([...points.slice(0, 9)], [3, 0, 1, 3, 0, .9, 3, 0, .8].map(Math.fround));
  near([...points.slice(last)], [2.5, 0, 1, 2.5, 0, 1, 2.5, 0, 1]);
  assert.equal(put[3].get('_Moves')[0], 6);
});

test('a video whose picture is not ready yet does not stop the replay', async () => {
  const { Films } = await from('film');
  const video = { readyState: 4, duration: 10, currentTime: 0, paused: true, pause() {}, play: async () => {} }, was = globalThis.document;
  globalThis.document = { createElement: () => video };
  try {
    let asked = 0;
    const films = new Films({ film() { if (++asked === 1) throw new Error('Failed to copy content from video element.'); } });
    const things = [{ age: 0, nodes: [{ film: { bytes: () => new Uint8Array(1), length: 10, speed: 1, texture: {} } }] }];
    for (let i = 0; i < 3; i++) films.show(things, 0);
    // Tried again once, and then the same picture isn't copied twice
    assert.equal(asked, 2);
  } finally { globalThis.document = was; }
});

test('the halves of a cut note fly apart and away', async () => {
  const { flown, lifeOf, seenFrom, thrown } = await from('debris');
  assert.deepEqual([lifeOf(.01), lifeOf(9)], [.3, 3]);
  assert.ok(Math.abs(lifeOf(.5) - .825) < 1e-12);
  const cut = { normal: [1, 0, 0], swing: [0, -1, 0], speed: 20, moves: [0, 0, -10], height: 1, next: .5, seed: 3 }, note = { position: [0, 1, 1], rotation: [0, 0, 0, 1], normal: [1, 0, 0] }, parts = thrown(cut);
  // Right before the eyes they would hide everything else
  assert.deepEqual([.4, .8, 1.3, 3].map(z => seenFrom([0, 1.7, 0], [0, 1.7, z])), [0, 0, 1, 1]);
  // Both begin as the whole note
  for (const part of parts) near([...Object.values(flown(part, note, 0)).flat()], [0, 1, 1, 0, 0, 0, 1]);
  const [right, left] = parts.map(part => flown(part, note, .2));
  assert.ok(right.position[0] > .3 && left.position[0] < -.3);
  // Down with the swing, on with the note, and turned against each other
  for (const half of [right, left]) assert.ok(half.position[1] < .8 && half.position[2] < .6);
  assert.ok(right.rotation[2] * left.rotation[2] < 0);
  // High ones aren't pushed down, and a replay looks the same every time
  assert.ok(thrown({ ...cut, height: 1.8 })[0].speed[1] > -.3);
  assert.deepEqual(thrown(cut), parts);
});

test('light groups follow chunks, seeds and limits', async () => {
  const { angleOf, chosen, stepsOf } = await from('groups'), f = { type: 1, p0: 1, p1: 0, reverse: false, chunks: 0, random: 0, seed: 0, limit: 0 };
  assert.deepEqual(stepsOf({ ...f, chunks: 2 }, 6), [[0, 1, 2], [3, 4, 5]]);
  assert.deepEqual(stepsOf({ ...f, chunks: 4 }, 6).flat(), [0, 1, 2, 3, 4, 5]);
  assert.deepEqual(chosen({ ...f, limit: .5 }, 6), [0, 1, 2]);
  const mixed = chosen({ ...f, random: 2, seed: 7 }, 12);
  assert.deepEqual(mixed, chosen({ ...f, random: 2, seed: 7 }, 12));
  assert.notDeepEqual(mixed, chosen({ ...f, random: 2, seed: 8 }, 12));
  assert.deepEqual([...mixed].sort((a, b) => a - b), chosen(f, 12));
  // Some of them by chance, in their own order
  const some = chosen({ ...f, random: 3, seed: 7, limit: .5 }, 12);
  assert.equal(some.length, 6);
  assert.deepEqual(some, [...some].sort((a, b) => a - b));
  const line = [{ t: 1, v: 350, ease: 0 }, { t: 2, v: 10, ease: 0, direction: 0 }];
  assert.equal(angleOf(line, 0), null);
  near([angleOf(line, 1), angleOf(line, 1.5), angleOf(line, 3)], [350, angleOf(line, 1.5), 10]);
  // The short way over 360, unless it says the other one
  assert.ok(angleOf(line, 1.999) > 350);
  assert.ok(angleOf([line[0], { ...line[1], direction: 2 }], 1.999) < 20);
});

test('colours are the environment\'s, under the map\'s own', async () => {
  const { colorsFor } = await from('stages'), first = colorsFor('DefaultEnvironment');
  assert.deepEqual(colorsFor('SomethingNewEnvironment'), first);
  assert.notDeepEqual(colorsFor('KDAEnvironment'), first);
  const own = colorsFor('KDAEnvironment', { envLeft: [1, 2, 3] }, null);
  assert.deepEqual(own.envLeft, [1, 2, 3]);
  assert.equal(own.envLeftBoost, undefined);
});

test('pieces a map takes away are found, and its mirrors show what is above them', async () => {
  const { hiddenKinds, isBare } = await from('scenery'), { mirrored } = await from('math'), { environmentFor } = await import('../HighSaber.Server/wwwroot/hyperviewer/arcviewer/environment.js');
  const off = (id, lookupMethod = 'Contains') => ({ id, lookupMethod, active: false });
  assert.deepEqual([...hiddenKinds([off('Window')], 'DefaultEnvironment')], ['windows']);
  assert.ok(hiddenKinds([off('SmallTrackLaneRing\\(Clone\\)$', 'Regex')], 'DefaultEnvironment').has('small'));
  assert.equal(hiddenKinds([off('(', 'Regex')], 'DefaultEnvironment').size, 0);
  assert.ok(isBare([off('Environment', 'EndsWith')]) && !isBare([off('Window')]));
  assert.deepEqual(['Dragons2Environment', 'Panic2Environment', 'WeaveEnvironment'].map(environmentFor).slice(0, 2), ['Dragons', 'Panic']);
  const view = Float32Array.from([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -1.7, 0, 1]), projection = Float32Array.from([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, -1, -1, 0, 0, -.1, 0]);
  const seen = mirrored({ position: [1, 1.7, 2], view, projection }, 0);
  near(seen.position, [1, -1.7, 2]);
  assert.ok([...seen.projection].every(Number.isFinite));
});

test('the pieces of the Halloween scenery a map moves are drawn where it puts them', async () => {
  const { halloweenGround, halloweenOf, halloweenShape } = await from('halloween');
  const environment = [
    { id: 'HalloweenEnvironment.[0]Environment.[5]GroundStone (12)', position: [1, 2, 3], track: 'path' },
    { id: 'Environment.[7]Tree3$', localPosition: [0, 0, 9], active: true },
    { id: 'Environment.[7]Moon', position: [0, 20, 90] },
    { id: 'Environment.[9]TombStone', position: [0, 0, 4], active: false },
    { id: 'Environment.[9]Fence' },
    { id: 'Environment.[2]Ground', position: [0, -4, 0] },
    { id: 'Environment', components: { BloomFogEnvironment: { startY: -5, height: 3 } } }];
  const pieces = halloweenOf(environment);
  assert.deepEqual(pieces.map(p => p.type), ['Halloween stone', 'Halloween tree 3', 'Halloween moon']);
  assert.deepEqual([pieces[0].position, pieces[0].tracks, pieces[2].light], [[1, 2, 3], ['path'], 1]);
  for (const { type } of pieces) {
    const { attributes, indices } = halloweenShape(type), points = attributes.get('in_POSITION0').data;
    assert.ok(points.length && points.every(Number.isFinite) && indices.every(i => i < points.length / 3), type);
  }
  assert.equal(halloweenShape('Cube'), null);
  const { ground, mist } = halloweenGround(environment);
  assert.deepEqual([ground, mist], [-4, [-5, -2]]);
  assert.equal(halloweenGround([{ id: 'Environment.[2]Ground', active: false }]), null);
});

// Somebody whose head is at a place, with hands that swing or don't
const player = (position, swing = 0) => t => ({ head: { position: position(t), rotation: [0, 0, 0, 1] }, ...Object.fromEntries([['left', -1], ['right', 1]].map(([name, s]) => [name, { position: position(t).map((v, k) => v + [s * .25, -.5 + Math.sin(t * 9 * s) * swing, .35][k]), rotation: [0, 0, 0, 1] }])) });

test('the network of hips and legs treats left and right alike and stays within a body', async () => {
  const { bodyOf, DOES, KNOWN } = await from('people'), told = Object.fromEntries(KNOWN.map(name => [name, 0]));
  Object.assign(told, { leftX: -.15, leftY: -.2, leftZ: .2, rightX: .2, rightY: -.1, rightZ: .25, leftSlowX: -.15, leftSlowY: -.2, leftSlowZ: .2, rightSlowX: .2, rightSlowY: -.1, rightSlowZ: .25, tiltX: .1 });
  const mirror = { ...told, tiltX: -.1 };
  for (const slow of ['', 'Slow']) for (const [a, b] of [['left', 'right'], ['right', 'left']]) for (const k of 'XYZ') mirror[a + slow + k] = told[b + slow + k] * (k === 'X' ? -1 : 1);
  const [one, two] = [told, mirror].map(t => Object.fromEntries([...bodyOf(KNOWN.map(name => t[name]))].map((v, i) => [DOES[i], v])));
  for (const name of ['hipsZ', 'back', 'feetZ', 'apartX']) assert.ok(Math.abs(one[name] - two[name]) < 1e-9, name);
  for (const name of ['hipsX', 'hipsTurn', 'feetX', 'apartZ']) assert.ok(Math.abs(one[name] + two[name]) < 1e-9, name);
  assert.ok(Math.abs(one.leftTurn + two.rightTurn) < 1e-9);
  assert.ok(one.apartX > .1 && one.apartX < .35, 'feet stand next to each other');
  // Whatever a broken replay says
  for (const v of [1e3, -1e3]) assert.ok(bodyOf(KNOWN.map(() => v)).every(x => Math.abs(x) < 20));
});

test('feet follow the player with steps and don\'t slide', async () => {
  const { Motion } = await from('body'), steps = f => f.up.reduce((sum, v, i) => sum + (v > 0 && !(f.up[i - 1] > 0)), 0);
  const none = new Motion(player(t => [Math.sin(t * 3) * .03, 1.7, 0]), 20);
  assert.ok(none.feet.every(f => steps(f) <= 2), 'swaying takes hardly any steps');
  // Half a metre to the right at 5 s
  const moved = new Motion(player(t => [Math.min(.5, Math.max(0, t - 5)), 1.7, 0]), 12), [left, right] = moved.at(11).feet;
  assert.ok(moved.feet.every(f => steps(f) > 0));
  // Under the player, and as far apart as people stand
  assert.ok(Math.abs((left.x + right.x) / 2 - .5) < .12 && right.x - left.x > .2 && right.x - left.x < .55, `${left.x} ${right.x}`);
  // Who plays shifts from one foot to the other
  const plays = new Motion(player(t => [Math.sin(t * 2) * .04, 1.7, 0], .3), 30);
  assert.ok(plays.feet.every(f => steps(f) >= 4 && steps(f) < 40), plays.feet.map(steps).join());
  for (const one of [moved, plays]) for (let i = 1; i < one.count; i++) {
    for (const f of one.feet) if (!f.up[i] && !f.up[i - 1]) assert.ok(Math.hypot(f.x[i] - f.x[i - 1], f.z[i] - f.z[i - 1]) < .012, 'a foot on the floor doesn\'t slide');
    // Only somebody in a hurry lifts the second one a little early
    assert.ok(Math.min(...one.feet.map(f => f.up[i])) < (one === plays ? 1e-6 : .06), 'one foot is on the floor');
  }
  assert.deepEqual(moved.at(7.3), moved.at(7.3));
});

test('players with much pp get a larger network, whose feet stay where they are as real ones do', async () => {
  const { Motion } = await from('body'), { bodyOf, DOES, KNOWN } = await from('people'), { PLUS } = await from('plus'), { LAYERS } = await from('legs');
  const count = layers => layers.reduce((sum, l) => sum + l.weight.length + l.bias.length, 0), times = (count(PLUS.layers) + 30) / (count(LAYERS) + 30);
  assert.ok(Math.abs(times - 3.25) < .01, `${times} times the numbers`);
  const into = PLUS.into, told = Float64Array.from(into, (_, i) => Math.sin(i * 1.7) * .1), other = told.map((_, i) => told[into[i][0]] * into[i][1]), one = bodyOf(told, PLUS).slice(), two = bodyOf(other, PLUS), at = name => DOES.indexOf(name);
  assert.equal(into.length, KNOWN.length + PLUS.seconds.length * PLUS.names.length);
  assert.ok(Math.abs(one[at('hipsX')] + two[at('hipsX')]) < 1e-9 && Math.abs(one[at('leftTurn')] + two[at('rightTurn')]) < 1e-9, 'left and right alike');
  for (const v of [1e3, -1e3]) assert.ok(bodyOf(into.map(() => v), PLUS).every(x => Math.abs(x) < 20));
  const steps = f => f.up.reduce((sum, v, i) => sum + (v > 0 && !(f.up[i - 1] > 0)), 0), make = (pose, end, advanced = false) => new Motion(pose, end, .07, .11, advanced, PLUS);
  for (const advanced of [false, true]) {
    const plays = make(player(t => [Math.sin(t * 2) * .04, 1.7, 0], .3), 30, advanced), moved = make(player(t => [Math.min(.5, Math.max(0, t - 5)), 1.7, 0]), 12, advanced), [left, right] = moved.at(11).feet;
    assert.ok(plays.feet.every(f => steps(f) <= 4), 'who plays on the spot stays there: ' + plays.feet.map(steps));
    assert.ok(moved.feet.every(f => steps(f) > 0) && Math.abs((left.x + right.x) / 2 - .5) < .12 && right.x - left.x > .2 && right.x - left.x < .55, `${left.x} ${right.x}`);
    for (const m of [plays, moved]) for (let i = 1; i < m.count; i++) for (const f of m.feet) {
      assert.ok([f.x[i], f.z[i], f.yaw[i], m.hips[i]].every(Number.isFinite));
      if (!f.up[i] && !f.up[i - 1]) assert.ok(Math.hypot(f.x[i] - f.x[i - 1], f.z[i] - f.z[i - 1]) < .012, 'a foot on the floor doesn\'t slide');
    }
  }
  // Nobody else changes
  const pose = player(t => [Math.sin(t * 2) * .04, 1.7, 0], .3), before = new Motion(pose, 10).at(8);
  make(pose, 10);
  assert.deepEqual(new Motion(pose, 10).at(8), before);
});

test('a body turns with its hands, the same to both sides', async () => {
  const { Motion } = await from('body'), still = player(() => [0, 1.7, 0]), turn = side => { const m = new Motion(t => { const p = still(t); p.left.position[2] += .3 * side; p.right.position[2] -= .3 * side; return p; }, 4).at(2); return [m.hips, m.chest, m.x]; };
  const [one, other] = [turn(1), turn(-1)];
  assert.ok(one[1] > .2 && one[0] > .1 && one[1] >= one[0] * .9, `the left hand ahead turns to the right: ${one}`);
  one.forEach((v, i) => assert.ok(Math.abs(v + other[i]) < .01, `${v} ${other[i]}`));
});

test('a head moves as it was recorded, without its shaking', async () => {
  const { Motion } = await from('body'), way = t => [Math.sin(t * 4) * .2, 1.6 + Math.sin(t * 3) * .1, 0], shakes = t => way(t).map((v, k) => v + Math.sin(t * 170 + k) * .004), motion = new Motion(player(shakes), 10);
  let off = 0, jumps = [0, 0];
  for (let t = 1; t < 9; t += 1 / 60) {
    const at = u => motion.at(u).head.position;
    off = Math.max(off, Math.hypot(...at(t).map((v, k) => v - way(t)[k])));
    [shakes, at].forEach((f, n) => { jumps[n] += Math.abs(f(t + 1 / 60)[1] - 2 * f(t)[1] + f(t - 1 / 60)[1]); });
  }
  assert.ok(off < .012, `${off} m from where it was`);
  assert.ok(jumps[1] < jumps[0] / 5, jumps.join(' '));
});

// A person of sticks, 1.7 m tall with the arms out, as a VRM file. Older files look the other way
function stickVrm(newer = false) {
  const way = newer ? -1 : 1, places = { hips: [null, 0, .95, 0], spine: ['hips', 0, .15, 0], chest: ['spine', 0, .15, 0], neck: ['chest', 0, .2, 0], head: ['neck', 0, .1, 0] };
  for (const [side, s] of [['left', -1], ['right', 1]]) Object.assign(places, { [side + 'UpperArm']: ['chest', s * .18, .12, 0], [side + 'LowerArm']: [side + 'UpperArm', s * .28, 0, 0], [side + 'Hand']: [side + 'LowerArm', s * .25, 0, 0], [side + 'UpperLeg']: ['hips', s * .09, -.03, 0], [side + 'LowerLeg']: [side + 'UpperLeg', 0, -.42, 0], [side + 'Foot']: [side + 'LowerLeg', 0, -.42, 0] });
  const names = Object.keys(places), nodes = names.map(name => ({ name, translation: [places[name][1] * way, places[name][2], places[name][3]], children: names.flatMap((n, i) => places[n][0] === name ? [i] : []) }));
  nodes.forEach(n => n.children.length || delete n.children);
  nodes.push({ name: 'skin', mesh: 0, skin: 0 });
  // One triangle that hangs on the left hand
  const points = new Float32Array([-.71 * way, 1.57, 0, -.75 * way, 1.57, 0, -.75 * way, 1.6, 0]), joints = new Uint8Array(12).map((_, i) => i % 4 ? 0 : 0), weights = new Float32Array(12).map((_, i) => i % 4 ? 0 : 1), hand = names.indexOf('leftHand'), bind = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, .71 * way, -1.57, 0, 1]);
  const data = Buffer.concat([points, weights, bind, joints].map(a => Buffer.from(a.buffer))), views = [[0, 36], [36, 48], [84, 64], [148, 12]].map(([byteOffset, byteLength]) => ({ buffer: 0, byteOffset, byteLength }));
  const human = Object.fromEntries(names.map((bone, node) => [bone, { node }]));
  const json = { asset: { version: '2.0' }, scene: 0, scenes: [{ nodes: [0, nodes.length - 1] }], nodes, meshes: [{ primitives: [{ attributes: { POSITION: 0, WEIGHTS_0: 1, JOINTS_0: 3 } }] }], skins: [{ joints: [hand], inverseBindMatrices: 2 }], buffers: [{ byteLength: data.length }], bufferViews: views,
    accessors: [{ bufferView: 0, componentType: 5126, count: 3, type: 'VEC3' }, { bufferView: 1, componentType: 5126, count: 3, type: 'VEC4' }, { bufferView: 2, componentType: 5126, count: 1, type: 'MAT4' }, { bufferView: 3, componentType: 5121, count: 3, type: 'VEC4' }],
    extensions: newer ? { VRMC_vrm: { humanoid: { humanBones: human } } } : { VRM: { humanoid: { humanBones: names.map((bone, node) => ({ bone, node })) } } } };
  const text = Buffer.from(JSON.stringify(json)), padded = Buffer.concat([text, Buffer.alloc(-text.length & 3, 32)]), word = n => { const b = Buffer.alloc(4); b.writeUInt32LE(n); return b; };
  return new Uint8Array(Buffer.concat([Buffer.from('glTF'), word(2), word(28 + padded.length + data.length), word(padded.length), Buffer.from('JSON'), padded, word(data.length), Buffer.from('BIN\0'), data]));
}

test('with Advanced+ a jump leaves the floor and walking takes a step for each bob', async () => {
  const { Motion } = await from('body'), up = (m, t) => m.at(t).feet.map(f => f.up);
  // Crouches at 4.5 s, flies for half a second from 5 s and gives way at the landing
  const dip = (u, long, deep) => u > 0 && u < long ? -deep * Math.sin(Math.PI * u / long) : 0, high = t => 1.7 + (t >= 5 && t <= 5.5 ? 4.905 * (t - 5) * (5.5 - t) : dip(t - 4.45, .55, .2) + dip(t - 5.5, .45, .15));
  const jump = player(t => [0, high(t), 0]), flies = new Motion(jump, 10, .2, 0, true), stays = new Motion(jump, 10);
  assert.equal(flies.jumps.length, 1);
  assert.ok(Math.min(...up(flies, 5.25)) > .03 && Math.min(...up(stays, 5.25)) < .01, 'only Advanced+ takes both feet off the floor');
  assert.ok([4, 6.5].every(t => Math.min(...up(flies, t)) < 1e-6));
  // Walks 1.2 m/s for 6 s, with 2 steps a second. The head is lowest when a foot comes down
  const walk = player(t => { const u = Math.min(6, Math.max(0, t - 2)); return [Math.sin(u * Math.PI * 2) * .02, 1.7 - Math.cos(u * Math.PI * 4) * .02, u * 1.2]; }), walks = new Motion(walk, 10, .2, 0, true), lands = walks.feet.map(f => Array.from(f.up).flatMap((v, i, all) => i && all[i - 1] > 0 && !(v > 0) ? [i] : []).filter(i => i > 2.5 / 10 * walks.count && i < 7.5 / 10 * walks.count));
  assert.ok(lands.every(l => l.length >= 4 && l.length <= 6), lands.map(l => l.length).join());
  const order = lands.flatMap((l, k) => l.map(i => [i, k])).sort((a, b) => a[0] - b[0]).map(([, k]) => k);
  assert.ok(order.every((k, i) => !i || k !== order[i - 1]), 'left and right take turns');
  for (let t = 0; t < 10; t += .05) for (const f of walks.at(t).feet) assert.ok(Math.hypot(f.x - walk(t).head.position[0], f.z - walk(t).head.position[2]) < .9, 'legs reach the feet');
});

test('a VRM\'s triangles face outwards', async () => {
  const { readAvatar } = await from('avatar');
  // The file\'s triangle faces the front of the avatar, which is the far side for one kind and the near side for the other
  for (const newer of [false, true]) {
    const { meshes: [{ points: p, indices }], bones, nodes } = readAvatar(stickVrm(newer)), [a, b, c] = Array.from(indices, i => i * 3), file = [-.71, -.75, -.75].map(x => x * (newer ? -1 : 1)), before = Math.sign((file[1] - file[0]) * .03);
    // Unity\'s way round: a mirrored file has its triangles turned as well
    assert.equal(Math.sign((p[b] - p[a]) * (p[c + 1] - p[a + 1]) - (p[b + 1] - p[a + 1]) * (p[c] - p[a])), newer ? before : -before);
    assert.ok(nodes.every(n => n.parent < nodes.length) && bones.head >= 0);
  }
});

test('in first person an avatar has arms, hands, hips and legs, but no head or chest', async () => {
  const { readAvatar, limbs } = await from('avatar'), model = readAvatar(stickVrm()), { bones } = model;
  model.nodes.push({ ...model.nodes[bones.head], name: 'hair', parent: bones.head }, { ...model.nodes[bones.hips], name: 'skirt', parent: bones.hips });
  const seen = on => { return limbs(model, { node: 0, points: new Float32Array(9), indices: new Uint32Array([0, 1, 2]), skin: { bones: [on], joints: new Uint16Array(12), weights: new Float32Array(12).map((_, i) => +!(i % 4)) } }).some(i => i > 0); };
  for (const name of ['hips', 'leftUpperLeg', 'rightFoot', 'leftUpperArm', 'rightLowerArm', 'leftHand']) assert.ok(seen(bones[name]), name);
  for (const name of ['head', 'neck', 'chest', 'spine']) assert.ok(!seen(bones[name]), name);
  assert.ok(!seen(model.nodes.length - 2) && seen(model.nodes.length - 1), 'hair goes with the head and a skirt stays with the hips');
  // With the torso, the body up to the neck is there too, and still no head or hair
  const torso = on => limbs(model, { node: 0, points: new Float32Array(9), indices: new Uint32Array([0, 1, 2]), skin: { bones: [on], joints: new Uint16Array(12), weights: new Float32Array(12).map((_, i) => +!(i % 4)) } }, true).some(i => i > 0);
  for (const name of ['spine', 'chest', 'hips', 'leftHand']) assert.ok(torso(bones[name]), name);
  for (const name of ['head', 'neck']) assert.ok(!torso(bones[name]), name);
  assert.ok(!torso(model.nodes.length - 2), 'hair stays away with the head');
});

test('a saber runs through the fist', async () => {
  const { readAvatar } = await from('avatar'), { Body } = await from('body'), { rotate, spin } = await from('math'), model = readAvatar(stickVrm()), { nodes, bones } = model;
  // A fist: a palm, and a tube around a hollow, 6 cm from the wrist and 3 cm under it
  const hand = bones.rightHand, finger = (name, z) => nodes.push({ ...nodes[hand], name, parent: hand, position: [.08, 0, z] });
  finger('Index', .03); finger('Little', -.03);
  const wrist = new Body(model).rest[hand].p, points = [], bind = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, ...wrist.map(v => -v), 1]);
  for (let z = 0; z < 9; z++) for (let a = 0; a < 24; a++) points.push(wrist[0] + .06 + Math.cos(a / 12 * Math.PI) * .03, wrist[1] - .03 + Math.sin(a / 12 * Math.PI) * .03, wrist[2] - .04 + z * .01);
  for (let x = 0; x < 10; x++) for (let z = 0; z < 9; z++) points.push(wrist[0] + x * .01, wrist[1], wrist[2] - .04 + z * .01);
  const count = points.length / 3;
  model.meshes = [{ node: 0, points: Float32Array.from(points), indices: new Uint32Array(0), skin: { bones: [hand], binds: [bind], joints: new Uint16Array(count * 4), weights: new Float32Array(count * 4).map((_, i) => +!(i % 4)) } }];
  const body = new Body(model), { position, rotation } = body.grips.right, back = ([x, y, z, w]) => [-x, -y, -z, w];
  // Where the middle of the handle is, seen from the wrist
  const at = rotate(back(spin(rotation, back(body.rest[hand].r))), body.middles.right.map((v, i) => v - position[i]));
  assert.ok(Math.hypot(at[0] - .06, at[1] + .03) < .006, at.join());
});

test('wrists turn and bend no further than a person\'s, however the saber is turned', async () => {
  const { readAvatar } = await from('avatar'), { Body } = await from('body'), { rotate, spin } = await from('math'), model = readAvatar(stickVrm()), body = new Body(model), back = ([x, y, z, w]) => [-x, -y, -z, w], spun = (axis, a) => [...axis.map(v => v * Math.sin(a / 2)), Math.cos(a / 2)];
  // The sabers go round and round, and over
  const pose = t => ({ head: { position: [0, 1.6, 0], rotation: [0, 0, 0, 1] }, left: { position: [-.3, 1.2, .35], rotation: spin(spun([1, 0, 0], Math.sin(t * 2) * 1.5), spun([0, 0, 1], t * 3)) }, right: { position: [.3, 1.2, .35], rotation: spin(spun([0, 1, 0], Math.sin(t * 2)), spun([0, 0, 1], -t * 3)) } });
  body.walk(pose, 12);
  const last = {};
  for (let t = 1; t < 11; t += 1 / 60) {
    body.pose(t, pose(t));
    for (const side of ['left', 'right']) {
      const turn = i => { let q = [0, 0, 0, 1]; const all = []; for (; i >= 0; i = model.nodes[i].parent) all.unshift(i); for (const k of all) q = spin(q, body.r[k]); return q; }, [lower, hand] = [side + 'LowerArm', side + 'Hand'].map(b => model.bones[b]);
      const of = i => spin(turn(i), back(body.rest[i].r)), relative = spin(back(of(lower)), of(hand)), axis = [side === 'left' ? -1 : 1, 0, 0], twist = 2 * Math.atan2(relative[0] * axis[0], relative[3]), near = twist - 2 * Math.PI * Math.round(twist / 2 / Math.PI), bend = Math.acos(Math.min(1, rotate(relative, axis)[0] * axis[0]));
      assert.ok(Math.abs(near) < 1.2, `${side} wrist turned by ${near} at ${t}`);
      assert.ok(bend < 1.9, `${side} wrist bent by ${bend} at ${t}`);
      if (last[side] !== undefined) assert.ok(Math.abs(near - last[side]) < .6, `${side} wrist jumps from ${last[side]} to ${near} at ${t}`);
      last[side] = near;
    }
  }
});

/** A stick figure in cloth: each piece is [shape, bones], and shape(around, down) gives a corner and its weights on those bones. */
function dressed({ readAvatar, rig, carried }, pieces) {
  const model = readAvatar(stickVrm()), stands = i => { const p = [0, 0, 0]; for (; i >= 0; i = model.nodes[i].parent) model.nodes[i].position.forEach((v, k) => { p[k] += v; }); return p; };
  model.meshes = pieces.map(([shape, bones]) => {
    const points = [], indices = [], joints = [], weights = [], around = 24, high = 12;
    for (let y = 0; y <= high; y++) for (let a = 0; a < around; a++) { const [x, h, z, w] = shape(a / around * 2 * Math.PI, y / high); points.push(x, h, z); joints.push(0, 1, 2, 0); weights.push(...w, 0); if (y < high) { const p = y * around + a, q = y * around + (a + 1) % around; indices.push(p, q, p + around, q, q + around, p + around); } }
    const list = bones.map(b => model.bones[b]);
    return { node: 0, count: points.length / 3, points: Float32Array.from(points), normals: null, indices: Uint32Array.from(indices), parts: [], skin: { bones: list, binds: list.map(i => { const p = stands(i); return new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -p[0], -p[1], -p[2], 1]); }), joints: Uint16Array.from(joints), weights: Float32Array.from(weights) } };
  });
  model.rigged = rig(model);
  return Object.assign(model, carried(model));
}

test('cloth without bones gets some, hangs down and stays outside of the legs', async () => {
  const { readAvatar } = await from('avatar'), { rig, carried } = await from('rig'), { Body } = await from('body');
  const dress = (shape, bones) => dressed({ readAvatar, rig, carried }, [[shape, bones]]);
  const legs = ['hips', 'leftUpperLeg', 'rightUpperLeg'], skirt = dress((a, y) => [Math.sin(a) * (.15 + y * .12), 1 - y * .5, Math.cos(a) * (.13 + y * .12), y < .2 ? [1, 0, 0] : [0, Math.sin(a) < 0 ? 1 : 0, Math.sin(a) < 0 ? 0 : 1]], legs);
  assert.deepEqual(skirt.rigged, ['skirt']);
  assert.ok(skirt.meshes[0].skin.plain, 'the old bending is kept for simple graphics');
  for (let v = 0; v < skirt.meshes[0].count; v++) assert.ok(Math.abs(skirt.meshes[0].skin.weights.slice(v * 4, v * 4 + 4).reduce((a, b) => a + b) - 1) < 1e-4);
  // One leg of trousers
  assert.deepEqual(dress((a, y) => [-.09 + Math.sin(a) * .07, .9 - y * .7, Math.cos(a) * .07, [0, 1, 0]], legs).rigged, []);
  // A cape
  assert.deepEqual(dress((a, y) => [Math.sin(a) * .3, 1.4 - y * .9, -.12 - y * .1 - Math.cos(a) * .01, [1, 0, 0]], ['chest', 'hips', 'spine']).rigged, ['cape']);

  const body = new Body(skirt), pose = t => { const x = Math.sin(t * 5) * .15; return { head: { position: [x, 1.6, 0], rotation: [0, 0, 0, 1] }, left: { position: [x - .3, 1.1, .35], rotation: [0, 0, 0, 1] }, right: { position: [x + .3, 1.1, .35], rotation: [0, 0, 0, 1] } }; };
  assert.ok(body.cloth.kinds.has('skirt'));
  body.walk(pose, 10);
  let swing = 0;
  for (let t = 1; t < 9; t += 1 / 60) {
    body.pose(t, pose(t));
    const at = i => [12, 13, 14].map(k => body.matrices[i][k]), hem = body.cloth.points.filter(p => p.next < 0), hips = at(skirt.bones.hips), beside = p => hem.reduce((sum, h) => sum + h.at[p], 0) / hem.length - hips[p];
    swing = Math.max(swing, Math.abs(beside(0)));
    for (const p of hem) {
      assert.ok(p.at.every(Number.isFinite));
      assert.ok(p.at[1] < hips[1] - .2, `the hem hangs, at ${p.at[1] - hips[1]} from the hips`);
      for (const side of ['left', 'right']) { const [a, b] = [side + 'UpperLeg', side + 'LowerLeg'].map(n => at(skirt.bones[n])), d = b.map((v, k) => v - a[k]), share = Math.min(1, Math.max(0, d.reduce((sum, v, k) => sum + v * (p.at[k] - a[k]), 0) / d.reduce((sum, v) => sum + v * v, 0))); assert.ok(Math.hypot(...p.at.map((v, k) => v - a[k] - d[k] * share)) > .03, 'the hem is outside of the legs'); }
    }
  }
  assert.ok(swing > .01 && swing < .3, `the hem swings by ${swing}`);
  // The same moment looks alike, whether it was played or jumped to
  body.pose(5, pose(5)); body.pose(8, pose(8)); const jumped = body.cloth.points.map(p => p.at);
  body.walk(pose, 10); for (let t = 4; t < 8; t += 1 / 60) body.pose(t, pose(t)); body.pose(8, pose(8));
  body.cloth.points.forEach((p, i) => assert.ok(Math.hypot(...p.at.map((v, k) => v - jumped[i][k])) < .08));
  // Without physics nothing of it is worked out
  body.moves = false; const before = body.cloth.points[0].at; body.pose(3, pose(3)); assert.equal(body.cloth.points[0].at, before);
});

test('a skirt stays outside of the hips', async () => {
  const { readAvatar, rig, carried } = await from('rig').then(async r => ({ ...r, ...(await from('avatar')) })), { Body } = await from('body');
  // Round hips, 13 cm to each side, from the hips down to where the legs begin, and a skirt over them that is tight at the top
  const hips = (a, y) => [Math.sin(a) * .13, .97 - y * .07, Math.cos(a) * .1, [1, 0, 0]], skirt = (a, y) => [Math.sin(a) * (.15 + y * .1), .98 - y * .45, Math.cos(a) * (.12 + y * .1), y < .1 ? [1, 0, 0] : [0, Math.sin(a) < 0 ? 1 : 0, Math.sin(a) < 0 ? 0 : 1]];
  const model = dressed({ readAvatar, rig, carried }, [[hips, ['hips', 'leftUpperLeg', 'rightUpperLeg']], [skirt, ['hips', 'leftUpperLeg', 'rightUpperLeg']]]);
  assert.ok(model.pelvis, 'the hips are found');
  assert.ok(Math.abs(model.pelvis.from[1] - .935) < .02 && model.pelvis.wide > .07 && model.pelvis.wide < .15, JSON.stringify(model.pelvis));
  const body = new Body(model), bar = body.cloth.bars.at(-1);
  assert.ok(bar.ends && bar.a === model.bones.hips, 'the hips are a bar that goes with them');
  // Swaying fast from side to side, and turning
  const pose = t => { const x = Math.sin(t * 6) * .2, a = Math.sin(t * 4) * .7; return { head: { position: [x, 1.6, 0], rotation: [0, Math.sin(a / 2), 0, Math.cos(a / 2)] }, left: { position: [x - .3, 1.1, .35], rotation: [0, 0, 0, 1] }, right: { position: [x + .3, 1.1, .35], rotation: [0, 0, 0, 1] } }; };
  body.walk(pose, 8);
  for (let t = 1; t < 7; t += 1 / 60) {
    body.pose(t, pose(t));
    const m = body.matrices[model.bones.hips], ends = bar.ends.map(e => [0, 1, 2].map(k => m[12 + k] + m[k] * e[0] / Math.hypot(m[0], m[1], m[2]) + m[4 + k] * e[1] / Math.hypot(m[4], m[5], m[6]) + m[8 + k] * e[2] / Math.hypot(m[8], m[9], m[10])));
    for (const p of body.cloth.points) {
      const d = ends[1].map((v, k) => v - ends[0][k]), share = Math.min(1, Math.max(0, d.reduce((sum, v, k) => sum + v * (p.at[k] - ends[0][k]), 0) / d.reduce((sum, v) => sum + v * v, 0)));
      const off = Math.hypot(...p.at.map((v, k) => v - ends[0][k] - d[k] * share)), limit = p.limits.find(([n]) => n === body.cloth.bars.length - 1)?.[1] ?? 0;
      assert.ok(off > limit - 1e-3, `a point of the skirt is ${limit - off} inside of the hips at ${t}`);
    }
  }
});

test('an avatar holds the sabers and stands on its feet', async () => {
  const { openAvatar, readAvatar } = await from('avatar'), { Body } = await from('body'), { rotate } = await from('math');
  await assert.rejects(openAvatar(new Uint8Array(100)), /no avatar/);
  for (const newer of [false, true]) {
    const file = stickVrm(newer), model = readAvatar(await openAvatar(file)), body = new Body(model), still = [0, 0, 0, 1], at = name => [12, 13, 14].map(k => body.matrices[model.bones[name]][k] * body.scale);
    assert.ok(body.human);
    // Left is left, whichever way the file looks
    assert.ok(body.rest[model.bones.leftHand].p[0] < -.5);
    assert.ok(model.meshes[0].points[0] < 0);
    const pose = (y = 1.6, x = 0, reach = .35) => ({ head: { position: [x, y, 0], rotation: still }, left: { position: [x - .25, y - .5, reach], rotation: still }, right: { position: [x + .25, y - .5, reach], rotation: still } });
    body.walk(t => pose(t > 5 && t < 7 ? .95 : 1.6), 12);
    for (const [time, now] of [[1, pose()], [6, pose(.95)], [9, pose(1.6, 0, 1.4)]]) {
      body.pose(time, now);
      for (const [side, s] of [['left', -1], ['right', 1]]) {
        // The wrist is a fist away from the saber's handle, also when the arm is too short
        const far = Math.hypot(...at(side + 'Hand').map((v, k) => v - now[side].position[k]));
        assert.ok(far < .12, `${side} hand is ${far} m away at ${time}`);
        const foot = at(side + 'Foot'), knee = at(side + 'LowerLeg');
        assert.ok(Math.abs(foot[1] - .08 * body.scale) < .06, `foot at ${foot[1]}`);
        assert.ok(foot[0] * s > .05);
        if (time === 6) assert.ok(knee[2] > foot[2] + .1, `knees go forward in a duck: ${knee} ${foot} ${at('hips')}`);
      }
      const head = at('head');
      assert.ok(Math.abs(head[1] - (now.head.position[1] - .06 * body.scale)) < .03, `head at ${head[1]}`);
      assert.ok(body.matrices.every(m => m.every(Number.isFinite)));
    }
  }
});

test('arms are as long as the reach of their replay, so elbows bend and arms aren\'t stretched', async () => {
  const { openAvatar, readAvatar } = await from('avatar'), { Body } = await from('body'), still = [0, 0, 0, 1];
  const elbows = async (reach, swing) => {
    const model = readAvatar(await openAvatar(stickVrm())), body = new Body(model), B = model.bones, at = i => [12, 13, 14].map(k => body.matrices[i][k] * body.scale), angles = [];
    const pose = t => { const out = Math.sin(t * 3) * swing; return { head: { position: [0, 1.6, 0], rotation: still }, left: { position: [-.25 - out, 1.15, reach], rotation: still }, right: { position: [.25 + out, 1.15, reach], rotation: still } }; };
    body.walk(pose, 12);
    const base = body.armBase.left[0] + body.armBase.left[1], now = body.lengths.left.arm[0] + body.lengths.left.arm[1];
    for (let t = 1; t < 11; t += .1) {
      body.pose(t, pose(t));
      for (const side of ['left', 'right']) {
        const s = at(B[side + 'UpperArm']), e = at(B[side + 'LowerArm']), h = at(B[side + 'Hand']), u = s.map((v, k) => e[k] - v), w = e.map((v, k) => h[k] - v);
        angles.push(180 - Math.acos(u.reduce((a, v, k) => a + v * w[k], 0) / Math.hypot(...u) / Math.hypot(...w)) * 180 / Math.PI);
      }
    }
    angles.sort((a, b) => a - b);
    return { grown: now / base, elbow: angles[angles.length >> 1] };
  };
  // Hands close to the body: the model's own arms
  const near = await elbows(.2, .05);
  assert.ok(Math.abs(near.grown - 1) < 1e-6, `grew by ${near.grown}`);
  // A long reach: longer arms, which still bend most of the time
  const far = await elbows(.55, .25);
  assert.ok(far.grown > 1.05 && far.grown <= 1.22 + 1e-6, `grew by ${far.grown}`);
  assert.ok(far.elbow < 160, `elbows at ${far.elbow} degrees`);
  // Worked out anew for every replay
  const again = await elbows(.2, .05);
  assert.ok(Math.abs(again.grown - 1) < 1e-6);
});

test('hands that are closed in the mesh already are left as they are', async () => {
  const { held } = await from('avatar'), node = { position: [0, .02, 0], rotation: [0, 0, 0, 1] }, bind = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
  const hand = tip => held({ nodes: Array(15).fill(node), meshes: [{ points: new Float32Array([0, tip, 0]), skin: { bones: [5, 8, 11, 14], binds: Array(4).fill(bind), joints: new Uint8Array([0, 1, 2, 3]), weights: new Float32Array([.6, .6, .6, .6]) } }] }, Array.from({ length: 15 }, (_, i) => i));
  assert.equal(hand(.03), false);
  assert.equal(hand(-.03), true);
  assert.equal(held({ nodes: [], meshes: [] }, []), false);
});

test('arcs go from note to note, and around when the map says so', async () => {
  const { along, curve, mist, strength } = await from('arcs'), far = (a, b) => Math.hypot(...a.map((v, i) => v - b[i]));
  // From an upwards cut on the left to one to the right
  const arc = { from: [-.3, 1], to: [.3, 1.8], long: 12, way: 0, tway: 3 }, { points, long } = along(curve(arc), 60);
  assert.equal(points.length, 61);
  assert.ok(far(points[0].at, [-.3, 1.225, .225]) < 1e-3, 'begins above the first note');
  assert.ok(far(points[60].at, [.075, 1.8, 12.225]) < 1e-3, 'ends left of the last one');
  assert.ok(points[6].at[1] > 1.6 && long > 12 && long < 15);
  const steps = points.slice(1).map((p, i) => far(p.at, points[i].at));
  assert.ok(Math.max(...steps) / Math.min(...steps) < 1.05, 'evenly spaced');
  for (const p of points) { assert.ok(Math.abs(Math.hypot(...p.flat) - 1) < 1e-3 && Math.abs(Math.hypot(...p.up) - 1) < 1e-3); assert.ok(Math.abs(p.flat[0] * p.up[0] + p.flat[1] * p.up[1] + p.flat[2] * p.up[2]) < 1e-3); }
  // Both cuts up and down in one lane: around on the side that is asked for, and only there
  const lane = { from: [0, 1], to: [0, 1], long: 12, way: 0, tway: 1, lane: true }, middle = mid => { const { points } = along(curve({ ...lane, mid }), 60); return points[30].at[0]; };
  assert.ok(middle(1) > 2 && middle(2) < -2 && Math.abs(middle(0)) < 1e-6);
  assert.equal(curve({ ...lane, mid: 1, lane: false }).length, 1);
  // Straight ahead between dots, without anything that isn't a number
  assert.ok(along(curve({ from: [0, 1], to: [0, 1], long: 5, way: 8, tway: 8 }), 20).points.every(p => [...p.at, ...p.flat, ...p.up].every(Number.isFinite)));
  assert.equal(strength({ since: 0, half: .5, lasts: 1 }), .5);
  assert.equal(strength({ since: 1, half: .5, lasts: 1 }), 1.5);
  assert.equal(strength({ since: .5, half: .5, lasts: 3, missed: .5 }), 0);
  assert.deepEqual(mist(16).map(l => l.length), [1024, 256, 64, 16, 4]);
});

test('sound that a phone put to sleep is made anew', async () => {
  const { Sound } = await from('sound'), node = () => ({ connect() {}, gain: { value: 1 }, playbackRate: {}, start() {}, stop() {} }), made = [];
  class Context { state = 'running'; currentTime = 1; constructor() { made.push(this); } createGain() { return node(); } createBufferSource() { return node(); } async resume() {} async close() { this.closed = true; } }
  const sound = new Sound(new Context(), []);
  let told = 0;
  sound.onstop = () => told++;
  sound.length = 60; sound.volume = .5;
  await sound.seek(20);
  await sound.play();
  made[0].currentTime = 4.03; made[0].state = 'interrupted';
  sound.tick();
  assert.ok(told === 1 && !sound.playing && Math.abs(sound.time - 23) < .01);
  await sound.play();
  assert.ok(sound.playing && made.length === 2 && made[0].closed && sound.context === made[1] && sound.out.gain.value === .25);
  made[1].currentTime = 2.03;
  assert.ok(Math.abs(sound.time - 24) < .01, 'goes on from where it was');
});

test('a video made on this device is a WebM file whose index points at its pieces', async () => {
  const { __test: { webm } } = await from('render');
  const chunk = (time, key, n) => ({ time, key, data: new Uint8Array(n).fill(7) }), opus = new Uint8Array(19);
  opus.set([...'OpusHead'].map(c => c.charCodeAt(0))); new DataView(opus.buffer).setUint16(10, 312, true);
  const out = { video: [chunk(0, true, 300), chunk(33333, false, 100), chunk(2000000, true, 300), chunk(2033333, false, 100)], audio: [0, 20000, 2000000].map(t => chunk(t, true, 50)), opus, delay: 312 };
  const bytes = new Uint8Array(await webm({ width: 1280, height: 720, codec: 'V_VP9', duration: 2.1, out }).arrayBuffer());
  // Every element: an id of 1 to 4 bytes, then its length in 8
  const read = at => { const first = bytes[at], wide = first >= 0x80 ? 1 : first >= 0x40 ? 2 : first >= 0x20 ? 3 : 4; let id = 0; for (let i = 0; i < wide; i++) id = id * 256 + bytes[at + i]; let length = 0; for (let i = 1; i < 8; i++) length = length * 256 + bytes[at + wide + i]; return { id, start: at + wide + 8, end: at + wide + 8 + length }; };
  const children = (from, to) => { const all = []; for (let at = from; at < to;) { const e = read(at); all.push(e); at = e.end; } return all; };
  const [head, segment] = children(0, bytes.length);
  assert.deepEqual([head.id, segment.id, segment.end], [0x1A45DFA3, 0x18538067, bytes.length]);
  const parts = children(segment.start, segment.end), named = id => parts.filter(p => p.id === id);
  assert.deepEqual(parts.map(p => p.id).filter((id, i, a) => a.indexOf(id) === i), [0x114D9B74, 0x1549A966, 0x1654AE6B, 0x1F43B675, 0x1C53BB6B]);
  assert.equal(named(0x1F43B675).length, 2, 'a cluster for each key picture');
  // Each cue says where a cluster begins, from the start of the segment
  const positions = children(named(0x1C53BB6B)[0].start, named(0x1C53BB6B)[0].end).map(cue => { const track = children(cue.start, cue.end).find(c => c.id === 0xB7), place = children(track.start, track.end).find(c => c.id === 0xF1); let v = 0; for (let i = place.start; i < place.end; i++) v = v * 256 + bytes[i]; return v; });
  assert.deepEqual(positions, named(0x1F43B675).map(c => c.start - 12 - segment.start));
  // And the seek head where the index is
  const seeks = children(parts[0].start, parts[0].end).map(s => children(s.start, s.end)), at = seeks.map(([id, place]) => { let v = 0; for (let i = place.start; i < place.end; i++) v = v * 256 + bytes[i]; return v; });
  assert.deepEqual(at, [0x1549A966, 0x1654AE6B, 0x1C53BB6B].map(id => named(id)[0].start - 12 - segment.start));
  // The blocks: track, time within the cluster, and whether a picture can be shown by itself
  const blocks = named(0x1F43B675).flatMap(c => children(c.start, c.end).filter(b => b.id === 0xA3)).map(b => [bytes[b.start] & 0x7f, new DataView(bytes.buffer, b.start + 1, 2).getInt16(0), bytes[b.start + 3]]);
  assert.deepEqual(blocks, [[1, 0, 128], [2, 0, 128], [2, 20, 128], [1, 33, 0], [1, 0, 128], [2, 0, 128], [1, 33, 0]]);
});

test('a video has 60 pictures for every second, also when a phone\'s video chip leaves some out', async () => {
  const { render } = await from('render'), was = {}, made = [];
  class Encoder {
    static isConfigSupported = async ({ codec }) => ({ supported: h264 || !codec.startsWith('avc1') });
    state = 'configured'; encodeQueueSize = 0; seen = 0;
    constructor({ output }) { this.output = output; made.push(this); }
    configure(config) { this.config = config; }
    encode({ timestamp }, { keyFrame }) {
      if (this.config.hardwareAcceleration !== 'prefer-software' && lazy && this.seen++ % 5 === 4) return;
      this.output({ timestamp, type: keyFrame ? 'key' : 'delta', byteLength: 1, copyTo: to => { to[0] = 9; } }, { decoderConfig: { description: Uint8Array.of(1, 100, 0, 32) } });
    }
    async flush() {}
    close() { this.state = 'closed'; }
  }
  let h264 = false;
  const fakes = { VideoEncoder: Encoder, VideoFrame: class { constructor(_, { timestamp }) { this.timestamp = timestamp; } close() {} }, OffscreenCanvas: class { getContext() { return { fillRect() {}, drawImage() {} }; } } };
  for (const name in fakes) { was[name] = globalThis[name]; globalThis[name] = fakes[name]; }
  let lazy = false;
  try {
    for (lazy of [false, true]) {
      made.length = 0;
      const bytes = new Uint8Array(await (await render({ picture: async () => ({ width: 1280, height: 720 }), from: 1, to: 4, song: null })).arrayBuffer());
      // A picture here is a simple block of track 1 with this one byte in it
      let pictures = 0; for (let i = 0; i + 13 < bytes.length; i++) if (bytes[i] === 0xA3 && bytes[i + 1] === 1 && bytes[i + 8] === 5 && bytes[i + 9] === 0x81 && bytes[i + 13] === 9) pictures++;
      assert.equal(pictures, 180);
      assert.equal(made[0].config.framerate, 60);
      assert.equal(made.length, lazy ? 2 : 1);
      assert.ok(made.every(e => e.state === 'closed'));
    }
    // Phones play H.264 with their video chip, so it comes first where there is one
    h264 = true;
    assert.equal((await render({ picture: async () => ({ width: 1280, height: 720 }), from: 0, to: 1, song: null })).type, 'video/mp4');
    // What goes wrong while drawing is no fault of the encoder's
    made.length = 0;
    await assert.rejects(render({ picture: async () => { throw new Error('no graphics'); }, from: 0, to: 1, song: null }), /no graphics/);
    assert.equal(made.length, 1);
  } finally { for (const name in was) globalThis[name] = was[name]; }
});

test('an MP4 says where every picture and piece of sound is, and when', async () => {
  const { mp4 } = await from('mp4'), at60 = i => Math.round(i * 1e6 / 60), piece = (n, fill) => new Uint8Array(n).fill(fill);
  // The third picture is encoded before the second, as encoders may
  const order = [0, 2, 1, ...Array.from({ length: 87 }, (_, i) => i + 3)];
  const blob = mp4({ width: 1280, height: 720, fps: 60, duration: 1.5, video: { description: Uint8Array.of(1, 100, 0, 32), chunks: order.map(i => ({ time: at60(i), key: i % 60 === 0, data: piece(10 + i, i) })) },
    audio: { description: Uint8Array.of(0x11, 0x90), delay: 2112, rate: 48000, chunks: Array.from({ length: 73 }, (_, i) => ({ data: piece(5, 200) })) } });
  const bytes = new Uint8Array(await blob.arrayBuffer()), view = new DataView(bytes.buffer), found = {};
  const walk = (start, end) => { for (let at = start; at < end;) { const long = view.getUint32(at), name = String.fromCharCode(...bytes.subarray(at + 4, at + 8)); assert.ok(long >= 8 && at + long <= end, name); (found[name] ??= []).push(at + 8); if (['moov', 'trak', 'edts', 'mdia', 'minf', 'stbl'].includes(name)) walk(at + 8, at + long); at += long; } };
  walk(0, bytes.length);
  const rows = (name, wide, track) => { const at = found[name][track]; return Array.from({ length: view.getUint32(at + 4) }, (_, i) => Array.from({ length: wide }, (_, j) => view.getUint32(at + 8 + (i * wide + j) * 4))); };
  assert.deepEqual(rows('stts', 2, 0), [[90, 1000]]);
  // Shown a picture later than decoded, which the edit takes back
  assert.deepEqual(rows('ctts', 2, 0), [[1, 1000], [1, 2000], [1, 0], [87, 1000]]);
  assert.deepEqual([0, 1].map(t => view.getUint32(found.elst[t] + 12)), [1000, 2112]);
  assert.deepEqual(rows('stss', 1, 0), [[1], [61]]);
  // Every piece is where the index says
  for (const t of [0, 1]) {
    const starts = rows('stco', 1, t).flat(), counts = rows('stsc', 3, t).map(r => r[1]), at = found.stsz[t], sizes = Array.from({ length: view.getUint32(at + 8) }, (_, i) => view.getUint32(at + 12 + i * 4));
    let i = 0;
    starts.forEach((place, c) => { for (let n = 0; n < counts[c]; n++, i++) { assert.ok(bytes.subarray(place, place + sizes[i]).every(b => b === (t ? 200 : order[i]))); place += sizes[i]; } });
    assert.equal(i, t ? 73 : 90);
  }
});

test('an MP4 has the two bytes about its sound, also when Safari wraps them', async () => {
  const { aacAbout, mp4 } = await from('mp4'), plain = Uint8Array.of(0x11, 0x90), long = n => [128, 128, 128, n];
  const safari = Uint8Array.of(3, ...long(34), 0, 0, 0, 4, ...long(20), 0x40, 0x15, 0, 24, 0, 0, 2, 238, 0, 0, 2, 238, 0, 5, ...long(2), 0x11, 0x90, 6, ...long(1), 2);
  assert.deepEqual([aacAbout(plain), aacAbout(safari)], [plain, plain]);
  const made = async description => new Uint8Array(await mp4({ width: 16, height: 16, fps: 60, duration: 1, video: { description: Uint8Array.of(1), chunks: [{ time: 0, key: true, data: Uint8Array.of(1) }] }, audio: { description, delay: 0, rate: 48000, chunks: [{ data: Uint8Array.of(2) }] } }).arrayBuffer());
  assert.deepEqual(await made(safari), await made(plain));
});

test('the corner screen shows the notes that are coming, and marks the ones that were missed', async () => {
  const { Ahead } = await from('ahead'), calls = [];
  const brush = new Proxy({}, { get: (_, name) => typeof name === 'string' && /^[a-z]/.test(name) && !['fillStyle', 'strokeStyle', 'lineWidth', 'globalAlpha'].includes(name) ? (...args) => calls.push(name) : undefined, set: () => true });
  const canvas = { clientWidth: 320, clientHeight: 200, width: 0, height: 0, getContext: () => brush };
  const note = (time, extra = {}) => ({ kind: 'note', time, x: 1, y: 0, side: 0, way: 1, angle: 0, half: .6, gone: time, ...extra });
  const game = { colors: [[1, 0, 0], [0, 0, 1]], wall: [1, .1, .1], objects: [note(1), note(1.2, { way: 8, side: 1 }), note(1.1, { hit: { event: 'miss' }, gone: Infinity }), { kind: 'bomb', time: 1.3, x: 2, y: 1, half: .6, gone: Infinity }, { kind: 'wall', time: 1.1, lasts: 1, x: 0, y: 0, wide: 1, high: 5, half: .6 }, note(9)] };
  const ahead = new Ahead(canvas, game), count = name => calls.filter(c => c === name).length;
  ahead.draw(.7);
  assert.deepEqual([count('roundRect'), count('strokeRect')], [3, 1], 'three notes and a wall on their way, the far note not yet');
  calls.length = 0;
  ahead.draw(1.15);
  // The first two are cut; the missed one is marked where it was, the bomb and the wall are still coming
  assert.deepEqual([count('roundRect'), count('strokeRect')], [1, 1]);
  assert.ok(calls.includes('lineTo'));
});
