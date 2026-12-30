/** The colors the owner can choose from. Each is light enough for dark text on it. */
export const COLORS = { magenta: '#ff3df2', pink: '#ff8fc7', red: '#ff7a7a', orange: '#ffa94d', yellow: '#ffd84d', green: '#5fe08a', blue: '#6fb7ff', violet: '#b69bff' };

export const styleOf = color => `
:root { color-scheme: dark; --ink: #f3f0f5; --dim: #aaa3b2; --main: ${COLORS[color] ?? COLORS.magenta}; --panel: #1a171d; --raised: #28242d; --line: #37323e; --bad: #ff8f8f; --warn: #ffc56b; }
* { box-sizing: border-box; }
body { margin: 0; background: #121014; color: var(--ink); font: 16px/1.5 system-ui, sans-serif; }
main { max-width: 860px; margin: 0 auto; padding: 24px 16px 64px; }
main.wide { max-width: 1180px; display: grid; grid-template-columns: 220px minmax(0, 1fr); gap: 32px; align-items: start; }
h1 { font-size: 26px; line-height: 1.25; margin: 0; overflow-wrap: anywhere; }
h2 { font-size: 19px; margin: 0 0 8px; }
p { margin: 0 0 12px; }
a { color: inherit; }
nav { position: sticky; top: 24px; display: grid; gap: 4px; }
nav .me { display: grid; justify-items: start; gap: 8px; margin-bottom: 16px; text-decoration: none; overflow-wrap: anywhere; }
nav .me b { display: block; line-height: 1.3; }
nav .button { margin-bottom: 8px; text-align: center; }
nav a.place { display: flex; justify-content: space-between; gap: 12px; padding: 9px 12px; border-radius: 10px; text-decoration: none; }
nav a.place:hover { background: var(--panel); }
nav a.place[aria-current] { background: var(--raised); font-weight: 600; }
nav a.place .many { color: var(--main); font-weight: 700; }
.face { width: 72px; height: 72px; border-radius: 50%; object-fit: cover; background: var(--raised); }
.bar { display: flex; flex-wrap: wrap; gap: 12px; align-items: center; justify-content: space-between; margin-bottom: 20px; }
.panel { background: var(--panel); border-radius: 14px; padding: 20px; }
.panel + .panel { margin-top: 16px; }
.panel > :last-child, .note > :last-child { margin-bottom: 0; }
.dim { color: var(--dim); font-weight: 400; }
.wrong { color: var(--bad); }
.note { padding: 14px 16px; border-radius: 10px; background: var(--raised); margin: 16px 0; }
.note.scam { border-left: 4px solid var(--bad); }
.note.spam { border-left: 4px solid var(--warn); }
.note ul { list-style: disc; padding-left: 20px; margin-bottom: 12px; }
ul { list-style: none; margin: 0; padding: 0; }
.mails { padding: 0; overflow: hidden; }
.mails a { display: grid; grid-template-columns: minmax(0, 200px) minmax(0, 1fr) auto; gap: 4px 16px; padding: 14px 20px; text-decoration: none; }
.mails li + li { border-top: 1px solid var(--line); }
.mails a:hover { background: var(--raised); }
.mails span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.new { font-weight: 700; }
.new > span:first-child::before { content: ''; display: inline-block; width: 8px; height: 8px; margin-right: 8px; border-radius: 50%; background: var(--main); }
button, .button { font: inherit; font-weight: 600; color: var(--ink); background: var(--raised); border: 0; border-radius: 10px; padding: 10px 16px; cursor: pointer; text-decoration: none; display: inline-block; }
.panel button:not(.primary), .panel .button:not(.primary) { background: var(--line); }
button:hover, .button:hover { filter: brightness(1.15); }
button.primary, .button.primary { background: var(--main) !important; color: #121014; }
:focus-visible { outline: 2px solid var(--main); outline-offset: 2px; }
form { display: inline; }
form.fields { display: grid; gap: 16px; }
.fields label, .fields fieldset { display: grid; gap: 6px; font-weight: 600; min-width: 0; }
.fields fieldset { border: 0; margin: 0; padding: 0; }
.fields legend { padding: 0; margin-bottom: 6px; }
.fields label.pick { display: flex; align-items: center; gap: 8px; font-weight: 400; }
.fields .row { display: flex; flex-wrap: wrap; gap: 8px 20px; }
input:not([type=checkbox], [type=radio], [type=file]), textarea { width: 100%; font: inherit; font-weight: 400; color: var(--ink); background: #121014; border: 1px solid #6d6676; border-radius: 10px; padding: 10px 12px; }
input[type=file] { font: inherit; font-weight: 400; max-width: 100%; }
input[type=checkbox], input[type=radio] { width: 18px; height: 18px; accent-color: var(--main); margin: 0; flex: none; }
textarea { min-height: 300px; resize: vertical; }
textarea.short { min-height: 100px; }
.dot { width: 18px; height: 18px; border-radius: 50%; }
.choices { display: flex; flex-wrap: wrap; gap: 12px; margin-top: 16px; }
.files { display: grid; grid-template-columns: repeat(auto-fill, minmax(180px, 1fr)); gap: 12px; margin: 16px 0; }
.files a { display: grid; gap: 8px; align-content: end; padding: 12px; border-radius: 10px; background: var(--raised); text-decoration: none; overflow-wrap: anywhere; }
.files img { width: 100%; height: 130px; object-fit: contain; }
iframe { width: 100%; height: 70vh; border: 0; border-radius: 10px; background: #fff; }
iframe.player { height: auto; aspect-ratio: 16 / 9; background: #000; margin-top: 12px; }
pre { font: inherit; white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; }
pre.long { max-height: 340px; overflow: auto; padding: 12px; border-radius: 10px; background: #121014; }
code { font: 14px/1.5 ui-monospace, monospace; background: #121014; padding: 2px 6px; border-radius: 6px; overflow-wrap: anywhere; }
.two { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; }
@media (max-width: 820px) {
  main.wide { grid-template-columns: minmax(0, 1fr); gap: 20px; }
  nav { position: static; display: flex; flex-wrap: wrap; align-items: center; }
  nav .me { flex: 1 1 100%; display: flex; align-items: center; gap: 12px; margin: 0 0 8px; }
  nav .button { margin: 0 8px 0 0; }
  .face { width: 48px; height: 48px; }
  .two { grid-template-columns: minmax(0, 1fr); }
}
@media (max-width: 600px) { .mails a { grid-template-columns: minmax(0, 1fr) auto; } .mails a span:nth-child(2) { grid-column: 1 / -1; grid-row: 2; } }`;
