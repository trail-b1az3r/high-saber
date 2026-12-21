# HighSaber v1 (local, Quest 1.40.8) implementation plan

**Goal:** Play a map on Quest, see it ranked on a local site, replay it with lights, and get coaching.
**Architecture:** One ASP.NET program (`server/HighSaber.Server`) with vendored BeatLeader libraries, SQLite and a static site. One Quest mod (`quest/`) that records BSOR, wraps it in BSRP and uploads it.
**Tech stack:** .NET 10, SQLite, ArcViewer, C++20 with bs-cordl 4008.
**Spec:** `docs/superpowers/specs/2026-12-21-highsaber-local-design.md`

## Global constraints
- Game 1.40.8_7379, Scotland2. PP limits: pass/tech 8%, acc 5%. Coach window rule: strictly under 29%.
- No code copied from vivify-quest. Vendored code keeps its licence and records its commit.

## Review focus
1. A replay cut short or edited is refused, not ranked.
2. A map not on BeatSaver (or no internet) still saves the score, unranked, and is retried.
3. A malformed or huge upload returns 4xx and never crashes the server.
4. Player names and song names containing HTML are shown as text.
5. The coach still answers when Ollama is off.

## Tasks
- [x] 1. BSRP reader/writer: `BsrpFile.Read(byte[])`, `.Write()`, `Sections`. Tests: round trip, unknown section kept, bad CRC, size bomb, truncation.
- [x] 2. Lighting: `LightshowReader.Read(mapDir, mode, difficulty) -> Lightshow` for v2, v3, v4 and Chroma. Test one fixture per format.
- [x] 3. PPv1: `PatternAnalyzer.Measure(swings, timescale)`, `PpV1.Adjust(...)`. Tests: typical map unchanged, limits hold, each pattern moves the right rating.
- [x] 4. Maps: `MapService.GetAsync(hash)` downloads and rates. Check against live BeatLeader stars.
- [x] 5. Store and API: link, upload, leaderboard, player, score, scene, coach. End-to-end tests over HTTP.
- [x] 6. Coach: `CoachReport.Build(...)`, `CoachService`. Tests: 29% edge, window sizes, 15 best and up to 25 worst, Ollama off.
- [x] 7. Website: rankings, maps, leaderboard, player, score with accuracy graph, viewer, coach, link page. Check in a browser.
- [x] 8. Quest mod: recorder, BSRP writer, server discovery, upload, panel. Compile a `.qmod`; decode a file made by the C++ writer with the server.
- [x] 9. README, CI, pull request.
- [x] 10. In-game UI after BeatLeader's: leaderboard panel, score window, coach, level line, link menu.
- [x] 11. Hosting: Dockerfile, `docs/HOSTING.md`, the coach's model on another PC over Tailscale.
- [x] 12. Accounts: Steam and BeatLeader sign-in, BeatLeader plays with HighSaber's stars and pp, daily log files.

## Next update (waiting for the user)
- [ ] New logo and colours, which the user will send.
- [ ] Website laid out like ScoreSaber and BeatLeader, in those colours.
