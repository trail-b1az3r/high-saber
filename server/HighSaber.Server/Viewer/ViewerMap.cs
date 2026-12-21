using System.IO.Compression;
using System.Text.Json.Nodes;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Viewer;

/// <summary>Packs one difficulty of a map for ArcViewer: with the colours the run was played with, and light groups turned into lights it knows.</summary>
public static class ViewerMap
{
    // Our name, SongCore's name in Info.dat
    static readonly (string Ours, string Theirs)[] ColorNames =
    [
        ("left", "colorLeft"), ("right", "colorRight"), ("envLeft", "envColorLeft"), ("envRight", "envColorRight"),
        ("envLeftBoost", "envColorLeftBoost"), ("envRightBoost", "envColorRightBoost"), ("wall", "obstacleColor"),
    ];

    /// <returns>False when the map doesn't have this difficulty.</returns>
    public static bool Write(Stream output, string folder, string mode, string difficulty, MapScene scene, IReadOnlyDictionary<string, float[]> played)
    {
        if (MapSceneReader.Find(folder, mode, difficulty) is not { } found) return false;
        var colors = new Dictionary<string, float[]>(scene.Lights.Colors);
        foreach (var (name, color) in played) colors[name] = color;
        bool groups = GroupLights.Has(scene.Lights);
        JsonObject info = groups ? NewInfo(found, mode, difficulty, scene, colors) : OwnInfo(found, mode, colors);

        // ArcViewer looks for the names in Info.dat, so files keep theirs
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        Text(zip, "Info.dat", info);
        if (groups) Text(zip, "Difficulty.dat", Difficulty(scene));
        foreach (string? name in groups ? [found.Song, found.Cover] : new[] { found.Song, found.Cover, found.Audio, found.Beatmap, found.Lightshow }.Distinct())
            if (MapSceneReader.Inside(folder, name) is { } path) zip.CreateEntryFromFile(path, name!, name!.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) ? CompressionLevel.Fastest : CompressionLevel.NoCompression);
        return true;
    }

    static void Text(ZipArchive zip, string name, JsonNode json)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        using var writer = new System.Text.Json.Utf8JsonWriter(stream);
        json.WriteTo(writer);
    }

    static JsonObject Colors(IReadOnlyDictionary<string, float[]> colors, string prefix)
    {
        var made = new JsonObject();
        foreach (var (ours, theirs) in ColorNames)
            if (colors.TryGetValue(ours, out var c) && c.Length >= 3) made[prefix + theirs] = new JsonObject { ["r"] = c[0], ["g"] = c[1], ["b"] = c[2] };
        return made;
    }

    /// <summary>The map's own Info.dat with only the played difficulty.</summary>
    static JsonObject OwnInfo(MapFiles found, string mode, IReadOnlyDictionary<string, float[]> colors)
    {
        var info = (JsonObject)found.Info.DeepClone();
        var entry = (JsonObject)found.Entry.DeepClone();
        bool v4 = info["difficultyBeatmaps"] is JsonArray;
        string custom = v4 ? "customData" : "_customData", scheme = v4 ? "beatmapColorSchemeIdx" : "_beatmapColorSchemeIdx";
        var data = entry[custom] as JsonObject;
        if (data == null) entry[custom] = data = [];
        if (colors.Count > 0)
        {
            // They hold the scheme's colours already, and the scheme would win
            foreach (var (name, color) in Colors(colors, v4 ? "" : "_").ToList()) data[name] = color!.DeepClone();
            entry[scheme] = -1;
        }
        if (v4) info["difficultyBeatmaps"] = new JsonArray(entry);
        else info["_difficultyBeatmapSets"] = new JsonArray(new JsonObject { ["_beatmapCharacteristicName"] = mode, ["_difficultyBeatmaps"] = new JsonArray(entry) });
        return info;
    }

    static JsonObject NewInfo(MapFiles found, string mode, string difficulty, MapScene scene, IReadOnlyDictionary<string, float[]> colors) => new()
    {
        ["_version"] = "2.0.0",
        ["_songName"] = found.Title, ["_songSubName"] = "", ["_songAuthorName"] = found.Artist, ["_levelAuthorName"] = found.Mapper,
        ["_beatsPerMinute"] = Bpm(scene), ["_shuffle"] = 0, ["_shufflePeriod"] = 0.5, ["_previewStartTime"] = 0, ["_previewDuration"] = 10,
        ["_songFilename"] = found.Song, ["_coverImageFilename"] = found.Cover, ["_environmentName"] = GroupLights.Stage, ["_songTimeOffset"] = 0,
        ["_difficultyBeatmapSets"] = new JsonArray(new JsonObject
        {
            ["_beatmapCharacteristicName"] = mode,
            ["_difficultyBeatmaps"] = new JsonArray(new JsonObject
            {
                ["_difficulty"] = difficulty, ["_difficultyRank"] = difficulty switch { "Easy" => 1, "Normal" => 3, "Hard" => 5, "Expert" => 7, _ => 9 },
                ["_beatmapFilename"] = "Difficulty.dat", ["_noteJumpMovementSpeed"] = scene.Objects.Njs, ["_noteJumpStartBeatOffset"] = scene.Objects.JumpOffset,
                ["_customData"] = Colors(colors, "_"),
            }),
        }),
    };

    static double Bpm(MapScene scene) => scene.Objects.Bpm > 0 ? scene.Objects.Bpm : 120;

    /// <summary>The difficulty as v3, with one tempo throughout: the scene's times are seconds.</summary>
    static JsonObject Difficulty(MapScene scene)
    {
        var (lights, objects) = (scene.Lights, scene.Objects);
        double bpm = Bpm(scene);
        double B(float seconds) => seconds * bpm / 60;
        static JsonArray List<T>(IEnumerable<T> items, Func<T, JsonNode> make) => new([.. items.Select(make)]);

        static JsonObject With(JsonObject made, float[]? color, bool exact, params (string Name, float A, float B)[] places)
        {
            var custom = new JsonObject();
            if (color != null) custom["color"] = new JsonArray([.. color.Select(c => (JsonNode)c)]);
            if (!exact) foreach (var (name, a, b) in places) custom[name] = new JsonArray(a, b);
            if (custom.Count > 0) made["customData"] = custom;
            return made;
        }
        static bool Whole(params float[] values) => values.All(v => v == MathF.Floor(v));

        var events = GroupLights.Events(lights, bpm);
        // The classic lights are there for games without groups. Without them, the groups have the lights to themselves
        return new()
        {
            ["version"] = "3.3.0", ["bpmEvents"] = new JsonArray(), ["rotationEvents"] = new JsonArray(), ["waypoints"] = new JsonArray(),
            ["colorNotes"] = List(objects.Notes, n => With(new() { ["b"] = B(n.T), ["x"] = (int)n.X, ["y"] = (int)n.Y, ["c"] = n.C, ["d"] = n.D, ["a"] = (int)n.A }, n.Color, Whole(n.X, n.Y), ("coordinates", n.X - 2, n.Y))),
            ["bombNotes"] = List(objects.Bombs, n => With(new() { ["b"] = B(n.T), ["x"] = (int)n.X, ["y"] = (int)n.Y }, n.Color, Whole(n.X, n.Y), ("coordinates", n.X - 2, n.Y))),
            ["obstacles"] = List(objects.Walls, w => With(new() { ["b"] = B(w.T), ["d"] = B(w.Dur), ["x"] = (int)w.X, ["y"] = (int)w.Y, ["w"] = (int)w.W, ["h"] = (int)w.H }, w.Color, Whole(w.X, w.Y, w.W, w.H), ("coordinates", w.X - 2, w.Y), ("size", w.W, w.H))),
            ["sliders"] = List(objects.Arcs, a => With(new() { ["b"] = B(a.T), ["tb"] = B(a.Tt), ["x"] = (int)a.X, ["y"] = (int)a.Y, ["tx"] = (int)a.Tx, ["ty"] = (int)a.Ty, ["c"] = a.C, ["d"] = a.D, ["tc"] = a.Td, ["mu"] = a.M, ["tmu"] = a.Tm, ["m"] = 0 },
                a.Color, Whole(a.X, a.Y, a.Tx, a.Ty), ("coordinates", a.X - 2, a.Y), ("tailCoordinates", a.Tx - 2, a.Ty))),
            ["burstSliders"] = List(objects.Chains, c => With(new() { ["b"] = B(c.T), ["tb"] = B(c.Tt), ["x"] = (int)c.X, ["y"] = (int)c.Y, ["tx"] = (int)c.Tx, ["ty"] = (int)c.Ty, ["c"] = c.C, ["d"] = c.D, ["sc"] = c.N, ["s"] = c.S },
                c.Color, Whole(c.X, c.Y, c.Tx, c.Ty), ("coordinates", c.X - 2, c.Y), ("tailCoordinates", c.Tx - 2, c.Ty))),
            ["basicBeatmapEvents"] = events,
            ["colorBoostBeatmapEvents"] = List(lights.Boost, e => new JsonObject { ["b"] = B(e.T), ["o"] = e.On }),
            ["useNormalEventsAsCompatibleEvents"] = true,
        };
    }
}
