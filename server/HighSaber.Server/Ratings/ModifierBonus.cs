namespace HighSaber.Server.Ratings;

/// <summary>
/// What playing with a harder modifier adds to the pp of a score. BeatLeader gives a fixed share for each. Here it follows from the map: hiding notes
/// costs more the busier and less regular a map is, and precise cuts cost more the faster it goes. The same map and modifiers always give the same.
/// </summary>
public static class ModifierBonus
{
    /// <summary>On a map that is typical in every way. The harder and easier ones go from <see cref="Least"/> to <see cref="Most"/> times this.</summary>
    static readonly Dictionary<string, (double Typical, double Memory)> Kinds = new()
    {
        // Memory: how much of it is about remembering notes. The rest is about precise cuts
        ["GN"] = (0.40, 1), // ghost notes
        ["PM"] = (0.35, 0.1), // pro mode
        ["DA"] = (0.325, 1), // disappearing arrows
        ["SC"] = (0.25, 0.25), // small notes
        ["SA"] = (0.10, 0), // strict angles
    };

    public const double Least = 0.5, Most = 1.4;
    /// <summary>Several at once overlap: the second largest counts half, the third a quarter.</summary>
    public const double Overlap = 0.5;

    public static IEnumerable<string> Names => Kinds.Keys;

    // The medians of 900 ranked maps taken evenly over the star range, and about one spread of each
    const double Swings = 4.8, Rhythm = 0.35, RhythmSpread = 0.14, Repetition = 0.045, RepetitionSpread = 0.06, Crossover = 0.006, CrossoverSpread = 0.034;

    static double Off(double value, double typical, double spread) => Math.Clamp((value - typical) / spread, -1.5, 1.5);

    /// <summary>Twice the swings per second need 1.3 times the attention. Unknown for maps that wait to be measured again.</summary>
    static double Busy(SpeedRating map) => map.Sustained > 0 ? Math.Pow(map.Sustained / Swings, 0.35) : 1;

    /// <summary>How hard this map is to play from memory, 1 being typical.</summary>
    public static double Memory(SpeedRating map) => Math.Clamp(Busy(map) * (1 + 0.12 * Off(map.Patterns.Rhythm, Rhythm, RhythmSpread) - 0.08 * Off(map.Patterns.Repetition, Repetition, RepetitionSpread)
        + 0.05 * Off(map.Patterns.Crossover, Crossover, CrossoverSpread) + 0.05 * Off(map.Patterns.Vision, 0, 0.02)), Least, Most);

    /// <summary>How hard it is to cut precisely on this map, 1 being typical. Tech asks for odd angles.</summary>
    public static double Precision(SpeedRating map) => Math.Clamp(Math.Sqrt(Busy(map)) * (0.85 + 0.3 * Math.Clamp(map.Tech / Math.Max(map.Acc, 0.01), 0, 1)), Least, Most);

    /// <summary>What one modifier adds, 0.4 being 40%. 0 for those that make a map easier or only faster.</summary>
    public static double Of(string modifier, SpeedRating map) =>
        Kinds.TryGetValue(modifier, out var kind) ? Math.Round(kind.Typical * (kind.Memory * Memory(map) + (1 - kind.Memory) * Precision(map)), 3) : 0;

    /// <summary>What all modifiers of a score add together.</summary>
    public static double Together(IEnumerable<string> modifiers, SpeedRating map) =>
        modifiers.Distinct().Select(m => Of(m, map)).Where(b => b > 0).OrderDescending().Select((b, i) => b * Math.Pow(Overlap, i)).Sum();
}
