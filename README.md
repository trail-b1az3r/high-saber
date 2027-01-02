# HighSaber

A Beat Saber leaderboard where players choose what gets ranked, with replays that show the lights and a coach that tells you why you missed.

For now: **Quest, Beat Saber 1.47.0, 1.45.3, 1.40.8 and 1.40.6**, with a server on your own PC.

- **Any map can be ranked**: players request it on the headset or the website, a rank admin approves it, and the approved maps are ranked together once a month. Until the day set as `Launched`, a map the owner or a rank admin opens is ranked right away. Stars come from BeatLeader's own rating code.
- **PPv1.2**: BeatLeader's v4.1 pp, with more attention to patterns, plus pp for stamina and reading. Every map also gets a type (Tech, Speed, Acc or Stamina) with an icon for how hard it is. The same map always gets the same stars, and notes that are only decoration in Noodle Extensions maps don't count. Bombs in the way, jump walls and arcs count too (a note on an arc is worth about 0.875 of a normal one).
- **Re-ranking**: when the pp formula changes, all maps and scores are worked out again by themselves. The owner and rank admins can also start it with **Edit profile** at the bottom of their own page.
- **Progress**: each player's page has a skill star with their level and prestige, and a graph of pp and new scores.
- **BSRP replays**: BeatLeader's recording plus Chroma, v2, v3 and v4 lights, walls and your colours. Watch them on the website in HyperViewer or, with the Replay mod or Replay4Vivify, in the game. They also keep your ReeSabers preset, and HyperViewer and BeatLeader's WebGPU viewer show it. For replays recorded without one, add your `.reesaber` file under Edit profile.
- **Attempts**: every run you fail, quit or restart is kept with its replay, as an ordinary BSOR. From 6,500 PP, runs that didn't beat your best are kept too, and all of them with the full BSRP replay. Only you can see them: on your page, on the map's page, and in the game behind the clock beside the leaderboard. Each one can be made public on its own page. They never count for PP.
- **Only better plays are sent**: the mod asks the server first, and a finished play that gives no more PP than your best on that map is neither sent nor kept. On maps without PP the higher score with the same modifiers decides. While an event is on, a play that is better than your others in the event is sent too.
- **After a ranked map**, both mods show your PP, global rank and country rank, each with a green arrow up or a red one down and by how much it moved, until you pick another map.
- **Pauses**: five long ones (20 seconds or more) are free. Each one after that costs 1% of the score.
- **Tech, speed or acc**: every ranked map says which of them it is, worked out from its ratings.
- **Modifiers**: Ghost Notes, Pro Mode, Disappearing Arrows, Small Notes and Strict Angles give more pp: Pro Mode and Strict Angles in acc pp, Disappearing Arrows in reading pp, the others on the whole score. How much is worked out for each map from its patterns, and shown on its page and beside the leaderboard in the game.
- **Clans** of any size, up to three per player, and a clan map that shows who holds each ranked map.
- **No Fail**: when it saves your run, the run is worth 10% of the PP it would have had. It costs nothing when you don't fail.
- **Ayva**, the Assistant for Your VR Accuracy: one press after a run. Ayva looks at the replay, listens to the song, reads your best and worst plays and your settings, and tells you what to work on. The model runs on your own PC.
- **Sign in with Steam or BeatLeader** and your BeatLeader plays get HighSaber's pp and ranks ([setup](docs/HOSTING.md#steam-and-beatleader-sign-in)).
- **Or an account with a name and a password**, without either. Until it passes 1700pp, it can send fewer scores per hour and its replays aren't kept, only the scores.
- **Events**: contests over a few maps, with their own ranking and playlist. A play on one of its maps is only on the event's leaderboard until the event ends. One that beats your best then takes its place and counts for PP. The first, *better tech*, runs from 29 December 2026 to 31 January 2027 ([how to plan one](docs/HOSTING.md#events)).
- **Playlists**: players with 2635pp or more make their own on the website. Everyone can download them for the game.
- **HighSaber Rewind**: when a month is over, your month as a story: minutes in songs, days, top songs, genres, mappers and artists, PP gained, ranks, best plays, notes cut, replays watched and your play style. It is on the home page in the first two weeks, and under **Rewind** on every profile. Save it as a picture or share its link. Private attempts and the hours you play are only counted for yourself. Months are in UTC.
- **Your own profile**: name, picture, banner, colour, frame and a few words about you. Click your name, then **Edit profile** at the bottom.
- **Live pp during a run** with [Qounters Qounts](https://github.com/trail-b1az3r/qounters-qounts), beside BeatLeader's and ScoreSaber's.
- **Leaderboard beside song select**: everyone, friends or clans; all runs, or only those without modifiers or pauses. A click on a score shows its replay, both hands, timing, the average cut for each place and more. The logo turns into a loading circle while a score is sent.
- **Stars, what the map asks for and your best under the play button**. The stars follow the modifiers you switch on. A button there turns sending scores off. Point at the first icon to see what it means and the map's skill triangle: Tech, Acc and Pass.
- **News in the main menu**, right of BeatLeader's and in its style: events with the covers of their hardest maps, their deadline and a button that downloads their playlist and the maps in it that you don't have, and below them posts, each with a shape that has one side more than the last.

## Start

1. On the PC, with the [.NET 10 SDK](https://dotnet.microsoft.com/download): `dotnet run -c Release --project server/HighSaber.Server`
2. For Ayva's words, point the server at a model ([how](docs/HOSTING.md#ayva)). Optional.
3. Install `HighSaber.qmod` with your mod manager. **Get the mod** on the website has it for both game versions, together with the changed Better Song Search. Each push also builds it: open the newest **Build qmod** run under Actions.
4. In the game, press **HighSaber** in the left menu, then **Link headset**. Type the code at http://localhost:7490. Or sign in on the website, click your name and then **Edit profile**, show your secret there, and type it with **Use my secret**. The mod tries the address in `quest/include/config.hpp` first, then looks for a PC on the Wi-Fi. **Address** in the same menu changes it.

Scores wait on the headset while the PC is off. **Ask Ayva** needs a replay mod and Camera Utils.

To play away from home, host it for others, or run Ayva on another PC, see [Hosting](docs/HOSTING.md).

## Updates of the mod

Versions are `major.minor/patch.build`, such as 0.1/2.8. Files, tags and mod managers can't hold the slash, so there it is `0.1.28`. Versions before `0.1.27` were called r20 to r26.

The mod looks for a newer version when the game starts, at the address in `quest/include/config.hpp` and only over https. It puts the new library in place for the next start, and into the mod manager's own copy. If a new version doesn't reach the main menu twice, the one before it comes back. A version that needs newer other mods has to be installed by hand. Players can turn this off in the mod's page. The server offers what is in `server/HighSaber.Server/Downloads`.

## BeatLeader's viewer

Replays also open in BeatLeader's web viewer of December 2026, which this server hosts in `wwwroot/replayer`. It needs a browser with WebGPU, and loads the game's models and sounds from BeatLeader. `server/replayer/build.sh` builds it from the commit in `server/replayer/COMMIT`. HighSaber's changes to it add avatars: the player's own, or one loaded with the Avatar button beside Home (`.avatar`, `.qavatar` or `.vrm`), drawn by BeatLeader's renderer and moved with HyperViewer's body, hair and cloth.

Mods Before Sunday, at `mbs.` under the site's name (`/mbs/` without https), puts mods on a Quest from the browser. It is a changed version of [ModsBeforeFriday](https://github.com/Lauriethefish/ModsBeforeFriday): see [mbs/README.md](mbs/README.md). Its mods are listed at `mods.mbs.`, where makers can ask for theirs to be added ([how](docs/HOSTING.md#with-your-own-domain)).

Browsers without WebGPU, such as Firefox on Linux, get BeatLeader's older WebGL viewer instead. It is in `wwwroot/webreplays`, and `server/webreplays/build.sh` builds it.

## HyperViewer

Replays and map previews on the website, drawn with WebGPU, or WebGL 2 where a browser doesn't have it. Nothing to install, and it works in the headset's browser.

- The map is downloaded once and kept in the browser (the last 12 maps).
- **Vivify maps** show what they bring: HyperViewer reads their asset bundle and draws its prefabs, materials, animations, videos and effects with the map's own shaders. It takes the Quest bundle, or the Windows one with its DirectX shaders translated in the browser. Bundles that aren't in the map's download come from the [Vivify bundle repository](https://repo.totalbs.dev) through the server. Noodle Extensions movement is played too, also when a map moves the player.
- **Previews** are played by a made-up player who faces the notes, ducks and steps aside for walls, and keeps the sabers off bombs, resets included. While they wait, hands and sabers wander, and never wait in the same place twice. The score and pp shown there are that player's.
- Hit scores and counters (score, accuracy, pp, combo and more) can be turned on and off below the picture, and there is a button for full screen.
- **Arcs** are the game's two crossed strips with streaks running through them. They brighten towards their last note, follow the saber that cut the first one, and go out for a moment when it was missed.
- **ReeSabers**: a replay is shown with the sabers, notes and bombs its player used, models included. The mod records their presets (r17 and newer for notes and bombs). Trails look like in their preset, with their pictures. Ribbons, sparks and pictures on blades and models aren't drawn.
- **Avatars**: add up to two of your own under Edit profile, from PC (`.avatar`, Custom Avatars) or Quest (`.qavatar` or `.vrm`). Your replays show one of them when they are watched from outside. With "Avatar in first person" on in the replay's settings (Show), you also see its arms, hands, hips and legs when watching from the player's eyes; the head and chest are left out. Hands are measured, so that the saber runs through the fist. With the CustomAvatars mod on Quest, the HighSaber mod (0.1.36 and newer) notes which avatar you wear, and that replay shows this one when somebody has uploaded the same file, or you one of the same name. In others' replays you can choose between the player's and yours. Replays only hold the head and hands, so the rest of the body, the legs and the steps are an estimate. Colours and pictures are kept, but the avatar's own shaders aren't. Hair and clothes swing by themselves in realistic graphics. With graphics on Advanced+, their whole bodies have weight: they crouch, leave the floor and land when they jump, take a step for each step the player took, and roll over their toes.
- **Chroma**: light colours, gradients, lights by their number, ring and laser settings, and the scenery that maps build from plain shapes, with its materials, tracks and lights. What a map does with the game's own scenery (moving or copying it) isn't shown, as the game's models aren't here; a map that takes most of it away gets an empty stage.
- Other maps are shown in [ArcViewer](https://github.com/AllPoland/ArcViewer)'s copies of the game's environments (thirteen of them; the others get the first one), with its notes and walls. Light groups of v3 and v4 maps are played there with their timing, colours and brightness; how single lights turn and move isn't shown.
- Not shown: a map's own saber trails with special shapes, and extra cameras.
- **Calm lights** leaves out flashing lights and effects over the whole picture. The scenery of a Vivify map can still flash.

Shaders are translated for WebGPU by [naga](https://github.com/gfx-rs/wgpu/tree/trunk/naga) (MIT or Apache 2.0), included as a WebAssembly file. Windows textures are unpacked by [bcdec](https://github.com/iOrange/bcdec) (MIT or Unlicense) where the graphics card can't.

## Profiles

- **Summary and bio.** The summary is the short text below a name. The bio is a page in HTML, CSS and a little JavaScript, for the first players, admins and players above 9999pp (`Accounts/Bio.cs`). It is shown in a sandboxed frame without access to the site, other addresses, storage, forms or windows. Only the script part runs, and pictures come from a fixed list of hosts. Admins can remove a bio on the player's page.
- **Countries** come from BeatLeader until a player chooses one. `#/players?country=DE` is the ranking of a country. The flags are from [country-flag-icons](https://gitlab.com/catamphetamine/country-flag-icons) (MIT).
- **Movement** (`Scores/Movement.cs`) is the way both hands went in a replay. Plays without one, and maps, are estimated with 4 m a second and 0.46 m a note, fitted to 12 replays. Energy is for 70 kg: 2 kcal a minute and 0.85 kcal per 60 m, so about 6 kcal a minute on easy maps and 9 on hard ones.

## Events and news

The events and posts in `events.json` and `news.json` come with the server. Event managers make more of them on the website under Events: with a title, a description, a PNG or WebP picture (kept as a square PNG of 360 pixels, or 240 when a tenth or less of the room for replays is left) and up to 34 maps with any of their difficulties. An event is open for 31 days. Maps that aren't ranked are measured for the event only (`EventMaps` in `Community/Made.cs`), so they count there and stay unranked. The owner gives out the role on a player's page.

## The game's own songs

`gamesongs.json` lists the free songs of Beat Saber with their ratings, the address of their cover at BeatLeader, and of each map its BeatLeader leaderboard, bombs and walls. None of the game's files are used. Their previews and map details are made the first time somebody opens them (`Maps/GameCharts.cs`), from a whole run on this server or else a public replay from BeatLeader, and kept in `charts` in the data folder. A run has every note but only the walls and bombs that were hit, so previews show neither walls nor bombs.

## HyperViewer game-song audio

HyperViewer can play OST audio from `Ranking:GameSongsAudioPath` (default: `gamesongs-audio` beside the server executable). Audio files are named after the song, not its internal game ID: `Cathedral.ogg`, `Beat Saber.ogg`, and so on. Only entries whose `pack` in `gamesongs.json` is an OST volume or `Extras` (the free singles, such as `Danger.ogg`) are served; paid DLC, such as the Camellia pack, is excluded.

To populate the folder from BeatSaver playlists, run this from the repository root:

```sh
python3 server/HighSaber.Server/download-ost-audio.py 170642
```

Pass more playlist IDs as additional arguments, or `--map KEY` (repeatable) to read single BeatSaver maps, for example `--map a128` for Breezer. The script uses only Python's standard library, requires no Beat Saber account or player ID, downloads each playlist's map archives, reads each map's `Info.dat`, and saves audio only when its song name matches an OST or Extras entry in `gamesongs.json`. Unknown songs and paid packs are skipped. The default output is `gamesongs-audio` at the repository root; use `--output` to change it. Use `--force` to replace existing files.

Set `Ranking:GameSongsAudioPath` to that same directory if it is not beside the server executable. HighSaber serves the audio through `/api/maps/{song-id}/audio` while resolving the requested game song ID to its canonical song-name filename. The server does not fetch or redistribute the game's own audio.

## Stars and pp

| | |
|---|---|
| Stars against BeatLeader's | half of the maps checked are within 0.09, the furthest is 0.50 |
| Score, accuracy and misses against BeatLeader's | equal for all 6 real replays checked |
| pp against BeatLeader's | 1.5% to 8% higher on those replays |

The pattern weights are set by hand, not learned from scores ([how it works](docs/superpowers/specs/2026-12-21-highsaber-local-design.md#ppv1)).

## Build and test

```
dotnet test server/HighSaber.slnx     # server
node --test server/HighSaber.Tests/hyperviewer.test.mjs   # HyperViewer
bash quest/test/run.sh                # the mod's network and file code, against a real server
bash quest/build.sh                   # HighSaber.qmod
bash song-search/build.sh             # BetterSongSearch.qmod
```

The mod needs [qpm](https://github.com/QuestPackageManager/QPM.CLI), CMake, Ninja and the Android NDK 27 (`qpm ndk resolve -d`).

| Folder | |
|---|---|
| `song-search` | [Better Song Search](song-search/README.md) with filters for HighSaber ranked maps and song artists |
| `server/HighSaber.Server` | API, website, rating, Ayva |
| `server/Calibrate` | Compares stars with BeatLeader's |
| `quest` | The mod |
| [`docs/BSRP.md`](docs/BSRP.md) | The replay format |

[AvatarExtender](https://github.com/trail-b1az3r/AvatarExtender), once DynamicBones, the mod for CustomAvatars that puts avatars where the player was in replays and swings their hair and skirts, has a repository of its own now.

Code from others: [THIRD_PARTY.md](THIRD_PARTY.md).

## License

The website and the scoring algorithm are under MIT, HyperViewer and the BeatLeader replayer under GPL 3.0, and the rest of HighSaber under LGPL 3.0. [LICENSE.md](LICENSE.md) says which part is under what.
