using Analyzer.BeatmapScanner.Data;

namespace HighSaber.Server.Ratings;

/// <summary>Share of the map's swings (0 to 1) that show each pattern.</summary>
public sealed record PatternProfile(double Crossover, double Rhythm, double Vision, double Endurance, double Repetition, double Angles = 0)
{
    public static readonly string[] Names = ["crossover", "rhythm", "vision", "endurance", "repetition"];
    public double[] Values => [Crossover, Rhythm, Vision, Endurance, Repetition];
}

/// <summary>
/// Patterns BeatLeader v4.1 doesn't score directly, read from its own swing list (parity, sliders and stacks already resolved).
/// Resets, linear swings, angle strain, sliders and walls are left out: v4.1 counts those.
/// </summary>
public static class PatternAnalyzer
{
    const double RhythmChange = 1.4, LongestRhythmGap = 1.0, VisionGap = 0.35, EnduranceWindow = 10, EnduranceLevel = 0.75, OffFlow = 40;

    public static PatternProfile Measure(IReadOnlyList<SwingData> swings, double timescale = 1)
    {
        if (swings.Count == 0) return new(0, 0, 0, 0, 0);
        var ordered = swings.OrderBy(s => s.Cubes[0].Seconds).ToList();
        int crossover = 0, rhythm = 0, repetition = 0, angles = 0;
        foreach (var hand in ordered.GroupBy(s => s.Cubes[0].Type))
        {
            var list = hand.ToList();
            int farLane = hand.Key == 0 ? 3 : 0;
            for (int i = 0; i < list.Count; i++)
            {
                var head = list[i].Cubes[0];
                if (head.X == farLane) crossover++;
                // A cut that doesn't come straight back from the one before
                if (i > 0 && (head.Seconds - list[i - 1].Cubes[0].Seconds) / timescale < LongestRhythmGap && AngleBetween(list[i].Direction, list[i - 1].Direction) < 180 - OffFlow) angles++;
                if (i < 2) continue;
                double before = (list[i - 1].Cubes[0].Seconds - list[i - 2].Cubes[0].Seconds) / timescale;
                double now = (head.Seconds - list[i - 1].Cubes[0].Seconds) / timescale;
                if (before > 0 && now > 0 && Math.Max(before, now) < LongestRhythmGap && Math.Max(before / now, now / before) > RhythmChange) rhythm++;
                var same = list[i - 2].Cubes[0];
                if (same.X == head.X && same.Y == head.Y && AngleBetween(list[i].Direction, list[i - 2].Direction) < 1) repetition++;
            }
        }
        double count = ordered.Count;
        return new(crossover / count, rhythm / count, Vision(ordered, timescale), Endurance(ordered, timescale), repetition / count, angles / count);
    }

    // A note in the two middle lanes at eye height hides what follows it in the same place
    static double Vision(List<SwingData> ordered, double timescale)
    {
        var notes = ordered.SelectMany(s => s.Cubes).OrderBy(c => c.Seconds).ToList();
        int hidden = 0;
        for (int i = 1; i < notes.Count; i++)
        {
            for (int j = i - 1; j >= 0; j--)
            {
                double gap = (notes[i].Seconds - notes[j].Seconds) / timescale;
                if (gap > VisionGap) break;
                if (gap <= 0.01 || notes[j].Y != 1 || notes[j].X is not (1 or 2)) continue;
                if (notes[i].X == notes[j].X && notes[i].Y <= 1) { hidden++; break; }
            }
        }
        return notes.Count > 0 ? hidden / (double)notes.Count : 0;
    }

    // Share of the map's 10 s windows with at least 75% of its busiest window's swings
    static double Endurance(List<SwingData> ordered, double timescale)
    {
        double start = ordered[0].Cubes[0].Seconds, length = (ordered[^1].Cubes[0].Seconds - start) / timescale;
        int windows = (int)Math.Ceiling(length / EnduranceWindow);
        if (windows < 3) return 0;
        var counts = new int[windows];
        foreach (var s in ordered) counts[Math.Min(windows - 1, (int)((s.Cubes[0].Seconds - start) / timescale / EnduranceWindow))]++;
        double peak = counts.Max();
        // Longer maps ask more: full weight from 3 minutes
        return counts.Count(c => c >= peak * EnduranceLevel) / (double)windows * Math.Min(1, length / 180);
    }

    static double AngleBetween(double a, double b)
    {
        double d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }
}
