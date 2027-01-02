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
    /// <summary>v4.1's own ratings. The formula can be applied to them again without the map (0: rated before they were kept).</summary>
    public double BasePass { get; init; }
    public double BaseTech { get; init; }
    public double BaseAcc { get; init; }
    /// <summary>Swings per second at the map's most tiring moment, and its length in seconds at this speed.</summary>
    public double Sustained { get; init; }
    public double Seconds { get; init; }
    /// <summary>From PPv1.2.1: swings per second over minutes, streams counting fully (StaminaAnalyzer). 0: measured before, or not measured.</summary>
    public double Streams { get; init; }
    /// <summary>0 to 15.</summary>
    public double Stamina { get; init; }
    public double Reading { get; init; }
    /// <summary>How much there is to take in at once, as ReadingAnalyzer counts it.</summary>
    public double Load { get; init; }
    public PatternProfile Patterns { get; init; } = new(0, 0, 0, 0, 0);
    public PatternAdjustment Adjustment { get; init; } = new(0, 0, 0);
    public ObjectProfile Objects { get; init; } = ObjectProfile.None;
    /// <summary>Accuracy curve as x, y pairs from 100% down.</summary>
    public List<float[]> Curve { get; init; } = [];

    public MapRatings ToRatings() => new((float)Acc, (float)Pass, (float)Tech, [.. Curve.Select(p => new Vector2(p[0], p[1]))], (float)PredictedAcc);
}

/// <summary>Total is the sum of the five.</summary>
public sealed record ScorePp(double Total, double Pass, double Acc, double Tech, double Stamina = 0, double Reading = 0)
{
    public ScorePp Times(double factor) => new(Total * factor, Pass * factor, Acc * factor, Tech * factor, Stamina * factor, Reading * factor);
}

/// <summary>
/// HighSaber PPv1.2: BeatLeader's v4.1 ratings moved a little by the map's patterns, then v4.1's own star and pp formula. From 1.2, an arc is valued by its own shape (ObjectAnalyzer).
/// Stamina and reading then add pp of their own. They never take any away, and they don't change the stars.
/// From 1.2.1, stamina also counts how long the song is and its streams with short breaks between them (StaminaAnalyzer). Players still see it as 1.2.
/// </summary>
public static class PpV1
{
    /// <summary>Goes up when what is stored of a map changes: every map is fetched and measured again, in the background.</summary>
    public const int MeasureVersion = 10;
    /// <summary>Goes up when only the numbers here change: all maps and scores are worked out again from what is stored, within seconds.</summary>
    public const int FormulaVersion = 12;
    /// <summary>What players call this version. A new name is marked in the pp graph from the day it first runs.</summary>
    public const string Release = "1.2";
    /// <summary>The version it really is. Players are shown Release, and no new name is marked for it.</summary>
    public const string Internal = "1.2.1";
    public const double Highest = 15;
    /// <summary>What a map with the highest stamina or reading rating adds to the pp of a score.</summary>
    public const double StaminaBonus = 0.145, ReadingBonus = 0.08;
    /// <summary>What is left of the pp when No Fail saved the run.</summary>
    /// <summary>Every tech rating is this much higher, so maps that are mostly tech gain most.</summary>
    public const double TechBoost = 1.05;
    /// <summary>The most an accuracy map gains for cuts that don't flow straight back and forth.</summary>
    public const double PrecisionBonus = 0.04;
    public const double NoFailShare = 0.1;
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

    /// <summary>For a map whose patterns nobody has measured: nothing is added or taken away.</summary>
    public static PatternProfile Typical { get; } = new(Reference[0].Typical, Reference[1].Typical, Reference[2].Typical, Reference[3].Typical, Reference[4].Typical);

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

    /// <summary>
    /// 5 swings per second, kept up: 7.5, 10: 11.3, 15: 13.1. PPv0.1 stopped at 10, so the hardest 6% of the maps were all the same,
    /// and fast maps gained more over the others of their stars than they do now.
    /// </summary>
    public static double StaminaRating(double sustained) => Highest * (1 - Math.Exp(-Math.Max(0, sustained) / 7.2));
    /// <summary>From 1.2.1: what StaminaRating is given. The streams over minutes add half of their swings per second to the most tiring minute.</summary>
    public const double StreamShare = 0.5;
    public static double Tiring(Effort effort) => effort.Sustained + StreamShare * effort.Streams;
    /// <summary>A load of 2: 1.2, 4: 4.2, 7: 9.5, 10: 13.0. Easy reading earns next to nothing.</summary>
    public static double ReadingRating(double load) => Highest * (1 - Math.Exp(-Math.Pow(Math.Max(0, load) / 7, 2)));

    public static double TimescaleOf(string speed) => speed switch { "SS" => 0.85, "FS" => 1.2, "SF" => 1.5, _ => 1 };

    /// <summary>The formula of today, on ratings that were stored earlier.</summary>
    public static Dictionary<string, SpeedRating> Refresh(IReadOnlyDictionary<string, SpeedRating> ratings, int notes, double songSeconds) =>
        ratings.ToDictionary(r => r.Key, r =>
        {
            var old = r.Value;
            // Before v4.1's ratings were kept: take the patterns' share out again
            MapRatings v41;
            if (old.BasePass > 0) v41 = new((float)old.BaseAcc, (float)old.BasePass, (float)old.BaseTech);
            else
            {
                // Older rows stored only the adjusted ratings. Undo every layer before applying today's
                // formula again, or TechBoost (and object/precision multipliers) compound on each refresh.
                double pass = old.Pass / ((1 + old.Adjustment.Pass) * old.Objects.Pass);
                double tech = old.Tech / ((1 + old.Adjustment.Tech) * old.Objects.Tech * TechBoost);
                double acc = old.Acc / ((1 + old.Adjustment.Acc) * old.Objects.Acc);
                for (int i = 0; i < 8; i++)
                    acc = old.Acc / ((1 + old.Adjustment.Acc) * old.Objects.Acc * Precision(new((float)acc, (float)pass, (float)tech), old.Patterns));
                v41 = new((float)acc, (float)pass, (float)tech);
            }
            var curve = old.Curve.Select(p => new Vector2(p[0], p[1])).ToList();
            var effort = old.Seconds > 0 ? new Effort(old.Sustained, old.Seconds, old.Streams) : StaminaAnalyzer.Guess(notes, songSeconds, TimescaleOf(r.Key));
            // A guess isn't stored, so a measurement can still be told apart
            var load = old.Load > 0 ? old.Load : ReadingAnalyzer.Guess(notes, songSeconds, TimescaleOf(r.Key));
            var made = Adjust(v41 with { Curve = curve, PredictedAcc = (float)old.PredictedAcc }, old.Patterns, effort, old.Objects, load);
            return old.Seconds > 0 ? made : made with { Sustained = 0, Seconds = 0, Streams = 0 };
        });

    public static SpeedRating Adjust(MapRatings v41, PatternProfile patterns, Effort effort = default, ObjectProfile? objects = null, double load = 0)
    {
        objects ??= ObjectProfile.None;
        var move = Adjustment(patterns);
        var made = new SpeedRating
        {
            Pass = v41.PassRating * (1 + move.Pass) * objects.Pass,
            Tech = v41.TechRating * (1 + move.Tech) * objects.Tech * TechBoost,
            Acc = v41.AccRating * (1 + move.Acc) * objects.Acc * Precision(v41, patterns),
            PredictedAcc = v41.PredictedAcc,
            BaseStars = PpCalculator.ToStars(v41),
            BasePass = v41.PassRating, BaseTech = v41.TechRating, BaseAcc = v41.AccRating,
            Sustained = effort.Sustained, Seconds = effort.Seconds, Streams = effort.Streams,
            Stamina = StaminaRating(Tiring(effort)), Reading = ReadingRating(load), Load = load,
            Patterns = patterns,
            Adjustment = move,
            Objects = objects,
            Curve = v41.Curve?.Select(p => new[] { p.X, p.Y }).ToList() ?? [],
        };
        return made with { Stars = PpCalculator.ToStars(made.ToRatings()) };
    }

    /// <summary>Little to pass beside the accuracy makes an accuracy map. There, awkward angles are what tells a hard one from an easy one.</summary>
    static double Precision(MapRatings v41, PatternProfile patterns)
    {
        double leaning = Math.Clamp((0.5 - v41.PassRating / Math.Max(v41.AccRating, 0.01)) / 0.2, 0, 1);
        return 1 + PrecisionBonus * leaning * Math.Clamp(patterns.Angles / 0.3, 0, 1);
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
        // The mod writes NF only when the energy ran out. v4.1 would then give nothing
        var list = modifiers.Split(',', StringSplitOptions.TrimEntries);
        if (list.Contains("NF"))
        {
            return Score(accuracy, string.Join(',', list.Where(m => m != "NF")), ratings).Times(NoFailShare);
        }
        string speed = SpeedOf(modifiers);
        // v4.1 gives nothing for the harder modifiers, and takes half for small notes
        MapRatings? speedRatings = speed != "none" && ratings.TryGetValue(speed, out var rated) ? rated.ToRatings() : null;
        var (pp, _, pass, acc, tech) = PpCalculator.ScorePp((float)accuracy, string.Join(',', list.Except(ModifierBonus.Names)), nomod.ToRatings(), speedRatings, speedRatings != null);
        if (pp <= 0) return new(0, 0, 0, 0);
        var played = speedRatings != null ? ratings[speed] : nomod;
        double stamina = pp * StaminaBonus * played.Stamina / Highest, reading = pp * ReadingBonus * played.Reading / Highest;
        // Pro Mode and Strict Angles add to acc pp, Disappearing Arrows to reading pp. Only the others (GN, SC) raise the whole score
        double accMore = acc * ModifierBonus.Together(list.Where(m => m is "PM" or "SA"), played);
        double readingMore = reading * ModifierBonus.Together(list.Where(m => m is "DA"), played);
        return new ScorePp(pp + stamina + reading + accMore + readingMore, pass, acc + accMore, tech, stamina, reading + readingMore)
            .Times(1 + ModifierBonus.Together(list.Where(m => m is not ("PM" or "SA" or "DA")), played));
    }

    /// <summary>
    /// The ratings of the map as it is with these modifiers. A changed speed has ratings of its own. The other modifiers don't change the map, so only
    /// the stars go up or down, by as much as the pp: stars are what a 96% run is worth.
    /// </summary>
    public static SpeedRating? With(string modifiers, IReadOnlyDictionary<string, SpeedRating> ratings)
    {
        // Whether No Fail is needed only shows at the end
        var list = modifiers.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(m => m != "NF").ToList();
        string speed = SpeedOf(modifiers);
        if (!ratings.TryGetValue(speed, out var played)) (speed, played) = ("none", ratings.GetValueOrDefault("none"));
        if (played == null) return null;
        double plain = Score(PpCalculator.StarAccuracy, speed == "none" ? "" : speed, ratings).Total;
        return plain > 0 ? played with { Stars = Math.Round(played.Stars * Score(PpCalculator.StarAccuracy, string.Join(',', list), ratings).Total / plain, 3) } : played;
    }

    /// <summary>What the harder modifiers of a run added to its pp, 0.4 being 40%. Measured on a 96% run.</summary>
    public static double BonusOf(string modifiers, IReadOnlyDictionary<string, SpeedRating> ratings)
    {
        var list = modifiers.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        double plain = Score(PpCalculator.StarAccuracy, string.Join(',', list.Except(ModifierBonus.Names)), ratings).Total;
        return plain > 0 ? Score(PpCalculator.StarAccuracy, modifiers, ratings).Total / plain - 1 : 0;
    }

    public const int CurveSteps = 1000;

    /// <summary>pp at 0%, 0.1%, … 100% with these modifiers, so the headset can show it during a run without knowing the formula.</summary>
    public static double[] PpCurve(string modifiers, IReadOnlyDictionary<string, SpeedRating> ratings) =>
        [.. Enumerable.Range(0, CurveSteps + 1).Select(i => Math.Round(Score(i / (double)CurveSteps, modifiers, ratings).Total, 3))];

    public static double PlayerTotal(IEnumerable<double> pps) =>
        pps.Where(p => p > 0).OrderDescending().Select((p, i) => p * Math.Pow(Weight, i)).Sum();
}
