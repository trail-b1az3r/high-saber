using HighSaber.Server.Maps;
using HighSaber.Server.Scores;
using ReplayDecoder;

namespace HighSaber.Tests;

/// <summary>What the pages of a map and of a play show beyond the score.</summary>
public sealed class SheetTests
{
    [Theory]
    // As the game shows them in its settings: 4 beats halved until they fit into 18 metres, a quarter at least
    [InlineData(16, 120, 0, 32)]
    [InlineData(18, 178, 0, 24.27)]
    [InlineData(20, 200, -.5, 18)]
    [InlineData(20, 200, -9, 3)]
    [InlineData(0, 120, 0, 0)]
    public void Jump_distance_is_the_games(double njs, double bpm, double offset, double meters) => Assert.Equal(meters, MapSheet.JumpDistanceOf(njs, bpm, offset), 2);

    [Fact]
    public void A_run_is_split_by_place_hand_and_points()
    {
        var replay = Fixtures.Replay(result: i => i == 4 ? NoteEventType.miss : i == 5 ? NoteEventType.bad : NoteEventType.good, change: r =>
        {
            // The first note, of the left hand, barely touches
            r.notes[0].noteCutInfo.cutDistanceToCenter = .3f;
            r.notes[0].noteCutInfo.cutNormal = new(0, 0, -.5f);
            r.notes[0].noteCutInfo.timeDeviation = -.02f;
        });
        var (read, _) = ReplayReader.Read(Fixtures.Bsor(replay));
        var sheet = RunSheet.Of(read);
        Assert.Equal(Fixtures.Notes - 2, sheet.Counts.Sum());
        Assert.Equal([1, 2, 5, 6], Enumerable.Range(0, 12).Where(i => sheet.Counts[i] > 0));
        Assert.Equal((99, 99), (sheet.Middle[0].Count, sheet.Middle[1].Count));
        Assert.Equal((0, 0), (sheet.Outer[0].Count, sheet.Crossed[1].Count));
        Assert.Equal((1, .5, .02), (sheet.Points[0][0].Count, sheet.Points[0][0].TimeDependence, sheet.Points[0][0].Timing));
        Assert.Equal((98, 99), (sheet.Points[0][14].Count, sheet.Points[1][14].Count));
        Assert.Equal(114, sheet.Averages[2]);
    }

    [Theory]
    [InlineData("Oculus Quest3S", "Quest 3S")]
    [InlineData("Meta Quest 3", "Quest 3")]
    [InlineData("Quest", "Quest")]
    [InlineData("Valve Index", "Valve Index")]
    [InlineData("Head Tracking - OpenXR", "PC VR headset")]
    [InlineData("Some new one", "Some new one")]
    [InlineData("", "")]
    public void Headsets_have_their_names(string raw, string name) => Assert.Equal(name, Gear.Headset(raw));

    [Fact]
    public async Task The_page_of_a_map_and_of_a_play_get_everything()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var sent = await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()))));
        string path = $"/api/leaderboard/{Fixtures.Hash}/Standard/Expert";
        var got = await App.Json(await ann.GetAsync(path + "/sheet"));
        var sheet = got["sheet"]!;
        Assert.Equal((0, 0, "3.2.0"), ((int)sheet["walls"]!, (int)sheet["arcs"]!, (string?)sheet["format"]));
        Assert.Equal(28, (double)sheet["jumpDistance"]!, 2);
        var graph = sheet["graph"]!;
        Assert.InRange((double)graph["pass"]!.AsArray().Where(v => (double)v! > 0).Average(v => (double)v!)!, .98, 1.02);
        Assert.All(graph["predicted"]!.AsArray(), v => Assert.InRange((double)v!, .8, 1));
        Assert.True((double)got["at96"]!["total"]! > 0);

        var plain = (await App.Json(await ann.GetAsync(path + "/curve")))["pp"]!.AsArray();
        var harder = (await App.Json(await ann.GetAsync(path + "/curve?modifiers=GN,PM")))["pp"]!.AsArray();
        Assert.Equal(81, plain.Count);
        Assert.True((double)harder[72]! > (double)plain[72]!);
        Assert.Equal("Ann", (string?)(await App.Json(await ann.GetAsync(path + "/graph"))).AsArray().Single()!["player"]);

        var play = await App.Json(await ann.GetAsync($"/api/scores/{(long)sent["id"]!}"));
        Assert.Equal(("Quest 3", 1), ((string?)play["more"]!["headset"], (int)play["more"]!["around"]!["total"]!));
        Assert.Equal(12, play["sheet"]!["counts"]!.AsArray().Count);
    }
}
