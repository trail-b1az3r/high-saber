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

It isn't a neural network. The movement is worked out by code (`src/human.js`), and 68 numbers in it, its habits, decide how fast it swings, how far it winds up, where it waits and how much that differs. 52 of them can be trained on replays; the other 16, leans and rolls for each way to cut, stay as they are.

## Files

| File | |
|---|---|
| `model.safetensors` | The habits, by name, in doubles |
| `config.json` | Space, units and what it was trained on |
| `model.mjs`, `src/` | The player in JavaScript. No packages needed |

There is no Python version. The habits can be read with `safetensors` in Python, but the movement is only in the JavaScript.

## Use

Places are in metres with x right, y up and z forward (Unity's), for a player whose eyes are at 1.7 m. Rotations are quaternions x, y, z, w.

```js
import { load } from './model.mjs';
const Autoplay = await load();
const player = new Autoplay(notes, walls, bombs);
player.at(12.5);   // { head, left, right }, each { position, rotation }
```

- `notes`: `{ time, side, spot: [x, y, z], way: [x, y] }`, in order of time. `side` is 0 for left and 1 for right, `way` is where the arrow points, or `null` for a dot
- `bombs`: `{ time, spot, speed }`
- `walls`: `{ from, to, left, right, low, high }`

`node example.mjs` runs as it is. The same map is always played the same way.

## Training

One habit is changed at a time, and kept when the player comes closer to real ones. Closer means two things: how far blade and hand are from the player's from the first note on, and whether waits differ from each other, and move, as much as players' do. Without the second, it waits in one spot, the middle of where everybody waits.

- 187 plays on 70 ranked maps, from public BeatLeader replays above 76.4% accuracy, without modifiers. 64 of the plays were added for this version
- Checked on 67 plays on 24 other maps. Another difficulty of the same song can be among the training maps
- The first 70 seconds from the first note
- `againTurn` and `againAt`, how much the way back to a repeated cut differs, were set by hand to fit 629 pairs of such cuts on the training maps

No replays or players' names are in these files.

## Results on maps it wasn't trained on

| | Players | Before | This version |
|---|---|---|---|
| Blade while resting, rad/s | 0.536 | 0.394 | 0.538 |
| Blade while resting, slowest quarter, rad/s | 0.283 | 0.037 | 0.284 |
| Hand while resting, m/s | 0.177 | 0.225 | 0.237 |
| Hand while resting, slowest quarter, m/s | 0.102 | 0.022 | 0.105 |
| Blade between two rests for the same cut, rad | 0.368 | 0.534 | 0.456 |
| Hand between two rests for the same cut, m | 0.116 | 0.115 | 0.134 |
| Blade between two resets around bombs, rad | 0.386 | 0.335 | 0.321 |
| Hand between two resets around bombs, m | 0.127 | 0.163 | 0.200 |
| Blade between two resets without bombs, rad | 0.513 | 0.286 | 0.328 |
| Hand between two resets without bombs, m | 0.078 | 0.066 | 0.137 |
| Blade away from the player's, rad | | 0.626 | 0.606 |
| Hand away from the player's, m | | 0.250 | 0.251 |

Medians, apart from the slowest quarters and the last two rows, which are averages. Rests and distances are from the first 70 seconds of a map, resets from whole maps.

## Limits

- It is one made-up player, not a copy of anybody, and it cuts every note it can. Its score says little about how hard a map is.
- Before the first note it holds the sabers up, which is set by hand. Real players differ much more there.
- Resets are the least certain: the unseen maps had 200 pairs around bombs and only 36 without. There the hand varies more than players' do, and the blade less.
- Trained on Standard maps without Noodle or Mapping Extensions and with one tempo, and on right-handed players.

## Licence

GPL 3.0 (`LICENSE`), like the viewer it is from.
