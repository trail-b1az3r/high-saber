# HighSaber

A Beat Saber leaderboard where players choose what gets ranked, with replays that show the lights and a coach that tells you why you missed.

For now: **Quest, Beat Saber 1.40.8**, with a server on your own PC.

- **Any map can be ranked**: players request it on the headset or the website, a rank admin approves it, and the approved maps are ranked together once a month. A map the owner or a rank admin opens is ranked right away. Stars come from BeatLeader's own rating code.
- **PPv0.1**: BeatLeader's v4.1 pp, with more attention to patterns, plus pp for stamina and song length. The same map always gets the same stars, and notes that are only decoration in Noodle Extensions maps don't count. Bombs in the way, jump walls and arcs count too (a note on an arc is worth about 0.875 of a normal one).
- **Re-ranking**: when the pp formula changes, all maps and scores are worked out again by themselves. The owner and rank admins can also start it on the account page.
- **Progress**: each player's page has a skill star with their level and prestige, and a graph of pp and new scores.
- **BSRP replays**: BeatLeader's recording plus Chroma, v2, v3 and v4 lights, walls and your colours. Watch them on the website in [ArcViewer](https://github.com/AllPoland/ArcViewer) or, with the Replay mod or Replay4Vivify, in the game.
- **Coach**: one press after a run. It reads the replay, your best and worst plays and your settings, and a small local model puts it into words.
- **Sign in with Steam or BeatLeader** and your BeatLeader plays get HighSaber's pp and ranks ([setup](docs/HOSTING.md#steam-and-beatleader-sign-in)).
- **Your own profile**: name, picture, banner, colour, frame and a few words about you, on your account page.
- **Live pp during a run** with [Qounters Qounts](https://github.com/trail-b1az3r/qounters-qounts), beside BeatLeader's and ScoreSaber's.
- **Leaderboard beside song select**, stars and your best under the play button.

## Start

1. On the PC, with the [.NET 10 SDK](https://dotnet.microsoft.com/download): `dotnet run -c Release --project server/HighSaber.Server`
2. For the coach's words, install [Ollama](https://ollama.com/download) and run `ollama pull qwen3:4b`. Optional.
3. Install `HighSaber.qmod` with your mod manager. Each push builds it: open the newest **Build qmod** run under Actions and download it there.
4. In the game, press **HighSaber** in the left menu, then **Link headset**. Type the code at http://localhost:7490. Or sign in on the website, show your secret on your account page, and type it with **Use my secret**. The mod tries the address in `quest/include/config.hpp` first, then looks for a PC on the Wi-Fi. **Address** in the same menu changes it.

The first start downloads ArcViewer (80 MB). Scores wait on the headset while the PC is off. The coach button needs a replay mod and Camera Utils.

To play away from home, host it for others, or run the coach's model on another PC, see [Hosting](docs/HOSTING.md).

## Replays on the website

ArcViewer runs unchanged; HighSaber adapts what it's given:

- your name, your links and the colours you played with
- light groups of v3 and v4 maps, which ArcViewer doesn't know, played on the lights of a classic stage with their timing, colours and brightness. How single lights turn and move isn't shown.

Maps that aren't on BeatSaver and Vivify scenes can't be shown there.

## Stars and pp

| | |
|---|---|
| Stars against BeatLeader's | half of the maps checked are within 0.09, the furthest is 0.50 |
| Score, accuracy and misses against BeatLeader's | equal for all 6 real replays checked |
| pp against BeatLeader's | 1.5% to 8% higher on those replays |

The pattern weights are set by hand, not learned from scores ([how it works](docs/superpowers/specs/2026-12-21-highsaber-local-design.md#ppv01)).

## Build and test

```
dotnet test server/HighSaber.slnx     # server
bash quest/test/run.sh                # the mod's network and file code, against a real server
bash quest/build.sh                   # HighSaber.qmod
bash song-search/build.sh             # BetterSongSearch.qmod
```

The mod needs [qpm](https://github.com/QuestPackageManager/QPM.CLI), CMake, Ninja and the Android NDK 27 (`qpm ndk resolve -d`).

| Folder | |
|---|---|
| `song-search` | [Better Song Search](song-search/README.md) with filters for HighSaber ranked maps and song artists |
| `server/HighSaber.Server` | API, website, rating, coach |
| `server/Calibrate` | Compares stars with BeatLeader's |
| `quest` | The mod |
| [`docs/BSRP.md`](docs/BSRP.md) | The replay format |

Code from others: [THIRD_PARTY.md](THIRD_PARTY.md).
