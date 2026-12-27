# HighSaber for Beat Saber on PC (beta)

The HighSaber mod as a BSIPA plugin, for **Beat Saber 1.45.3 and 1.40.8 on PC**. It is a beta and hasn't been tried in the game yet.

## What it does

- **HighSaber** in the main menu's mods links the game to a server: press **Link this game** and type the code on the website, or use the secret from your page there. Without an address it links to highsaber.ing, then to HighSaber on the same PC.
- **Records every run** with the same events and data as BeatLeader's recorder, as a BSRP file (`docs/BSRP.md`) with `INFO`, `BSOR` and `ENVR`. Clears go to `/api/scores` once `/api/worth` says they beat your best; failed, quit and restarted runs go to `/api/attempts`. Runs wait in `UserData/HighSaber/pending` while the server is away. Practice runs and party mode aren't recorded, and nothing is sent when BS Utils says another mod turned posting off.
- **Leaderboard beside song select** through LeaderboardCore: everyone, friends or your clan, ten at a time, with the map's state and stars, your place, and a button that asks for the map to be ranked.
- **Send scores** and **Show the HighSaber leaderboard** can be turned off in its menu.

Not yet on PC: the news panel, Ayva, live pp, avatars, ReeSabers presets, saber tricks and updating by itself.

## Needs

BSIPA, BeatSaberMarkupLanguage, SiraUtil and LeaderboardCore, all on BeatMods for both versions.

## Build

```
REFS=<folder> ./build.sh
```

`REFS/<version>/Managed` is the game's `Beat Saber_Data/Managed` (or stripped copies of it), and `REFS/<version>/mods` holds BSIPA's `Libs` and `BSML.dll`, `SiraUtil.dll` and `LeaderboardCore.dll` of that version. The zips land in `dist/` and are copied into `server/HighSaber.Server/PCDownloads/` for the server's admin-only downloads page. Each ZIP contains `Plugins/HighSaber.dll` for the game folder.

The 1.40.8 build is made against that version's own assemblies. No copy of 1.45.3's exists outside the game, so the 1.45.3 build uses 1.42.0's with 1.45.3's mods. The parts that changed by 1.45.3 (the scene setup without `SO`, `score.multiplied`, the characteristic of a `BeatmapKey`) are looked up by name, every patch is applied on its own, and the recorder stops quietly instead of breaking a run when something is missing. Building it against the real 1.45.3 files is the next step.

`test/FormatCheck` writes a run the way the mod does and reads it back with the server's own BSRP and BSOR readers.
