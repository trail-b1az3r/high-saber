# Third-party code

| Part | From | Licence |
|---|---|---|
| `server/third_party`: `rating`, `analyzer`, `parser`, `replay-decoder` | BeatLeader's rating, analyzer, parser and replay decoder ([commits](server/third_party/README.md)) | MIT, in each folder |
| `server/third_party/bcdec`, built into `wwwroot/hyperviewer/bcdec/unpack.wasm` | [bcdec](https://github.com/iOrange/bcdec) by Sergii Kudlai | MIT or Unlicense, at the end of `bcdec.h` |
| [StbImageSharp](https://github.com/StbSharp/StbImageSharp), a NuGet package that reads covers for event pictures | Roman Shapiro, after stb_image by Sean Barrett | MIT or Unlicense |
| [BouncyCastle.Cryptography](https://github.com/bcgit/bc-csharp), a NuGet package that checks what Discord signed | The Legion of the Bouncy Castle | MIT |
| `quest/src/recorder.cpp` | Ported from `src/Core/ReplayRecorder.cpp` and `src/Enhancers` of [beatleader-qmod](https://github.com/BeatLeader/beatleader-qmod) | MIT, below |
| `pc/src/Recording/Recorder.cs`, `Replay.cs`, `SwingRatings.cs` | Ported from `Source/2_Core/Managers/ReplayRecorder.cs`, `Source/2_Core/Models/Replays/BeatLeaderReplay/Replay.cs`, `Source/2_Core/Managers/NoteEnhancer` and `Source/0_Harmony/InstallersPatches` of [beatleader-mod](https://github.com/BeatLeader/beatleader-mod) | MIT, Copyright (c) 2023 BeatLeader |
| `quest/src/ui/leaderboard.cpp` | Layout and table handling follow `src/UI/LeaderboardUI.cpp` of beatleader-qmod | MIT, below |
| `quest/src/ui/details.cpp` | What the second page shows follows `src/UI/ScoreDetails` of beatleader-qmod | MIT, below |
| `quest/src/ui/news.cpp` | Layout and behaviour follow `src/UI/MainMenu` of beatleader-qmod | MIT, below |
| `type_*.png` in `quest/assets` and the same in `wwwroot/types`: seal, cobra, rabbit, cheetah, fitbeat, linear, bombs | BeatLeader's map type icons | © BeatLeader |
| The others there: rattlesnake, snail, turtle, penguin, camel | [game-icons.net](https://game-icons.net), white on transparent | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/) |
| `song-search/` | A fork of [BetterSongSearchQuest](https://github.com/bsq-ports/BetterSongSearchQuest) 2.2.13 for Beat Saber 1.40.8 | MIT, `song-search/LICENSE` |
| `Replay4Vivify` in `server/HighSaber.Server/Downloads`, offered on the site | A program of its own: [its source](https://github.com/trail-b1az3r/vivify-quest/tree/main/replay4vivify), after [Replay4Vivify](https://github.com/donoigabriel6-a11y/Replay4Vivify) by GRFN and [Replay](https://github.com/Metalit/Replay) by Metalit | Neither of those two states a licence. Those of the parts added since are in `THIRD-PARTY.md` in the file |
| `server/HighSaber.Server/wwwroot/hyperviewer/arcviewer` | [ArcViewer](https://github.com/AllPoland/ArcViewer): note, chain and bomb meshes, its note reflection picture and its environments, converted from its project (`server/arcviewer` turns the environments into JSON). HyperViewer shows them with shaders and rules after ArcViewer's, so HyperViewer is under GPL 3.0 too | GPL 3.0, `LICENSE` there. `SOURCE.txt` says what was changed |
| `server/HighSaber.Server/wwwroot/hyperviewer/arcs.js` | The shape of arcs and their shader, after [BeatLeader-Replayer](https://github.com/BeatLeader/BeatLeader-Replayer) at commit `9d387bd` (`bsr-game/src/objects/arcs`, `bsr-engine/src/shaders/objects/arc.wgsl`), written again in JavaScript and GLSL. The picture of the streaks is HyperViewer's own | GPL 3.0 or later |
| `mbs`, built into `server/HighSaber.Server/wwwroot/mbs` | [ModsBeforeFriday](https://github.com/Lauriethefish/ModsBeforeFriday) by Lauriethefish and its contributors, at commit `b930612`. [mbs/README.md](mbs/README.md) says what was changed. The built page also contains [ya-webadb](https://github.com/FrozenAlex/ya-webadb) (MIT), React (MIT) and the font Roboto (OFL 1.1) | AGPL 3.0, `mbs/LICENSE` |
| `server/HighSaber.Server/wwwroot/hyperviewer/stages.js` | Colours and light groups of every environment, from [BeatSaber-Deno](https://github.com/KivalEvan/BeatSaber-Deno) (`server/arcviewer/stages.mjs` turns them into the file) | MIT, below |
| `server/HighSaber.Server/wwwroot/replayer` | [BeatLeader-Replayer](https://github.com/BeatLeader/BeatLeader-Replayer), built by `server/replayer/build.sh` with `highsaber.patch`. A program of its own, shown in a frame | GPL 3.0 or later, `LICENSE.txt` there. `SOURCE.txt` next to it tells visitors where the source is |
| `server/HighSaber.Server/wwwroot/icons/beatleader-replay.svg` | The replay icon of [beatleader-website](https://github.com/BeatLeader/beatleader-website) | GPL 3.0 |
| `server/HighSaber.Server/wwwroot/vendor/gifenc.js` | [gifenc](https://github.com/mattdesl/gifenc) | MIT, in the file |
| `server/HighSaber.Server/wwwroot/vendor/saira*.woff2` | [Saira](https://github.com/Omnibus-Type/Saira) | SIL OFL 1.1, `saira-LICENSE` |

HighSaber isn't affiliated with BeatLeader, ScoreSaber or Beat Games.

## beatleader-qmod

```
MIT License

Copyright (c) 2022 BeatLeader

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## BeatSaber-Deno

```
MIT License

Copyright (c) 2021 Kival Evan

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
