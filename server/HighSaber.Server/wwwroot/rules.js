// The rules for ranked maps, and what the checker says about a map
import { h, api, clock, message, difficultyName } from './ui.js';

const day = (seconds, zone) => new Date(seconds * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric', timeZone: zone });

/** A block with its arrow pointing down, as the game shows it. */
const block = (x, y) => h('g', {}, h('rect', { x, y, width: 34, height: 34, rx: 6 }), h('polygon', { points: `${x + 7},${y + 9} ${x + 27},${y + 9} ${x + 17},${y + 19}` }));
const picture = (name, fine, ...blocks) => h('figure' + (fine ? '.fine' : ''), {}, h('svg', { viewBox: '0 0 100 100', role: 'img', 'aria-label': name }, blocks.map(([x, y]) => block(x, y))), h('figcaption', {}, h('strong', {}, fine ? 'Allowed' : 'Not allowed'), name));
const list = lines => h('ul.rules', {}, lines.map(line => h('li', {}, line)));

export async function rules() {
  const { from, inForce, madeFrom } = await api('/rules');
  return { title: 'Ranking rules', content: [
    h('h1', {}, 'Ranking rules'),
    h('p.lead', {}, `${inForce ? 'Every ranked map follows these rules.' : `From ${new Date(from * 1000).toLocaleString('en', { day: 'numeric', month: 'long', hour: 'numeric', minute: '2-digit' })}, your time, every ranked map has to follow these rules.`} That includes maps ranked before them: what breaks a rule leaves the ranking, and its scores stay without PP. HighSaber checks each requested map by itself, then a rank admin decides.`),
    h('section.panel.main', {}, h('h2', {}, 'No doubles of one color'), h('p', {}, 'Two notes of the same color at the same moment must lie along the swing. Side by side with both arrows down, one swing can\'t go through both. One note for each hand at once is fine.'),
      h('div.pictures', {}, picture('Side by side', false, [12, 33], [54, 33]), picture('One above the other', true, [33, 10], [33, 54]))),
    h('section.panel.main', {}, h('h2', {}, 'What HighSaber checks'), h('p', {}, 'A difficulty that breaks one of these can\'t be ranked. The page of the map says what is wrong, and where in the song.'), list([
      `The map was first published on ${day(madeFrom, 'UTC')} or later.`,
      'There are at least 45 seconds from the first to the last note.',
      'The first note comes after 1.5 seconds or later, and the song goes on for 2 seconds after the last one.',
      'Nothing comes before the start or after the end of the song.',
      'Notes and bombs aren\'t inside each other: at least half a meter apart in the same place. Notes aren\'t inside walls.',
      'Walls have a width, height and length, and never block both middle lanes. A wall shorter than 13.8 milliseconds closely follows another one.',
      'Chains have links, stay on the grid, don\'t run backwards, and aren\'t among the first 16 notes.',
      'The song time offset and shuffle are 0.'])),
    h('section.panel.main', {}, h('h2', {}, 'What rank admins look at'), h('p', {}, 'These need ears, eyes or taste. The checker points out what it notices.'), list([
      'Notes are on sounds you can hear, and the rhythm is consistent.',
      'You can see notes, bombs and walls early enough, and bombs aren\'t in the way of a swing.',
      'Swings flow, resets are on purpose, and hands don\'t hit each other.',
      'Lights: about one event per beat, without strobing that hides the notes.',
      'Song name, artist and mapper are right. The cover is square, with 256 pixels or more.',
      'The song is officially released and not mostly made by AI. Nothing hateful or illegal.',
      'The difficulty isn\'t a copy of one in another map.'])),
    h('section.panel.main', {}, h('h2', {}, 'What is different from BeatLeader'), h('p', {}, 'The rules follow ', h('a.more', { href: 'https://beatleader.wiki/en/ranking/rules/criteria', target: '_blank', rel: 'noopener' }, 'BeatLeader\'s criteria'), ', with these changes:'), list([
      'Maps may need Noodle Extensions, Chroma, Vivify or Cinema.',
      'Fake-outs and trick notes are allowed: notes that make you think you have to hit them and then change, fly away or disappear. They don\'t count for the score or the stars.',
      'Tech maps with long or unusual swings, such as poodles, are allowed. Lawless difficulties can be ranked too.',
      'Maps published before the day above and doubles of one color are not allowed.'])),
    h('div.line', {}, h('a.button.primary', { href: '#/request' }, 'Request a map'))] };
}

const places = f => f.at.length > 0 && h('span.dim', {}, ` At ${f.at.map(clock).join(', ')}${f.count > f.at.length ? ` and ${f.count - f.at.length} more` : ''}.`);
const line = (f, names) => h('li', {}, names && h('strong', {}, names + ': '), f.text, places(f));

/** On the page of a map that the rules keep from getting ranked. */
export const brokenRules = report => message('This difficulty breaks the ranking rules', null, h('ul.found', {}, report.findings.filter(f => f.level === 'breaks').map(f => line(f))), h('a.button', { href: '#/rules' }, 'Read the rules'));

/** Under a request. All: also what a person should look at. */
export function checked(difficulties, all) {
  if (difficulties.some(d => !d.check)) return h('p.found.dim', {}, 'Not checked against the rules yet');
  // The same finding in several difficulties is said once
  const said = new Map();
  for (const d of difficulties) for (const f of d.check.findings) if (all || f.level === 'breaks') {
    const key = f.level + f.text + f.at;
    said.set(key, { f, of: [...said.get(key)?.of ?? [], difficultyName(d.name) + (d.mode === 'Standard' ? '' : ' ' + d.mode)] });
  }
  const show = level => { const some = [...said.values()].filter(s => s.f.level === level); return some.length > 0 && h('ul.found.' + level, {}, some.map(s => line(s.f, s.of.length < difficulties.length ? s.of.join(', ') : null))); };
  const parts = [show('breaks'), show('look')].filter(Boolean);
  return parts.length ? h('div', {}, parts) : h('p.found.good', {}, 'Follows every rule HighSaber can check');
}
