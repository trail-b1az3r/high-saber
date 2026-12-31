# HighSaber for Beat Saber on PC (alpha)

The HighSaber mod as a BSIPA plugin, for **Beat Saber 1.45.3 and 1.40.8 on PC**. It is a public alpha (see *Not checked in the game*).

## What it does

- **HighSaber** in the main menu's mods links the game to a server: press **Link this game** and type the code on the website, or use the secret from your page there. Without an address it links to highsaber.ing, then to HighSaber on the same PC.
- **Records every run** as a BSRP file (`docs/BSRP.md`) with `INFO`, `BSOR`, `ENVR`, and, when there is something to say, `REES` (ReeSabers presets, with their models and trail pictures within the limits of the format), `TRIK` (where a saber was while a trick mod had thrown or spun it) and the custom avatar in `INFO` (CustomAvatars). Clears go to `/api/scores` once `/api/worth` says they beat your best; failed, quit and restarted runs go to `/api/attempts`. Runs wait in `UserData/HighSaber/pending` while the server is away. Practice runs and party mode aren't recorded, and nothing is sent when BS Utils says another mod turned posting off.
- **Leaderboard beside song select** through LeaderboardCore: everyone, friends or your clans; all runs, no modifiers, no pauses or small notes with pro mode; your own attempts. The header shows the map's stars with the modifiers you chose, its signs, your place, your name, rank and pp, and a button that turns sending scores on and off. The board pins your own score, names the clan that captures the map, and shows the request button.
- **Score window**: click a row. It shows the player's rank, level and pentagram, this run's pp, mistakes, the accuracy over the song (point at it to see the time, the accuracy and the mistakes there), both hands, and a stats table. **Watch replay** opens the run in the Replay mod, **Ask Ayva** gives the coach's pages for your own runs (Camera Utils needed), and **Add friend** follows the player.
- **News**: the **HighSaber news** button in the main menu lists events and posts, and each event has a button, **Download and install**: it puts the event's playlist into the game's `Playlists` folder, downloads the maps in it that you don't have from BeatSaver, and loads both without a restart. That needs SongCore, and a mod like PlaylistManager to see the playlist.
- **Live pp** for counter mods: `HighSaber.PC.Live.LivePp` offers the same three calls as the Quest mod (`HighSaberMapState`, `HighSaberPp`, `HighSaberOnPpChange`).
- Leaderboards, other players' plays and their replays are there without linking. Attempts, friends, clans and posting scores need it.
- **Send scores** and **Show the HighSaber leaderboard** can be turned off in the link menu.

## Not on PC

- **Updating by itself.** The server has update files for the headset only (`/api/mod`); PC zips are only downloads on the website. A PC update needs an endpoint on the server first.
- **Pointer reach over the bent screens.** The Quest mod adds a pointer search for its own panels. Whether PC needs the same is a question for a game test; `pc/src/Core/BentCurve.cs` has the maths ready.
- **Restart.** The PC game doesn't rebuild its menus the way the headset does.
- **Finding a PC on the Wi-Fi.** The PC is the server, or links to highsaber.ing.

## Checks that run without the game

- `dotnet test test/CoreTests`: the protocol readers, URLs, formatting, news rules, event playlists, bent-screen maths, version rules, the drawing and GIF decoder, ReeSabers, avatars, trick sections and the modifier filter.
- `dotnet build test/StubCompile -c Release`: compiles the whole mod for net48 against stand-ins for the game, BSIPA, BSML, HMUI, Zenject, Harmony, LeaderboardCore and SiraUtil. It catches errors in our code. It does **not** check the real game APIs.
- `dotnet run` in `test/FormatCheck` writes runs and reads them back with the server's readers.

## Layouts

The layouts are in `src/Views`. What BSML does with them, and doesn't say:

- Don't use `child-control-height='false'`: a text then keeps Unity's 100 by 100, and a group is 0 high.
- A group that stretches its children asks for all the height that is left. Give one with a `preferred-height` a `flexible-height='0'` too.
- A text has no size of its own. Its `preferred-width` is ignored: put it in a group that has one.
- `source` is the name of a file. A `Sprite` is put in by the code, with `Textures.Put`.
- `NotifyPropertyChanged` takes the property's name (`Row0`), not the layout's (`row-0`).
- There is room for a height of 25 in the panel, of which the header covers the lowest 6, and of 60 in the leaderboard.

`ViewTests` checks what can be checked without the game.

## Not checked in the game

- The windows of a score and of the news, and the pictures, since their layouts were rewritten for 0.1.41. The link page and the leaderboard were seen in the game with 0.1.40, with broken layouts.
- The Harmony patches.
- Where ReeSabers keeps its presets and settings (`UserData/ReeSabers`, `UserData/FreeSabers`), where CustomAvatars keeps its settings and avatars (`UserData/CustomAvatars`, then the game folder), and the Replay mod's `PlayBSORFromFile` entry point, which is found by name.
- The Playlists folder (`<game>/Playlists`), loading an event's maps and playlist into the running game (SongCore's and BeatSaberPlaylistsLib's functions are found by name), and whether a counter mod reads the live pp API.

## Needs

BSIPA, BeatSaberMarkupLanguage, SiraUtil and LeaderboardCore, all on BeatMods for both versions. The Replay mod and Camera Utils for watching replays and Ayva; ReeSabers and CustomAvatars for their parts of a recording.

## Build

```
test/CoreTests and test/StubCompile run first, without the game.
REFS=<folder> ./build.sh
```

`REFS/<version>/Managed` is the game's `Beat Saber_Data/Managed` (or stripped copies of it), and `REFS/<version>/mods` holds BSIPA's `Libs` and `BSML.dll`, `SiraUtil.dll` and `LeaderboardCore.dll` of that version. The zips land in `dist/` and are copied into `server/HighSaber.Server/PCDownloads/` for the server's public downloads page. Each ZIP contains `Plugins/HighSaber.dll` for the game folder.

The 1.40.8 build is made against that version's own assemblies. No copy of 1.45.3's exists outside the game, so the 1.45.3 build uses 1.42.0's with 1.45.3's mods. The parts that changed by 1.45.3 (the scene setup without `SO`, `score.multiplied`, the characteristic of a `BeatmapKey`) are looked up by name, every patch is applied on its own, and the recorder stops quietly instead of breaking a run when something is missing.

`src/Core` is plain C# with no game types, shared by the tests and the plugin.
