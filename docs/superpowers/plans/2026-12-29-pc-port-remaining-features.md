# PC port of the remaining Quest features Implementation Plan

> **For agentic workers:** Execution is inline in this session (native). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Bring every feature of the Quest mod (`quest/`) that the BSIPA PC plugin (`pc/`) does not have yet, for Beat Saber 1.40.8 and 1.45.3, so the compiled package is about 2.2 MB.

**Architecture:** Pure logic (protocol parsing, formatting, drawing into RGBA buffers, ReeSabers/avatar/BSRP section building, curve math, update version rules) goes into plain C# files under `pc/src/Core/` that do not reference game types, and is unit-tested by `pc/test/CoreTests` on net10. Game-facing code (BSML views, Harmony patches, Zenject installers) stays in `pc/src/UI`, `pc/src/Recording`, `pc/src/Server`, and is compiled against stub game types in `pc/test/StubCompile` to catch errors in our own code. Pixels produced by `Core` become `Texture2D`/`Sprite` on the game side.

**Tech Stack:** C# (LangVersion latest, net48 for the plugin, net10 for tests), BSIPA, BSML, SiraUtil, LeaderboardCore, Zenject, HarmonyLib, Newtonsoft.Json, Ionic.Zip (BSIPA ships it), Unity UI.

**Spec:** `docs/superpowers/specs/2026-12-21-highsaber-local-design.md` (PC section), `docs/BSRP.md` (format), `quest/src` and `quest/include` (behaviour to port).

## Global Constraints

- Plugin targets net48 and is built once per game version through `pc/build.sh`; `pc/src/Core/**` must compile under both net48 and net10.
- Server API calls and paths are exactly those of `quest/src/core/client.cpp`; no new server endpoints.
- BSRP section limits are those of `docs/BSRP.md`: REES at most 4 MiB total, models 1 MiB each and 2 MiB per recording, pictures 1.25 MiB each, TRIK at most 4,000 stretches and 120,000 times per hand, 400,000 in all.
- Names and text from others pass through `Plain()` (tags replaced by `‹ ›`) before reaching rich text.
- Async results apply only when the request counter they carry is still current.
- Compiled package size target: about 2.2 MB (`HighSaber-PC-<version>-<game>.zip`). Reported as measured; not padded.
- No model identifier in commits, PR text or code comments.

## Review Focus

1. Server answers with missing, null or wrong-typed fields → parsing yields defaults or an error message, never an exception on the game thread.
2. A recording over the BSRP limits → the section is trimmed (pictures first, then models) and the run is still written.
3. A leaderboard or details answer that arrives after the player moved on → dropped, not shown on the wrong map or score.
4. Update download cut short or size mismatch → nothing is installed; the running version stays.
5. A player name or clan tag containing `<`, `>` or `&` → shown literally, never breaks the rich text.

## Phases and tasks

### Task 1: Server client parity (Core/Protocol)

**Files:**
- Create: `pc/src/Core/Protocol.cs` (models and JSON readers moved out of `pc/src/Server/Client.cs`)
- Modify: `pc/src/Server/Client.cs` (thin wrappers over Core readers, plus HTTP calls)
- Modify: `pc/src/Server/Http.cs` (GET/POST/DELETE with bytes; no change in behaviour)
- Test: `pc/test/CoreTests/ProtocolTests.cs`

**Interfaces:**
- Produces: `Score` (adds `Accuracy`, `Ending`, `Reached`, `Picture`, `Walls`, `PausePenalty`, `MaxCombo`, `FcAccuracy` as in `quest/include/core/client.hpp`), `Stars` (`Value, Pass, Acc, Tech, Type, Signs`), `Sign { Icon, Kind, Name }`, `Board` (adds `Passed`, `RequestAgain`, `Modifiers`, `Captor`, `Event`, `PageSize`), `Profile`, `PlayedRun`, `Coaching`, `Finding`, `NewsItem`, `PpCurve { State, Pp[], Rating }` with `At(double)`, `ModUpdate`.
- Produces: `static class ProtocolReader` with `Board ReadBoard(JObject)`, `Score ReadScore(JToken)`, `PlayedRun ReadRun(JObject)`, `Profile ReadProfile(JObject)`, `List<NewsItem> ReadNews(JObject)`, `Coaching ReadCoaching(JObject)`, `PpCurve ReadPpCurve(JObject)`, `ModUpdate ReadModUpdate(JObject)`. Each returns defaults on missing fields.
- Consumes: nothing.

- [ ] **Step 1: Write failing tests** for `ReadScore` on a sample with `pauses`, `ending`, `reached`, a null `accuracy`, and a string `pp`; expect `Accuracy == 0`, `Pp == 0`, `Ending == "failed"`, `Reached == 1`.
- [ ] **Step 2: Run** `dotnet test pc/test/CoreTests` and expect compile failure (types missing).
- [ ] **Step 3: Implement** the models and readers in `Core/Protocol.cs`, mirroring `quest/src/core/client.cpp` `ReadScore`, `ReadBoard`, `GetRun`, `GetProfile`, `GetPpCurve`, `GetCoaching`, `GetNews`. Helper rules: missing or wrong type → 0, "" or null, as in the C++ `Text/Number/Int/Flag`.
- [ ] **Step 4: Run** the tests and expect PASS.
- [ ] **Step 5: Commit** `Port Quest client readers to PC core`.

### Task 2: Server calls beyond linking (Server/Client.cs)

**Files:**
- Modify: `pc/src/Server/Client.cs`
- Test: `pc/test/CoreTests/UrlTests.cs` (URL building only, via `Client.BoardPath(...)`, `Client.AttemptsPath(...)`, `Client.PpPath(...)`, `Client.WorthPath(...)`)

**Interfaces:**
- Produces (all `Task<Answer<T>>`, in `Client`): `GetBoard(ServerLink, hash, mode, difficulty, page, count, BoardView view, string modifiers)`, `GetAttempts(...)`, `GetPpCurve(...)`, `StarsWith(...)`, `SetFriend(ServerLink, long player, bool on)`, `GetRun(ServerLink, long score)`, `GetProfile(ServerLink, long player)`, `GetPicture(ServerLink, long player, long version)`, `GetReplay(ServerLink, long score)`, `GetCoaching(ServerLink, long score)`, `GetNews(ServerLink)`, `GetPostPicture(ServerLink, string picture)`, `GetEventPicture(ServerLink, string event)`, `GetEventPlaylist(ServerLink, string event)`, `GetModUpdate(ServerLink, string game)`, `GetModFile(ServerLink, ModUpdate)`.
- `BoardView { string Kind; string Scope; }` where Kind is `""`, `nomods`, `nopause` or `scpm`.
- Consumes: Task 1 readers.

- [ ] **Step 1: Write failing URL tests**, e.g. board URL contains `kind=nomods&scope=friends`, escaped hash, `modifiers=` is passed.
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement** the path builders and each call, same paths as `quest/src/core/client.cpp`; `GetModFile` fails (Status 0) when the byte count differs from `size`.
- [ ] **Step 4: Run** tests, expect PASS.
- [ ] **Step 5: Commit** `Port the remaining server calls`.

### Task 3: Formatting, news rules, curve, version rules (Core)

**Files:**
- Create: `pc/src/Core/Format.cs`, `pc/src/Core/News.cs`, `pc/src/Core/BentCurve.cs`, `pc/src/Core/Versions.cs`, `pc/src/Core/Address.cs`
- Test: `pc/test/CoreTests/FormatTests.cs`, `NewsTests.cs`, `CurveTests.cs`, `VersionTests.cs`, `AddressTests.cs`

**Interfaces:**
- `Format`: `Plain(string, int longest = 60)`, `Accuracy(double)`, `Pp(double)`, `StarRating(Stars)`, `Clans(IList<ClanTag>, int most = 3)`, `Modifiers(IList<KeyValuePair<string,double>>)`, `Number(int)`, `Ago(long unixSeconds, long now)`, `Date(long)`, `Clock(double)`, `Marks(Score)`, `Ending(Score)`. Same outputs as `quest/src/ui/format.cpp`.
- `News`: `State StateOf(NewsItem, long now)`, `string Span(long seconds)`, `string Deadline(NewsItem, long now)`, `string PlaylistFile(string event)`.
- `BentCurve`: `(float x, float y, float times)? Meet(float[3] from, float[3] along, float radius)`, `float[3] Bend(float x, float y, float radius)`; same maths as `quest/src/core/curve.cpp`.
- `Versions.IsNewer(string version, string than)`: `major.minor.build`, numeric compare, per `quest/src/core/update.cpp`.
- `Address.Normalize(string)` already exists in `ServerLink.NormalizeAddress`; move it here and add `Candidates(string)` (adds `:7490` variant for `*.ts.net`).

- [ ] **Step 1: Write failing tests** with the exact cases: `Span(3*86400)` → `"3 days"`; `Span(30)` → `"1 minute"`; `PlaylistFile("A/B")` has no `/`; `IsNewer("0.1.27","0.1.9") == true`; `IsNewer("0.0.1-dev.r26","0.1.1")` per the C++ rule; `Normalize("192.168.1.5")` → `http://192.168.1.5:7490`; `Plain("<b>x</b>")` → `‹b›x‹/b›`.
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement** each file, reading the matching `quest/src` file for exact wording and thresholds.
- [ ] **Step 4: Run** and expect PASS.
- [ ] **Step 5: Commit** `Port formatting, news rules and curve maths`.

### Task 4: Drawing into pixels, GIF first frame, embedded assets (Core/Draw)

**Files:**
- Create: `pc/src/Core/Canvas.cs` (RGBA raster: fill even-odd, stroke, disc, ring), `pc/src/Core/Pictures.cs` (SkillStar, MapTriangle, AccuracyChart, PostShape, Spinner, PrestigeShape, GifFirstFrame), `pc/src/Core/PngIn.cs` (PNG decode for embedded assets only; Unity decodes the rest)
- Create: `pc/src/Assets/*.png` copied from `quest/assets/` (type_*.png, attempts.png, logo.png, up.png, down.png)
- Test: `pc/test/CoreTests/CanvasTests.cs`, `GifTests.cs`, `PictureTests.cs`

**Interfaces:**
- `Canvas(int w, int h, double scale)`; `Fill(Point[], Color)`, `Line(Point[], double width, Color, bool closed)`, `Disc`, `Ring`; `byte[] Pixels` (RGBA, row major); `Texture2D` creation happens only in `pc/src/UI/Textures.cs`.
- `SkillStar(Profile) → Canvas`, `MapTriangle(Stars) → Canvas`, `AccuracyChart(PlayedRun) → (Canvas, double low, double end)?`, `PostShape(int number) → Canvas`, `Spinner() → Canvas`, `PrestigeShape(int) → Canvas`, `GifFirstFrame(byte[]) → byte[] png-or-null` (returns decoded RGBA + size instead of PNG; Unity side decodes nothing).
- `Glyph(string name)` returns the embedded resource bytes name `HighSaber.PC.Assets.<name>.png`.

- [ ] **Step 1: Write failing tests**: a 10×10 filled square has its centre pixel opaque and outside pixel transparent; `GifFirstFrame` on a 1×1 GIF returns 1×1 RGBA; `AccuracyChart` returns null for a run without graph; `MapTriangle` for zero stars produces a canvas with no opaque pixels.
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement** the rasteriser, then each picture function, following `quest/src/core/draw.cpp` coordinates (420×376 pentagram, 700×200 chart).
- [ ] **Step 4: Run** and expect PASS. Also check the `Assets` folder total (≈90 KB) is embedded in the csproj.
- [ ] **Step 5: Commit** `Port the pictures the mod draws`.

### Task 5: ReeSabers, avatar, BSRP section builders (Core/Replay)

**Files:**
- Create: `pc/src/Core/Sabers.cs`, `pc/src/Core/Avatar.cs`, `pc/src/Core/Tricks.cs`, `pc/src/Core/Sections.cs`
- Test: `pc/test/CoreTests/SabersTests.cs`, `AvatarTests.cs`, `TricksTests.cs`, `SectionsTests.cs`
- Modify: `pc/HighSaber.PC.csproj` (`<PackageReference Include="DotNetZip">` for tests only is not used; plugin uses `Ionic.Zip` from ModRefs, as it already does)

**Interfaces:**
- `Sabers.FindPresets(IEnumerable<string> folders) → List<SaberPreset{Name, Path}>`, `Sabers.ReadPreset(path) → string` (JSON, no spaces), `Sabers.Choice(IEnumerable<string> settings, List<SaberPreset>) → SaberChoice{Left, Right, Notes, Bombs}`, `Sabers.Section(SaberChoice, presets) → string` (REES JSON, limits applied).
- `Avatar.Find(string customAvatarsFolder) → WornAvatar?{Name, Bytes, Sha256}`; `Avatar.Sha256(path)`.
- `Tricks.Stretch` tracking: `TrickRecorder` with `Add(side, time, Pose)`, `string Section()` (TRIK JSON, limits applied).
- `Sections.Trim(sections)` applies the REES order: pictures first, then models.

- [ ] **Step 1: Write failing tests**: a `.reesaber` fixture zip with `preset.json` is read; `Choice` on settings naming `left` picks that name for the left hand; `Avatar.Find` on settings `avatar=Foo` with `Avatars/Foo.avatar` returns name `Foo`; `Avatar.Find` with empty `avatar=` returns null; `TricksRecorder` with 4,001 stretches drops the excess.
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement**, reading `quest/src/core/sabers.cpp` and `quest/src/core/avatar.cpp` for the rules.
- [ ] **Step 4: Run** and expect PASS.
- [ ] **Step 5: Commit** `Port ReeSabers, avatars and trick sections`.

### Task 6: Recorder parity (Recording)

**Files:**
- Modify: `pc/src/Recording/Recorder.cs` (write REES, TRIK, AVAT in INFO; the `sabers` reason; `trackingSytem` typo fixed to `trackingSystem` in `Headset.cs`)
- Create: `pc/src/Recording/Tricks.cs` (Harmony-free tracking of saber visuals: the transform of the drawing saber per hand, copies by name, `Pose` relative to hand)
- Modify: `pc/src/Recording/Bsrp.cs` (section list writer with trimming from `Sections`)

**Interfaces:**
- Consumes: Task 5 `Sabers`, `Avatar`, `TrickRecorder`, `Sections`.
- `Recorder.Finish` builds sections `INFO, BSOR, ENVR`, then `REES` when non-empty, `TRIK` when a trick happened, and posts through `App.Post(bytes, ending)` as today.

- [ ] **Step 1: Extend** `pc/test/FormatCheck` to write a run with REES, TRIK and AVAT and read it back with the server's readers (`dotnet run` there).
- [ ] **Step 2: Run** and expect FAIL until implemented.
- [ ] **Step 3: Implement** the tracking and section writes. Stub-compile check: `pc/test/StubCompile` (Task 12).
- [ ] **Step 4: Run** `FormatCheck` and expect PASS.
- [ ] **Step 5: Commit** `Record ReeSabers, tricks and avatars like the Quest mod`.

### Task 7: Leaderboard parity (UI/Leaderboard)

**Files:**
- Modify: `pc/src/UI/Leaderboard.cs` (scope and kind filters, attempts view, own score pinned, captor line, header with portrait, rank, pp, prestige and level bar, posting status line, score click → details)
- Modify: `pc/src/Views/Board.bsml`, `pc/src/Views/Panel.bsml`
- Create: `pc/src/UI/Modifiers.cs` (reads chosen modifiers from `PlayerDataModel.playerData.gameplayModifiers` through `GameApi`, fires on `GameplaySetupViewController.HandleGameplayModifiersPanelControllerDidChangeGameplayModifiers` with a 0.25 s debounce; `Without = IF, BE, CS, NF`)

**Interfaces:**
- Consumes: Tasks 1, 2, 4 (`Textures`), 3 (`Format`).
- Produces: `Modifiers.Chosen() → string`, `Modifiers.Changed` event.

- [ ] **Step 1: Write** the pure parts' test: `Modifiers.Filter("IF,DA,NF")` → `"DA"` (`pc/test/CoreTests/ModifiersTests.cs`, with the filter moved to `Core/Modifiers.cs`).
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement** the Core filter and the UI, following `quest/src/ui/leaderboard.cpp` `Fill`, `FillAttempts`, `ShowPlayer`, `ShowModified`.
- [ ] **Step 4: Run** tests (expect PASS) and stub compile (Task 12).
- [ ] **Step 5: Commit** `Port the leaderboard's filters, player header and modifiers`.

### Task 8: Score details and Ayva window (UI/Details)

**Files:**
- Create: `pc/src/UI/Details.cs` (BSML modal with the score, its pp breakdown, counts, accuracy chart, hands, the "More" page with the 12-cell grid, friend toggle, Watch replay, Ask Ayva)
- Create: `pc/src/Views/Details.bsml`, `pc/src/Views/Coach.bsml`
- Create: `pc/src/Recording/ReplayMod.cs` (finds `PlayBSORFromFile` and `IsInReplay` by reflection on `Replay` and `Replay4Vivify` plugins via `IPA.Loader.PluginManager`; camera-utils presence)

**Interfaces:**
- `Details.Show(Score, bool mine)`; `Details.Hide()`.
- Consumes: Tasks 1, 2, 4, 5 (`Core.Pictures`), 7 (leaderboard calls `Details.Show`).

- [ ] **Step 1: Write** a test for the stats grid formatting in `Core/Format` (`Figure("Head", ...)` strings) — `pc/test/CoreTests/DetailsTests.cs`.
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement** `Core/DetailsText.cs` (string builders) and the UI, following `quest/src/ui/details.cpp`.
- [ ] **Step 4: Run** tests (PASS) and stub compile.
- [ ] **Step 5: Commit** `Port the score window and Ayva`.

### Task 9: Level info under the play button (UI/LevelInfo)

**Files:**
- Create: `pc/src/UI/LevelInfo.cs` (stars with modifiers via `Client.StarsWith`, best line, "Send scores on/off" button, event line, signs with hover meaning)
- Create: `pc/src/UI/Signs.cs` (sign icons from `Assets`, meanings from `Core/Format.Meaning`)

**Interfaces:**
- Consumes: Tasks 1–4, 7 (`Modifiers.Changed`).

- [ ] **Step 1: Write** `Meaning` tests in `pc/test/CoreTests/SignTests.cs` (`rattlesnake` → `Tech`, unknown → its name).
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement** Core `Meaning` and the UI following `quest/src/ui/levelinfo.cpp` and `quest/src/ui/signs.cpp`.
- [ ] **Step 4: Run** and stub compile.
- [ ] **Step 5: Commit** `Port the level info and signs`.

### Task 10: News panel (UI/News)

**Files:**
- Create: `pc/src/UI/News.cs` (main-menu panel: events with covers, deadline, playlist button writing `Playlists/<PlaylistFile>.bplist` into the game's playlist folder; posts with `PostShape`, each with its picture or shape)
- Create: `pc/src/Views/News.bsml`

**Interfaces:**
- Consumes: `Client.GetNews`, `GetEventPicture`, `GetEventPlaylist`, `GetPostPicture`, `Core.News`, `Core.Pictures`.

- [ ] **Step 1: Write** a test that `GetEventPlaylist` JSON with empty `songs` gives the "no maps yet" message (in `CoreTests/NewsTests.cs`).
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement** the panel following `quest/src/ui/news.cpp` and `quest/src/core/news.cpp`.
- [ ] **Step 4: Run** and stub compile.
- [ ] **Step 5: Commit** `Port the news panel`.

### Task 11: Live pp, self-update, pointer reach, background (Live, Updates, Reach)

**Files:**
- Create: `pc/src/Live/LivePp.cs` (state None/Loading/Ranked from `GameplaySceneStarted`; public static `HighSaberMapState()`, `HighSaberPp(float accuracy, bool failed)`, `HighSaberOnPpChange(Action)`, the same API names as `quest/src/livepp.cpp`)
- Create: `pc/src/Updates/Updater.cs` (`Updater.Look()` on start if `Config.Updates`; `GetModUpdate(game)`; download to `UserData/HighSaber/update/`; check size; keep old copy; apply on exit with a detached helper script `UserData/HighSaber/apply-update.cmd`, which waits for the game process and moves the file into `Plugins/`)
- Create: `pc/src/UI/Reach.cs` (pointer reach: `Curve.Meet` against the panel's world rect; attaches to the panel only)
- Create: `pc/src/Core/Background.cs` (`ThreadPriority.BelowNormal` for pack and download tasks)

**Interfaces:**
- Consumes: Tasks 1–3 (`ModUpdate`, `Versions.IsNewer`, `BentCurve`).
- `Updater.Look()`, `Updater.Works()` (main menu shown), `Updater.State` string, `Updater.Ready` string.

- [ ] **Step 1: Write** tests: `Updater.Verify(bytes, size)` returns false when short; `Versions.IsNewer` (Task 3).
- [ ] **Step 2: Run** and expect FAIL.
- [ ] **Step 3: Implement**. The apply-at-exit approach is untested in game; document it in `pc/README.md`.
- [ ] **Step 4: Run** and stub compile.
- [ ] **Step 5: Commit** `Port live pp, updates and pointer reach`.

### Task 12: Build, size, docs, verification (Build)

**Files:**
- Create: `pc/test/CoreTests/CoreTests.csproj` (net10, compiles `pc/src/Core/**` and `pc/test/CoreTests/*.cs`, references Newtonsoft.Json and Ionic.Zip from NuGet)
- Create: `pc/test/StubCompile/StubCompile.csproj` and `Stubs/*.cs` (net48 compile of `pc/src/**` against stub game types; no runtime)
- Modify: `pc/build.sh` (also runs `dotnet test` on CoreTests and a stub compile, when `REFS` is missing), `pc/HighSaber.PC.csproj` (embed `src/Assets/*.png`, version 0.1.38)
- Modify: `pc/README.md` (what is on PC now; what needs in-game checking)

- [ ] **Step 1: Run** `dotnet test pc/test/CoreTests` and expect all PASS.
- [ ] **Step 2: Run** the stub compile and fix errors until it is clean.
- [ ] **Step 3: Measure** the zip-equivalent size: `zip -r` of the stub-compiled `HighSaber.dll` plus the embedded assets, and report it as measured.
- [ ] **Step 4: Update** `pc/README.md`.
- [ ] **Step 5: Commit** `Build and test the PC port`.

## Self-review notes

- Spec coverage: every Quest feature area in the README maps to Tasks 1–11 (client, leaderboard, details and Ayva, level info and signs, news, modifiers, pictures, sabers, avatars, tricks, live pp, updates, reach, background). Restart is not ported: the PC game does not rebuild its menus the way the headset does (documented in README).
- Discovery on the LAN is not ported: the PC is the server or links to highsaber.ing; documented.
- Type names are consistent across tasks: `Score`, `Stars`, `Board`, `PlayedRun`, `Profile`, `Coaching`, `NewsItem`, `PpCurve`, `ModUpdate`, `WornAvatar`, `SaberChoice`, `TrickRecorder`.

## UI pattern checklist (finding-patterns)

Sized as a new set of pages: the whole phase. Reference: `pc/src/Views/Board.bsml` for list-shaped pages (leaderboard, news); `pc/src/Views/Link.bsml` for settings-shaped layout. Recency doesn't separate them (all three changed in one commit), so the reference was chosen by kind.

| Role | Project's component | Written as | Notes |
|---|---|---|---|
| Page holder | `<vertical>` with `child-control-height='false' child-expand-height='false'`, `pad`, `spacing` | BSML view | every view has the xsi schema header |
| Header row of filters | `<horizontal spacing='1' horizontal-fit='PreferredSize'>` with `<button>` | Board.bsml | Everyone / Friends / Clan, then up/down pager |
| Pager buttons | `interactable='~can-up'` / `'~can-down'` | Board.bsml | disabled, not hidden |
| List body | `<text rich-text='true' word-wrapping='false'>` bound to `~rows` | Board.bsml | rich text built in C# |
| Action button | `<button on-click=... active='~can-request'>` | Board.bsml | shown only when allowed |
| Settings row | `<bool-setting>` / `<string-setting>` with `hover-hint` | Link.bsml | hints say what the setting does |
| Status line | `<text align='Center' font-size='3.6'>` bound to `~status` | Link.bsml | errors are magenta or orange in rich text |
| Panel | `<vertical bg='round-rect-panel' bg-color='#1A1230CC'>` | Panel.bsml | the leaderboard header |

Colours: a single constants class `pc/src/UI/Style.cs` holds the hex values used now (`#FF8AF5` accent, `#B0A8D6` dim, `#6FE39A` ranked, `#8CFFFF` modifiers, `#C08BFF` pp, `#FF8B7A` red, `#5FD38A` green, `#FFB454` amber). Proposal, not asked: the project has no theme, so this is the single place for shared values. Nothing else changes.

Decisions and what settled them:
- Reference: Board.bsml by kind (list shape), level 7 of the order; tie on recency, so the kind decided.
- Shared piece: none exists; nothing imported.
- New copy the user reads (Quest wording, kept where it fits, phrased like the existing strings).

Cost of this phase: 4 searches, 3 project files opened in full plus the Quest UI files read earlier. Estimates only.
