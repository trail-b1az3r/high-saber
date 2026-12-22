using System.Numerics;
using HighSaber.Server.Ratings;
using RatingAPI.Pp;

namespace HighSaber.Tests;

public class PpTests
{
    // What the median ranked map measures
    static readonly PatternProfile Typical = new(0.003, 0.362, 0, 0.327, 0.051);
    static readonly MapRatings Map = new(9, 5, 6, null, 0.975f);

    [Fact]
    public void A_typical_map_keeps_its_v41_rating()
    {
        var rating = PpV1.Adjust(Map, Typical);
        Assert.Equal((5, 6, 9), (Math.Round(rating.Pass, 3), Math.Round(rating.Tech, 3), Math.Round(rating.Acc, 3)));
        Assert.Equal(rating.BaseStars, rating.Stars, 3);
    }

    [Fact]
    public void Each_pattern_moves_its_own_ratings()
    {
        static (int, int, int) Signs(PatternProfile p) => PpV1.Adjustment(p) is var a ? (Math.Sign(Math.Round(a.Pass, 9)), Math.Sign(Math.Round(a.Tech, 9)), Math.Sign(Math.Round(a.Acc, 9))) : default;
        Assert.Equal((1, 1, 0), Signs(Typical with { Crossover = 0.02 }));
        Assert.Equal((0, 1, 1), Signs(Typical with { Rhythm = 0.5 }));
        Assert.Equal((0, 0, 1), Signs(Typical with { Vision = 0.01 }));
        Assert.Equal((1, 0, 0), Signs(Typical with { Endurance = 0.5 }));
        Assert.Equal((0, -1, 0), Signs(Typical with { Repetition = 0.1 }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void No_map_moves_past_the_limits(double share)
    {
        var move = PpV1.Adjustment(new(share, share, share, share, share));
        Assert.InRange(move.Pass, -PpV1.PassLimit, PpV1.PassLimit);
        Assert.InRange(move.Tech, -PpV1.TechLimit, PpV1.TechLimit);
        Assert.InRange(move.Acc, -PpV1.AccLimit, PpV1.AccLimit);
    }

    [Fact]
    public void Pp_grows_with_accuracy_and_speed_and_no_fail_leaves_a_tenth()
    {
        var ratings = new Dictionary<string, SpeedRating> { ["none"] = PpV1.Adjust(Map, Typical), ["FS"] = PpV1.Adjust(Map with { PassRating = 7, AccRating = 10 }, Typical) };
        double at90 = PpV1.Score(0.9, "", ratings).Total, at97 = PpV1.Score(0.97, "", ratings).Total;
        Assert.True(0 < at90 && at90 < at97);
        Assert.True(PpV1.Score(0.97, "FS", ratings).Total > at97);
        Assert.Equal(at97 * 0.1, PpV1.Score(0.97, "NF", ratings).Total, 6);
        Assert.Equal(PpV1.Score(0.97, "FS", ratings).Total * 0.1, PpV1.Score(0.97, "FS,NF", ratings).Total, 6);
        Assert.Equal(0, PpV1.Score(0.97, "", new Dictionary<string, SpeedRating>()).Total);
    }

    [Fact]
    public void A_players_total_counts_the_best_first() => Assert.Equal(200 + 100 * 0.965, PpV1.PlayerTotal([100, 200, 0]), 6);

    [Theory]
    // Pass, tech and acc as the maps of each label have them on average
    [InlineData(1.6, 2.4, 5.4, "acc")]
    [InlineData(6.3, 8.0, 11.5, "tech")]
    [InlineData(5.3, 4.6, 9.3, "speed")]
    [InlineData(10.9, 5.1, 12.8, "speed")]
    [InlineData(0, 0, 0, "acc")]
    public void A_map_is_tech_speed_or_acc(double pass, double tech, double acc, string type) =>
        Assert.Equal(type, PpV1.TypeOf(new() { Pass = pass, Tech = tech, Acc = acc }));

    [Theory]
    [InlineData(5, 20, 0)]
    [InlineData(6, 20, 1)]
    [InlineData(8, 300, 3)]
    [InlineData(50, 19, 0)]
    [InlineData(300, 20, 100)]
    public void Long_pauses_after_the_fifth_cost_one_percent_each(int pauses, long seconds, int percent)
    {
        var replay = Fixtures.Replay(change: r =>
        {
            for (int i = 0; i < pauses; i++) r.pauses.Add(new() { duration = seconds, time = 10 });
            // Before the first note and after the last one nothing counts
            for (int i = 0; i < 9; i++) r.pauses.Add(new() { duration = 60, time = i % 2 == 0 ? 0 : 1000 });
        });
        Assert.Equal(percent, PausePenalty.Percent(replay));
        Assert.Equal((100 - percent) * 9000, PausePenalty.Apply(900000, percent));
        Assert.Equal(1_287_000_000, PausePenalty.Apply(1_300_000_000, 1));
    }
}
