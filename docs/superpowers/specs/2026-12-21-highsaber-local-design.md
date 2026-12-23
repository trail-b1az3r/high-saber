# HighSaber v1 (local, Quest 1.40.8): design

## Intent
A Beat Saber leaderboard where every map counts for PP, and where a player can find out *why* they missed.

## Goals
- Quest mod for Beat Saber 1.40.8: leaderboard panel with profile pictures, a window per score (the player's pentagram, accuracy over the song, average cut per hand), replay recording, score upload, "Watch" and "Coach" buttons.
- One local .NET program that serves the API, the website, map rating and the coach. Works without an account or cloud service.
- Every map published on BeatSaver is rated and ranked the first time someone plays it.
- **PPv1**: BeatLeader v4.1 pp and star code, with extra pattern awareness.
- **BSRP** (Beat Saber Replay Plus): replay file that also carries what is needed to show lighting.
- Website replays in ArcViewer (the author's build, downloaded by the server): notes, walls, sabers, v2/v3/v4 lights, Chroma colours.

## Non-goals for v1
PC mod, 1.45+, GitHub Pages, Cloudflare. Nothing here should block them: the API is plain HTTP + JSON.
ArcViewer has no light groups, so the server plays each group on lights of the BigMirror stage. Changing ArcViewer's own code needs a Unity licence; `Viewer:Folder` takes such a build.

## Rules the user set
- Replays use the same hooks as BeatLeader. Recording is BSOR inside BSRP, so Replay and Replay4Vivify can play it.
- Vivify: works with the user's Quest port through the installed mod. No vivify-quest code is copied (its licence would carry over).
- The coach button needs a replay mod (`replay` or `replay4vivify`) **and** `camera-utils` installed.
- Coach input: replay, score, map notes, misses, bad cuts, PP, top 15 ranked plays, 20 to 25 worst plays, star rating,
  controller settings, accuracy graph, pause count.
- Only when (misses + bad cuts) / notes < 29%: per saber, saber angle for the 4 notes before and 1 after each miss;
  saber position and angle for the 6 notes before and 2 after each bad cut.

## Approaches
1. **One .NET program (chosen).** The rating engine, replay decoder and pp code are already C#, so they run unmodified in-process.
2. TypeScript API + .NET rating service. Easier to move to Workers later, but two runtimes to install now.
3. Port the engine to TypeScript. Risks stars drifting from BeatLeader's.

## PPv1
`rating = BeatLeader v4.1 rating x (1 + pattern adjustment)`, then BeatLeader's own `PpCalculator` for stars and pp.
Pattern shares are measured on the engine's own swings, for things v4.1 does not score directly:

| Pattern | Meaning | Moves |
|---|---|---|
| crossover | hand cuts in the far outer lane of the other side | tech, pass |
| rhythm | a hand's swing interval changes by more than 1.4x | tech, acc |
| vision | a note in the two centre squares hides one behind it | acc |
| endurance | share of the map spent near its peak swing rate | pass |
| repetition | same position and direction as two swings before | tech (down) |

Each share is compared with a typical map's share, so a typical map keeps its v4.1 rating.
Limits: pass and tech +/-8%, acc +/-5%. Weights are hand-set, not trained on scores.

**Stamina and song length** (formula 2) add pp on top of the v4.1 parts. They never take any away and don't change the stars.

- Stamina, 0 to 15: `15 × (1 − e^(−swings / 7.2))`, from the map's swings per second at its most tiring moment. Each swing tires, and a minute's rest takes about two thirds of it away. It adds up to 11.5% of the score's pp.
- Song length, 0 to 15: `15 × (1 − e^(−seconds / 240))`, from the first swing to the last. It adds up to 8%. Each further minute adds less, so marathons aren't farmed.
- The bonus sizes are set by hand.
- PPv0.1 cut stamina off at 10 swings per second, so the hardest 6% of all maps counted the same, and gave 12%. PPv1 is that formula with the smoother stamina: speed maps gained 5.5% more than acc maps on average and now gain 4%, and maps of the same stars are closer together. Pass, acc, tech and stars didn't change.

**Map types** (`MapTypes`): a map has one of four, worked out from its ratings, and up to three more signs.

| Type | When | Icon |
|---|---|---|
| Stamina | at least 8 swings per second kept up, and at least 4 minutes | camel |
| Tech | tech above 0.6 × acc and above 0.6 × pass | rattlesnake, king cobra from 10.36 tech |
| Acc | pass below 0.42 × acc | penguin, seal from 6.24 acc |
| Speed | everything else | snail, turtle from 6.85 pass, rabbit from 8.35, cheetah from 9.35 |
| also Linear | repetition from 0.08, crossover up to 0.02, tech below 0.6 × acc, pass from 0.4 × acc | line |
| also Bomb avoidance | at least 19 bomb resets | bomb |
| also Fitbeat | at least 3 walls to duck under | weightlifter |

The rating limits were given in BeatLeader's stars (9.75 tech, 6.25 acc, 6.75 and 8.24 pass, and 9.25 where BeatLeader calls half of its maps fast) and converted with a line through the maps near each limit that both sites have rated.

**Noodle Extensions maps** are cleaned first (`NoodleNotes`), because the engine knows neither decoration nor positions off the grid. It only runs on difficulties that require Noodle Extensions; all others are rated exactly as BeatLeader does.

- Fake notes count for nothing: not for the stars, and not for the possible score.
- Notes that can't be touched (`uninteractable`, `interactable` animations) or are out of reach count for the possible score only. The reach is not checked when the map moves the player or whole tracks.
- Notes are moved to the lane, row and direction Noodle gives them, and most notes' own jump speed is used.
- Pictures and trails: notes of one hand less than 45 ms apart and going the same way are one swing, and one hand begins at most 13 swings a second.

**The same map file always gives the same stars.** Nothing but the file goes in: no plays, no time, no random numbers.

**Bombs, walls and arcs** (`ObjectAnalyzer`, measure 4) multiply the ratings after the pattern step. The engine already rates the swings of bomb resets, dodges and ducks, so those are only counted and shown.

| Object | Kind | When | What it does |
|---|---|---|---|
| Bomb | bottom / top reset | between two cuts of a hand the same way round, at most 2 s apart, in or next to its lane | left to the engine |
| | obstacle | in a cell next to a note, within 0.15 s of it | up to Tech +10%, Acc +5%, Pass +3%, by the share of swings with one |
| | decor | any other | nothing |
| Wall | obstacle | covers a middle lane at head height | left to the engine (swings x 1.1) |
| | duck | over both middle lanes, from the top row | left to the engine (swings x 2) |
| | inside | all four lanes, floor to head, 0.1 s or longer | left to the engine, which takes it for a dodge |
| | jump | low, over both middle lanes, and over within 0.7 s | swings within 0.5 s of it x 1.5 for Pass |
| | decor | beside the player, a flash, or a low wall too long to jump (a floor) | hidden from the engine, which takes low walls for dodges |
| | fake | Noodle Extensions says it can't be touched | removed by `NoodleNotes` |
| Arc | on a note | see below | the note's share of Pass, Tech and Acc |

A note on an arc is worth 0.875 of a normal note: less with an arc at both ends (-0.025) or one longer than 1.5 s (-0.025), more with one shorter than 0.2 s (+0.075) or when both of its cuts go the same way round (+0.1). An arc on no note is decoration. The engine doesn't get the arcs, because its accuracy AI has its own idea of them and they would count twice.

The factors are set by hand. The engine's parity AI also reads bombs and walls, so adding one can move its own numbers a little either way.

**Re-ranking** has two steps, each with its own version in `PpV1`. `FormulaVersion`: stars and pp are worked out again from what is stored, in seconds. `MeasureVersion`: every map is also downloaded and measured again, in the background. Maps that left BeatSaver keep what is known. Until a map is measured, stamina is estimated from its notes and length.

**Skill star**: the pp of each kind in the player's total, divided by its usual share (`Skills.Typical`, printed by the Calibrate tool). 20% on every arm is the typical mix. **Levels** come from playing: score / 10,000, plus 50 for a finished run. After level 50 a new prestige starts, up to 10.

## BSRP v1
Little endian. Header `BSRP`, u8 version (1), u8 flags (0), u16 section count. Each section: 4-char id, u8 compression
(0 none, 1 zlib), u32 raw length, u32 stored length, u32 CRC-32 of the raw bytes, stored bytes. Unknown sections are skipped.

| Id | Written by | Content |
|---|---|---|
| `INFO` | mod | JSON: player, map, base score, end type, mod versions, device |
| `BSOR` | mod | complete BeatLeader-format recording |
| `ENVR` | mod | JSON: colours, environment, Chroma/Noodle/Vivify present |
| `LGHT` | server | JSON: lighting normalised to seconds (see `docs/BSRP.md`) |

## Trust
The server recomputes the score from the cuts and uses only that value. It rejects a file whose claimed base score differs by
more than 1%, or that is missing more than 2% of the map's possible score. Linking a headset is only allowed from the PC itself, or with the `AdminKey` the owner set.

## Left to the builder
Page layout, SQL schema, coach wording. Default model `qwen3:4b` through Ollama; without Ollama the measured findings are shown alone.

## Added later
- **In-game UI** follows BeatLeader's: the panel beside song select with up/around me/down, the player and upload state above it, a score window, and stars under the play button. Name, logo and colours are HighSaber's.
- **Hosting**: one container runs everywhere; `docs/HOSTING.md` has the free ways. Nothing is put online by the project itself.
- **Tailscale**: the mod accepts tailnet names and addresses. The coach's model may run on another PC. Rating and scoring stay on the server, so a PC that is off never holds up a score.
- **Sign-in** with Steam (OpenID) or BeatLeader (OAuth). It is only offered on localhost, the server's own addresses and `PublicUrl`. A BeatLeader profile brings its best plays over; a Steam account does so if BeatLeader knows it.
  For these plays the score, misses and accuracy are BeatLeader's and stars and pp are HighSaber's. A better run of your own replaces them. Signed-in players link their own headsets.
- **Website**: top bar with search, table-like ranking, map cards with filters beside them, player banner with statistics. Colours come from the user's logo; its white background became transparent, the drawing is unchanged.
- **Batches**: BeatLeader's site works its batch number out from the date a map was ranked; `BeatLeaderBatches.BatchOf` does the same.
- **Logs**: one file a day in the data folder.
- Measured PPv1: stars differ from BeatLeader's by 0.09 (median) and 0.50 (worst); pp is 1.5% to 8% higher on six real replays.
