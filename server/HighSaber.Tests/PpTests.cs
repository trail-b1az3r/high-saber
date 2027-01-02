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
    public void A_typical_map_keeps_its_v41_base_and_applies_the_tech_boost()
    {
        var rating = PpV1.Adjust(Map, Typical);
        Assert.Equal((5, 6.3, 9), (Math.Round(rating.Pass, 3), Math.Round(rating.Tech, 3), Math.Round(rating.Acc, 3)));
        Assert.Equal(7.879, rating.BaseStars, 3);
        Assert.Equal(7.908, rating.Stars, 3);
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
        Assert.Equal(type, MapTypes.Of(new() { Pass = pass, Tech = tech, Acc = acc }));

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

    [Theory]
    [InlineData(6, 10.35, 9, "rattlesnake")]
    [InlineData(6, 10.36, 9, "cobra")]
    [InlineData(1, 1, 6.23, "penguin")]
    [InlineData(1, 1, 6.24, "seal")]
    [InlineData(6.84, 3, 9, "snail")]
    [InlineData(6.85, 3, 9, "turtle")]
    [InlineData(8.35, 3, 9, "rabbit")]
    [InlineData(9.35, 3, 9, "cheetah")]
    public void Each_type_has_an_icon_for_how_hard_it_is(double pass, double tech, double acc, string icon)
    {
        var rating = new SpeedRating { Pass = pass, Tech = tech, Acc = acc };
        Assert.Equal(icon, Assert.Single(MapTypes.Signs(rating)).Icon);
        // Long and tiring wins over all of them
        Assert.Equal("camel", MapTypes.Signs(rating with { Sustained = 8, Seconds = 240 })[0].Icon);
        Assert.Equal(icon, MapTypes.Signs(rating with { Sustained = 8, Seconds = 239 })[0].Icon);
    }

    [Fact]
    public void Other_signs_come_after_the_type()
    {
        var rating = new SpeedRating { Pass = 7, Tech = 3, Acc = 9, Patterns = new(0, 0, 0, 0, 0.08), Objects = new() { BottomResets = 10, TopResets = 9, Ducks = 3 } };
        Assert.Equal(["turtle", "linear", "bombs", "fitbeat"], MapTypes.Signs(rating).Select(s => s.Icon));
        Assert.Equal(["turtle"], MapTypes.Signs(rating with { Patterns = new(0, 0, 0, 0, 0.07), Objects = new() { BottomResets = 18, Ducks = 2 } }).Select(s => s.Icon));
    }

    [Fact]
    public void Stamina_keeps_growing_but_ever_slower()
    {
        double[] at = [.. new double[] { 0, 5, 10, 15, 20 }.Select(PpV1.StaminaRating)];
        Assert.Equal(0, at[0]);
        for (int i = 1; i < at.Length; i++) Assert.InRange(at[i], at[i - 1] + 0.1, PpV1.Highest);
        for (int i = 2; i < at.Length; i++) Assert.True(at[i] - at[i - 1] < at[i - 1] - at[i - 2]);
    }

    /// <summary>Swings at a steady rate per second for a number of seconds, then a break, as often as asked.</summary>
    static List<double> Swings(double rate, double seconds, double rest = 0, int times = 1) =>
        [.. Enumerable.Range(0, times).SelectMany(t => Enumerable.Range(0, (int)(rate * seconds)).Select(i => t * (seconds + rest) + i / rate))];

    static double Stamina(List<double> swings) => PpV1.StaminaRating(PpV1.Tiring(StaminaAnalyzer.Measure(swings)));

    [Fact]
    public void From_1_2_1_a_longer_song_of_streams_is_more_tiring()
    {
        // The most tiring minute is about the same after two minutes, but the streams keep adding up
        var two = StaminaAnalyzer.Measure(Swings(8, 120));
        var four = StaminaAnalyzer.Measure(Swings(8, 240));
        Assert.InRange(four.Sustained / two.Sustained, 1, 1.2);
        Assert.True(four.Streams > two.Streams * 1.5);
        Assert.True(Stamina(Swings(8, 240)) > Stamina(Swings(8, 120)) + 0.5);
        Assert.Equal("1.2", PpV1.Release);
    }

    [Fact]
    public void From_1_2_1_short_breaks_between_streams_tire_more_than_long_ones()
    {
        double Short = Stamina(Swings(8, 10, rest: 2, times: 12)), Long = Stamina(Swings(8, 10, rest: 15, times: 12));
        Assert.True(Short > Long);
        // The same swings, but too far apart to be a stream, count less over the song
        var streams = StaminaAnalyzer.Measure(Swings(4, 180));
        var apart = StaminaAnalyzer.Measure(Swings(3.5, 180));
        Assert.True(streams.Streams > apart.Streams * 1.5);
        // Bursts shorter than two seconds are no streams
        Assert.DoesNotContain(true, StaminaAnalyzer.Streams(Swings(8, 1.5, rest: 1, times: 20)));
        Assert.All(StaminaAnalyzer.Streams(Swings(8, 3)), inside => Assert.True(inside));
    }

    [Fact]
    public void Stamina_of_1_2_1_never_takes_away_from_1_2()
    {
        foreach (var swings in new[] { Swings(2, 60), Swings(8, 30), Swings(8, 10, 5, 10), Swings(12, 300) })
        {
            var effort = StaminaAnalyzer.Measure(swings);
            Assert.True(PpV1.StaminaRating(PpV1.Tiring(effort)) >= PpV1.StaminaRating(effort.Sustained));
        }
    }
}
