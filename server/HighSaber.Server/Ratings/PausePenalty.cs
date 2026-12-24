using ReplayDecoder;

namespace HighSaber.Server.Ratings;

/// <summary>Resting is fine a few times. Past that, each long pause costs points.</summary>
public static class PausePenalty
{
    /// <summary>In seconds. The headset cuts off what comes after the point, so 20 is more than that.</summary>
    public const int Long = 20;
    public const int Free = 5;

    /// <summary>How many percent of the score go: one for each long pause after the free ones. Before the first and after the last note nothing counts.</summary>
    public static int Percent(Replay replay)
    {
        if (replay.notes.Count == 0) return 0;
        float first = replay.notes[0].eventTime, last = replay.notes[^1].eventTime;
        return Percent(replay.pauses.Count(p => p.duration >= Long && p.time >= first && p.time <= last));
    }

    public static int Percent(int longPauses) => Math.Clamp(longPauses - Free, 0, 100);

    public static int Apply(int score, int percent) => (int)((long)score * (100 - percent) / 100);
}
