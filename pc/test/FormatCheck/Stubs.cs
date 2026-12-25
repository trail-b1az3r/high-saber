// Stand-ins for the few game and Unity types that Replay.cs touches, since the game's files only run inside the game
namespace UnityEngine {
    public struct Vector3 { public float x, y, z; }
    public struct Quaternion {
        public float x, y, z, w;
        public static Quaternion identity => new Quaternion { w = 1 };
    }
}

public enum SaberType { SaberA, SaberB }

public struct NoteCutInfo {
    public bool speedOK, directionOK, saberTypeOK, wasCutTooSoon;
    public float saberSpeed, timeDeviation, cutDirDeviation, cutDistanceToCenter, cutAngle;
    public UnityEngine.Vector3 saberDir, cutPoint, cutNormal;
    public SaberType saberType;
}

namespace HighSaber.PC {
    internal static class Plugin { public static readonly Logger Log = new Logger(); }
    internal class Logger { public void Warn(string s) => System.Console.WriteLine("warn: " + s); }
}
