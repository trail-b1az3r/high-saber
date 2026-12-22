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
}
