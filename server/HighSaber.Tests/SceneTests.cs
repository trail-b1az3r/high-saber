using HighSaber.Server.Maps;

namespace HighSaber.Tests;

public sealed class SceneTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("highsaber").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    MapScene Read(string map, string? info = null)
    {
        File.WriteAllText(Path.Combine(folder, "Info.dat"), info ?? """
            { "_version": "2.1.0", "_beatsPerMinute": 60, "_songFilename": "../secret.egg", "_environmentName": "TheFirst",
              "_environmentNames": ["Weave"], "_difficultyBeatmapSets": [ { "_beatmapCharacteristicName": "Standard", "_difficultyBeatmaps": [
                { "_difficulty": "Hard", "_beatmapFilename": "map.dat", "_noteJumpMovementSpeed": 16, "_environmentNameIdx": 0,
                  "_customData": { "_envColorLeft": { "r": 1, "g": 0.5, "b": 0 } } } ] } ] }
            """);
        File.WriteAllText(Path.Combine(folder, "map.dat"), map);
        return MapSceneReader.Read(folder, "Standard", "Hard")!;
    }

    [Fact]
    public void Reads_v2_lights_with_chroma_and_bpm_changes()
    {
        var scene = Read("""
            { "_version": "2.6.0", "_notes": [ { "_time": 4, "_lineIndex": 1, "_lineLayer": 2, "_type": 1, "_cutDirection": 0, "_customData": { "_color": [1, 0, 0] } },
                { "_time": 5, "_lineIndex": 0, "_lineLayer": 0, "_type": 3, "_cutDirection": 0 } ], "_obstacles": [],
              "_events": [ { "_time": 2, "_type": 100, "_value": 0, "_floatValue": 120 }, { "_time": 3, "_type": 5, "_value": 1 },
                { "_time": 4, "_type": 1, "_value": 5, "_floatValue": 0.5, "_customData": { "_color": [0.1, 0.2, 0.3, 1], "_lightID": 7,
                  "_lightGradient": { "_duration": 2, "_startColor": [1, 0, 0], "_endColor": [0, 0, 1], "_easing": "easeLinear" } } } ] }
            """);
        Assert.Equal("v2", scene.Lights.Format);
        Assert.Equal("Weave", scene.Lights.Environment);
        Assert.True(scene.Lights.Chroma);
        Assert.Equal([1, 0.5f, 0, 1], scene.Lights.Colors["envLeft"]);
        // 2 beats at 60 BPM, then 2 at 120
        var light = Assert.Single(scene.Lights.Basic);
        Assert.Equal((3f, 1, 5, 0.5f), (light.T, light.Type, light.Value, light.F));
        Assert.Equal([7], light.Ids!);
        Assert.Equal([0.1f, 0.2f, 0.3f, 1], light.Color!);
        Assert.Equal(1f, light.Gradient!.Duration);
        Assert.Equal(new BoostEvent(2.5f, true), Assert.Single(scene.Lights.Boost));
        Assert.Equal([1, 0, 0], Assert.Single(scene.Objects.Notes).Color!);
        Assert.Single(scene.Objects.Bombs);
    }

    [Fact]
    public void Reads_v3_groups_of_every_kind()
    {
        var scene = Read("""
            { "version": "3.3.0", "bpmEvents": [], "colorNotes": [ { "b": 1, "x": 0, "y": 0, "c": 0, "d": 1, "a": 15 } ],
              "lightColorEventBoxGroups": [ { "b": 2, "g": 3, "e": [ { "f": { "f": 2, "p": 1, "t": 2, "r": 1 }, "w": 1, "d": 1, "r": 0.5, "t": 1, "b": 1,
                "e": [ { "b": 0, "c": 1, "s": 0.8, "i": 0, "f": 4 }, { "b": 1, "c": 2, "s": 0, "i": 1, "f": 0 }, { "b": 2, "c": 0, "s": 0, "i": 2, "f": 0 } ] } ] } ],
              "lightRotationEventBoxGroups": [ { "b": 2, "g": 4, "e": [ { "f": {}, "w": 0, "d": 1, "s": 30, "t": 2, "b": 0, "a": 1, "r": 1, "l": [ { "b": 0, "p": 0, "e": 3, "l": 2, "r": 90, "o": 1 } ] } ] } ],
              "lightTranslationEventBoxGroups": [ { "b": 2, "g": 5, "e": [ { "f": {}, "a": 2, "l": [ { "b": 0.5, "p": 1, "e": 0, "t": 1.5 } ] } ] } ],
              "vfxEventBoxGroups": [ { "b": 3, "g": 6, "e": [ { "f": {}, "s": 2, "t": 1, "b": 1, "l": [1, 99] } ] } ],
              "_fxEventsCollection": { "_fl": [ { "b": 0, "v": 1 }, { "b": 1, "p": 0, "i": 1, "v": 100 } ], "_il": [] } }
            """);
        Assert.Equal(["color", "rotation", "translation", "fx"], scene.Lights.Groups.Select(g => g.Kind));
        var color = scene.Lights.Groups[0].Boxes[0];
        Assert.Equal((2, 1, 2, true), (color.Filter.Type, color.Filter.P0, color.Filter.P1, color.Filter.Reverse));
        Assert.Equal((1f, 0.5f, true), (color.Delay, color.Spread, color.SpreadFirst));
        Assert.Equal([(2f, -1, false), (3f, 0, false), (4f, -1, true)], color.Events.Select(e => (e.T, e.Ease, e.Extend)));
        Assert.Equal(4, color.Events[0].Strobe);
        var turn = scene.Lights.Groups[1].Boxes[0];
        Assert.True(turn.Flip);
        Assert.Equal((90f, 3, 2, 1), (turn.Events[0].V, turn.Events[0].Ease, turn.Events[0].Loops, turn.Events[0].Direction));
        Assert.True(scene.Lights.Groups[2].Boxes[0].Events[0].Extend);
        // The index that isn't there is skipped
        Assert.Equal((4f, 100f), scene.Lights.Groups[3].Boxes[0].Events.Select(e => (e.T, e.V)).Single());
        Assert.Equal(15, scene.Objects.Notes[0].A);
    }

    [Fact]
    public void Reads_v4_through_its_indexes()
    {
        File.WriteAllText(Path.Combine(folder, "audio.dat"), """{ "version": "4.0.0", "songFrequency": 100, "bpmData": [ { "si": 0, "ei": 200, "sb": 0, "eb": 4 } ] }""");
        File.WriteAllText(Path.Combine(folder, "lights.dat"), """
            { "version": "4.0.0", "basicEvents": [ { "b": 2, "i": 0 } ], "basicEventsData": [ { "t": 4, "i": 7, "f": 0.25 } ],
              "colorBoostEvents": [ { "b": 1, "i": 0 } ], "colorBoostEventsData": [ { "b": 1 } ],
              "eventBoxGroups": [ { "t": 1, "b": 4, "g": 2, "e": [ { "f": 0, "e": 0, "l": [ { "b": 0, "i": 0 } ] } ] }, { "t": 4, "b": 4, "g": 3, "e": [ { "f": 0, "e": 0, "l": [ { "b": 0, "i": 0 } ] } ] } ],
              "indexFilters": [ { "f": 1, "p": 2, "t": 0 } ], "lightColorEventBoxes": [ { "w": 0, "d": 1, "s": 0.5, "t": 1, "b": 1 } ],
              "lightColorEvents": [ { "p": 0, "e": -1, "c": 1, "b": 0.9 } ], "fxEventBoxes": [ { "s": 3 } ], "floatFxEvents": [ { "p": 0, "e": 0, "v": 5 } ] }
            """);
        var scene = Read("""
            { "version": "4.1.0", "colorNotes": [ { "b": 4, "i": 1 } ], "colorNotesData": [ {}, { "x": 3, "y": 2, "c": 1, "d": 8 } ],
              "bombNotes": [], "obstacles": [ { "b": 2, "i": 0 } ], "obstaclesData": [ { "d": 2, "x": 1, "y": 0, "w": 1, "h": 5 } ] }
            """, """
            { "version": "4.0.0", "song": { "title": "T" }, "audio": { "songFilename": "song.ogg", "audioDataFilename": "audio.dat", "bpm": 120 }, "environmentNames": ["Lattice"],
              "colorSchemes": [ { "saberAColor": "#FF0000FF", "environmentColor0": "#00FF00FF" } ],
              "difficultyBeatmaps": [ { "characteristic": "Standard", "difficulty": "Hard", "environmentNameIdx": 0, "beatmapColorSchemeIdx": 0, "noteJumpMovementSpeed": 18,
                "beatmapDataFilename": "map.dat", "lightshowDataFilename": "lights.dat" } ] }
            """);
        Assert.Equal(("v4", "Lattice"), (scene.Lights.Format, scene.Lights.Environment));
        Assert.Equal([1, 0, 0, 1], scene.Lights.Colors["left"]);
        Assert.Equal((1f, 4, 7, 0.25f), scene.Lights.Basic.Select(e => (e.T, e.Type, e.Value, e.F)).Single());
        Assert.Equal(new BoostEvent(0.5f, true), scene.Lights.Boost.Single());
        Assert.Equal(["color", "fx"], scene.Lights.Groups.Select(g => g.Kind));
        Assert.Equal(0.9f, scene.Lights.Groups[0].Boxes[0].Events[0].V);
        Assert.Equal((2, 0.5f), (scene.Lights.Groups[0].Boxes[0].Filter.P0, scene.Lights.Groups[0].Boxes[0].Spread));
        Assert.Equal(5, scene.Lights.Groups[1].Boxes[0].Events[0].V);
        Assert.Equal((2f, 3f, 2f, 1, 8), scene.Objects.Notes.Select(n => (n.T, n.X, n.Y, n.C, n.D)).Single());
        Assert.Equal((1f, 1f, 5f), scene.Objects.Walls.Select(w => (w.T, w.Dur, w.H)).Single());
    }

    [Fact]
    public void Never_reads_outside_the_map()
    {
        Read("""{ "version": "3.0.0", "colorNotes": [] }""");
        string outside = Path.Combine(Path.GetDirectoryName(folder)!, "secret.egg");
        File.WriteAllText(outside, "x");
        try { Assert.Null(MapSceneReader.SongFile(folder)); } finally { File.Delete(outside); }
        Assert.Null(MapSceneReader.Read(folder, "Standard", "Easy"));
    }

    [Fact]
    public void An_arc_knows_which_way_around_it_goes()
    {
        string root = Directory.CreateTempSubdirectory("arcs").FullName;
        try
        {
            object[] arcs = [new { b = 4, x = 1, y = 0, c = 0, d = 0, mu = 1.5, tb = 6, tx = 1, ty = 2, tc = 1, tmu = 1, m = 2 }];
            var arc = Assert.Single(MapSceneReader.Read(NoodleTests.MapIn(root, NoodleTests.Plain(), arcs: arcs), "Standard", "Expert")!.Objects.Arcs);
            Assert.Equal((2, 0, 1, 1.5f), (arc.Mid, arc.D, arc.Td, arc.M));
        }
        finally { Directory.Delete(root, true); }
    }
}
