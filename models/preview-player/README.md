---
license: gpl-3.0
tags:
- motion
- motion-generation
- virtual-reality
- beat-saber
---

# HighSaber preview player

Plays a Beat Saber map the way a person might: give it notes, bombs and walls, and it says where head and both sabers are at any moment. HighSaber's map previews are played by it.

Two parts work together:

- **Habits.** Code works out the movement (`src/human.js`), and 68 numbers decide how fast it swings, how far it winds up, where it waits and how much that differs. This part cuts the notes and finds the ways around bombs and walls.
- **A neural network** (`src/instinct.js`): three layers, 71 → 167 → 247 → 10, 56,000 weights and biases. Between the cuts it moves blade and hand from where the habits have them to where players would. It has no say in the moment of a cut, nor on the ways around bombs.

## Files

| File | |
|---|---|
| `model.safetensors` | The habits by name, the network (`layers.0.weight` and so on, as PyTorch has them) and `amounts`, in doubles |
| `config.json` | Space, units and what it was trained on |
| `model.mjs`, `src/` | The player in JavaScript. No packages needed |

There is no Python version. The numbers can be read with `safetensors` in Python, but the movement is only in the JavaScript.

## Use

Places are in metres with x right, y up and z forward (Unity's), for a player whose eyes are at 1.7 m. Rotations are quaternions x, y, z, w.

```js
import { load } from './model.mjs';
const Autoplay = await load();   // load(undefined, { network: false }) for the habits alone
const player = new Autoplay(notes, walls, bombs);
player.at(12.5);   // { head, left, right }, each { position, rotation }
```

- `notes`: `{ time, side, spot: [x, y, z], way: [x, y] }`, in order of time. `side` is 0 for left and 1 for right, `way` is where the arrow points, or `null` for a dot
- `bombs`: `{ time, spot, speed }`
- `walls`: `{ from, to, left, right, low, high }`

`node example.mjs` runs as it is. The same map is always played the same way.

## Training

The network learnt from 406 plays on 142 ranked maps, 1.9 million moments of public BeatLeader replays above 76.4% accuracy, without modifiers. A sixth of these maps said when to stop. It is told about the last and next swings of both hands and where the habits have blade, hand and head, and it says how much further the player's are and how much players differ there. A left hand is mirrored.

Its average alone would hold still and wait in one spot, so five more numbers (`amounts`) put back how much a player varies. They were set on training maps until waits differ, and move, as much as players' do.

The habits are from the version before: 187 plays on 70 of these maps.

No replays or players' names are in these files.

## Results on maps it wasn't trained on

110 plays on 40 maps. Another difficulty of the same song can be among the training maps.

| | Players | Habits alone (before) | With the network |
|---|---|---|---|
| Blade away from the player's, rad | | 0.598 | 0.557 |
| Hand away from the player's, m | | 0.253 | 0.219 |
| Blade away from the player's while resting, rad | | 0.862 | 0.751 |
| Blade while resting, rad/s | 0.565 | 0.505 | 0.520 |
| Hand while resting, m/s | 0.169 | 0.237 | 0.164 |
| Blade between two rests for the same cut, rad | 0.401 | 0.499 | 0.533 |
| Hand between two rests for the same cut, m | 0.122 | 0.138 | 0.144 |
| Blade between two resets around bombs, rad | 0.510 | 0.422 | 0.408 |
| Hand between two resets around bombs, m | 0.126 | 0.207 | 0.207 |
| Blade between two resets without bombs, rad | 0.608 | 0.646 | 0.700 |
| Hand between two resets without bombs, m | 0.131 | 0.162 | 0.193 |
| Time holding still between cuts | 1.1% | 7.2% | 4.3% |

The first three rows are averages, the others up to the last medians. They are from the first 70 seconds of a map, resets from whole maps, and holding still (under 0.15 m/s at the tip) from the first 90 seconds. It cuts the same notes as the habits alone, for 110.9 instead of 111.7 points each, and touched none of 611 bombs.

## Limits

- It is one made-up player, not a copy of anybody, and it cuts every note it can. Its score says little about how hard a map is.
- Before the first note it holds the sabers up, which is set by hand. Real players differ much more there.
- The network brings it closer to players on average, but its waits vary slightly more than theirs, and than those of the habits alone. Around bombs nothing changed.
- There were only 71 pairs of resets without bombs on the unseen maps.
- The network learnt from what these habits do. With other habits it has to be trained again.
- Trained on Standard maps without Noodle or Mapping Extensions and with one tempo, and on right-handed players.

## Licence

GPL 3.0 (`LICENSE`), like the viewer it is from.
