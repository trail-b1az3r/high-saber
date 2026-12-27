namespace HighSaber.Server.Ratings;

/// <summary>A sign for what a map asks for. Icon is the name of its picture, in wwwroot/types and in the mod.</summary>
public sealed record MapSign(string Icon, string Kind, string Name);

/// <summary>
/// What a map asks for most, and what else is special about it. The limits come from BeatLeader's 3,986 ranked maps that HighSaber has rated too:
/// people labelled those by hand. They were set on one half and tried on the other.
/// </summary>
public static class MapTypes
{
    // Asked for in BeatLeader's stars. Here they are in HighSaber's: a line through the maps close to each limit, rated by both
    /// <summary>BeatLeader's 9.75 tech.</summary>
    public const double Cobra = 10.36;
    /// <summary>BeatLeader's 6.75 and 8.24 pass. 9.25 is where half of its maps are called fast rather than medium.</summary>
    public const double Turtle = 6.85, Rabbit = 8.35, Cheetah = 9.35;
    /// <summary>BeatLeader's 6.25 acc.</summary>
    public const double Seal = 6.24;

    /// <summary>Swings per second kept up, and for how long, that make stamina the point of a map: the most tiring 6%.</summary>
    public const double Tiring = 8, Long = 240;

    /// <summary>Resets, and walls to duck under. Right for 92% and 71% of what they mark, and they find 87% and 74%.</summary>
    public const int Resets = 19, Ducks = 3;

    /// <summary>"tech", "speed", "acc" or "stamina". Every map needs accuracy, so what counts is how much passing and tech there is beside it.</summary>
    public static string Of(SpeedRating rating)
    {
        if (rating.Sustained >= Tiring && rating.Seconds >= Long) return "stamina";
        double acc = Math.Max(rating.Acc, 0.01), pass = rating.Pass / acc, tech = rating.Tech / acc;
        // Broken rhythm, crossed hands and awkward angles are tech too, also when the rating of the swings is modest
        var p = rating.Patterns;
        if (p.Angles > 0) tech *= 1 + Math.Clamp((p.Rhythm - 0.36) * 0.6 + p.Crossover * 3 + (p.Angles - 0.15) * 0.8, -0.1, 0.3);
        return tech > 0.57 && tech > pass * 0.55 ? "tech" : pass < 0.42 ? "acc" : "speed";
    }

    /// <summary>The same places over and over, hardly any angles. Right for 61% of what it marks, and it finds 42%.</summary>
    static bool Linear(SpeedRating r) => r.Tech < r.Acc * 0.6 && r.Pass >= r.Acc * 0.4 && r.Patterns.Repetition >= 0.08 && r.Patterns.Crossover <= 0.02;

    /// <summary>Its type first, then what else there is to it.</summary>
    public static List<MapSign> Signs(SpeedRating rating)
    {
        List<MapSign> signs = [Of(rating) switch
        {
            "stamina" => new("camel", "stamina", "Stamina"),
            "tech" => new(rating.Tech < Cobra ? "rattlesnake" : "cobra", "tech", "Tech"),
            "acc" => new(rating.Acc < Seal ? "penguin" : "seal", "acc", "Acc"),
            _ => new(rating.Pass < Turtle ? "snail" : rating.Pass < Rabbit ? "turtle" : rating.Pass < Cheetah ? "rabbit" : "cheetah", "speed", "Speed"),
        }];
        if (Linear(rating)) signs.Add(new("linear", "extra", "Linear"));
        if (rating.Objects.BottomResets + rating.Objects.TopResets >= Resets) signs.Add(new("bombs", "extra", "Bomb avoidance"));
        if (rating.Objects.Ducks >= Ducks) signs.Add(new("fitbeat", "extra", "Fitbeat"));
        return signs;
    }
}
