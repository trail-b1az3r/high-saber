using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Maps;
using Microsoft.Extensions.Logging.Abstractions;

namespace HighSaber.Tests;

public sealed class NoodleTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("noodle").FullName;
    public void Dispose() => Directory.Delete(root, true);

    internal static JsonObject Note(double beat, int x, int color, int direction, object? custom = null, bool old = false)
    {
        var note = old ? new JsonObject { ["_time"] = beat, ["_lineIndex"] = x, ["_lineLayer"] = 0, ["_type"] = color, ["_cutDirection"] = direction }
            : new JsonObject { ["b"] = beat, ["x"] = x, ["y"] = 0, ["c"] = color, ["d"] = direction, ["a"] = 0 };
        if (custom != null) note[old ? "_customData" : "customData"] = JsonSerializer.SerializeToNode(custom);
        return note;
    }

    /// <summary>Both hands by turns, up and down: 60 plain notes, one a beat at 120 bpm.</summary>
    internal static List<JsonObject> Plain(bool old = false) => [.. Enumerable.Range(0, 60).Select(i => Note(4 + i, i % 2 == 0 ? 1 : 2, i % 2, i / 2 % 2 == 0 ? 1 : 0, old: old))];

    string Map(IEnumerable<JsonObject> notes, bool noodle = true, bool old = false, object? custom = null) => MapIn(root, notes, noodle, old, custom);

    internal static string MapIn(string root, IEnumerable<JsonObject> notes, bool noodle = false, bool old = false, object? custom = null, object[]? bombs = null, object[]? walls = null, object[]? arcs = null)
    {
        static JsonNode List(object[]? things) => JsonSerializer.SerializeToNode(things ?? [])!;
        string folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var difficulty = new { _difficulty = "Expert", _difficultyRank = 7, _beatmapFilename = "Expert.dat", _noteJumpMovementSpeed = 14, _noteJumpStartBeatOffset = 0, _customData = new { _requirements = noodle ? new[] { "Noodle Extensions" } : [] } };
        File.WriteAllText(Path.Combine(folder, "Info.dat"), JsonSerializer.Serialize(new { _version = "2.0.0", _songName = "Test", _beatsPerMinute = 120, _songFilename = "song.egg", _difficultyBeatmapSets = new[] { new { _beatmapCharacteristicName = "Standard", _difficultyBeatmaps = new[] { difficulty } } } }));
        var list = new JsonArray([.. notes]);
        var map = old ? new JsonObject { ["_version"] = "2.6.0", ["_notes"] = list, ["_obstacles"] = new JsonArray(), ["_events"] = new JsonArray(), ["_customData"] = JsonSerializer.SerializeToNode(custom) }
            : new JsonObject { ["version"] = "3.2.0", ["bpmEvents"] = new JsonArray(), ["rotationEvents"] = new JsonArray(), ["colorNotes"] = list, ["bombNotes"] = List(bombs), ["obstacles"] = List(walls), ["sliders"] = List(arcs), ["burstSliders"] = new JsonArray(), ["basicBeatmapEvents"] = new JsonArray(), ["colorBoostBeatmapEvents"] = new JsonArray(), ["customData"] = JsonSerializer.SerializeToNode(custom) };
        File.WriteAllText(Path.Combine(folder, "Expert.dat"), map.ToJsonString());
        return folder;
    }

    internal static RatedMap Rate(string folder) => new MapRater(NullLoggerFactory.Instance).Rate(folder, "Standard", "Expert")!;
    static string Ratings(RatedMap map) => JsonSerializer.Serialize(map.Ratings);
    static NoodleNotes.Loaded Load(string folder) => NoodleNotes.Load(folder, "Standard", "Expert")!;

    [Fact]
    public void Fake_notes_change_neither_the_stars_nor_the_possible_score()
    {
        var plain = Rate(Map(Plain(true), old: true));
        var fakes = Enumerable.Range(0, 400).Select(i => Note(4 + i * 0.1, i % 4, i % 2, i % 8, new { _fake = true, _interactable = false }, true));
        var decorated = Rate(Map(Plain(true).Concat(fakes).OrderBy(n => (double)n["_time"]!), old: true));
        Assert.Equal((plain.MaxScore, plain.Notes), (decorated.MaxScore, decorated.Notes));
        Assert.Equal(Ratings(plain), Ratings(decorated));
    }

    [Fact]
    public void Notes_nobody_can_touch_count_for_the_score_but_not_for_the_stars()
    {
        var plain = Rate(Map(Plain()));
        object[] decor =
        [
            new { uninteractable = true }, new { animation = new { interactable = new[] { new[] { 0, 0 } } } }, new { track = "ghost" },
            new { coordinates = new[] { -20, 1 } }, new { coordinates = new[] { 0, 9 } }, new { animation = new { offsetPosition = "away" } },
        ];
        var events = new { customEvents = new[] { new { b = 0, t = "AnimateTrack", d = new { track = "ghost", duration = 0, interactable = new[] { 0 } } } }, pointDefinitions = new { away = new[] { new[] { 0.0, 0, 0, 0 }, [30.0, 0, 0, 0.4] } } };
        for (int kind = 0; kind < decor.Length; kind++)
        {
            var made = Rate(Map(Plain().Concat(Enumerable.Range(0, 200).Select(i => Note(4 + i * 0.1, i % 4, i % 2, i % 8, decor[kind]))), custom: events));
            Assert.Equal(260, made.Notes);
            Assert.True(made.MaxScore > plain.MaxScore);
            Assert.True(Ratings(plain) == Ratings(made), $"kind {kind}");
        }
    }

    [Fact]
    public void Notes_that_move_with_the_player_or_come_back_are_kept()
    {
        var far = Enumerable.Range(0, 30).Select(i => Note(4 + i, 1, 0, i % 2, new { coordinates = new[] { 40, 1 } }));
        Assert.Equal(30, Load(Map(far, custom: new { customEvents = new[] { new { b = 0, t = "AssignPlayerToTrack", d = new { track = "p" } } } })).Cut.Data.Notes.Count);
        // Starts far away, is at its place when the player cuts it
        var arriving = Enumerable.Range(0, 30).Select(i => Note(4 + i, 1, 0, i % 2, new { animation = new { offsetPosition = new[] { new[] { 50.0, 0, 0, 0 }, [0.0, 0, 0, 0.4] } } }));
        Assert.Equal(30, Load(Map(arriving)).Cut.Data.Notes.Count);
        // Can't be touched only until beat 10
        var later = new { customEvents = new[] { new { b = 0, t = "AnimateTrack", d = new { track = "t", interactable = new[] { 0 } } }, new { b = 10, t = "AnimateTrack", d = new { track = "t", interactable = new[] { 1 } } } } };
        Assert.Equal(24, Load(Map(Enumerable.Range(0, 30).Select(i => Note(4 + i, 1, 0, i % 2, new { track = "t" })), custom: later)).Cut.Data.Notes.Count);
    }

    [Fact]
    public void A_trail_of_notes_is_one_swing_and_real_streams_stay()
    {
        // 100 notes a second, all down, for a second
        var trail = Enumerable.Range(0, 100).Select(i => Note(4 + i * 0.02, 1, 0, 1, new { coordinates = new[] { -1, 1 - i * 0.01 } }));
        var loaded = Load(Map(trail));
        Assert.Equal(100, loaded.Scored.Data.Notes.Count);
        Assert.InRange(loaded.Cut.Data.Notes.Count, 1, 2);
        // Up and down with one hand, ten times a second
        Assert.Equal(40, Load(Map(Enumerable.Range(0, 40).Select(i => Note(4 + i * 0.2, 1, 0, i % 2)))).Cut.Data.Notes.Count);
        // A stack and a slider are kept whole
        Assert.Equal(4, Load(Map([Note(4, 0, 0, 1), Note(4, 1, 0, 1), Note(6, 3, 1, 2), Note(6.05, 2, 1, 2)])).Cut.Data.Notes.Count);
    }

    [Fact]
    public void Notes_are_rated_where_noodle_puts_them()
    {
        var note = Load(Map([Note(4, 0, 0, 1, new { coordinates = new[] { 0.9, 2.2 } })])).Cut.Data.Notes.Single();
        Assert.Equal((3, 2), (note.x, note.y));
        // v2: 90 degrees from down against the clock is right
        var turned = Load(Map([Note(4, 0, 0, 2, new { _position = new[] { -1, 1 }, _cutDirection = 92 }, true)], old: true)).Cut.Data.Notes.Single();
        Assert.Equal((1, 1, 3), (turned.x, turned.y, turned.CutDirection));
    }

    [Fact]
    public void Plain_noodle_maps_rate_like_maps_without_it_and_others_are_left_alone()
    {
        string without = Map(Plain(), noodle: false);
        Assert.Null(NoodleNotes.Load(without, "Standard", "Expert"));
        Assert.Equal(Ratings(Rate(without)), Ratings(Rate(Map(Plain()))));
    }

    [Fact]
    public void The_same_map_always_gets_the_same_ratings()
    {
        string noodle = Map(Plain().Concat(Enumerable.Range(0, 300).Select(i => Note(4 + i * 0.03, i % 4, i % 2, i % 9, new { coordinates = new[] { i % 5 - 2.5, i % 3 } })))), plain = Map(Plain(), noodle: false);
        foreach (string folder in new[] { noodle, plain })
        {
            string first = Ratings(Rate(folder));
            Assert.All(ParallelEnumerable.Range(0, 12).WithDegreeOfParallelism(4).Select(_ => Ratings(Rate(folder))).ToList(), r => Assert.Equal(first, r));
        }
    }
}
