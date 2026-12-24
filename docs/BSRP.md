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
| `INFO` | mod | JSON `{mod, game, score, hash, mode, difficulty, modifiers, pauses}`. `score` is what the game showed, without modifiers. The last five are there since mod 0.1.32, for asking the server whether the run is worth sending; `pauses` counts those of 20 seconds or more. Since 0.1.34 also `njs`, `bpm` and `duration` (seconds) of the map, which rate songs from the game whose files the server doesn't have. For those songs `hash` is the game's name of the song. Since 0.1.36 `avatar`, only there when the player wears one with the CustomAvatars mod: `{name, bytes, sha256}` of its file, so that the model can be known again. The model itself is never sent. `sabers` is only there when the player has ReeSabers presets and the mod couldn't tell which one is in use. |
| `ENVR` | mod | JSON `{environment, colors, mods}`: what the player saw |
| `REES` | mod | JSON `{left, right, notes, bombs}`: the player's ReeSabers presets. Only there when they use one. |
| `TRIK` | mod | JSON `{left, right}`: where a saber was while a trick mod had thrown or spun it. Only there when that happened. |
| `LGHT` | server | JSON: the map's lights |
| `MAPO` | server | JSON: notes, bombs, walls, chains and arcs |

The server discards any `LGHT` and `MAPO` that a headset sends and makes its own from the published map.

Colours are `[r, g, b]` or `[r, g, b, a]` from 0 to 1; Chroma may go above 1. Times are seconds in the song. `t` is the start.

### ENVR

`colors` has any of `left`, `right` (sabers and notes), `envLeft`, `envRight`, `envLeftBoost`, `envRightBoost`, `wall`. They win over the map's own colours, as they do in the game. `mods` lists which of `Chroma`, `NoodleExtensions` and `Vivify` were installed.

### REES

Each hand is `{name, preset}`, or `null` for the game's own saber. Without `right`, both hands have the left one. `preset` is the `preset.json` of ReeSabers as it is, from any version of it. At most 4 MiB for the whole section.

`notes` and `bombs` are the same for the presets that dress those, and only there when the player has one. A preset with both is in `notes` alone. Which kind of thing a part of a preset is for says its `Type`: 0 sabers, 7 notes, 8 arrows, 9 dots, 10 the first note of a chain, 11 and 13 its links, 12 bombs.

`models`, next to `preset`, has the models that the preset uses: `modelId` to the file in base64, `.obj` or `.glb`. Up to 1 MiB each and 2 MiB in a recording; the others are left out.

`pictures`, next to it, has the pictures of the preset's trails in the same way: `customTextureId` and `opacityTextureId` of a `ModuleId` that ends in `trail`, `.png` or `.jpg`, up to 1.25 MiB each. When the section gets too big, a recording goes without pictures first and then without models. Pictures of blades and models are never in it.

The preset comes from a player: treat it like any other upload. HighSaber's server reads the parts it can draw and only gives those to the viewer (`Scores/SaberLook.cs`): `reezonate.blur-saber`, `reezonate.simple-trail`, `reezonate.empty` with its turning, `reezonate.clone`, `reezonate.vanilla-saber` and `reezonate.custom-model`. It doesn't draw ribbons, sparks, pictures on blades and models, and what reacts to speed or cuts. Trails keep their shape, colours, blending, both pictures and how those move. Of models it reads corners and faces (`Scores/SaberModels.cs`), up to 30,000 corners in a recording. ReeSabers mirrors `.glb` files front to back and takes `.obj` files as they are, and so does the server.

BeatLeader's viewer draws presets itself, so it gets the files: `GET /api/scores/{id}/reesabers` lists them as `[{name, hands, file}]`, and `file` is a `.reesaber` packed from the recording (`Scores/SaberFiles.cs`). Its module reads them in WebAssembly. Players can also keep 4 presets for sabers, 4 for notes and 1 for bombs on their profile. Replays without `REES` show those, and one with the same name as the recorded preset lends it its pictures. A saber added there is tried on the first ten seconds of Introduction (Expert+) in the background. When it points the wrong way, a turn that makes it cut the notes is saved beside the file (`Scores/SaberCheck.cs`); the file stays as it is.

A part that forces colour mode 3, or is plain red, takes the colour of the player's saber. Notes take the colour of their hand unless a part forces another one.

### TRIK

BSOR keeps where the hands are. A mod such as TrickSaber can throw a saber or spin it in the hand, and then the saber the player saw is somewhere else. The mod watches what draws each saber: the player's ReeSabers saber, another saber mod's, or the game's own. It takes the part of the saber, or of the controller holding it, that draws the most, and where it sits in the hand once the run has started. When a trick mod hides it and throws a copy, the mod follows the copy by its name. When the saber is more than 1 cm or about 2 degrees from where it sits in the hand, the mod keeps where the hand would have to be for the saber to be there, so a viewer can draw its own saber in that place.

Each hand is a list of stretches `{t, p}`, in time order. `t` has the times, `p` seven numbers per time: position `x, y, z` and rotation `x, y, z, w`, in the same space as BSOR's frames. A stretch starts and ends where the hand was, so a viewer can draw the saber in between and in the hand otherwise. At most 4,000 stretches and 120,000 times per hand, 400,000 in all.

The server checks every number and gives a viewer nothing of a section that breaks these rules (`Bsrp/Tricks.cs`). HyperViewer draws the saber and its trail there (`trickAt` in `replay.js`). Scoring isn't touched: cuts are as BSOR says.

### LGHT

One form for every map format, so a viewer needs only one reader. Default values are written too.

| Field | |
|---|---|
| `format` | `v2`, `v3` or `v4`: how the lights were written |
| `environment`, `chroma` | Environment name; whether Chroma data was found |
| `colors` | Set by the map. Names as in `ENVR`. |
| `basic` | Classic events: `t`, `type`, `value`, `f` (brightness). From Chroma: `color`, `ids`, `easing`, `lerp`, `gradient {duration, start, end, easing}`, and `speed`, `rotation`, `step`, `prop`, `direction`, `lock` for lasers and rings. |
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

## Attempts

Only a player's best score on a map is a BSRP. Runs that were failed, quit or restarted, and clears that aren't the best (any more), are plain BSOR files. Players from 6,500 PP are the exception: all their runs stay BSRP. For runs that weren't finished, this needs mod 0.1.37.

## What it doesn't hold

Vivify and Noodle animations. They are in the map itself: play the recording in the game with the Replay mod or Replay4Vivify to see them.
