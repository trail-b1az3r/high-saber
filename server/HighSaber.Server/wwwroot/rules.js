// The rules for ranked maps, and what the checker says about a map
import { h, api, clock, message, difficultyName } from './ui.js';

const day = (seconds, zone) => new Date(seconds * 1000).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric', timeZone: zone });

/** A block with its arrow pointing down, as the game shows it. */
const block = (x, y) => h('g', {}, h('rect', { x, y, width: 34, height: 34, rx: 6 }), h('polygon', { points: `${x + 7},${y + 9} ${x + 27},${y + 9} ${x + 17},${y + 19}` }));
const picture = (name, fine, ...blocks) => h('figure' + (fine ? '.fine' : ''), {}, h('svg', { viewBox: '0 0 100 100', role: 'img', 'aria-label': name }, blocks.map(([x, y]) => block(x, y))), h('figcaption', {}, h('strong', {}, fine ? 'Allowed' : 'Not allowed'), name));
const list = lines => h('ul.rules', {}, lines.map(line => h('li', {}, line)));

/** What a program can't judge, by topic. */
const JUDGED = [
  ['Song and files', [
    'The BPM of the map is the BPM of the song or a multiple of it, and the beats line up with the music.',
    'The song has decent sound quality and is an .ogg or .egg file.',
    'The cover is a square .png or .jpg with 256 pixels or more on each side.',
    'A color scheme of its own gives a value for every color.',
    'Two seconds before the first note are better than the 1.5 it takes.',
    'Misplaced notes get fixed when someone finds them.',
    'If 40% or more of a difficulty is the same as one in another map, only the older one can be ranked.']],
  ['Timing and rhythm', [
    'Notes are within 12 milliseconds of a sound you can hear well.',
    'For instruments that is the start or the peak of the sound. For vocals it is a point in the word or breath, mostly its start.',
    'The same kind of sound is always timed the same way. Another style of singing may be timed differently, as long as that stays consistent.',
    'Notes may follow the rhythm that was meant instead of the sound only for vocals or slow sounds, like violins, that are off the beat by mistake. They then go to the nearest 1/1, 1/2, 1/3, 1/4, 1/6, 1/8, 1/12 or 1/16 beat. This isn\'t for sounds that are off on purpose or always by the same amount.',
    'A section keeps the rhythm it starts with, without leaving out or adding single notes. The rhythm changes when the music does.']],
  ['Where notes are', [
    'The way into a note isn\'t blocked by a note or chain of the other color.',
    'The area that counts as a good cut overlaps the bad cut area of a note of the other color by 20% at most. The same goes for the path of a slider past notes that are still there.']],
  ['Swings', [
    'The notes of one swing have one speed, and sliders in a section are equally fast unless there is a good reason.',
    'Sliders are at least as tight as 1/16, or 1/8 for a window of two notes. In a section mapped in 1/8, that becomes 1/32 and 1/16.',
    'A chain takes at most twice as long as the average slider.',
    'One smooth swing goes through all of its notes. No note turns more than 45 degrees from the first one, and the swing bends in only one direction.',
    'Hands don\'t get to the same place at the same moment more than the difficulty and style justify. Replays can show whether they do.']],
  ['Seeing what comes', [
    'Notes, chains and bombs are visible long enough to react. How long that is depends on the stars.',
    'An outer note may be hidden by an object up to 150 milliseconds before it. A note in the bottom middle may be hidden for up to 75 milliseconds if it follows the flow.',
    'Bombs may be hidden if they belong to a group you can see, or if you don\'t have to move for them.',
    'Notes and chains aren\'t behind a wall or a wall of bombs, seen from where the player stands. Bombs aren\'t behind walls either, unless they started in plain sight and clearly go on.',
    'Notes that appear behind a wall down to the floor, until a quarter beat after it ends, need a good reason.']],
  ['Resets', [
    'Resets are on purpose and fit something in the music.',
    'Bombs or arcs show that a reset is coming. Without them, each note turns at most 45 degrees from the one before, and there is half a beat between resets or the next note moves to the side the arm turns to.',
    'Without such help, the number of swings in the same direction is odd, or the last reset has it. This no longer counts if the map showed a similar reset in its first third or its first 30 seconds, whichever is longer.']],
  ['Chains and arcs', [
    'The arrow of a chain\'s first note points into its links. A dot counts as down.',
    'A chain turns at most 45 degrees from its first note.',
    'Links may be one lane outside the grid, but not above or below it.',
    'Links fill at least 12.5% of a chain. From 33% on, a chain that blocks the view is judged more strictly.',
    'The next note of that hand comes at least as long after a chain as the chain takes.',
    'A chain has a first note, and arcs aren\'t connected to bombs.']],
  ['Bombs', [
    'Bombs aren\'t in the way into or out of a note or chain, and there is time to avoid one that a swing leads to.',
    'A light with a brightness of 50 or more is on from a quarter second before a bomb until it has passed.',
    'Bombs never push a saber all the way out of the grid.']],
  ['Walls', [
    'There is enough room to avoid a wall, and at least 250 milliseconds to do it, or 235 in rare cases.',
    'More than two head movements a second need a good reason. 3.8 a second is the most, or 4 in rare cases that the rank admins agree to.',
    'A wall shorter than 13.8 milliseconds comes at most 250 milliseconds after a longer one in its lane, or 100 after any other.',
    'Walls 3 or 4 rows up need map format 4.1.0 or newer.',
    'A wall with a negative height stays out of the four lanes.',
    'Under a wall you crouch for, notes are in the middle row or lower. Notes in the bottom middle count as hidden until half a beat after it.']],
  ['Changing note speed', [
    'The note jump speed never goes below 1, not even where there is nothing to hit. Below 4 may need a good reason.',
    'The speed the map is set to is one it really uses while there are notes, ideally the most common one.',
    'A change never pulls notes from far away to within 1.5 meters of where they are cut.',
    'The change uses a curve the game supports. In/Out Sine, Cubic, Quart, Quint and Expo aren\'t.']],
  ['Lights', [
    'There is about one light event per beat or more. Programs that make lights are fine.',
    'No strobing or flashing that makes the notes hard to see, and no lasers or scenery in the way of them.']],
  ['Song details', [
    'The song is officially out: on streaming, on an album or single, in a soundtrack, or released with permission. The mapper can show that when asked.',
    'The song was never taken off the map site for copyright.',
    'Song name and artist are written like in one official release, capitals included.',
    'Names in other scripts are translated or romanized, so that people can search for them. Official versions come first. Symbols nobody can type are replaced by a letter or their name.',
    'The sub-name says when it is a remix, cover, short, sped up or special version, and who is featured, like "feat. Nanahira (Camellia Remix) (Short Edit)".',
    'Everyone who mapped or lit it is named. If they don\'t fit, "Various Mappers" is fine.',
    'Names of difficulties don\'t overlap in the game: one line for a single difficulty, two lines for two, three lines for three or more.',
    'Difficulties are in order of their stars. Up to half a star the wrong way is fine.']],
  ['Content', [
    'Nothing obscene in the description, cover, difficulty names or the map itself.',
    'Slurs only where the published song has them, and never in a hateful way. Hate speech and anything illegal can\'t be ranked, even if it is official.',
    'The map follows the rules of the site it is on.',
    'The song isn\'t made by AI, or mostly made by it. People may use AI for a smaller part of a song.']]];

export async function rules() {
  const { from, inForce, madeFrom, likesAbove } = await api('/rules');
  return { title: 'Ranking rules', content: [
    h('h1', {}, 'Ranking rules'),
    h('p.lead', {}, `${inForce ? 'Every map ranked since' : 'Every map ranked from'} ${new Date(from * 1000).toLocaleString('en', { day: 'numeric', month: 'long', hour: 'numeric', minute: '2-digit' })}, your time, ${inForce ? 'follows' : 'on has to follow'} these rules. Maps ranked before that stay ranked. HighSaber checks each requested map by itself, then a rank admin decides.`),
    h('section.main', {}, h('h2', {}, 'Which maps can be ranked'), list([
      `Maps that were first published on ${day(madeFrom, 'UTC')} or later.`,
      likesAbove >= 0 && `Maps with more than ${likesAbove} likes on BeatSaver. One with fewer can be requested once it has enough.`,
      'Maps of every kind and difficulty name, Lawless included.',
      'Maps that need Noodle Extensions, Chroma, Vivify or Cinema.',
      'Maps with fake-outs and trick notes: notes that make you think you have to hit them and then change, fly away or disappear. They don\'t count for the score or the stars.',
      'Tech maps with long or unusual swings, such as poodles, pauls and dot spam.',
      'A poodle counts as 8 notes at most for the stars, however many it has: notes for one hand less than 45 milliseconds apart, more than eight in a row. The score counts all of them. Streams, inlines, sliders and stacks count in full. A map with fewer than 20 notes left can\'t be rated.'].filter(Boolean))),
    h('section.main', {}, h('h2', {}, 'Songs from the game'), list([
      'The free songs are ranked and give PP, except Original Soundtrack 8.',
      'Original Soundtrack 8 and the songs you can buy have stars and leaderboards, but give no PP.',
      'A bought song gets its stars from the first full clear that somebody sends.'])),
    h('section.main', {}, h('h2', {}, 'No doubles of one color'), h('p', {}, 'Two notes of the same color at the same moment must lie along the swing. Side by side with both arrows down, one swing can\'t go through both. One note for each hand at once is fine.'),
      h('div.pictures', {}, picture('Side by side', false, [12, 33], [54, 33]), picture('One above the other', true, [33, 10], [33, 54]))),
    h('section.main', {}, h('h2', {}, 'What HighSaber checks'), h('p', {}, 'A difficulty that breaks one of these can\'t be ranked, unless three rank admins overrule the check. The page of the map says what is wrong, and where in the song.'), list([
      'There are at least 45 seconds from the first to the last note.',
      'The first note comes after 1.5 seconds or later, and the song goes on for at least 0.75 seconds after the last one. 1.5 seconds or more is recommended.',
      'Nothing comes before the start or after the end of the song.',
      'Notes and bombs aren\'t inside each other: at least half a meter apart in the same place. Notes aren\'t inside walls.',
      'While there are notes to play, walls have a width, height and length, and never block both middle lanes. Walls in a part with no notes or chains are only scenery. A wall shorter than 13.8 milliseconds closely follows another one.',
      'Chains stay on the grid, don\'t run backwards, and aren\'t among the first 16 notes. A chain may have no links: then it counts 1.05 times as much as other chains for the stars.',
      'The song time offset and shuffle are 0.']),
      h('p.dim', {}, 'In maps with Noodle Extensions, notes move and disappear, so a person looks at the rules about overlaps, walls and chains there.')),
    h('section.main', {}, h('h2', {}, 'What rank admins look at'), h('p', {}, 'These need ears, eyes or taste, so a person decides. The checker points out what it notices. Open a topic to read its rules.'),
      JUDGED.map(([name, lines]) => h('details.rules', {}, h('summary', {}, name), list(lines)))),
    h('p.dim', {}, 'Many of these rules come from ', h('a.more', { href: 'https://beatleader.wiki/en/ranking/rules/criteria', target: '_blank', rel: 'noopener' }, 'BeatLeader\'s criteria'), '.'),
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
