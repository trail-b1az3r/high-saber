// Makes wwwroot/hyperviewer/stages.js: node --experimental-strip-types stages.mjs <where to>, inside a checkout of KivalEvan/BeatSaber-Deno
import { writeFileSync } from 'node:fs';
const { ColorScheme, EnvironmentSchemeName } = await import('./src/beatmap/misc/colorScheme.ts');
const G = (await import('./src/beatmap/misc/environment.ts')).GroupTrackDefinitions;
const N = { _colorLeft: 'left', _colorRight: 'right', _obstacleColor: 'wall', _envColorLeft: 'envLeft', _envColorRight: 'envRight', _envColorWhite: 'envWhite', _envColorLeftBoost: 'envLeftBoost', _envColorRightBoost: 'envRightBoost', _envColorWhiteBoost: 'envWhiteBoost' };
const r = v => Math.round(v * 1000) / 1000, short = e => e.replace(/Environment$/, '');
let out = '// What each of the game\'s environments has: its colours, and how many lights its groups have. Made from the lists of\n// KivalEvan\'s BeatSaber-Deno (MIT, see THIRD_PARTY.md), by server/arcviewer/stages.mjs.\n\nexport const SCHEMES = {\n';
for (const [name, c] of Object.entries(ColorScheme)) out += `  ${JSON.stringify(name)}: { ${Object.entries(N).filter(([k]) => c[k]).map(([k, n]) => `${n}: [${[c[k].r, c[k].g, c[k].b].map(r)}]`).join(', ')} },\n`;
out += '};\nexport const SCHEME_OF = {\n';
for (const [e, s] of Object.entries(EnvironmentSchemeName)) out += `  ${JSON.stringify(short(e))}: ${JSON.stringify(s)},\n`;
out += '};\n/** Per group: how many lights it has. */\nexport const GROUPS = {\n';
for (const [e, g] of Object.entries(G)) if (Object.keys(g).length) out += `  ${JSON.stringify(short(e))}: { ${Object.entries(g).map(([id, d]) => `${id}: ${d.count}`).join(', ')} },\n`;
out += `};

/** An environment's colours, with a map's or a player's own over them. */
export function colorsFor(environment, ...own) {
  const all = Object.assign({}, ...own.filter(Boolean)), base = { ...SCHEMES[SCHEME_OF[String(environment ?? '').replace(/Environment$/, '')]] ?? SCHEMES['The First'] };
  // Own lights without colours for a boost keep their colour in it
  for (const name of ['envLeft', 'envRight', 'envWhite']) if (all[name] && !all[name + 'Boost']) delete base[name + 'Boost'];
  return { ...base, ...all };
}
`;
writeFileSync(process.argv[2], out);
