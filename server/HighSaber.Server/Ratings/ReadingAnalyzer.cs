using Analyzer.BeatmapScanner.Data;

namespace HighSaber.Server.Ratings;

/// <summary>
/// How much there is to take in: the moments with notes that come within the next 0.6 seconds, at the busier places of the map,
/// and more when notes hide each other, hands cross or notes approach fast.
/// </summary>
public static class ReadingAnalyzer
{
    const double Ahead = 0.6, Together = 0.02, TypicalNjs = 16;

    public static double Measure(IReadOnlyList<SwingData> swings, PatternProfile patterns, double njs, double timescale = 1)
    {
        var times = new List<double>();
        foreach (double time in swings.SelectMany(s => s.Cubes).Select(c => c.Seconds / timescale).Order())
            if (times.Count == 0 || time - times[^1] > Together) times.Add(time);
        if (times.Count == 0) return 0;
        var seen = new int[times.Count];
        for (int i = 0, end = 0; i < times.Count; i++)
        {
            while (end < times.Count && times[end] - times[i] <= Ahead) end++;
            seen[i] = end - i;
        }
        Array.Sort(seen);
        double speed = njs > 0 ? Math.Clamp(njs * timescale / TypicalNjs, 0.8, 1.4) : 1;
        return seen[(int)((seen.Length - 1) * 0.9)] * (1 + 3 * patterns.Vision + 2 * patterns.Crossover) * speed;
    }

    /// <summary>For a map that hasn't been measured: from its notes and length alone.</summary>
    public static double Guess(int notes, double seconds, double timescale) => notes > 0 && seconds > 0 ? notes / (seconds / timescale) * Ahead * 1.5 : 0;
}
