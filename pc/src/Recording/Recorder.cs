// Records a run with the same events and the same data as BeatLeader's recorder.
// Ported from BeatLeader's beatleader-mod, Source/2_Core/Managers/ReplayRecorder.cs (MIT, see THIRD_PARTY.md).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using Zenject;

namespace HighSaber.PC.Recording {
    internal class Recorder : IInitializable, IDisposable, ILateTickable {
        [Inject] private readonly SaberManager _saberManager;
        [Inject] private readonly PlayerTransforms _playerTransforms;
        [Inject] private readonly BeatmapObjectManager _beatmapObjectManager;
        [Inject] private readonly AudioTimeSyncController _timeSyncController;
        [Inject] private readonly ScoreController _scoreController;
        [Inject] private readonly PlayerHeadAndObstacleInteraction _phaoi;
        [Inject] private readonly GameEnergyCounter _gameEnergyCounter;
        [Inject] private readonly GameplayCoreSceneSetupData _setup;
        [InjectOptional] private readonly IVRPlatformHelper _vrPlatformHelper;
        [InjectOptional] private readonly IVariableMovementDataProvider _movementDataProvider;
        [InjectOptional] private readonly BeatmapObjectSpawnController _beatSpawnController;
        [InjectOptional] private readonly PlayerHeightDetector _playerHeightDetector;
        // There is no pause in multiplayer
        [InjectOptional] private readonly PauseController _pauseController;

        /// The run being played, for the patches
        internal static Recorder Current { get; private set; }

        private readonly Replay _replay = new Replay();
        private Pause _currentPause;
        private DateTime _pauseStartTime;
        private WallEvent _currentWallEvent;
        private bool _stopRecording, _practice;

        private readonly Dictionary<NoteData, int> _noteIdCache = new Dictionary<NoteData, int>();
        private readonly Dictionary<int, NoteEvent> _noteEventCache = new Dictionary<int, NoteEvent>();
        private int _noteId;
        private readonly Dictionary<ObstacleController, int> _wallCache = new Dictionary<ObstacleController, int>();
        private readonly Dictionary<int, WallEvent> _wallEventCache = new Dictionary<int, WallEvent>();
        private int _wallId;

        /// Set when a part of the game this was built for isn't there: the run goes on without being recorded
        private bool _broken;

        /// Every call from the game goes through here, so that a game version this wasn't built against can't break the run
        private void Safe(Action work) {
            if (_broken) return;
            try {
                work();
            } catch (Exception e) {
                _broken = true;
                _stopRecording = true;
                Plugin.Log.Error("Recording stopped: " + e);
            }
        }

        public void Initialize() => Safe(Start);
        public void Dispose() {
            if (Current == this) Current = null;
            Safe(Stop);
        }
        public void LateTick() => Safe(Tick);

        private void Start() {
            _practice = _setup.practiceSettings != null;
            if (_practice) {
                Plugin.Log.Info("Practice runs aren't recorded");
                return;
            }
            Current = this;
            var info = _replay.info;
            info.version = "HighSaber PC " + typeof(Recorder).Assembly.GetName().Version.ToString(3);
            info.gameVersion = Application.version;
            info.timestamp = ((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds).ToString();
            info.playerName = Plugin.Config.Name;
            info.platform = "steam";

            _beatmapObjectManager.noteWasAddedEvent += OnNoteWasAdded;
            _beatmapObjectManager.obstacleWasSpawnedEvent += OnObstacleWasSpawned;
            _beatmapObjectManager.noteWasCutEvent += OnNoteWasCut;
            if (_beatSpawnController != null) _beatSpawnController.didInitEvent += OnBeatSpawnControllerDidInit;
            _phaoi.headDidEnterObstacleEvent += OnObstacle;
            _scoreController.scoringForNoteFinishedEvent += OnScoringDidFinish;
            if (_pauseController != null) {
                _pauseController.didPauseEvent += OnPause;
                _pauseController.didResumeEvent += OnResume;
            }
            if (_playerHeightDetector != null) _playerHeightDetector.playerHeightDidChangeEvent += OnPlayerHeightChange;
        }

        private void Stop() {
            if (_practice) return;
            _beatmapObjectManager.noteWasAddedEvent -= OnNoteWasAdded;
            _beatmapObjectManager.obstacleWasSpawnedEvent -= OnObstacleWasSpawned;
            _beatmapObjectManager.noteWasCutEvent -= OnNoteWasCut;
            if (_beatSpawnController != null) _beatSpawnController.didInitEvent -= OnBeatSpawnControllerDidInit;
            _phaoi.headDidEnterObstacleEvent -= OnObstacle;
            _scoreController.scoringForNoteFinishedEvent -= OnScoringDidFinish;
            if (_pauseController != null) {
                _pauseController.didPauseEvent -= OnPause;
                _pauseController.didResumeEvent -= OnResume;
            }
            if (_playerHeightDetector != null) _playerHeightDetector.playerHeightDidChangeEvent -= OnPlayerHeightChange;
        }

        private void Tick() {
            if (_practice || _timeSyncController == null || _playerTransforms == null || _currentPause != null || _stopRecording) return;
            RecordFrame();
            if (_currentWallEvent != null && !_phaoi.playerHeadIsInObstacle) {
                _currentWallEvent.energy = _gameEnergyCounter.energy;
                _currentWallEvent = null;
            }
            LazyRecordSaberOffsets();
        }

        // ---- frames ----

        private Transform _origin, _head, _leftSaber, _rightSaber;

        private void RecordFrame() {
            if (_origin == null) {
                _origin = Traverse.Create(_playerTransforms).Field("_originParentTransform").GetValue<Transform>()
                          ?? Traverse.Create(_playerTransforms).Field("_originTransform").GetValue<Transform>();
                _head = Traverse.Create(_playerTransforms).Field("_headTransform").GetValue<Transform>();
                _leftSaber = _saberManager.leftSaber.transform;
                _rightSaber = _saberManager.rightSaber.transform;
                if (_origin == null || _head == null) return;
            }
            Pose Local(Transform t) => new Pose(_origin.InverseTransformPoint(t.position), Quaternion.Inverse(_origin.rotation) * t.rotation);
            _replay.frames.Add(new Frame {
                time = _timeSyncController.songTime,
                fps = Mathf.RoundToInt(Time.timeScale / Mathf.Max(Time.deltaTime, 1e-5f)),
                head = Local(_head),
                leftHand = Local(_leftSaber),
                rightHand = Local(_rightSaber)
            });
        }

        // ---- saber offsets ----

        private bool _saberOffsetsRecorded;
        private int _framesSkipped;

        private void LazyRecordSaberOffsets() {
            if (_framesSkipped++ < 10 || _saberOffsetsRecorded) return;
            _saberOffsetsRecorded = true;
            try {
                SaberOffset(_saberManager.leftSaber, out _replay.saberOffsets.LeftSaberLocalPosition, out _replay.saberOffsets.LeftSaberLocalRotation);
                SaberOffset(_saberManager.rightSaber, out _replay.saberOffsets.RightSaberLocalPosition, out _replay.saberOffsets.RightSaberLocalRotation);
            } catch (Exception e) {
                Plugin.Log.Debug("No saber offsets: " + e.Message);
            }
        }

        private void SaberOffset(Saber saber, out Vector3 localPosition, out Quaternion localRotation) {
            localPosition = Vector3.zero;
            localRotation = Quaternion.identity;
            var controller = saber.gameObject.GetComponentInParent<VRController>();
            var rig = controller != null ? controller.transform.parent : null;
            if (rig == null || _vrPlatformHelper == null) return;
            var node = Traverse.Create(controller).Field("_node").GetValue();
            var index = Traverse.Create(controller).Field("_nodeIndex").GetValue<int>();
            var method = AccessTools.Method(_vrPlatformHelper.GetType(), "GetNodePose");
            if (node == null || method == null) return;
            var args = new object[] { node, index, Vector3.zero, Quaternion.identity };
            method.Invoke(_vrPlatformHelper, args);
            var controllerPosition = rig.position + rig.rotation * (Vector3)args[2];
            var controllerRotation = rig.rotation * (Quaternion)args[3];
            var handle = Traverse.Create(saber).Field("_handleTransform").GetValue<Transform>() ?? saber.transform;
            var inverse = Quaternion.Inverse(controllerRotation);
            localPosition = inverse * (handle.position - controllerPosition);
            localRotation = inverse * handle.rotation;
        }

        // ---- notes ----

        private void OnNoteWasAdded(NoteData noteData, NoteSpawnData spawnData) => Safe(() => NoteWasAdded(noteData));

        private void NoteWasAdded(NoteData noteData) {
            if (_stopRecording) return;
            var noteId = _noteId++;
            _noteIdCache[noteData] = noteId;
            _noteEventCache[noteId] = new NoteEvent {
                noteID = ((int)noteData.scoringType + 2) * 10000 + noteData.lineIndex * 1000 + (int)noteData.noteLineLayer * 100 + (int)noteData.colorType * 10 + (int)noteData.cutDirection,
                spawnTime = noteData.time
            };
        }

        private void OnNoteWasCut(NoteController noteController, in NoteCutInfo noteCutInfo) {
            var cut = noteCutInfo;
            Safe(() => NoteWasCut(noteController, cut));
        }

        private void NoteWasCut(NoteController noteController, NoteCutInfo noteCutInfo) {
            if (_stopRecording || !_noteIdCache.TryGetValue(noteCutInfo.noteData, out var noteId)) return;
            var noteEvent = _noteEventCache[noteId];
            noteEvent.noteCutInfo = CutInfo.From(noteCutInfo);
            if (Vector3.Dot(noteCutInfo.cutNormal, noteCutInfo.cutPoint - noteController.noteTransform.position) <= 0) noteEvent.noteCutInfo.cutDistanceToCenterPositive = true;
        }

        /// From the patch of ScoreController.LateUpdate: notes are written in the order the game scores them
        internal void BeforeScoreControllerLateUpdate(List<float> sortedNoteTimesWithoutScoringElements, List<ScoringElement> sortedScoringElementsWithoutMultiplier) =>
            Safe(() => ScoreOrder(sortedNoteTimesWithoutScoringElements, sortedScoringElementsWithoutMultiplier));

        private void ScoreOrder(List<float> sortedNoteTimesWithoutScoringElements, List<ScoringElement> sortedScoringElementsWithoutMultiplier) {
            if (_stopRecording || sortedNoteTimesWithoutScoringElements == null || sortedScoringElementsWithoutMultiplier == null) return;
            var songTime = _timeSyncController.songTime;
            var nearestNotCutNoteTime = sortedNoteTimesWithoutScoringElements.Count > 0 ? sortedNoteTimesWithoutScoringElements[0] : float.MaxValue;
            var skipAfter = songTime + 0.15f;
            foreach (var scoringElement in sortedScoringElementsWithoutMultiplier) {
                if (scoringElement.time >= skipAfter && scoringElement.time <= nearestNotCutNoteTime) break;
                var noteData = scoringElement.noteData;
                if (scoringElement is MissScoringElement && noteData.scoringType == NoteData.ScoringType.NoScore) continue;
                if (!_noteIdCache.TryGetValue(noteData, out var noteId)) continue;
                var noteEvent = _noteEventCache[noteId];
                noteEvent.eventTime = songTime;
                _replay.notes.Add(noteEvent);
            }
        }

        private void OnScoringDidFinish(ScoringElement scoringElement) => Safe(() => ScoringDidFinish(scoringElement));

        private void ScoringDidFinish(ScoringElement scoringElement) {
            if (_stopRecording || !_noteIdCache.TryGetValue(scoringElement.noteData, out var noteId)) return;
            var noteEvent = _noteEventCache[noteId];
            var isBomb = scoringElement.noteData.colorType == ColorType.None;
            switch (scoringElement) {
                case MissScoringElement _:
                    if (isBomb) return;
                    noteEvent.eventType = NoteEventType.miss;
                    break;
                case BadCutScoringElement _:
                    noteEvent.eventType = isBomb ? NoteEventType.bomb : NoteEventType.bad;
                    break;
                case GoodCutScoringElement goodCut:
                    var buffer = Traverse.Create(goodCut).Field("_cutScoreBuffer").GetValue<CutScoreBuffer>();
                    var counter = buffer != null ? Traverse.Create(buffer).Field("_saberSwingRatingCounter").GetValue<SaberSwingRatingCounter>() : null;
                    if (counter != null && noteEvent.noteCutInfo != null) {
                        SwingRatings.Enhance(noteEvent.noteCutInfo, counter);
                        SwingRatings.Reset(counter);
                    }
                    noteEvent.eventType = NoteEventType.good;
                    break;
            }
        }

        // ---- walls ----

        private void OnObstacleWasSpawned(ObstacleController obstacleController) => Safe(() => ObstacleWasSpawned(obstacleController));

        private void ObstacleWasSpawned(ObstacleController obstacleController) {
            if (_stopRecording) return;
            var wallId = _wallId++;
            _wallCache[obstacleController] = wallId;
            var data = obstacleController.obstacleData;
            _wallEventCache[wallId] = new WallEvent { wallID = data.lineIndex * 100 + (int)data.type * 10 + data.width, spawnTime = data.time };
        }

        private void OnObstacle(ObstacleController obstacle) => Safe(() => HeadInObstacle(obstacle));

        private void HeadInObstacle(ObstacleController obstacle) {
            if (_stopRecording || _currentWallEvent != null || !_wallCache.TryGetValue(obstacle, out var wallId)) return;
            var wallEvent = _wallEventCache[wallId];
            wallEvent.time = _timeSyncController.songTime;
            _replay.walls.Add(wallEvent);
            _currentWallEvent = wallEvent;
        }

        // ---- pauses ----

        private void OnPause() => Safe(Paused);

        private void Paused() {
            if (_stopRecording) return;
            _currentPause = new Pause { time = _timeSyncController.songTime };
            _pauseStartTime = DateTime.Now;
        }

        private void OnResume() => Safe(Resumed);

        private void Resumed() {
            if (_stopRecording || _currentPause == null) return;
            _currentPause.duration = (long)(DateTime.Now - _pauseStartTime).TotalSeconds;
            _replay.pauses.Add(_currentPause);
            _currentPause = null;
        }

        // ---- the rest ----

        private void OnBeatSpawnControllerDidInit() => Safe(SpawnControllerDidInit);

        private void SpawnControllerDidInit() {
            if (_movementDataProvider != null) _replay.info.jumpDistance = _movementDataProvider.jumpDistance;
        }

        private void OnPlayerHeightChange(float height) => Safe(() => HeightChanged(height));

        private void HeightChanged(float height) {
            if (_stopRecording) return;
            _replay.heights.Add(new AutomaticHeight { height = height, time = _timeSyncController.songTime });
        }

        // ---- the end ----

        /// From the patches of the scene setups' Finish. party: a guest of party mode, whose runs don't count
        internal static void Finished(LevelCompletionResults results, bool party) {
            var run = Current;
            if (run == null || run._stopRecording || run._broken || results == null) return;
            run._stopRecording = true;
            if (party) return;
            try {
                run.Finish(results);
            } catch (Exception e) {
                Plugin.Log.Error("The run couldn't be saved: " + e);
            }
        }

        private void Finish(LevelCompletionResults results) {
            bool cleared = results.levelEndStateType == LevelCompletionResults.LevelEndStateType.Cleared;
            bool failed = results.levelEndStateType == LevelCompletionResults.LevelEndStateType.Failed;
            var key = _setup.beatmapKey;
            var level = _setup.beatmapLevel;
            var hash = GameApi.MapHash(key);
            if (hash.Length == 0) return;
            // As the server calls them
            var ending = cleared ? "" : failed ? "failed" : results.levelEndAction == LevelCompletionResults.LevelEndAction.Restart ? "restart" : "quit";
            _replay.notes.RemoveAll(note => note.eventType == NoteEventType.unknown);
            // Left before the first note: nothing to look at
            if (!cleared && _replay.notes.Count == 0) return;
            if (!Plugin.Config.Submit) {
                Plugin.Log.Info("Not posted: the player turned sending off");
                return;
            }
            if (Patches.ScoringChanged()) {
                Plugin.Log.Info("Not posted: another mod changed the scoring or turned posting off");
                return;
            }
            var info = _replay.info;
            info.score = GameApi.MultipliedScore(results);
            info.hash = hash;
            info.songName = level.songName;
            info.mapper = GameApi.Mappers(level);
            info.difficulty = GameApi.DifficultyName(key);
            info.mode = GameApi.ModeName(key);
            info.environment = GameApi.EnvironmentName(_setup);
            info.modifiers = Modifiers(_setup.gameplayModifiers, results.energy);
            info.leftHanded = _setup.playerSpecificSettings.leftHanded;
            info.height = _setup.playerSpecificSettings.automaticPlayerHeight ? 0 : _setup.playerSpecificSettings.playerHeight;
            if (!cleared) info.failTime = Mathf.Max(0.02f, _timeSyncController.songTime);
            Headset.Describe(info);
            // Left from the pause menu
            if (_currentPause != null) {
                _currentPause.duration = (long)(DateTime.Now - _pauseStartTime).TotalSeconds;
                _replay.pauses.Add(_currentPause);
                _currentPause = null;
            }
            var details = new Dictionary<string, object> {
                ["mod"] = info.version, ["game"] = info.gameVersion, ["score"] = info.score,
                ["hash"] = info.hash, ["mode"] = info.mode, ["difficulty"] = info.difficulty, ["modifiers"] = info.modifiers,
                ["pauses"] = _replay.pauses.Count(p => p.duration >= 20),
            };
            var njs = GameApi.NoteJumpSpeed(level, key);
            if (!float.IsNaN(njs) && !float.IsInfinity(njs)) details["njs"] = njs;
            details["bpm"] = level.beatsPerMinute;
            details["duration"] = level.songDuration;
            var look = Look(info.environment, _setup.colorScheme);
            var replay = _replay;
            // Packing a megabyte takes a moment: not on the game's thread
            Task.Run(() => {
                try {
                    var file = Bsrp.Write(
                        ("INFO", System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(details))),
                        ("BSOR", ReplayEncoder.Encode(replay)),
                        ("ENVR", System.Text.Encoding.UTF8.GetBytes(look)));
                    App.Post(file, ending);
                } catch (Exception e) {
                    Plugin.Log.Error("The run couldn't be packed: " + e);
                }
            });
        }

        internal static string Modifiers(GameplayModifiers m, float energy) {
            var list = new List<string>();
            if (m.disappearingArrows) list.Add("DA");
            if (m.songSpeed == GameplayModifiers.SongSpeed.Faster) list.Add("FS");
            if (m.songSpeed == GameplayModifiers.SongSpeed.Slower) list.Add("SS");
            if (m.songSpeed == GameplayModifiers.SongSpeed.SuperFast) list.Add("SF");
            if (m.ghostNotes) list.Add("GN");
            if (m.noArrows) list.Add("NA");
            if (m.noBombs) list.Add("NB");
            if (m.noFailOn0Energy && energy == 0) list.Add("NF");
            if (m.enabledObstacleType == GameplayModifiers.EnabledObstacleType.NoObstacles) list.Add("NO");
            if (m.strictAngles) list.Add("SA");
            if (m.proMode) list.Add("PM");
            if (m.smallCubes) list.Add("SC");
            if (m.failOnSaberClash) list.Add("CS");
            if (m.instaFail) list.Add("IF");
            if (m.energyType == GameplayModifiers.EnergyType.Battery) list.Add("BE");
            return string.Join(",", list);
        }

        /// Section ENVR (docs/BSRP.md): the colours and mods the run was played with
        private static string Look(string environment, ColorScheme colors) {
            float[] Rgb(Color c) => new[] { Finite(c.r), Finite(c.g), Finite(c.b) };
            var look = new Dictionary<string, object> { ["environment"] = environment ?? "" };
            if (colors != null) {
                var map = new Dictionary<string, object> {
                    ["left"] = Rgb(colors.saberAColor), ["right"] = Rgb(colors.saberBColor),
                    ["envLeft"] = Rgb(colors.environmentColor0), ["envRight"] = Rgb(colors.environmentColor1),
                };
                if (colors.supportsEnvironmentColorBoost) {
                    map["envLeftBoost"] = Rgb(colors.environmentColor0Boost);
                    map["envRightBoost"] = Rgb(colors.environmentColor1Boost);
                }
                map["wall"] = Rgb(colors.obstaclesColor);
                look["colors"] = map;
            }
            look["mods"] = new[] { "Chroma", "NoodleExtensions", "Vivify" }.Where(id => IPA.Loader.PluginManager.GetPluginFromId(id) != null).ToArray();
            return JsonConvert.SerializeObject(look);
        }

        private static float Finite(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0 : value;
    }
}
