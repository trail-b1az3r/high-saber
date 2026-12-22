using System.Numerics;
using RatingAPI.Pp;

namespace HighSaber.Server.Ratings;

/// <summary>What the pattern layer does to each rating: 0.03 is +3%.</summary>
public sealed record PatternAdjustment(double Pass, double Tech, double Acc);

/// <summary>A map's ratings for one speed (none, SS, FS or SF).</summary>
public sealed record SpeedRating
{
    public double Stars { get; init; }
    public double Pass { get; init; }
    public double Tech { get; init; }
    public double Acc { get; init; }
    public double PredictedAcc { get; init; }
    /// <summary>BeatLeader v4.1's stars, before the patterns.</summary>
    public double BaseStars { get; init; }
    public PatternProfile Patterns { get; init; } = new(0, 0, 0, 0, 0);
    public PatternAdjustment Adjustment { get; init; } = new(0, 0, 0);
    /// <summary>Accuracy curve as x, y pairs from 100% down.</summary>
    public List<float[]> Curve { get; init; } = [];

    public MapRatings ToRatings() => new((float)Acc, (float)Pass, (float)Tech, [.. Curve.Select(p => new Vector2(p[0], p[1]))], (float)PredictedAcc);
}

public sealed record ScorePp(double Total, double Pass, double Acc, double Tech);

/// <summary>
/// HighSaber PPv1: BeatLeader's v4.1 ratings moved a little by the map's patterns, then v4.1's own star and pp formula.
/// </summary>
public static class PpV1
{
    public const int Version = 1;
    public const double PassLimit = 0.08, TechLimit = 0.08, AccLimit = 0.05;
    /// <summary>Each score of a player counts this much of the one above it (as BeatLeader).</summary>
    public const double Weight = 0.965;

    /// <summary>
    /// Median and spread of each share over 48 BeatLeader ranked maps taken evenly over the star range (the Calibrate tool
    /// prints them): a map at the median isn't moved. Ranked maps hardly ever hide notes, so vision's spread is a floor.
    /// </summary>
    static readonly (double Typical, double Spread)[] Reference =
    [
        (0.003, 0.010), // crossover
        (0.362, 0.118), // rhythm
        (0, 0.005), // vision
        (0.327, 0.156), // endurance
        (0.051, 0.033), // repetition
    ];

    // How far one spread above typical moves each rating
    static readonly double[] PassWeights = [0.010, 0, 0, 0.020, 0];
    static readonly double[] TechWeights = [0.020, 0.015, 0, 0, -0.015];
    static readonly double[] AccWeights = [0, 0.010, 0.015, 0, 0];

    public static PatternAdjustment Adjustment(PatternProfile patterns)
    {
        // Each pattern counts up to 2.5 spreads, so one odd section can't use the whole limit
        var values = patterns.Values.Select((v, i) => Math.Clamp((v - Reference[i].Typical) / Reference[i].Spread, -2.5, 2.5)).ToArray();
        double Sum(double[] weights, double limit) => Math.Clamp(values.Zip(weights, (v, w) => v * w).Sum(), -limit, limit);
        return new(Sum(PassWeights, PassLimit), Sum(TechWeights, TechLimit), Sum(AccWeights, AccLimit));
    }

    public static SpeedRating Adjust(MapRatings v41, PatternProfile patterns)
    {
        var move = Adjustment(patterns);
        var made = new SpeedRating
        {
            Pass = v41.PassRating * (1 + move.Pass),
            Tech = v41.TechRating * (1 + move.Tech),
            Acc = v41.AccRating * (1 + move.Acc),
            PredictedAcc = v41.PredictedAcc,
            BaseStars = PpCalculator.ToStars(v41),
            Patterns = patterns,
            Adjustment = move,
            Curve = v41.Curve?.Select(p => new[] { p.X, p.Y }).ToList() ?? [],
        };
        return made with { Stars = PpCalculator.ToStars(made.ToRatings()) };
    }

    /// <summary>Which speed's ratings a modifier list uses.</summary>
    public static string SpeedOf(string modifiers)
    {
        var list = modifiers.Split(',', StringSplitOptions.TrimEntries);
        return list.Contains("SF") ? "SF" : list.Contains("FS") ? "FS" : list.Contains("SS") ? "SS" : "none";
    }

    public static ScorePp Score(double accuracy, string modifiers, IReadOnlyDictionary<string, SpeedRating> ratings)
    {
        if (!ratings.TryGetValue("none", out var nomod)) return new(0, 0, 0, 0);
        string speed = SpeedOf(modifiers);
        MapRatings? speedRatings = speed != "none" && ratings.TryGetValue(speed, out var rated) ? rated.ToRatings() : null;
        var (pp, _, pass, acc, tech) = PpCalculator.ScorePp((float)accuracy, modifiers, nomod.ToRatings(), speedRatings, speedRatings != null);
        return new(Math.Max(0, pp), pass, acc, tech);
    }

    public const int CurveSteps = 1000;

    /// <summary>pp at 0%, 0.1%, … 100% with these modifiers, so the headset can show it during a run without knowing the formula.</summary>
    public static double[] PpCurve(string modifiers, IReadOnlyDictionary<string, SpeedRating> ratings) =>
        [.. Enumerable.Range(0, CurveSteps + 1).Select(i => Math.Round(Score(i / (double)CurveSteps, modifiers, ratings).Total, 3))];

    public static double PlayerTotal(IEnumerable<double> pps) =>
        pps.Where(p => p > 0).OrderDescending().Select((p, i) => p * Math.Pow(Weight, i)).Sum();
}
