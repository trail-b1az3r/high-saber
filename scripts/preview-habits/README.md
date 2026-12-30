# Habits of the preview player

HyperViewer plays a map with a made-up player when nobody has played it here (`wwwroot/hyperviewer/human.js`).
How it moves is in `habits`, and the server hands out newer numbers from `habits.json` in its data folder (`/api/habits`).
These scripts learn those numbers from real BeatLeader plays.

1. `node gather.mjs --maps=90 --per=4` downloads ranked Standard maps without Noodle or Mapping Extensions to
   `~/.cache/highsaber-habits`, with a few plays on each from players of every level above 76.4% accuracy (`--least`) and without modifiers.
   Run it again for more: what it has is kept. `--batch=NAME` marks the plays a run adds, so that the report can say how many of them were trained on.
   About half can be used: maps that change their tempo, plays with pauses and left-handed players are left out.
2. `nice -n 19 node train.mjs --before=DIR` changes one habit at a time while the made-up player comes closer to the real sabers and hands,
   from the first note on (the start of a map is set by hand in human.js). A quarter of the maps are kept out, and the result is measured on them:
   the player with the old habits, with the new ones, and with `--before`, a folder with an older `human.js` and `math.js` to compare with.
   `--from=habits.json` goes on from earlier training.
   Being close on average isn't enough: that is best in one fixed spot, the middle of where everybody waits. So the trainer also looks at rests and resets (`waits.mjs`):
   how far apart two waits for the same kind of cut are, and how much hand and saber move meanwhile. `--variety` is how much that counts (0.2; 0 leaves it out).
3. Copy `habits.json` into the server's data folder (`~/.local/share/HighSaber`). It takes effect at once, also on the second server.
   A `habits.json` that is there already wins over the numbers in human.js, so replace it after an update.

Between the cuts a neural network plays along, trained on what these habits do ([how](../preview-instinct/README.md)): after changing them, train that again.

Everything runs on the CPU, so a training run on the graphics card isn't slowed.
