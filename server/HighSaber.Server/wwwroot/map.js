// The page of a difficulty: its leaderboard, what it asks for, and what it is worth.
import { hasStars, ofGame, h, api, whole, percent, pp, clock, ago, difficultyTag, difficultyName, colors, starsTag, typeTag, accuracyTag, accuracyColor, cover, glow, mapLink, mistakes, message, pages, triangle, avatar, badge, playButton, rank, result, figure, chainedLock } from './ui.js';
import { clanTags, standing } from './clans.js';
import { addToPlaylist } from './community.js';
import { brokenRules } from './rules.js';
import { lines, dots } from './charts.js';
import { kcalText, kjText } from './places.js';

const modifierNames = { GN: 'Ghost notes', PM: 'Pro mode', DA: 'Disappearing arrows', SC: 'Small notes', SA: 'Strict angles' };
const seconds = [5, 10, 15, 20, 30, 60, 120, 300, 600, 1200];
const askFor = wish => api('/requests', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(wish) });

/** On the page of a map that isn't ranked yet. */
function notRequested(m, request) {
  if (/^lightshow$/i.test(m.mode)) return message('Light shows aren\'t ranked', 'There is nothing to play in a light show, so it can\'t be requested.');
  const says = { open: `${request?.count === 1 ? '1 player has' : whole(request?.count ?? 0) + ' players have'} asked for it. A rank admin decides.`, approved: 'It is approved and gets ranked with the next monthly batch.', declined: request?.until ? `A rank admin declined it. It can be requested again from ${new Date(request.until * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric' })}.` : 'The request for it was declined.' }[request?.state];
  const text = h('span', {}, says ?? 'Request it, and a rank admin decides. Scores set before then get their PP once it is ranked.');
  const button = !request?.mine && request?.state !== 'declined' && h('button.primary', { onclick: async () => {
    button.disabled = true;
    try { const { count } = await askFor({ hash: m.hash }); text.textContent = count === 1 ? 'Requested. You are the first to ask for it.' : `Requested. ${whole(count)} players have asked for it.`; button.remove(); }
    catch (error) { if (error.status === 401) { location.hash = '/signin'; return; } text.textContent = error.message; button.disabled = false; }
  } }, 'Request ranking');
  return message('This map isn\'t ranked yet', null, text, button || '');
}

/** Every run of the one who looks, under the leaderboard. Loads more on request. */
function ownRuns(m) {
  const list = h('ul.rows'), more = h('button', { onclick: () => load() }, 'Show more'), box = h('section.stack.attempts', { hidden: true }, h('h2', {}, 'Attempts'), list, more);
  let at = 0;
  const load = async () => {
    more.disabled = true;
    try {
      const got = await api(`/attempts/${encodeURIComponent(m.hash)}/${encodeURIComponent(m.mode)}/${m.difficulty}?page=${++at}`);
      list.append(...got.scores.map(s => h('li.row.attempt', {}, h('div', {}, h('div.title', {}, h('a', { href: '#/score/' + s.id }, ago(s.setAt))), h('div.sub', {}, [whole(s.baseScore), s.modifiers.replaceAll(',', ' '), s.shared && 'Public'].filter(Boolean).join(', '))), h('span.right.extra', {}, mistakes(s)), accuracyTag(s.accuracy), result(s), playButton(s))));
      box.hidden = !list.children.length;
      more.hidden = !got.more;
    } catch (error) { at--; if (error.status !== 401) more.textContent = 'Try again'; }
    more.disabled = false;
  };
  load();
  return box;
}

/** Rows of a leaderboard: the map's, and the part of it around one play. */
export const scoreRow = (s, looks, clans, badges, here) => h('li.row.score' + (here ? '.here' : ''), { 'aria-current': here && 'true' }, rank(s.rank), avatar(s.playerId, s.playerName, looks?.[s.playerId]),
  h('div', {}, h('div.title', {}, h('a', { href: '#/score/' + s.id }, s.playerName), badge(badges?.[s.playerId]), clanTags(clans?.[s.playerId])), h('div.sub', {}, [s.modifiers.replaceAll(',', ' '), ago(s.setAt)].filter(Boolean).join(', '))),
  h('span.right.extra', {}, mistakes(s)), accuracyTag(s.accuracy), result(s), h('span.right.dim.extra', {}, whole(s.baseScore)), playButton(s));

export async function map(hash, mode, difficulty, query) {
  const at = +(query.get('page') ?? 1), kind = query.get('kind') ?? '', view = query.get('scope') ?? '', scope = ['friends', 'clan'].includes(view) ? view : '';
  const path = `/leaderboard/${encodeURIComponent(hash)}/${encodeURIComponent(mode)}/${difficulty}`;
  const board = await api(path + '?' + new URLSearchParams({ page: at, kind, scope })), m = board.map, none = m.ratings.none, ranked = m.state === 'ranked', own = ofGame(m.hash), known = !own || Boolean(m.song.pack);
  const link = change => mapLink(m) + '?' + new URLSearchParams(Object.entries({ kind, scope: view, ...change }).filter(([, v]) => v));
  const views = [['', 'Everyone'], ['friends', 'Friends'], ['clan', 'My clans'], ...ranked ? [['clans', 'Clan ranking']] : [], ['graph', 'Graph']];
  // Of the game's own songs, the server knows those in its list
  const facts = h('div.stack.facts', {}, known && h('p.dim', { role: 'status' }, 'Reading the map…'));
  const graphs = h('div.stack.graphs');
  if (known) api(path + '/sheet').then(got => sheet(m, got, facts, graphs), error => facts.replaceChildren(h('p.dim', {}, error.message)));
  const song = [m.song.author, m.song.mapper && 'mapped by ' + m.song.mapper].filter(Boolean).join(', ');
  return { title: m.song.name, content: [
    h('section.hero.maphero', {}, glow(m.song.cover), cover(m.song.cover), h('div.what', {}, h('h1', {}, m.song.name || m.hash), h('p.dim', {}, song),
      h('div.line', {}, starsTag(m.stars, m.state, m.was), typeTag(m), difficultyTag(m.difficulty, m.mode, m.lightShow), own && h('span.tag', {}, m.song.pack || 'Game song'), board.event && h('a.tag.event', { href: '#/event/' + board.event.id }, 'Event map: ' + board.event.name)),
      m.was && h('p.dim', {}, `PPv${m.was.release} ${m.stars > m.was.stars ? 'raised' : 'lowered'} this map from ${m.was.stars.toFixed(2)}★ to ${m.stars.toFixed(2)}★. Shown until ${new Date(m.was.until * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long' })}.`),
      known && h('div.line', {}, h('a.button.primary', { href: `#/look/${m.hash}/${encodeURIComponent(m.mode)}/${m.difficulty}` }, 'Preview map'),
        /^[0-9a-f]{1,8}$/i.test(m.song.key) && h('a.button', { href: 'https://beatsaver.com/maps/' + m.song.key, target: '_blank', rel: 'noreferrer' }, 'Open on BeatSaver'), ranked && addToPlaylist(m)))),
    h('div.levels', { role: 'group', 'aria-label': 'Difficulties' }, board.others.map(o => h('a', { href: mapLink({ ...m, ...o }), 'aria-current': o.mode === m.mode && o.difficulty === m.difficulty && 'true', vars: { '--diff': colors[o.difficulty] ?? 'var(--dim)' } }, difficultyName(o.difficulty) + (o.mode === 'Standard' ? '' : ' ' + o.mode), h('span', {}, o.lightShow || o.mode === 'Lightshow' ? chainedLock() : hasStars(o.state) ? o.stars.toFixed(2) + '★' : 'Unranked')))),
    h('div.split.board', {},
      h('div.main', {},
        own ? m.state === 'unrated' && message('This song has no stars yet', 'The first full clear gives it its stars.') : m.state === 'unrequested' ? board.broken ? brokenRules(board.broken) : notRequested(m, board.request) : board.broken ? brokenRules(board.broken) : !ranked && message(m.state === 'pending' ? 'Waiting for BeatSaver' : 'This map is unranked', m.state === 'pending' ? 'The map is rated as soon as BeatSaver can be reached. The scores are safe.' : 'It isn\'t on BeatSaver, or it is too short to rate.'),
        h('div.bar.boardbar', {}, h('div.tabs', {}, views.map(([key, name]) => h('a', { href: link({ scope: key }), 'aria-current': key === view && 'true' }, name))),
          !['clans', 'graph'].includes(view) && (board.total > 0 || kind) && h('label.inline', {}, 'Runs', h('select', { onchange: e => { location.hash = link({ kind: e.target.value }); } }, [['', 'All runs'], ...board.event ? [['event', 'Event leaderboard']] : [], ['nomods', 'No modifiers'], ['nopause', 'No pauses'], ['scpm', 'Small notes and pro mode']].map(([value, name]) => h('option', { value, selected: value === kind }, name))))),
        view === 'clans' ? standing(board.standing) ?? message('No clan has played this yet', 'The clan whose players\' scores are worth the most PP together holds the map.')
          : view === 'graph' ? scoreGraph(await api(path + '/graph'), m) : [
          h('ul.rows', {}, board.scores.map(s => scoreRow(s, board.looks, board.clans, board.badges, s.id === board.mine?.id)),
            board.mine && !board.scores.some(s => s.id === board.mine.id) && scoreRow(board.mine, board.looks, board.clans, board.badges, true)),
          board.event?.state === 'on' && h('p.dim', {}, kind === 'event' ? `Runs set during ${board.event.name}. Once it ends, they count for PP as well, where they beat a player's best.` : ['New runs on this map are on the ', h('a.more', { href: link({ kind: 'event', page: '' }) }, 'event leaderboard'), ' until the event ends.']),
          board.total === 0 && (kind || scope) && message('No such scores yet', kind === 'event' ? board.event?.state === 'soon' ? 'The event hasn\'t started. Runs from before it don\'t count.' : 'Nobody has cleared this map during the event yet.' : scope === 'friends' ? 'Add friends on their profiles to compare with them.' : 'Choose other runs or players above.'),
          board.total === 0 && !kind && !scope && message('Nobody has cleared this yet', hasStars(m.state) ? 'Its stars are ready. The first clear takes rank 1.' : 'The first clear shows up here.'),
          pages(at, board.pageSize, board.total, p => { location.hash = link({ page: p }); }), ownRuns(m)],
        graphs, ranked && worth(m, path)),
      h('aside', {}, h('section.panel.song', {}, none && triangle(none), h('dl.figures', {}, m.song.duration > 0 && figure('Length', clock(m.song.duration)), m.song.bpm > 0 && figure('BPM', Math.round(m.song.bpm)), m.notes > 0 && figure('Notes', whole(m.notes)), m.njs > 0 && figure('Jump speed', m.njs), m.effort && estimate('Calories', kcalText(m.effort.kcal)), m.effort && estimate('Energy', kjText(m.effort.kcal))), facts),
        view !== 'clans' && standing(board.standing && { ...board.standing, clans: board.standing.clans.slice(0, 5) }),
        m.modifiers && h('section.panel', {}, h('h2', {}, 'Modifiers'), h('dl.figures', {}, Object.entries(m.modifiers).map(([key, v]) => figure(modifierNames[key], '+' + (v * 100).toFixed(1) + '%'))), h('p.dim', {}, 'Extra PP, worked out from how fast, dense and varied this map is. With several, the largest counts in full, the next half and so on.')),
        none && h('section.panel', {}, h('h2', {}, 'How PPv1.2 rates it'),
          h('dl.figures', {}, figure('BeatLeader v4.1', none.baseStars.toFixed(2) + '★'), figure('With patterns and objects', none.stars.toFixed(2) + '★'),
            none.stamina > 0 && figure('Stamina', none.stamina.toFixed(2)), none.reading > 0 && figure('Reading', none.reading.toFixed(2)),
            [['SS', 'Slower'], ['FS', 'Faster'], ['SF', 'Super fast']].filter(([key]) => m.ratings[key]).map(([key, name]) => figure(name, m.ratings[key].stars.toFixed(2) + '★'))),
          h('p.dim', {}, m.song.pack ? 'BeatLeader measured this song. Its patterns count as typical.' : patternText(none)), objectText(none.objects) && h('p.dim', {}, objectText(none.objects)))))] };
}

const estimate = (name, value) => h('div', { title: 'What one play burns, roughly, for somebody of 70 kg' }, h('dt', {}, name), h('dd', {}, value));
const extras = { 'Noodle Extensions': 'Noodle', 'Mapping Extensions': 'Mapping Extensions' };

/** What only the map's files say. Comes later than the leaderboard when nobody has opened the map before. */
function sheet(m, { sheet: s, at96 }, facts, graphs) {
  const share = v => (v * 100).toFixed(v > 0 && v < .1 ? 1 : 0) + '%', own = ofGame(m.hash), newer = /^[34]/.test(s.format) || s.arcs + s.chains > 0;
  facts.replaceChildren(h('dl.figures', {}, figure('Notes per second', s.notesPerSecond.toFixed(2)), s.peakEbpm > 0 && figure('Peak EBPM', whole(s.peakEbpm)), s.jumpDistance > 0 && figure('Jump distance', s.jumpDistance.toFixed(2) + ' m'), figure('Bombs', whole(s.bombs)),
    figure('Walls', whole(s.walls)), !own && figure('To dodge, duck', `${whole(s.dodge)}, ${whole(s.crouch)}`), !own && [figure('Arcs', whole(s.arcs)), figure('Chains', whole(s.chains))], (!own || s.graph) && [figure('Linear swings', share(s.linear)), figure('Multi hits', share(s.multi))]),
    !own && h('div.line.made', {}, h('span.chip', {}, 'Format ' + s.format), newer && s.arcs + s.chains > 0 && h('span.chip', {}, 'V3 notes'), s.needs.map(n => h('span.chip.needs', { title: 'Needed to play it' }, extras[n] ?? n)), s.uses.map(n => h('span.chip', { title: 'Used when it is there' }, extras[n] ?? n))));
  const g = s.graph, none = m.ratings.none;
  if (!g || !none) return;
  const x = { format: clock, steps: seconds }, at = i => g.start + i, sum = none.pass + none.acc + none.tech;
  const kinds = [['Pass', 'pass', 'var(--pass)'], ['Acc', 'acc', 'var(--acc)'], ['Tech', 'tech', 'var(--tech)']].map(([name, key, color]) => {
    const values = g[key].map((v, i) => [at(i), v * none[key]]), peak = values.reduce((a, b) => b[1] > a[1] ? b : a);
    return { name, color, values, about: `${name}: ${Math.round(none[key] / sum * 100)}% of the ratings, ${none[key].toFixed(2)}★${at96 ? `, ${whole(at96[key])}pp at 96%` : ''}, peak ${peak[1].toFixed(1)}★ at ${clock(peak[0])}` };
  });
  const guess = g.predicted.map((v, i) => [at(i), v]).filter(([, v]) => v > 0);
  graphs.replaceChildren(
    h('section.panel', {}, h('h2', {}, 'Ratings through the song'), lines({ series: kinds, x, y: { from: 0, format: v => v.toFixed(1) + '★', tick: v => +v.toFixed(1) + '★' }, height: 260, label: kinds.map(k => k.about).join('. ') }),
      h('ul.peaks', {}, kinds.map(k => h('li', {}, h('i', { style: { background: k.color } }), k.about))), h('p.dim', {}, 'The average over the song is the rating of the map.')),
    guess.length > 1 && h('section.panel', {}, h('h2', {}, `Predicted accuracy ${percent(none.predictedAcc)}`), lines({ series: [{ name: 'Accuracy', color: 'var(--accent)', values: guess }], x, y: { format: v => percent(v), tick: v => +(v * 100).toFixed(2) + '%', most: 1 }, smallest: .02, label: `Predicted accuracy through the song, ${percent(none.predictedAcc)} on average` }),
      h('p.dim', {}, 'What a very good player gets here, by BeatLeader\'s rating model.')));
}

/** PP for each accuracy, with the modifiers the visitor picks. */
function worth(m, path) {
  const chosen = new Set(), plot = h('div'), choices = [['SS', 'Slower'], ['FS', 'Faster'], ['SF', 'Super fast'], ...Object.entries(modifierNames).filter(([key]) => key !== 'SA' || m.modifiers?.SA !== undefined)];
  let plain = null, visit = 0;
  const show = async () => {
    const mine = ++visit;
    try {
      const got = await api(path + '/curve?modifiers=' + [...chosen].join(',')), row = c => c.pp.map((v, i) => [c.from + i * c.step, v]);
      if (mine !== visit) return;
      plain ??= got;
      const series = chosen.size ? [{ name: 'With modifiers', color: 'var(--accent)', values: row(got) }, { name: 'Without', color: 'var(--dim)', values: row(plain) }] : [{ name: 'PP', color: 'var(--accent)', values: row(got) }];
      plot.replaceChildren(lines({ series, x: { format: v => percent(v), tick: v => Math.round(v * 100) + '%', steps: [.05, .1] }, y: { from: 0, format: pp, tick: v => whole(v) }, label: `PP from 60% to 100% accuracy, ${pp(got.pp.at(-9))} at 96%` }));
    } catch (error) { plot.replaceChildren(h('p.wrong', {}, error.message)); }
  };
  show();
  return h('section.panel', {}, h('h2', {}, 'PP by accuracy'), h('div.line', { role: 'group', 'aria-label': 'Modifiers' }, choices.map(([key, name]) => h('button.chip', { type: 'button', 'aria-pressed': 'false', onclick: e => {
    const speed = ['SS', 'FS', 'SF'], on = !chosen.has(key);
    // Only one speed at a time
    if (on && speed.includes(key)) for (const other of speed) chosen.delete(other);
    on ? chosen.add(key) : chosen.delete(key);
    [...e.currentTarget.parentNode.children].forEach((b, i) => b.setAttribute('aria-pressed', String(chosen.has(choices[i][0]))));
    show();
  } }, name))), plot);
}

function scoreGraph(all, m) {
  if (!all.length) return message('Nobody has cleared this yet', 'Every clear shows up as a dot.');
  const day = v => new Date(v * 1000).toLocaleDateString('en', { day: 'numeric', month: 'short', year: '2-digit' });
  const say = p => p ? p.name : 'Each dot is a player\'s best score. Click one to open it.';
  return h('section.panel', {}, dots({ points: all.map(s => ({ x: s.setAt, y: s.accuracy, color: accuracyColor(s.accuracy), href: '/score/' + s.id, name: `#${s.rank} ${s.player}, ${percent(s.accuracy)}${m.state === 'ranked' ? ', ' + pp(s.pp) : ''}, ${day(s.setAt)}` })), x: { format: day }, y: { format: v => +(v * 100).toFixed(1) + '%', most: 1 }, label: 'Accuracy of the best scores by date', read: say }));
}

function patternText(rating) {
  const moves = [['Pass', rating.adjustment.pass], ['Tech', rating.adjustment.tech], ['Acc', rating.adjustment.acc]].filter(([, v]) => Math.abs(v) >= .005).map(([n, v]) => `${n} ${v > 0 ? '+' : '−'}${Math.abs(v * 100).toFixed(1)}%`);
  const p = rating.patterns, share = v => Math.round(v * 100) + '%';
  return `${share(p.crossover)} crossovers, ${share(p.rhythm)} rhythm changes, ${share(p.repetition)} repeated swings. ` + (moves.length ? `The patterns change ${moves.join(', ')}.` : 'These patterns are typical, so nothing changes.');
}

/** Decor isn't listed: it changes nothing. */
function objectText(o) {
  if (!o) return '';
  const some = [[o.bottomResets, 'bottom reset'], [o.topResets, 'top reset'], [o.bombObstacles, 'bomb in the way', 'bombs in the way'], [o.ducks, 'duck wall'], [o.jumps, 'jump wall'], [o.inside, 'wall to stand in', 'walls to stand in'], [o.wallObstacles, 'wall to dodge', 'walls to dodge']]
    .filter(([n]) => n > 0).map(([n, one, many = one + 's']) => `${whole(n)} ${n === 1 ? one : many}`);
  if (o.arcNotes > 0) some.push(`${o.arcNotes === 1 ? '1 note on an arc,' : whole(o.arcNotes) + ' notes on arcs, each'} worth ${Math.round(o.arcWorth * 100)}% of a normal one`);
  return some.length ? some.join(', ') + '.' : '';
}
