using HighSaber.Server.Bsrp;
using ReplayDecoder;

namespace HighSaber.Server.Scores;

/// <summary>An upload that can't be accepted. The message is shown to the player.</summary>
public sealed class RejectedException(string message) : Exception(message);

/// <summary>Turns untrusted BSOR bytes into a replay whose numbers are safe to calculate with.</summary>
public static class ReplayReader
{
    const float LongestSong = 4 * 60 * 60;

    public static (Replay Replay, ScoreStatistic Statistic) Read(byte[] bsor)
    {
        Replay? replay;
        try { (replay, _) = ReplayDecoder.ReplayDecoder.Decode(bsor); }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new RejectedException("The replay is damaged."); }
        if (replay == null || replay.notes.Count == 0 || replay.frames.Count == 0) throw new RejectedException("The replay is empty.");
        if (!IsSane(replay)) throw new RejectedException("The replay is damaged.");
        // Recorders may write a cut after a later note's miss
        replay.notes = [.. replay.notes.OrderBy(n => n.eventTime)];
        var (statistic, _) = ReplayStatistic.ProcessReplay(replay);
        return statistic is { winTracker.maxScore: > 0 } ? (replay, statistic) : throw new RejectedException("The replay could not be scored.");
    }

    static bool IsSane(Replay replay)
    {
        static bool Time(float t) => t is > -60 and < LongestSong;
        static bool Place(Transform t) => Fine(t.position) && float.IsFinite(t.rotation.x + t.rotation.y + t.rotation.z + t.rotation.w);
        static bool Fine(Vector3 v) => Math.Abs(v.x) < 1000 && Math.Abs(v.y) < 1000 && Math.Abs(v.z) < 1000;
        static bool Cut(NoteCutInfo c) => float.IsFinite(c.saberSpeed + c.timeDeviation + c.cutDirDeviation + c.cutDistanceToCenter + c.cutAngle + c.beforeCutRating + c.afterCutRating)
            && Fine(c.cutPoint) && Fine(c.cutNormal);
        return replay.info.modifiers != null && float.IsFinite(replay.info.failTime + replay.info.height + replay.info.speed + replay.info.startTime + replay.info.jumpDistance)
            && replay.frames.All(f => Time(f.time) && Place(f.head) && Place(f.leftHand) && Place(f.rightHand))
            && replay.notes.All(n => Time(n.eventTime) && Time(n.spawnTime) && n.noteID >= 0 && Enum.IsDefined(n.eventType)
                && (n.eventType is NoteEventType.miss or NoteEventType.bomb || n.noteCutInfo != null && Cut(n.noteCutInfo)))
            && replay.walls.All(w => Time(w.time) && float.IsFinite(w.energy)) && replay.pauses.All(p => Time(p.time));
    }
}
