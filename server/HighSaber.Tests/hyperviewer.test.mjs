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
