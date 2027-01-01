// The page of one play: what it was worth, what went wrong, and how it was cut.
import { h, api, whole, percent, pp, clock, ago, difficultyTag, starsTag, typeTag, cover, glow, mapLink, avatar, ended, lower, viewersOf, share, figure, gradeOf, grades, gradeColors } from './ui.js';
import { kinds } from './progress.js';
import { clanTags } from './clans.js';
import { scoreRow } from './map.js';
import { lines, bars } from './charts.js';

const left = 'var(--left)', right = 'var(--right)';

export async function score(id) {
  const [got, me] = await Promise.all([api('/scores/' + id), api('/account')]), { score: s, map: m, replay, bsrp, graph, hits, accuracy, mistakes: wrong, more, win, sheet } = got;
  const own = me.player?.id === s.playerId;
  const name = () => h('h2', {}, 'Ayva'), coach = h('section.panel', {}, name()), show = report => coach.replaceChildren(name(), ...coaching(report));
  const saved = replay ? await api(`/scores/${id}/coach`).catch(() => null) : null;
  if (saved) show(saved);
  else {
    const button = h('button.primary', { style: { justifySelf: 'start' }, onclick: async () => {
      button.disabled = true; button.textContent = 'Ayva is looking at your swings…';
      try { show(await api(`/scores/${id}/coach`, { method: 'POST' })); }
      catch (error) { button.disabled = false; button.textContent = 'Ask Ayva'; failed.textContent = error.message; }
    } }, 'Ask Ayva'), failed = h('p.wrong', { role: 'status' });
    coach.append(h('p.dim', {}, 'Ayva, the Assistant for Your VR Accuracy, finds what cost you points in this run, from the replay, the map and your other plays.'), button, failed);
  }
  const gear = more.headset && `Played on ${/^[AEIOU]/.test(more.headset) ? 'an' : 'a'} ${more.headset}`;
  const pages = more.around;
  // A link to an attempt only works for others while it is public
  const sharing = replay && share(s.id);
  if (sharing) sharing.hidden = s.failed && !s.shared;
  return { title: `${s.playerName} on ${s.song}`, content: [
    h('section.hero.playhero', {}, glow(s.cover), cover(s.cover), h('div.what', {}, h('h1', {}, h('a', { href: mapLink(s) }, s.song || s.hash)),
      h('div.line', {}, difficultyTag(s.difficulty, s.mode), starsTag(s.stars, s.state), typeTag(m), s.modifiers && h('span.tag', {}, s.modifiers.replaceAll(',', ' '))),
      h('div.line.who', {}, avatar(s.playerId, s.playerName, pages?.looks[s.playerId]), h('a', { href: '#/player/' + s.playerId }, s.playerName), clanTags(more.clans), h('span.dim', {}, ago(s.setAt))),
      gear && h('p.dim', {}, gear),
      s.heldUntil > 0 && h('p.dim', {}, `On the event leaderboard only, until ${new Date(s.heldUntil * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long' })}. If it is still better than the player's best then, it replaces it.`)),
      dial(s), h('div.worth', {}, s.failed && !lower(s) ? h('strong', {}, ended(s)) : s.pp > 0 ? h('strong.much', {}, pp(s.pp)) : s.state !== 'rated' && h('strong', {}, 'No PP'), !s.failed && s.rank > 0 && h('span', {}, `#${whole(s.rank)}${pages ? ` of ${whole(pages.total)}` : ''}`), h('span.dim', {}, whole(s.baseScore) + ' points'))),
    replay && h('div.line', {}, viewersOf(s.hash).map(([path, name, icon]) => h('a.button', { href: `#/${path}/${s.id}` }, h('img', { src: icon, alt: '', width: 22, height: 22 }), `Watch in ${name}`)), bsrp && h('a.button', { href: `/api/scores/${s.id}/replay.bsrp`, download: true }, 'Save BSRP'), h('a.button', { href: `/api/scores/${s.id}/replay.bsor`, download: true }, 'Save BSOR'), own && !s.failed && toggle(more.pinned, 'Pin to profile', 'Unpin', `/scores/${s.id}/pin`)),
    own && s.failed && attempt(s, sharing),
    sharing,
    replay && more.removal != null && removal(s.id, more.removal),
    h('div.two.play', {},
      h('section.panel', {}, h('h2', {}, 'General'), counts(s, hits),
        h('dl.figures', {}, figure('Bombs hit', whole(s.bombs)), figure('Walls hit', whole(s.walls)), figure('Max combo', whole(s.maxCombo)), figure('Pauses', whole(s.pauses)),
          more.metrics?.fcAccuracy > 0 && figure('FC score', percent(more.metrics.fcAccuracy)), more.fcPp > s.pp + .005 && figure('FC PP', pp(more.fcPp)), more.metrics?.streak > 0 && figure('115 streak', whole(more.metrics.streak)),
          win?.jumpDistance > 0 && figure('Jump distance', win.jumpDistance.toFixed(2) + ' m'), win?.averageHeight > 0 && figure('Player height', win.averageHeight.toFixed(2) + ' m'), more.watched > 0 && figure('Replay watched', more.watched === 1 ? 'Once' : whole(more.watched) + ' times')),
        s.pp > 0 && parts(s), notes(s, more, replay)),
      accuracy && h('section.panel', {}, h('h2', {}, 'Each hand'), hands(hits, accuracy))),
    graph && h('section.panel', {}, h('h2', {}, 'Acc over time'), accuracyGraph(graph, wrong),
      wrong.length > 0 && h('div.legend', {}, [['miss', 'Missed'], ['bad', 'Bad cut'], ['bomb', 'Bomb']].filter(([k]) => wrong.some(w => w.kind === k)).map(([k, name]) => h('span', {}, h('i', { style: { background: kindColor[k] } }), name))),
      replay && wrong.length > 0 && h('div.moments', {}, h('span.dim', {}, 'Watch from'), moments(wrong).map(w => h('a.chip', { href: `#/watch/${s.id}?t=${Math.max(0, Math.floor(w.time - 3))}`, title: kindName[w.kind] }, h('i', { style: { background: kindColor[w.kind] } }), clock(w.time))))),
    sheet && h('div.two.play', {}, places(sheet), ...centres(sheet)),
    replay && coach,
    pages && h('section.main', {}, h('div.bar', {}, h('h2', {}, 'Around this score'), h('a.more', { href: mapLink(s) + '?page=' + pages.page }, 'Whole leaderboard')), h('ul.rows', {}, pages.scores.map(o => scoreRow(o, pages.looks, pages.clans, null, o.playerId === s.playerId)))),
  ] };
}

/** Accuracy as a ring in the colour of its grade, with the grade in it. */
function dial(s) {
  const grade = gradeOf(s.accuracy), color = gradeColors[grade], around = 2 * Math.PI * 52, above = grades[grades.findIndex(([g]) => g === grade) - 1];
  return h('div.dial', {}, h('svg', { viewBox: '0 0 120 120', role: 'img', 'aria-label': `Grade ${grade}, ${percent(s.accuracy)}` },
    h('circle', { cx: 60, cy: 60, r: 52, fill: '#100a18b0', stroke: '#fff2', 'stroke-width': 8 }), h('circle', { cx: 60, cy: 60, r: 52, fill: 'none', stroke: color, 'stroke-width': 8, 'stroke-linecap': 'round', 'stroke-dasharray': `${s.accuracy * around} ${around}`, transform: 'rotate(-90 60 60)' }),
    h('text.grade', { x: 60, y: 64, 'text-anchor': 'middle', fill: color }, grade), h('text', { x: 60, y: 84, 'text-anchor': 'middle' }, percent(s.accuracy))), above && h('span.dim', {}, `${((above[1] - s.accuracy) * 100).toFixed(2)}% to ${above[0]}`));
}

const pair = (l, r) => [h('b.l', { title: 'Left hand' }, whole(l)), h('b.r', { title: 'Right hand' }, whole(r))];
const counts = (s, hits) => h('ul.mistakes', {}, [['Mistakes', s.misses + s.badCuts, hits && [hits.leftMiss + hits.leftBadCuts, hits.rightMiss + hits.rightBadCuts]], ['Missed', s.misses, hits && [hits.leftMiss, hits.rightMiss]], ['Bad cuts', s.badCuts, hits && [hits.leftBadCuts, hits.rightBadCuts]]]
  .map(([name, n, sides]) => h('li', {}, h('span', {}, name), h('strong', {}, whole(n)), sides && pair(...sides))));

const parts = s => h('ul.parts', {}, kinds.filter(([key]) => s[key + 'Pp'] > 0).map(([key, name, color]) => h('li', {}, h('span', {}, name), h('span.track', {}, h('i', { style: { width: Math.max(1, s[key + 'Pp'] / s.pp * 100) + '%', background: color } })), h('strong', {}, pp(s[key + 'Pp'])))));

const notes = (s, more, replay) => [
  more.bonus > 0 && s.pp > 0 && h('p.dim', {}, `The modifiers add ${(more.bonus * 100).toFixed(1)}% PP on this map.`),
  s.pausePenalty > 0 && h('p.dim', {}, `${s.pausePenalty + 5} pauses took 20 seconds or longer. Five are free, the others cost 1% of the score each: ${s.pausePenalty}% here.`),
  s.pp > 0 && s.modifiers.split(',').includes('NF') && h('p.dim', {}, 'No Fail saved this run, so it is worth 10% of its PP.'),
  s.imported && h('p.dim', {}, replay ? 'Played with BeatLeader. The stars, PP and rank are HighSaber\'s.' : 'Played with BeatLeader, which has no replay of it to show here. The stars, PP and rank are HighSaber\'s.')];

/** A button that is on or off on the server. */
function toggle(on, turnOn, turnOff, path, changed) {
  const button = h('button', { type: 'button', onclick: async () => {
    button.disabled = true;
    try { await api(path, { method: on ? 'DELETE' : 'PUT' }); on = !on; button.textContent = on ? turnOff : turnOn; changed?.(on); } catch (error) { button.textContent = error.message; }
    button.disabled = false;
  } }, on ? turnOff : turnOn);
  return button;
}
/** For the player, about a run that isn't their best. */
function attempt(s, sharing) {
  const text = h('span', { role: 'status' }), say = on => { text.textContent = (lower(s) ? 'This run didn\'t beat your best, so it is an attempt. ' : 'This is an attempt. ') + (on ? 'Everybody can open and watch it, and it is on your profile.' : 'Only you can see it.'); if (sharing) sharing.hidden = !on; };
  say(s.shared);
  return h('section.panel.judging', {}, text, toggle(s.shared, 'Make public', 'Make private', `/scores/${s.id}/shared`, say));
}
/** For rank admins. */
function removal(id, on) {
  const text = h('span', { role: 'status' }), say = on => { text.textContent = on ? 'This replay is removed when the next batch comes out. The score stays.' : 'Rank admins can have this replay removed when the next batch comes out. The score stays.'; };
  say(on);
  return h('section.panel.judging', {}, text, toggle(on, 'Remove replay with next batch', 'Keep replay', `/scores/${id}/removal`, say));
}

/** A ring with the average cut of each hand, and what it is made of. */
function hands(hits, a) {
  const ring = (value, color, name) => { const around = 2 * Math.PI * 40; return h('svg.handring', { viewBox: '0 0 96 96', role: 'img', 'aria-label': `${name}: ${value.toFixed(2)} of 115 points on average` }, h('circle', { cx: 48, cy: 48, r: 40, fill: 'none', stroke: 'var(--raised)', 'stroke-width': 7 }),
    h('circle', { cx: 48, cy: 48, r: 40, fill: 'none', 'stroke-width': 7, 'stroke-linecap': 'round', 'stroke-dasharray': `${value / 115 * around} ${around}`, transform: 'rotate(-90 48 48)', style: { stroke: color } }), h('text', { x: 48, y: 54, 'text-anchor': 'middle' }, value.toFixed(2))); };
  const cut = (c, i) => c?.length === 3 ? c[i].toFixed(2) : '–';
  const rows = [['Before the cut, of 70', cut(a.leftAverageCut, 0), cut(a.rightAverageCut, 0)], ['Centre, of 15', cut(a.leftAverageCut, 1), cut(a.rightAverageCut, 1)], ['After the cut, of 30', cut(a.leftAverageCut, 2), cut(a.rightAverageCut, 2)],
    ['Swing before', percent(a.leftPreswing), percent(a.rightPreswing)], ['Swing after', percent(a.leftPostswing), percent(a.rightPostswing)], ['Time dependence', a.leftTimeDependence.toFixed(3), a.rightTimeDependence.toFixed(3)], ['Timing', (hits.leftTiming * 1000).toFixed(1) + ' ms', (hits.rightTiming * 1000).toFixed(1) + ' ms']];
  return [h('div.rings', {}, h('div', {}, ring(a.accLeft, left, 'Left hand'), h('span.l', {}, 'Left')), h('div', {}, ring(a.accRight, right, 'Right hand'), h('span.r', {}, 'Right'))),
    h('table.hands', {}, h('thead', {}, h('tr', {}, h('td'), h('th.l', { scope: 'col' }, 'Left'), h('th.r', { scope: 'col' }, 'Right'))), h('tbody', {}, rows.map(([name, l, r]) => h('tr', {}, h('th', { scope: 'row' }, name), h('td', {}, l), h('td', {}, r))))),
    h('p.dim', {}, 'A swing of 100% is wide enough for all points. Time dependence is 0 when cuts don\'t depend on when you swing, and lower is steadier.')];
}

/** Average cut and number of notes for each place, as seen by the player, then by lanes. */
function places({ counts, averages, middle, outer, crossed }) {
  const seen = averages.filter(v => v > 0);
  if (!seen.length) return null;
  const low = Math.min(...seen, 108), group = (name, about, sides) => sides.some(c => c.count > 0) && h('tr', {}, h('th', { scope: 'row', title: about }, name), sides.flatMap(c => c.count ? [h('td', {}, c.average.toFixed(2)), h('td.dim', {}, c.timeDependence.toFixed(3))] : [h('td', {}, '–'), h('td.dim', {}, '–')]));
  return h('section.panel', {}, h('h2', {}, 'Best cuts'), h('div.cuts', { role: 'img', 'aria-label': 'Average cut by place. ' + [2, 1, 0].map(row => ['Bottom', 'Middle', 'Top'][row] + ' row: ' + [0, 1, 2, 3].map(c => averages[row * 4 + c] ? `${averages[row * 4 + c].toFixed(1)} over ${counts[row * 4 + c]} notes` : 'no notes').join(', ')).join('. ') },
    [2, 1, 0].flatMap(row => [0, 1, 2, 3].map(c => { const i = row * 4 + c, v = averages[i], share = (v - low) / (115 - low); return h('span', { style: v > 0 ? { background: `color-mix(in oklab, var(--raised), #b93aff ${Math.round(10 + share * 65)}%)` } : {} }, v > 0 ? [v.toFixed(2), h('small', {}, whole(counts[i]) + (counts[i] === 1 ? ' note' : ' notes'))] : '–'); }))),
    h('div.scroll', {}, h('table.hands.lanes', {}, h('thead', {}, h('tr', {}, h('td'), h('th.l', { scope: 'col' }, 'Left'), h('th.dim', { scope: 'col', title: 'Time dependence' }, 'TD'), h('th.r', { scope: 'col' }, 'Right'), h('th.dim', { scope: 'col', title: 'Time dependence' }, 'TD'))), h('tbody', {},
      group('Middle lanes', 'The two lanes in front of you', middle), group('Outer lanes', 'The lanes on the far left and far right', outer), group('Crossovers', 'Notes on the other hand\'s side', crossed)))),
    h('p.dim', {}, 'Average points out of 115, and TD for time dependence.'));
}

/** How close to the centre the cuts were, and what the good and the bad ones have in common. */
function centres({ points }) {
  const sum = points.map(hand => hand.reduce((n, p) => n + p.count, 0));
  if (!sum[0] && !sum[1]) return [];
  const groups = Array.from({ length: 16 }, (_, i) => String(i)), sides = [['Left', left, 0], ['Right', right, 1]].filter(([, , k]) => sum[k] > 0), share = (k, i) => points[k][i].count / sum[k];
  const say = i => i == null ? 'Point at a bar for its numbers.' : [h('strong', {}, i === 1 ? '1 point ' : i + ' points '), sides.map(([name, color, k]) => h('span.key', {}, h('i', { style: { background: color } }), `${name} ${whole(points[k][i].count)} (${(share(k, i) * 100).toFixed(1)}%) `))];
  const line = key => sides.map(([name, color, k]) => ({ name, color, values: points[k].map((p, i) => [i, p.count ? p[key] : null]).filter(([, v]) => v != null) })).filter(s => s.values.length > 1);
  const x = { format: v => Math.round(v) + (Math.round(v) === 1 ? ' point' : ' points'), tick: v => String(Math.round(v)), steps: [1, 2, 3, 5] };
  const dependence = line('timeDependence'), timing = line('timing');
  return [h('section.panel', {}, h('h2', {}, 'Center cut score'), bars({ groups, series: sides.map(([name, color, k]) => ({ name, color, values: groups.map((_, i) => share(k, i)) })), format: v => +(v * 100).toFixed(1) + '%', label: 'Share of cuts for each number of points for the centre, from 0 to 15', read: say }), h('p.dim', {}, 'Share of each hand\'s cuts that got so many of the 15 points for hitting the centre.')),
    dependence.length > 0 && h('section.panel', {}, h('h2', {}, 'Time dependence'), lines({ series: dependence, x, y: { from: 0, format: v => v.toFixed(2) }, height: 170, label: 'Time dependence for each number of points' })),
    timing.length > 0 && h('section.panel', {}, h('h2', {}, 'Vs beat'), lines({ series: timing, x, y: { from: 0, format: v => (v * 1000).toFixed(0) + ' ms' }, height: 170, label: 'Average timing for each number of points' }))];
}

const kindName = { miss: 'Missed', bad: 'Bad cut', bomb: 'Bomb' };
// Mistakes close together are one moment to watch
const moments = wrong => wrong.filter((w, i) => i === 0 || w.time - wrong[i - 1].time > 3).slice(0, 12);
const kindColor = { miss: '#ff8b7a', bad: '#ffd76a', bomb: '#8fc7ff' };

function accuracyGraph(graph, wrong) {
  // Nothing to show before the first note
  const first = Math.max(0, graph.findIndex(v => v > 0 && v < 1) - 1), values = graph.map((v, i) => [i, v]).slice(first).filter(([, v]) => v > 0);
  if (values.length < 2) return h('p.dim', {}, 'The run was too short for a graph.');
  // The first notes swing it wildly, so they don't decide the scale
  const settled = values.slice(Math.min(10, values.length >> 2)).map(([, v]) => v), low = Math.max(0, Math.min(...settled) - .01), high = Math.min(1, Math.max(...settled) + .01);
  const near = at => { const some = wrong.filter(w => Math.abs(w.time - at) < .75); return some.length ? ' ' + some.map(w => kindName[w.kind].toLowerCase()).join(', ') : ''; };
  return lines({ series: [{ name: 'Accuracy', color: 'var(--accent)', values }], x: { format: clock, steps: [5, 10, 15, 20, 30, 60, 120, 300, 600, 1200] }, y: { from: low, to: high, most: 1, format: percent, tick: v => +(v * 100).toFixed(1) + '%' }, smallest: .01, marks: wrong.filter(w => w.time <= graph.length).map(w => ({ x: Math.max(first, w.time), color: kindColor[w.kind] })), read: near,
    label: `Accuracy from ${percent(settled[0])} to ${percent(graph.at(-1) ?? 0)}, ${wrong.length} mistakes` });
}

function coaching(r) {
  const degrees = v => v == null ? '' : Math.round(v) + '°';
  return [
    r.advice ? h('p.advice', {}, r.advice) : null,
    r.advice ? h('p.dim', {}, 'Ayva runs on this server and can be wrong. The measurements below are exact' + (r.body ? ', apart from the steps.' : '.')) : h('p.dim', {}, 'Measured from your replay. When Ayva\'s model is on, you also get tips in plain words.'),
    h('ul.findings', {}, r.findings.map(f => h('li', {}, h('strong', {}, f.title), h('span.dim', {}, f.detail + (f.time != null ? ` First at ${clock(f.time)}.` : '')), h('div', {}, f.advice)))),
    r.body && h('details', {}, h('summary', {}, 'How you moved'), h('p.dim', {}, 'Your head was recorded. Steps are an estimate from it.'), h('ul', {}, [`About ${r.body.steps} steps, ${Math.round(r.body.stepsPerMinute)} a minute`, r.body.ducks ? `${r.body.ducks} ${r.body.ducks === 1 ? 'duck' : 'ducks'}, up to ${Math.round(r.body.low * 100)} cm down` : 'No ducks',
      `Up to ${Math.round(r.body.left * 100)} cm to the left and ${Math.round(r.body.right * 100)} cm to the right of where you began`].map(t => h('li', {}, t)))),
    r.detailed && r.mistakes.length > 0 && h('details', {}, h('summary', {}, `Saber angles around ${r.mistakes.length === 1 ? 'the mistake' : `all ${r.mistakes.length} mistakes`}`), r.mistakes.map(m => h('div', { style: { marginTop: '14px' } },
      h('strong', {}, `${clock(m.time)} ${m.saber} ${m.kind}, ${m.direction}${m.reasons.length ? ` (${m.reasons.join(', ')})` : ''}`),
      h('div.scroll', {}, h('table.sabers', {}, h('thead', {}, h('tr', {}, ['Note', 'Off the arrow', 'Pitch', 'Yaw', 'Roll', ...m.kind === 'miss' ? [] : ['Right (m)', 'Up (m)', 'Forward (m)']].map(t => h('th', { scope: 'col' }, t)))),
        h('tbody', {}, m.sabers.map(s => h('tr' + (s.step === 0 ? '.here' : ''), {}, h('td', {}, s.step === 0 ? 'Mistake' : s.step < 0 ? `${-s.step} before` : `${s.step} after`), [s.swingOff, s.pitch, s.yaw, s.roll].map(v => h('td', {}, degrees(v))), (s.position ?? []).map(v => h('td', {}, v.toFixed(2)))))))))))
  ].filter(Boolean);
}
