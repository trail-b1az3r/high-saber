# BSRP v1: Beat Saber Replay Plus

A replay file that also holds what is needed to show the map's lights, walls and colours. The recording inside is an ordinary BSOR file, so any BSOR player can use it once it is taken out.

Reference code: `server/HighSaber.Server/Bsrp/BsrpFile.cs` (C#) and `quest/src/core/bsrp.cpp` (C++).

## Layout

Little endian, no padding.

| Header | Type | |
|---|---|---|
| magic | 4 bytes | `BSRP` |
| version | u8 | 1. Refuse others. |
| flags | u8 | 0. The server sets 1 in its own storage when a file is as small as it gets |
| sections | u16 | at most 64 |

Then every section, one after the other:

| Section | Type | |
|---|---|---|
| id | 4 ASCII characters | appears once |
| compression | u8 | 0 none, 1 zlib, 2 Brotli, 3 split and Brotli (see below) |
| raw length | u32 | after unpacking, at most 128 MiB (192 MiB for all sections) |
| stored length | u32 | |
| checksum | u32 | CRC-32 (as in zlib) of the raw bytes |
| data | stored length bytes | |

Keep sections you don't know, and skip them when reading. Never trust the lengths: stop unpacking once the raw length is reached.

### Smaller storage

The server stores files with methods 2 and 3, about a quarter smaller than zlib. Files it gives away only use 0 and 1, so a reader outside of HighSaber needs no more than that.

Method 3 is for `BSOR`. Take the recording as little endian u32 numbers and leave up to 3 bytes at the end as they are. Replace each number by its difference to the one 23 places earlier, which is one frame, and let it wrap around. Then write the highest byte of the numbers 0, 23, 46 and so on, their second byte, third and lowest, then the same from number 1, up to 22. Nothing gets lost, also in the parts of the file that aren't frames. `Split` and `Join` in `BsrpFile.cs` do this, and `replay.js` undoes it in the browser.

## Sections

| Id | Written by | Content |
|---|---|---|
| `BSOR` | mod, required | The complete recording in BeatLeader's [BSOR format](https://github.com/BeatLeader/BS-Open-Replay) |
| `INFO` | mod | JSON `{mod, game, score}`. `score` is what the game showed, without modifiers. |
| `ENVR` | mod | JSON `{environment, colors, mods}`: what the player saw |
| `LGHT` | server | JSON: the map's lights |
| `MAPO` | server | JSON: notes, bombs, walls, chains and arcs |

The server discards any `LGHT` and `MAPO` that a headset sends and makes its own from the published map.

Colours are `[r, g, b]` or `[r, g, b, a]` from 0 to 1; Chroma may go above 1. Times are seconds in the song. `t` is the start.

### ENVR

`colors` has any of `left`, `right` (sabers and notes), `envLeft`, `envRight`, `envLeftBoost`, `envRightBoost`, `wall`. They win over the map's own colours, as they do in the game. `mods` lists which of `Chroma`, `NoodleExtensions` and `Vivify` were installed.

### LGHT

One form for every map format, so a viewer needs only one reader. Default values are written too.

| Field | |
|---|---|
| `format` | `v2`, `v3` or `v4`: how the lights were written |
| `environment`, `chroma` | Environment name; whether Chroma data was found |
| `colors` | Set by the map. Names as in `ENVR`. |
| `basic` | Classic events: `t`, `type`, `value`, `f` (brightness). From Chroma: `color`, `ids`, `easing`, `lerp`, `gradient {duration, start, end, easing}`, and `speed`, `rotation`, `step`, `prop`, `direction` for lasers and rings. |
| `boost` | `t`, `on` |
| `groups` | v3 and v4 group lights: `t`, `group`, `kind` (`color`, `rotation`, `translation` or `fx`), `boxes` |

A box has a `filter` (`type` 1: section `p1` of `p0`; 2: from light `p0`, every `p1`; plus `reverse`, `chunks`, `limit`, `random`, `seed`), `delay` and `spread` with their `delayType` and `spreadType` (1: over all lights, 2: per light), `spreadFirst`, `axis`, `flip` and `events`.
An event has `t` (song time, like every other), `v` (brightness, degrees, distance or fx value), `color` (0 left, 1 right, 2 white), `extend` (keep the previous value), `ease` (-1: jump, otherwise move from the previous event), `strobe` (flashes a second), `strobeV` (brightness between them), `loops`, `direction`.

### MAPO

`njs`, `jumpOffset`, `bpm`, and lists in lanes and rows, with Noodle Extensions' positions as fractions:

- `notes`, `bombs`: `t, x, y, c` (0 left, 1 right), `d` (cut direction 0 to 8), `a` (angle), `color`
- `walls`: `t, dur, x, y, w, h, color`
- `chains`: `t, tt, x, y, tx, ty, c, d, n` (links), `s` (squish), `color`
- `arcs`: `t, tt, x, y, tx, ty, c, d, td, m, tm, color`

## What it doesn't hold

Vivify and Noodle animations. They are in the map itself: play the recording in the game with the Replay mod or Replay4Vivify to see them.
