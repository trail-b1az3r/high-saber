# Third-party code

| Part | From | Licence |
|---|---|---|
| `server/third_party/*` | BeatLeader's rating, analyzer, parser and replay decoder ([commits](server/third_party/README.md)) | MIT, in each folder |
| `quest/src/recorder.cpp` | Ported from `src/Core/ReplayRecorder.cpp` and `src/Enhancers` of [beatleader-qmod](https://github.com/BeatLeader/beatleader-qmod) | MIT, below |
| `quest/src/ui/leaderboard.cpp` | Layout and table handling follow `src/UI/LeaderboardUI.cpp` of beatleader-qmod | MIT, below |
| `song-search/` | A fork of [BetterSongSearchQuest](https://github.com/bsq-ports/BetterSongSearchQuest) 2.2.13 for Beat Saber 1.40.8 | MIT, `song-search/LICENSE` |
| `server/HighSaber.Server/wwwroot/vendor/saira*.woff2` | [Saira](https://github.com/Omnibus-Type/Saira) | SIL OFL 1.1, `saira-LICENSE` |

[ArcViewer](https://github.com/AllPoland/ArcViewer) by AllPoland shows the replays on the website. It isn't in this repository: the server downloads version 0.8.1 as its author published it ([build](https://github.com/AllPoland/ArcViewer/tree/c776256497b66f7c91a74162cfcd943b0f45ee2e), [source](https://github.com/AllPoland/ArcViewer/tree/a7b2d984f91346ade9f25e523afb5ed67cb2cb84)) and serves it unchanged. Licence: [GPL 3](https://github.com/AllPoland/ArcViewer/blob/a7b2d984f91346ade9f25e523afb5ed67cb2cb84/LICENSE). The page around it, `wwwroot/viewer`, is HighSaber's.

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
