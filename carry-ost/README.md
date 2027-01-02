# Carrying OST 8 and OST 9 to Beat Saber 1.40.8

Beat Saber 1.40.8 ends at OST 7. This takes OST 8 and OST 9 from a newer version on the Quest (such as 1.47.0) and puts them back
on 1.40.8, where they show in OST and Extras right after OST 7, in the same order as in the newer game.

Each level keeps its beatmaps, light shows, audio data (BPM), song, cover, colors, note jump settings and info. Only its
environment changes: Cube and Prism, which 1.40.8 doesn't have, become 1.40.8's Collider. What changed is written in each
level's `Info.dat`, under `customData.highsaberCarried`.

The songs and maps belong to the game, so they stay on your PC and your Quest, and nothing here uploads them.

## How

1. With the Quest on the newer version, plugged in, USB debugging allowed and the Mods Before Sunday tab closed:

   ```fish
   python3 carry-ost/carry_ost.py save
   ```

   It copies the game's APK and OBB to `~/.cache/highsaber/carry-ost/<version>` (about 2 GB, once per version), reads the two
   packs, keeps the converted levels in `~/.local/share/highsaber/carry-ost/<version>`, and leaves them on the Quest in
   `ModsBeforeSunday/Carried/OST 8 and OST 9` with the Carried Packs mod. Then it stops adb, so the page can have the Quest.

2. Downgrade to 1.40.8 with Mods Before Sunday as usual. After it mods 1.40.8, it puts the levels into SongCore's
   `CustomLevels/Carried packs` and installs the Carried Packs mod, and the page says so. The copy in `ModsBeforeSunday/Carried`
   stays, so the next downgrade puts them on again. When MBS mods a version they aren't for, they leave `CustomLevels`, so that
   version doesn't show them twice.

If the Quest is on 1.40.8 already, and `save` ran before, `python3 carry-ost/carry_ost.py install` puts them on over adb.

If a pack isn't found, `python3 carry-ost/carry_ost.py inspect --dump` lists the packs and objects in the game's files.

Other packs work too: `save --packs "OST 8"`, or any pack's name or ID.

## The parts

| | |
|---|---|
| `carry_ost.py` | reads the game's Unity files with UnityPy, writes SongCore levels (`Info.dat` 4.0.1), stages them on the Quest |
| `mod/` | Carried Packs, a Scotland2 mod for 1.40.8 with SongCore: takes the levels in `CustomLevels/Carried packs` out of Custom Levels and shows each pack in OST and Extras after the pack `packs.json` says it follows. `mod/build.sh` builds `CarriedPacks.qmod` |
| `mbs/mbf-agent/src/carried.rs` | the part of Mods Before Sunday that puts them on after a downgrade |

Needs adb, ffmpeg, qpm, the Android NDK and Python with UnityPy (with its fmod_toolkit, Pillow and texture2ddecoder). If the
game's own files have no type trees for its scripts, reading them also needs `TypeTreeGeneratorAPI`, and `inspect` says so.

Tests: `python3 -m pytest carry-ost -q` and `cargo test --manifest-path mbs/mbf-agent/Cargo.toml carried`.
