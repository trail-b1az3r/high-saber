using HighSaber.Server.Data;
using ReplayDecoder;

namespace HighSaber.Server.Scores;

/// <summary>How far both hands moved together, and for how long.</summary>
public sealed record Movement(double Metres, double Seconds)
{
    /// <summary>To the Moon at its average distance, and back.</summary>
    public const double MoonAndBack = 2 * 384_400_000d;

    // Fitted to replays from 4 to 19 notes per second
    public const double MetresPerSecond = 4, MetresPerNote = .46;
    // For a player of 70 kg, so that easy maps come to about 6 kcal a minute and Expert+ to about 9, as breath measurements found
    public const double KcalPerSecond = 2 / 60d, KcalPerMetre = .85 / 60;

    public static double KcalOf(double metres, double seconds) => seconds * KcalPerSecond + metres * KcalPerMetre;
    public double Kcal => KcalOf(Metres, Seconds);

    /// <summary>What a whole play of a map takes, or null when its length isn't known.</summary>
    public static Movement? Expected(int notes, double seconds) => notes > 0 && seconds > 0 && double.IsFinite(seconds) ? new(seconds * MetresPerSecond + notes * MetresPerNote, seconds) : null;
    public static Movement? Expected(Difficulty map) => Expected(map.Notes, map.Song.Duration);

    // Frames are in the time of the song
    public static double SpeedOf(string modifiers) => modifiers.Contains("SF") ? 1.5 : modifiers.Contains("FS") ? 1.2 : modifiers.Contains("SS") ? .85 : 1;

    public static Movement Of(Replay replay)
    {
        const double longest = .5, fastest = 60;
        double metres = 0, seconds = 0, speed = SpeedOf(replay.info.modifiers ?? "");
        var frames = replay.frames;
        for (int i = 1; i < frames.Count; i++)
        {
            double took = (frames[i].time - frames[i - 1].time) / speed;
            if (took <= 0) continue;
            seconds += Math.Min(took, longest);
            double way = Way(frames[i - 1].leftHand.position, frames[i].leftHand.position) + Way(frames[i - 1].rightHand.position, frames[i].rightHand.position);
            // Pauses, and controllers that lost their tracking
            if (took < longest && way / took < fastest) metres += way;
        }
        return new(metres, seconds);
    }

    static double Way(Vector3 a, Vector3 b) => Math.Sqrt(Math.Pow(b.x - a.x, 2) + Math.Pow(b.y - a.y, 2) + Math.Pow(b.z - a.z, 2));
}

/// <summary>Measures the replays from before HighSaber knew about this, once, without hurry.</summary>
public sealed class MovementFinder(Store store, ReplayFiles files, ILogger<MovementFinder> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        await Task.Yield();
        int done = 0;
        foreach (long score in store.Unmeasured().Where(files.Has))
        {
            try
            {
                if (files.Load(score)?[Bsrp.BsrpFile.Bsor] is { } bsor) { store.SaveEffort(score, Movement.Of(ReplayReader.Read(bsor).Replay)); done++; }
            }
            catch (Exception e) when (e is RejectedException or Bsrp.BsrpException or IOException) { log.LogWarning("Score {Score} can't be measured: {Reason}", score, e.Message); }
            await Task.Delay(20, stopping);
        }
        if (done > 0) log.LogInformation("Measured the movement in {Count} replays", done);
    }
}
