using Analyzer.BeatmapScanner.Data;

namespace HighSaber.Server.Ratings;

/// <summary>
/// Sustained: swings per second the map asks for at its most tiring moment, both hands together. Seconds: from the first swing to the last.
/// Streams (PPv1.2.1): the same over minutes instead of one, where swings in streams count fully: long maps of streams with short breaks between them rate highest.
/// </summary>
public readonly record struct Effort(double Sustained, double Seconds, double Streams = 0);

/// <summary>How long and how hard a map keeps the arms busy. v4.1 rates the hardest parts, not how long they last.</summary>
public static class StaminaAnalyzer
{
    /// <summary>Each swing tires, and a minute's rest takes about two thirds of it away. A short burst hardly counts, a long stream fully.</summary>
    const double Memory = 60;
    /// <summary>
    /// From PPv1.2.1, what the whole song asks: four minutes' rest take two thirds of it away, so a break of a few seconds between two streams
    /// hardly lets the arms rest, and a longer song keeps adding up where Memory has long stopped growing.
    /// </summary>
    const double Long = 240;
    /// <summary>A stream: swings at most this far apart (4 a second or more, both hands together), for StreamLength seconds or more.</summary>
    public const double StreamGap = 0.25, StreamLength = 2;
    /// <summary>What a swing outside a stream counts for Streams, against 1 inside one.</summary>
    const double Outside = 0.5;

    public static Effort Measure(IReadOnlyList<SwingData> swings, double timescale = 1) =>
        Measure(swings.Select(s => s.Cubes[0].Seconds / timescale).ToList());

    /// <summary>The same from the song seconds of the swings, at the speed they are played.</summary>
    public static Effort Measure(List<double> seconds)
    {
        if (seconds.Count == 0) return default;
        var times = seconds.Order().ToList();
        var inStream = Streams(times);
        double load = 0, peak = 0, along = 0, most = 0, before = times[0];
        for (int i = 0; i < times.Count; i++)
        {
            double time = times[i];
            load = load * Math.Exp(-(time - before) / Memory) + 1 / Memory;
            along = along * Math.Exp(-(time - before) / Long) + (inStream[i] ? 1 : Outside) / Long;
            peak = Math.Max(peak, load);
            most = Math.Max(most, along);
            before = time;
        }
        return new(peak, times[^1] - times[0], most);
    }

    /// <summary>Which swings (in order of time) are part of a stream.</summary>
    internal static bool[] Streams(List<double> times)
    {
        var inside = new bool[times.Count];
        for (int start = 0, end = 0; start < times.Count; start = end + 1)
        {
            for (end = start; end + 1 < times.Count && times[end + 1] - times[end] <= StreamGap; end++) { }
            if (times[end] - times[start] >= StreamLength) Array.Fill(inside, true, start, end - start + 1);
        }
        return inside;
    }

    /// <summary>A guess from what is known without the map's files, until they are measured again.</summary>
    public static Effort Guess(int notes, double seconds, double timescale)
    {
        if (notes <= 0 || seconds <= 0) return default;
        seconds /= timescale;
        // The factor is from 48 ranked maps: busy parts and stacks about cancel out (the Calibrate tool prints how far this is off).
        // Without the swings nobody knows the streams: half of the swings are taken to be in one
        double rate = notes / seconds * 1.04;
        return new(rate * (1 - Math.Exp(-seconds / Memory)), seconds * 0.95, rate * (1 + Outside) / 2 * (1 - Math.Exp(-seconds / Long)));
    }
}
