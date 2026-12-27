using System.Text.Json.Nodes;
using HighSaber.Server.Ratings;
using Parser.Map.Difficulty.V3.Grid;
using static HighSaber.Tests.NoodleTests;

namespace HighSaber.Tests;

public sealed class PoodleTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("poodles").FullName;
    public void Dispose() => Directory.Delete(root, true);

    static Note At(double seconds, int color = 0, int x = 1, int y = 0) => new() { Seconds = (float)seconds, Color = color, x = x, y = y, CutDirection = 8 };
    static int Kept(IEnumerable<Note> notes) => Poodles.Thin([.. notes]).Count;

    [Fact]
    public void A_poodle_counts_as_eight_notes_at_most()
    {
        List<Note> one = [.. Enumerable.Range(0, 80).Select(i => At(1 + i * .026))];
        var kept = Poodles.Thin(one);
        Assert.Equal((8, one[0], one[^1]), (kept.Count, kept[0], kept[^1]));
        // A short one is a single swing
        Assert.Equal(1, Kept(one.Take(9)));
        // Two notes at each moment are no more
        Assert.Equal(8, Kept(one.SelectMany(n => new[] { n, At(n.Seconds, 0, 2) })));
        // Each hand and each poodle has its own eight
        Assert.Equal(16, Kept(one.Concat(Enumerable.Range(0, 80).Select(i => At(1 + i * .026, 1)))));
        Assert.Equal(16, Kept(one.Concat(Enumerable.Range(0, 80).Select(i => At(9 + i * .026)))));
    }

    [Fact]
    public void Streams_inlines_sliders_and_stacks_keep_all_their_notes()
    {
        void Same(IEnumerable<Note> some) { List<Note> notes = [.. some]; Assert.Same(notes, Poodles.Thin(notes)); }
        // A stream at 400 bpm, and one hand twice as fast as it at 200
        Same(Enumerable.Range(0, 600).Select(i => At(i * 60 / 400.0 / 4, i % 2)));
        Same(Enumerable.Range(0, 300).Select(i => At(i * 60 / 200.0 / 4)));
        // Two and three behind each other, again and again
        Same(Enumerable.Range(0, 200).Select(i => At(i / 2 * .2 + i % 2 * .03)));
        Same(Enumerable.Range(0, 300).Select(i => At(i / 3 * .15 + i % 3 * .02)));
        // Three stacks of three in one swing
        Same(Enumerable.Range(0, 90).Select(i => At(i / 9 * .4 + i % 9 / 3 * .015, 0, i % 3, i / 3 % 3)));
    }

    [Fact]
    public void Poodles_give_no_stars_but_the_score_counts_them()
    {
        // 120 bpm: a beat is half a second
        var plain = Rate(MapIn(root, Plain()));
        var many = Rate(MapIn(root, Plain().Concat(Enumerable.Range(0, 200).Select(i => Note(70 + i * .05, 1, 0, 8)))));
        var few = Rate(MapIn(root, Plain().Concat(new[] { 0, 28, 57, 85, 114, 142, 171, 199 }.Select(i => Note(70 + i * .05, 1, 0, 8)))));
        Assert.Equal((plain.Notes + 200, plain.Notes + 8), (many.Notes, few.Notes));
        Assert.True(many.MaxScore > few.MaxScore);
        Assert.Equal(few.Ratings["none"].Stars, many.Ratings["none"].Stars, 1);
    }
}
