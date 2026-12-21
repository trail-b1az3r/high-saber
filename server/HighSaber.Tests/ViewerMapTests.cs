using System.IO.Compression;
using System.Text.Json.Nodes;
using HighSaber.Server.Maps;
using HighSaber.Server.Viewer;

namespace HighSaber.Tests;

public sealed class ViewerMapTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("highsaber").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    const string V2 = """
        { "_version": "2.1.0", "_beatsPerMinute": 60, "_songName": "Song", "_songFilename": "song.egg", "_coverImageFilename": "../secret.png", "_environmentName": "NiceEnvironment",
          "_difficultyBeatmapSets": [ { "_beatmapCharacteristicName": "Standard", "_difficultyBeatmaps": [
            { "_difficulty": "Easy", "_beatmapFilename": "easy.dat" },
            { "_difficulty": "Hard", "_beatmapFilename": "map.dat", "_noteJumpMovementSpeed": 16, "_noteJumpStartBeatOffset": 0.5, "_beatmapColorSchemeIdx": 0, "_customData": { "_warnings": ["x"] } } ] } ],
          "_colorSchemes": [] }
        """;

    Dictionary<string, string> Pack(string info, string map, Dictionary<string, float[]>? played = null)
    {
        foreach (var (name, text) in new[] { ("Info.dat", info), ("map.dat", map), ("easy.dat", "{}"), ("lights.dat", "{}"), ("song.egg", "ogg"), ("audio.dat", "{}") }) File.WriteAllText(Path.Combine(folder, name), text);
        using var stream = new MemoryStream();
        Assert.True(ViewerMap.Write(stream, folder, "Standard", "Hard", MapSceneReader.Read(folder, "Standard", "Hard")!, played ?? []));
        using var zip = new ZipArchive(stream);
        return zip.Entries.ToDictionary(e => e.FullName, e => { using var reader = new StreamReader(e.Open()); return reader.ReadToEnd(); });
    }

    [Fact]
    public void Keeps_the_map_and_puts_in_the_played_colours()
    {
        const string map = """{ "_version": "2.0.0", "_notes": [], "_obstacles": [], "_events": [ { "_time": 1, "_type": 1, "_value": 5 } ] }""";
        string outside = Path.Combine(Path.GetDirectoryName(folder)!, "secret.png");
        File.WriteAllText(outside, "x");
        Dictionary<string, string> files;
        try { files = Pack(V2, map, new() { ["left"] = [1, .5f, 0], ["wall"] = [0, 0, 1] }); } finally { File.Delete(outside); }
        Assert.Equal(["Info.dat", "map.dat", "song.egg"], files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(map, files["map.dat"]);
        var set = JsonNode.Parse(files["Info.dat"])!["_difficultyBeatmapSets"]!.AsArray().Single()!;
        var hard = set["_difficultyBeatmaps"]!.AsArray().Single()!;
        Assert.Equal("Hard", (string?)hard["_difficulty"]);
        Assert.Equal(-1, (int)hard["_beatmapColorSchemeIdx"]!);
        Assert.Equal("""{"_warnings":["x"],"_colorLeft":{"r":1,"g":0.5,"b":0},"_obstacleColor":{"r":0,"g":0,"b":1}}""", hard["_customData"]!.ToJsonString());
    }

    [Fact]
    public void Keeps_v4_files_and_their_names()
    {
        var files = Pack("""
            { "version": "4.0.0", "song": { "title": "Song", "author": "A" }, "audio": { "songFilename": "song.egg", "audioDataFilename": "audio.dat", "bpm": 120 }, "environmentNames": ["NiceEnvironment"],
              "difficultyBeatmaps": [ { "characteristic": "Standard", "difficulty": "Hard", "beatmapDataFilename": "map.dat", "lightshowDataFilename": "lights.dat", "noteJumpMovementSpeed": 16 } ] }
            """, """{ "version": "4.0.0", "colorNotes": [], "colorNotesData": [] }""", new() { ["right"] = [0, 1, 0] });
        Assert.Equal(["Info.dat", "audio.dat", "lights.dat", "map.dat", "song.egg"], files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("""{"colorRight":{"r":0,"g":1,"b":0}}""", JsonNode.Parse(files["Info.dat"])!["difficultyBeatmaps"]![0]!["customData"]!.ToJsonString());
    }

    [Fact]
    public void Turns_light_groups_into_lights_ArcViewer_knows()
    {
        var files = Pack(V2, """
            { "version": "3.3.0", "bpmEvents": [ { "b": 0, "m": 60 }, { "b": 2, "m": 120 } ],
              "colorNotes": [ { "b": 4, "x": 1, "y": 2, "c": 1, "d": 3, "a": 15 } ],
              "obstacles": [ { "b": 4, "d": 2, "x": 0, "y": 0, "w": 1, "h": 5 } ],
              "lightColorEventBoxGroups": [
                { "b": 2, "g": 3, "e": [ { "f": { "f": 1, "p": 1, "t": 0, "r": 0 }, "w": 0, "d": 1, "r": 0, "t": 1, "b": 0,
                  "e": [ { "b": 0, "c": 1, "s": 0.8, "i": 0, "f": 0 }, { "b": 2, "c": 0, "s": 0.5, "i": 1, "f": 0 } ] } ] },
                { "b": 2, "g": 9, "e": [ { "f": { "f": 1, "p": 1, "t": 0, "r": 0 }, "w": 0, "d": 1, "r": 0, "t": 1, "b": 0, "e": [ { "b": 0, "c": 2, "s": 1, "i": 0, "f": 2 }, { "b": 2, "c": 2, "s": 0, "i": 0, "f": 0 } ] } ] } ] }
            """);
        Assert.Equal(["Difficulty.dat", "Info.dat", "song.egg"], files.Keys.Order(StringComparer.Ordinal));
        var info = JsonNode.Parse(files["Info.dat"])!;
        Assert.Equal((GroupLights.Stage, 60d), ((string?)info["_environmentName"], (double)info["_beatsPerMinute"]!));
        var map = JsonNode.Parse(files["Difficulty.dat"])!;
        // Beat 4 is after 3 seconds: beat 3 when the tempo never changes
        Assert.Equal((3d, 1, 2, 1, 3, 15), map["colorNotes"]!.AsArray().Select(n => ((double)n!["b"]!, (int)n["x"]!, (int)n["y"]!, (int)n["c"]!, (int)n["d"]!, (int)n["a"]!)).Single());
        Assert.Equal((3d, 1d), map["obstacles"]!.AsArray().Select(n => ((double)n!["b"]!, (double)n["d"]!)).Single());
        var lights = map["basicBeatmapEvents"]!.AsArray().Select(e => (B: (double)e!["b"]!, Type: (int)e["et"]!, Value: (int)e["i"]!, F: Math.Round((double)e["f"]!, 2), Ids: e["customData"]!["lightID"]!.AsArray().Count)).ToList();
        // The first group: blue on, then a move to red, on every light of its place
        Assert.Equal([(2, 4, 1, .8, 16), (3, 4, 8, .5, 16)], lights.Where(e => e.Type == 4));
        // The second flashes until it goes out
        var second = lights.Where(e => e.Type == 1).ToList();
        Assert.All(second, e => Assert.Equal((9, 40), (e.Value, e.Ids)));
        Assert.Equal(second.Select((_, i) => i % 2 == 0 ? 1d : 0d).SkipLast(1), second.Select(e => e.F).SkipLast(1));
        Assert.Equal((3d, 0d), (second[^1].B, second[^1].F));
        Assert.True(second.Count > 2);
    }
}
