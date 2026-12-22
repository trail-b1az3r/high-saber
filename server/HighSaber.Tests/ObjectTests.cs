using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Ratings;
using Parser.Map.Difficulty.V3.Grid;
using static HighSaber.Tests.NoodleTests;

namespace HighSaber.Tests;

public sealed class ObjectTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("objects").FullName;
    public void Dispose() => Directory.Delete(root, true);

    // 120 bpm: a beat is half a second. The notes are on beats 4 to 63
    SpeedRating Rating(object[]? bombs = null, object[]? walls = null, object[]? arcs = null, IEnumerable<JsonObject>? notes = null, bool noodle = false) =>
        Rate(MapIn(root, notes ?? Plain(), noodle, bombs: bombs, walls: walls, arcs: arcs)).Ratings["none"];
    static object Wall(double beat, int x, int y, double beats, int width, int height, object? custom = null) => new { b = beat, x, y, d = beats, w = width, h = height, customData = custom ?? new { } };
    static object Arc(double beat, int x, int color, int way, double end, int endX, int endWay) => new { b = beat, c = color, x, y = 0, d = way, mu = 1, tb = end, tx = endX, ty = 0, tc = endWay, tmu = 1, m = 0 };
    static Wall Box(int x, int y, int width, int height, double seconds = 1) => new() { x = x, y = y, Width = width, Height = height, DurationInSeconds = (float)seconds };
    static (double, double, double) Parts(SpeedRating r) => (r.Pass, r.Tech, r.Acc);

    [Theory]
    [InlineData(0, 0, 1, 5, 1.0, WallKind.Decor)] // beside the player
    [InlineData(-3, 0, 3, 5, 1.0, WallKind.Decor)]
    [InlineData(1, 0, 1, 5, 1.0, WallKind.Obstacle)] // dodge
    [InlineData(0, 0, 3, 5, 1.0, WallKind.Obstacle)] // room on the right
    [InlineData(0, 2, 4, 3, 1.0, WallKind.Duck)]
    [InlineData(0, 0, 4, 1, 0.2, WallKind.Low)]
    [InlineData(1, 0, 1, 1, 0.2, WallKind.Decor)] // only one lane is low: a step aside will do
    [InlineData(0, 0, 4, 5, 1.0, WallKind.Inside)]
    [InlineData(0, 0, 4, 5, 0.05, WallKind.Decor)] // a flash
    public void Walls_are_told_apart(int x, int y, int width, int height, double seconds, WallKind kind) =>
        Assert.Equal(kind, ObjectAnalyzer.KindOf(Box(x, y, width, height, seconds)));

    [Fact]
    public void Decor_and_fake_walls_change_nothing_and_ducks_count_most()
    {
        var plain = Rating();
        double With(int x, int y, int width, int height, double beats = 1) => Rating(walls: [.. Enumerable.Range(0, 14).Select(i => Wall(4 + i * 4, x, y, beats, width, height))]).Pass;
        var decor = Rating(walls: [.. Enumerable.Range(0, 100).Select(i => Wall(4 + i * 0.5, i % 2 == 0 ? 0 : 3, 0, 1, 1, 5))]);
        Assert.Equal((Parts(plain), 100), (Parts(decor), decor.Objects.WallDecor));
        var fake = Rating(noodle: true, walls: [.. Enumerable.Range(0, 14).Select(i => Wall(4 + i * 4, 0, 2, 1, 4, 3, new { uninteractable = true }))]);
        Assert.Equal((Parts(plain), 0), (Parts(fake), fake.Objects.Ducks));
        double dodge = With(1, 0, 1, 5), jump = With(0, 0, 4, 1, 0.4), duck = With(0, 2, 4, 3);
        Assert.True(plain.Pass < dodge && dodge < jump && jump < duck, $"plain {plain.Pass} dodge {dodge} jump {jump} duck {duck}");
        // The engine rates standing in a wall as a dodge, so it has to get those and nothing that is only to look at
        List<Wall> kept = ObjectAnalyzer.Walls([Box(0, 0, 4, 5), Box(0, 2, 4, 3), Box(1, 0, 1, 5), Box(0, 0, 4, 1), Box(0, 0, 1, 5)]);
        Assert.Equal([WallKind.Inside, WallKind.Duck, WallKind.Obstacle], kept.Select(ObjectAnalyzer.KindOf));
    }

    [Fact]
    public void Low_walls_are_jumps_only_when_a_jump_gets_over_them()
    {
        var jumps = Rating(walls: [Wall(10, 0, 0, 0.4, 4, 1), Wall(20, 1, 0, 0.4, 2, 2)]);
        Assert.Equal((2, 0), (jumps.Objects.Jumps, jumps.Objects.WallDecor));
        var plain = Rating();
        Assert.True(jumps.Pass > plain.Pass);
        Assert.Equal(plain.Tech, jumps.Tech);
        // One long, or many in a row: a floor
        var floor = Rating(walls: [Wall(5, 0, 0, 20, 4, 1), .. Enumerable.Range(0, 40).Select(i => Wall(30 + i * 0.5, 0, 0, 0.5, 4, 1))]);
        Assert.Equal((0, 41), (floor.Objects.Jumps, floor.Objects.WallDecor));
        Assert.Equal(Parts(plain), Parts(floor));
    }

    /// <summary>The left hand cuts only down, once in two beats. Bombs between send it back.</summary>
    static IEnumerable<JsonObject> OneWay(int way) => Enumerable.Range(0, 30).Select(i => Note(4 + i * 2, 1, 0, way));

    [Fact]
    public void Bombs_are_resets_obstacles_or_decor()
    {
        object[] Row(int y) => [.. Enumerable.Range(0, 29).SelectMany(i => new object[] { new { b = 5 + i * 2, x = 1, y }, new { b = 5 + i * 2, x = 2, y } })];
        var bottom = Rating(Row(0), notes: OneWay(1)).Objects;
        Assert.Equal((29, 0, 0, 0), (bottom.BottomResets, bottom.TopResets, bottom.BombObstacles, bottom.BombDecor));
        var top = Rating(Row(2), notes: OneWay(0)).Objects;
        Assert.Equal((0, 29), (top.BottomResets, top.TopResets));

        var plain = Rating();
        // Beside every note, at the same time
        var beside = Rating([.. Plain().Select(n => new { b = (double)n["b"]!, x = (int)n["x"]! == 1 ? 0 : 3, y = 0 })]);
        Assert.Equal(60, beside.Objects.BombObstacles);
        // Against the engine's own numbers: its parity AI reads bombs too, and changes its mind on a map this small
        Assert.Equal((1.03, 1.10, 1.05), (beside.Objects.Pass, beside.Objects.Tech, beside.Objects.Acc));
        Assert.True(beside.Acc > plain.Acc);
        var decor = Rating([.. Enumerable.Range(0, 50).Select(i => new { b = 70.0 + i, x = i % 4, y = 1 })]);
        Assert.Equal((Parts(plain), 50), (Parts(decor), decor.Objects.BombDecor));
    }

    [Fact]
    public void A_note_on_an_arc_is_worth_seven_eighths_unless_the_arc_says_otherwise()
    {
        var plain = Rating();
        // Down on beat 4, up on beat 6: with the flow, a second long
        var usual = Rating(arcs: [Arc(4, 1, 0, 1, 6, 1, 0)]);
        Assert.Equal(2, usual.Objects.ArcNotes);
        Assert.Equal(0.875, usual.Objects.ArcWorth, 6);
        Assert.Equal((60 - 2 * 0.125) / 60, usual.Objects.Acc, 6);
        Assert.Equal(plain.Acc * usual.Objects.Acc, usual.Acc, 4);
        Assert.True(usual.Stars < plain.Stars);
        double Worth(object[] arcs, IEnumerable<JsonObject>? notes = null) => Rating(arcs: arcs, notes: notes).Objects.ArcWorth;
        // Every left hand note between two arcs, but for the ends
        Assert.InRange(Worth([.. Enumerable.Range(0, 29).Select(i => Arc(4 + i * 2, 1, 0, i % 2 == 0 ? 1 : 0, 6 + i * 2, 1, i % 2 == 0 ? 0 : 1))]), 0.85, 0.86);
        // Two seconds long; too fast to use; back along the arc
        Assert.Equal(0.85, Worth([Arc(4, 1, 0, 1, 8, 1, 1)], OneWayPairs(4)), 6);
        Assert.Equal(0.95, Worth([Arc(4, 1, 0, 1, 4.3, 1, 0)], OneWayPairs(0.3)), 6);
        Assert.Equal(0.975, Worth([Arc(4, 1, 0, 1, 6, 1, 1)], OneWay(1)), 6);
        // On no note: decoration
        var loose = Rating(arcs: [Arc(4.5, 3, 0, 1, 5.5, 3, 0)]);
        Assert.Equal((Parts(plain), 0), (Parts(loose), loose.Objects.ArcNotes));
    }

    /// <summary>Down and up, so far apart.</summary>
    static IEnumerable<JsonObject> OneWayPairs(double gap) => Enumerable.Range(0, 30).Select(i => Note(4 + i / 2 * 10 + i % 2 * gap, 1, 0, i % 2 == 0 ? 1 : 0));

    [Fact]
    public void Formula_changes_keep_what_the_objects_do()
    {
        var made = Rating(arcs: [Arc(4, 1, 0, 1, 6, 1, 0)], walls: [Wall(10, 0, 0, 0.4, 4, 1)]);
        var stored = JsonSerializer.Deserialize<Dictionary<string, SpeedRating>>(JsonSerializer.Serialize(new Dictionary<string, SpeedRating> { ["none"] = made }))!;
        var again = PpV1.Refresh(stored, 60, 40)["none"];
        Assert.Equal(made.Objects, again.Objects);
        Assert.Equal(made.Stars, again.Stars, 4);
    }
}
