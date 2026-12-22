using Analyzer.BeatmapScanner.Data;

namespace HighSaber.Server.Ratings;

/// <summary>Sustained: swings per second the map asks for at its most tiring moment, both hands together. Seconds: from the first swing to the last.</summary>
public readonly record struct Effort(double Sustained, double Seconds);

/// <summary>How long and how hard a map keeps the arms busy. v4.1 rates the hardest parts, not how long they last.</summary>
public static class StaminaAnalyzer
{
    /// <summary>Each swing tires, and a minute's rest takes about two thirds of it away. A short burst hardly counts, a long stream fully.</summary>
    const double Memory = 60;

    public static Effort Measure(IReadOnlyList<SwingData> swings, double timescale = 1)
    {
        if (swings.Count == 0) return default;
        var times = swings.Select(s => s.Cubes[0].Seconds / timescale).Order().ToList();
        double load = 0, peak = 0, before = times[0];
        foreach (double time in times)
        {
            load = load * Math.Exp(-(time - before) / Memory) + 1 / Memory;
            peak = Math.Max(peak, load);
            before = time;
        }
        return new(peak, times[^1] - times[0]);
    }

    /// <summary>A guess from what is known without the map's files, until they are measured again.</summary>
    public static Effort Guess(int notes, double seconds, double timescale)
    {
        if (notes <= 0 || seconds <= 0) return default;
        seconds /= timescale;
        // The factor is from 48 ranked maps: busy parts and stacks about cancel out (the Calibrate tool prints how far this is off)
        return new(notes / seconds * 1.04 * (1 - Math.Exp(-seconds / Memory)), seconds * 0.95);
    }
}
