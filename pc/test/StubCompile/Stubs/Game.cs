// Stand-ins for the game's own classes (the global namespace, as the code assumes). Only what the mod reads.
using System;
using System.Collections.Generic;
using UnityEngine;

public enum BeatmapDifficulty { Easy, Normal, Hard, Expert, ExpertPlus }

public class BeatmapCharacteristicSO : UnityEngine.Object { public string serializedName; }

public struct BeatmapKey {
    public string levelId;
    public BeatmapCharacteristicSO beatmapCharacteristic;
    public BeatmapDifficulty difficulty;
    public object characteristic;
}

public class BeatmapLevel : UnityEngine.Object {
    public string songName, songAuthorName;
    public string[] allMappers;
    public float beatsPerMinute, songDuration;
}

public class LevelCompletionResults {
    public enum LevelEndStateType { None, Failed, Cleared }
    public enum LevelEndAction { None, Quit, Restart }
    public LevelEndStateType levelEndStateType;
    public LevelEndAction levelEndAction;
    public float energy;
}

public class GameplayModifiers {
    public enum SongSpeed { Normal, Faster, Slower, SuperFast }
    public enum EnabledObstacleType { All, FullHeightOnly, NoObstacles }
    public enum EnergyType { Bar, Battery }
    public bool disappearingArrows, ghostNotes, noArrows, noBombs, noFailOn0Energy, strictAngles, proMode, smallCubes, failOnSaberClash, instaFail;
    public SongSpeed songSpeed;
    public EnabledObstacleType enabledObstacleType;
    public EnergyType energyType;
}

public class PlayerSpecificSettings {
    public bool leftHanded, automaticPlayerHeight;
    public float playerHeight;
}

public class ColorScheme {
    public Color saberAColor, saberBColor, environmentColor0, environmentColor1, environmentColor0Boost, environmentColor1Boost, obstaclesColor;
    public bool supportsEnvironmentColorBoost;
}

public class GameplayCoreSceneSetupData : UnityEngine.Object {
    public object practiceSettings;
    public BeatmapKey beatmapKey;
    public BeatmapLevel beatmapLevel;
    public GameplayModifiers gameplayModifiers;
    public PlayerSpecificSettings playerSpecificSettings;
    public ColorScheme colorScheme;
}

public class PlayerData { public GameplayModifiers gameplayModifiers; }
public class PlayerDataModel : UnityEngine.Object { public PlayerData playerData; }
public class GameplaySetupViewController : UnityEngine.MonoBehaviour { }

public class NoteData {
    public enum ScoringType { NoScore, Normal, ArcHeadNormal }
    public enum NoteLineLayer { Bottom, Middle, Top }
    public enum CutDirection { Up, Down, Left, Right }
    public float time;
    public ScoringType scoringType;
    public int lineIndex;
    public NoteLineLayer noteLineLayer;
    public ColorType colorType;
    public CutDirection cutDirection;
}

public class NoteSpawnData { }

public enum SaberType { SaberA, SaberB }
public enum ColorType { None, ColorA, ColorB }

public struct NoteCutInfo {
    public float beforeCutRating, afterCutRating;
    public bool speedOK, directionOK, saberTypeOK, wasCutTooSoon;
    public float saberSpeed, timeDeviation, cutDirDeviation, cutDistanceToCenter, cutAngle;
    public Vector3 saberDir, cutPoint, cutNormal;
    public SaberType saberType;
    public NoteData noteData;
}

public class ScoringElement {
    public float time;
    public NoteData noteData;
}
public class MissScoringElement : ScoringElement { }
public class BadCutScoringElement : ScoringElement { }
public class GoodCutScoringElement : ScoringElement { }
public class CutScoreBuffer : UnityEngine.Object { public SaberSwingRatingCounter _saberSwingRatingCounter; }

public class ScoreController : UnityEngine.MonoBehaviour {
    public event Action<ScoringElement> scoringForNoteFinishedEvent;
}

public class NoteController : UnityEngine.MonoBehaviour { public Transform noteTransform; }

public class ObstacleData {
    public enum ObstacleType { FullHeight, Crouch }
    public int lineIndex, width;
    public ObstacleType type;
    public float time;
}

public class ObstacleController : UnityEngine.MonoBehaviour { public ObstacleData obstacleData; }

public class BeatmapObjectManager : UnityEngine.MonoBehaviour {
    public event Action<NoteData, NoteSpawnData> noteWasAddedEvent;
    public event Action<ObstacleController> obstacleWasSpawnedEvent;
    public event NoteWasCutHandler noteWasCutEvent;
}
public delegate void NoteWasCutHandler(NoteController noteController, in NoteCutInfo noteCutInfo);

public class BeatmapObjectSpawnController : UnityEngine.MonoBehaviour { public event Action didInitEvent; }
public interface IVariableMovementDataProvider { float jumpDistance { get; } }
public interface IVRPlatformHelper { }

public class AudioTimeSyncController : UnityEngine.MonoBehaviour { public float songTime; }
public class PlayerTransforms : UnityEngine.MonoBehaviour { }
public class SaberManager : UnityEngine.MonoBehaviour { public Saber leftSaber, rightSaber; }
public class Saber : UnityEngine.MonoBehaviour { }
public class VRController : UnityEngine.MonoBehaviour { }
public class PauseController : UnityEngine.MonoBehaviour {
    public event Action didPauseEvent, didResumeEvent;
}
public class PlayerHeadAndObstacleInteraction : UnityEngine.MonoBehaviour {
    public event Action<ObstacleController> headDidEnterObstacleEvent;
    public bool playerHeadIsInObstacle;
}
public class GameEnergyCounter : UnityEngine.MonoBehaviour { public float energy; }
public class PlayerHeightDetector : UnityEngine.MonoBehaviour { public event Action<float> playerHeightDidChangeEvent; }

public struct BladeMovementDataElement { public float time; public Vector3 segmentNormal, topPos; public float segmentAngle; }
public static class SaberSwingRating { public static float BeforeCutStepRating(float angle, float normalDiff) => 0; public static float AfterCutStepRating(float angle, float normalDiff) => 0; }
public class SaberMovementData : UnityEngine.MonoBehaviour { }
public class SaberSwingRatingCounter : UnityEngine.MonoBehaviour { public float beforeCutRating, afterCutRating; }
