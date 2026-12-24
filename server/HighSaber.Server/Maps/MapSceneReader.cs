using System.Text.Json;
using System.Text.Json.Nodes;

namespace HighSaber.Server.Maps;

/// <summary>Reads notes and lighting of a v2, v3 or v4 difficulty, Chroma included, into one shape.</summary>
public static class MapSceneReader
{
    static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static MapScene? Read(string folder, string mode, string difficulty)
    {
        var info = Load(folder, "Info.dat") ?? Load(folder, "info.dat");
        return info == null ? null
            : info["difficultyBeatmaps"] is JsonArray ? ReadV4Info(folder, info, mode, difficulty)
            : ReadV2Info(folder, info, mode, difficulty);
    }

    /// <summary>The map's song, or null.</summary>
    public static string? SongFile(string folder)
    {
        var info = Load(folder, "Info.dat") ?? Load(folder, "info.dat");
        return Inside(folder, info?["_songFilename"].Text() ?? info?["audio"]?["songFilename"].Text());
    }

    /// <summary>The files and names of one difficulty, or null when the map doesn't have it.</summary>
    public static MapFiles? Find(string folder, string mode, string difficulty)
    {
        if ((Load(folder, "Info.dat") ?? Load(folder, "info.dat")) is not JsonObject info) return null;
        if (info["difficultyBeatmaps"] is JsonArray)
        {
            var one = info["difficultyBeatmaps"].Items().FirstOrDefault(d => d["characteristic"].Text() == mode && d["difficulty"].Text() == difficulty);
            return one == null ? null : new(info, one, info["song"]?["title"].Text() ?? "", info["song"]?["author"].Text() ?? "", string.Join(", ", (one["beatmapAuthors"]?["mappers"] as JsonArray ?? []).Select(m => m.Text())),
                info["audio"]?["songFilename"].Text(), info["coverImageFilename"].Text(), info["audio"]?["audioDataFilename"].Text(), one["beatmapDataFilename"].Text(), one["lightshowDataFilename"].Text());
        }
        var entry = info["_difficultyBeatmapSets"].Items().FirstOrDefault(s => s["_beatmapCharacteristicName"].Text() == mode)?["_difficultyBeatmaps"].Items().FirstOrDefault(d => d["_difficulty"].Text() == difficulty);
        return entry == null ? null : new(info, entry, info["_songName"].Text() ?? "", info["_songAuthorName"].Text() ?? "", info["_levelAuthorName"].Text() ?? "",
            info["_songFilename"].Text(), info["_coverImageFilename"].Text(), null, entry["_beatmapFilename"].Text(), entry["_lightshowDataFilename"].Text());
    }

    // File names come from the map: never leave its folder
    internal static string? Inside(string folder, string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar, path = Path.GetFullPath(Path.Combine(folder, name));
        return path.StartsWith(root, StringComparison.Ordinal) && File.Exists(path) ? path : null;
    }

    static JsonNode? Load(string folder, string? name) => Inside(folder, name) is { } path ? JsonNode.Parse(File.ReadAllText(path), null, Lenient) : null;

    static MapScene? ReadV2Info(string folder, JsonNode info, string mode, string difficulty)
    {
        var set = info["_difficultyBeatmapSets"].Items().FirstOrDefault(s => s["_beatmapCharacteristicName"].Text() == mode);
        var entry = set?["_difficultyBeatmaps"].Items().FirstOrDefault(d => d["_difficulty"].Text() == difficulty);
        var map = Load(folder, entry?["_beatmapFilename"].Text());
        if (entry == null || map == null) return null;

        double bpm = info["_beatsPerMinute"].Num(120);
        string environment = info["_environmentNames"].At(entry["_environmentNameIdx"].Int(-1)).Text() ?? info["_environmentName"].Text() ?? "";
        var lights = new Lightshow { Environment = environment };
        var scheme = info["_colorSchemes"].At(entry["_beatmapColorSchemeIdx"].Int(-1));
        if (scheme?["useOverride"].Num() == 1) AddScheme(lights, scheme["colorScheme"], unit: false);
        AddCustomColors(lights, entry["_customData"]);

        var objects = new MapObjects
        {
            Njs = (float)entry["_noteJumpMovementSpeed"].Num(),
            JumpOffset = (float)entry["_noteJumpStartBeatOffset"].Num(),
            Bpm = (float)bpm,
        };
        if (map["colorNotesData"] != null || map["version"].Text()?.StartsWith('4') == true)
        {
            var clock = BeatClock.FromBpm(bpm, []);
            ReadV4Notes(map, clock, objects);
            if (Load(folder, entry["_lightshowDataFilename"].Text()) is { } show) ReadV4Lights(show, clock, lights);
        }
        else if (map["_notes"] != null || map["_events"] != null) ReadV2(map, bpm, objects, lights);
        else ReadV3(map, bpm, objects, lights);
        return Finish(lights, objects);
    }

    static MapScene? ReadV4Info(string folder, JsonNode info, string mode, string difficulty)
    {
        var entry = info["difficultyBeatmaps"].Items().FirstOrDefault(d => d["characteristic"].Text() == mode && d["difficulty"].Text() == difficulty);
        var map = Load(folder, entry?["beatmapDataFilename"].Text());
        if (entry == null || map == null) return null;

        double bpm = info["audio"]?["bpm"].Num(120) ?? 120;
        var audio = Load(folder, info["audio"]?["audioDataFilename"].Text());
        var lights = new Lightshow { Environment = info["environmentNames"].At(entry["environmentNameIdx"].Int()).Text() ?? "" };
        if (info["colorSchemes"].At(entry["beatmapColorSchemeIdx"].Int(-1)) is { } scheme) AddScheme(lights, scheme, unit: true);
        AddCustomColors(lights, entry["customData"]);

        var objects = new MapObjects
        {
            Njs = (float)entry["noteJumpMovementSpeed"].Num(),
            JumpOffset = (float)entry["noteJumpStartBeatOffset"].Num(),
            Bpm = (float)bpm,
        };
        if (map["_notes"] != null) ReadV2(map, bpm, objects, lights);
        else if (map["colorNotesData"] == null && map["bpmEvents"] != null) ReadV3(map, bpm, objects, lights);
        else
        {
            var clock = audio != null ? BeatClock.FromAudioData(audio, bpm) : BeatClock.FromBpm(bpm, []);
            ReadV4Notes(map, clock, objects);
            if (Load(folder, entry["lightshowDataFilename"].Text()) is { } show) ReadV4Lights(show, clock, lights);
        }
        return Finish(lights, objects);
    }

    static MapScene Finish(Lightshow lights, MapObjects objects)
    {
        lights.Basic = [.. lights.Basic.OrderBy(e => e.T)];
        lights.Boost = [.. lights.Boost.OrderBy(e => e.T)];
        lights.Groups = [.. lights.Groups.OrderBy(e => e.T)];
        objects.Notes = [.. objects.Notes.OrderBy(n => n.T)];
        lights.Chroma = lights.Basic.Any(e => e.Color != null || e.Ids != null || e.Gradient != null)
            || objects.Notes.Any(n => n.Color != null) || objects.Walls.Any(w => w.Color != null);
        return new(lights, objects);
    }

    // ---- v2 ----

    static void ReadV2(JsonNode map, double bpm, MapObjects objects, Lightshow lights)
    {
        if (lights.Format == "") lights.Format = "v2";
        var events = map["_events"].Items().ToList();
        var clock = BeatClock.FromBpm(bpm, events.Where(e => e["_type"].Int() == 100).Select(e => (e["_time"].Num(), e["_floatValue"].Num())));
        float T(JsonNode node, string name = "_time") => (float)clock.ToSeconds(node[name].Num());

        foreach (var note in map["_notes"].Items())
        {
            int type = note["_type"].Int();
            var custom = note["_customData"];
            var at = Position(custom, note["_lineIndex"].Int(), note["_lineLayer"].Int());
            double cut = note["_cutDirection"].Num();
            // Mapping extensions: 1000 to 1360 is an angle
            var made = new SceneNote(T(note), at.x, at.y, type, cut >= 1000 ? 1 : (int)cut, cut >= 1000 ? (float)-(cut - 1000) : 0, Color(custom));
            if (type == 3) objects.Bombs.Add(made); else if (type is 0 or 1) objects.Notes.Add(made);
        }
        foreach (var wall in map["_obstacles"].Items())
        {
            float start = T(wall), end = (float)clock.ToSeconds(wall["_time"].Num() + wall["_duration"].Num());
            bool full = wall["_type"].Int() == 0;
            objects.Walls.Add(Wall(wall["_customData"], start, end - start, wall["_lineIndex"].Int(), full ? 0 : 2, wall["_width"].Int(), full ? 5 : 3));
        }
        foreach (var arc in map["_sliders"].Items())
        {
            objects.Arcs.Add(new(T(arc, "_headTime"), T(arc, "_tailTime"), arc["_headLineIndex"].Int(), arc["_headLineLayer"].Int(),
                arc["_tailLineIndex"].Int(), arc["_tailLineLayer"].Int(), arc["_colorType"].Int(), arc["_headCutDirection"].Int(), arc["_tailCutDirection"].Int(),
                (float)arc["_headControlPointLengthMultiplier"].Num(1), (float)arc["_tailControlPointLengthMultiplier"].Num(1), arc["_sliderMidAnchorMode"].Int(), Color(arc["_customData"])));
        }
        foreach (var e in events)
        {
            int type = e["_type"].Int();
            if (type == 100) continue;
            if (type == 5) lights.Boost.Add(new(T(e), e["_value"].Int() == 1));
            else lights.Basic.Add(Basic(T(e), type, e["_value"].Int(), (float)e["_floatValue"].Num(1), e["_customData"], clock, e["_time"].Num()));
        }
    }

    // ---- v3 ----

    static void ReadV3(JsonNode map, double bpm, MapObjects objects, Lightshow lights)
    {
        if (lights.Format == "") lights.Format = "v3";
        var clock = BeatClock.FromBpm(bpm, map["bpmEvents"].Items().Select(e => (e["b"].Num(), e["m"].Num())));
        float T(double beat) => (float)clock.ToSeconds(beat);

        foreach (var note in map["colorNotes"].Items())
        {
            var at = Position(note["customData"], note["x"].Int(), note["y"].Int());
            objects.Notes.Add(new(T(note["b"].Num()), at.x, at.y, note["c"].Int(), note["d"].Int(), (float)note["a"].Num(), Color(note["customData"])));
        }
        foreach (var bomb in map["bombNotes"].Items())
        {
            var at = Position(bomb["customData"], bomb["x"].Int(), bomb["y"].Int());
            objects.Bombs.Add(new(T(bomb["b"].Num()), at.x, at.y, 3, 0, 0, Color(bomb["customData"])));
        }
        foreach (var wall in map["obstacles"].Items())
        {
            float start = T(wall["b"].Num()), end = T(wall["b"].Num() + wall["d"].Num());
            objects.Walls.Add(Wall(wall["customData"], start, end - start, wall["x"].Int(), wall["y"].Int(), wall["w"].Int(1), wall["h"].Int(1)));
        }
        foreach (var chain in map["burstSliders"].Items())
        {
            objects.Chains.Add(new(T(chain["b"].Num()), T(chain["tb"].Num()), chain["x"].Int(), chain["y"].Int(), chain["tx"].Int(), chain["ty"].Int(),
                chain["c"].Int(), chain["d"].Int(), Math.Clamp(chain["sc"].Int(), 0, 64), (float)chain["s"].Num(1), Color(chain["customData"])));
        }
        foreach (var arc in map["sliders"].Items())
        {
            objects.Arcs.Add(new(T(arc["b"].Num()), T(arc["tb"].Num()), arc["x"].Int(), arc["y"].Int(), arc["tx"].Int(), arc["ty"].Int(),
                arc["c"].Int(), arc["d"].Int(), arc["tc"].Int(), (float)arc["mu"].Num(1), (float)arc["tmu"].Num(1), arc["m"].Int(), Color(arc["customData"])));
        }

        foreach (var e in map["basicBeatmapEvents"].Items())
        {
            if (e["et"].Int() == 5) lights.Boost.Add(new(T(e["b"].Num()), e["i"].Int() == 1));
            else lights.Basic.Add(Basic(T(e["b"].Num()), e["et"].Int(), e["i"].Int(), (float)e["f"].Num(1), e["customData"], clock, e["b"].Num()));
        }
        foreach (var e in map["colorBoostBeatmapEvents"].Items()) lights.Boost.Add(new(T(e["b"].Num()), e["o"].Num() == 1));

        // Box fields are the same in all kinds: w/d delay, then a spread value, its type and whether it affects the first event
        AddGroupsV3("lightColorEventBoxGroups", "color", "r", "t", "b", (e, beat) => new GroupEvent(T(beat), (float)e["s"].Num())
        {
            Color = e["c"].Int(), Extend = e["i"].Int() == 2, Ease = e["i"].Int() == 1 ? 0 : -1,
            Strobe = (float)e["f"].Num(), StrobeV = (float)e["sb"].Num(),
        }, "e");
        AddGroupsV3("lightRotationEventBoxGroups", "rotation", "s", "t", "b", (e, beat) => new GroupEvent(T(beat), (float)e["r"].Num())
        {
            Extend = e["p"].Num() == 1, Ease = e["e"].Int(), Loops = e["l"].Int(), Direction = e["o"].Int(),
        }, "l");
        AddGroupsV3("lightTranslationEventBoxGroups", "translation", "s", "t", "b", (e, beat) => new GroupEvent(T(beat), (float)e["t"].Num())
        {
            Extend = e["p"].Num() == 1, Ease = e["e"].Int(),
        }, "l");

        // Effects point into a list of values
        var values = map["_fxEventsCollection"]?["_fl"];
        foreach (var group in map["vfxEventBoxGroups"].Items())
        {
            double beat = group["b"].Num();
            lights.Groups.Add(new(T(beat), group["g"].Int(), "fx", [.. group["e"].Items().Select(box => new LightBox
            {
                Filter = Filter(box["f"]),
                Delay = (float)(clock.ToSeconds(beat + box["w"].Num()) - clock.ToSeconds(beat)),
                DelayType = box["d"].Int(),
                Spread = (float)box["s"].Num(),
                SpreadType = box["t"].Int(),
                SpreadFirst = box["b"].Num() == 1,
                Events = [.. (box["l"] as JsonArray ?? []).Select(index => values.At(index.Int(-1))).OfType<JsonObject>().Select(e =>
                    new GroupEvent(T(beat + e["b"].Num()), (float)e["v"].Num()) { Ease = e["i"].Int(), Extend = e["p"].Num() == 1 })],
            })]));
        }

        void AddGroupsV3(string name, string kind, string spread, string spreadType, string first, Func<JsonObject, double, GroupEvent> make, string list)
        {
            foreach (var group in map[name].Items())
            {
                double beat = group["b"].Num();
                var boxes = group["e"].Items().Select(box => new LightBox
                {
                    Filter = Filter(box["f"]),
                    Delay = (float)(clock.ToSeconds(beat + box["w"].Num()) - clock.ToSeconds(beat)),
                    DelayType = box["d"].Int(),
                    Spread = (float)box[spread].Num(),
                    SpreadType = box[spreadType].Int(),
                    SpreadFirst = box[first].Num() == 1,
                    Axis = box["a"].Int(),
                    Flip = kind != "color" && box["r"].Num() == 1,
                    Events = [.. box[list].Items().Select(e => make(e, beat + e["b"].Num()))],
                });
                lights.Groups.Add(new(T(beat), group["g"].Int(), kind, [.. boxes]));
            }
        }
    }

    // ---- v4: every object points into a list of shared data ----

    static void ReadV4Notes(JsonNode map, BeatClock clock, MapObjects objects)
    {
        float T(JsonNode node, string name = "b") => (float)clock.ToSeconds(node[name].Num());
        JsonNode? Data(string list, JsonNode node, string index = "i") => map[list].At(node[index].Int());
        static float[]? ColorOf(JsonNode node, JsonNode? data) => Color(node["customData"]) ?? Color(data?["customData"]);

        foreach (var note in map["colorNotes"].Items())
        {
            var data = Data("colorNotesData", note);
            var at = Position(note["customData"] ?? data?["customData"], (data?["x"]).Int(), (data?["y"]).Int());
            objects.Notes.Add(new(T(note), at.x, at.y, (data?["c"]).Int(), (data?["d"]).Int(), (float)(data?["a"]).Num(), ColorOf(note, data)));
        }
        foreach (var bomb in map["bombNotes"].Items())
        {
            var data = Data("bombNotesData", bomb);
            objects.Bombs.Add(new(T(bomb), (data?["x"]).Int(), (data?["y"]).Int(), 3, 0, 0, ColorOf(bomb, data)));
        }
        foreach (var wall in map["obstacles"].Items())
        {
            var data = Data("obstaclesData", wall);
            float start = T(wall), end = (float)clock.ToSeconds(wall["b"].Num() + (data?["d"]).Num());
            objects.Walls.Add(Wall(wall["customData"] ?? data?["customData"], start, end - start,
                (data?["x"]).Int(), (data?["y"]).Int(), (data?["w"]).Int(1), (data?["h"]).Int(1)));
        }
        foreach (var chain in map["chains"].Items())
        {
            var head = Data("colorNotesData", chain);
            var data = Data("chainsData", chain, "ci");
            objects.Chains.Add(new(T(chain, "hb"), T(chain, "tb"), (head?["x"]).Int(), (head?["y"]).Int(), (data?["tx"]).Int(), (data?["ty"]).Int(),
                (head?["c"]).Int(), (head?["d"]).Int(), Math.Clamp((data?["c"]).Int(), 0, 64), (float)(data?["s"]).Num(1), ColorOf(chain, data)));
        }
        foreach (var arc in map["arcs"].Items())
        {
            JsonNode? head = Data("colorNotesData", arc, "hi"), tail = Data("colorNotesData", arc, "ti"), data = Data("arcsData", arc, "ai");
            objects.Arcs.Add(new(T(arc, "hb"), T(arc, "tb"), (head?["x"]).Int(), (head?["y"]).Int(), (tail?["x"]).Int(), (tail?["y"]).Int(),
                (head?["c"]).Int(), (head?["d"]).Int(), (tail?["d"]).Int(), (float)(data?["m"]).Num(1), (float)(data?["tm"]).Num(1), (data?["a"]).Int(), ColorOf(arc, data)));
        }
    }

    static void ReadV4Lights(JsonNode show, BeatClock clock, Lightshow lights)
    {
        lights.Format = "v4";
        float T(double beat) => (float)clock.ToSeconds(beat);
        foreach (var e in show["basicEvents"].Items())
        {
            var data = show["basicEventsData"].At(e["i"].Int());
            lights.Basic.Add(Basic(T(e["b"].Num()), (data?["t"]).Int(), (data?["i"]).Int(), (float)(data?["f"]).Num(1),
                e["customData"] ?? data?["customData"], clock, e["b"].Num()));
        }
        foreach (var e in show["colorBoostEvents"].Items())
        {
            lights.Boost.Add(new(T(e["b"].Num()), (show["colorBoostEventsData"].At(e["i"].Int())?["b"]).Num() == 1));
        }
        foreach (var group in show["eventBoxGroups"].Items())
        {
            (string kind, string boxes, string events) = group["t"].Int() switch
            {
                1 => ("color", "lightColorEventBoxes", "lightColorEvents"),
                2 => ("rotation", "lightRotationEventBoxes", "lightRotationEvents"),
                3 => ("translation", "lightTranslationEventBoxes", "lightTranslationEvents"),
                4 => ("fx", "fxEventBoxes", "floatFxEvents"),
                _ => ("", "", ""),
            };
            if (kind == "") continue;
            double beat = group["b"].Num();
            var made = group["e"].Items().Select(box =>
            {
                var data = show[boxes].At(box["e"].Int());
                return new LightBox
                {
                    Filter = Filter(show["indexFilters"].At(box["f"].Int())),
                    Delay = (float)(clock.ToSeconds(beat + (data?["w"]).Num()) - clock.ToSeconds(beat)),
                    DelayType = (data?["d"]).Int(),
                    Spread = (float)(data?["s"]).Num(),
                    SpreadType = (data?["t"]).Int(),
                    SpreadFirst = (data?["b"]).Num() == 1,
                    Axis = (data?["a"]).Int(),
                    Flip = (data?["f"]).Num() == 1,
                    Events = [.. box["l"].Items().Select(e =>
                    {
                        var item = show[events].At(e["i"].Int());
                        string value = kind switch { "color" => "b", "rotation" => "r", "translation" => "t", _ => "v" };
                        return new GroupEvent(T(beat + e["b"].Num()), (float)(item?[value]).Num())
                        {
                            Color = kind == "color" ? (item?["c"]).Int() : 0,
                            Extend = (item?["p"]).Num() == 1,
                            Ease = (item?["e"]).Int(),
                            Strobe = kind == "color" ? (float)(item?["f"]).Num() : 0,
                            StrobeV = (float)(item?["sb"]).Num(),
                            Loops = (item?["l"]).Int(),
                            Direction = (item?["d"]).Int(),
                        };
                    })],
                };
            });
            lights.Groups.Add(new(T(beat), group["g"].Int(), kind, [.. made]));
        }
    }

    // ---- shared pieces ----

    static LightFilter Filter(JsonNode? f) => f == null ? new() : new(f["f"].Int(1), f["p"].Int(), f["t"].Int(), f["r"].Num() == 1,
        f["c"].Int(), (float)f["l"].Num(), f["n"].Int(), f["s"].Int());

    static BasicLight Basic(float t, int type, int value, float f, JsonNode? custom, BeatClock clock, double beat)
    {
        if (custom is not JsonObject) return new(t, type, value, f);
        var gradient = custom["_lightGradient"];
        float[]? start = gradient?["_startColor"].Floats(3), end = gradient?["_endColor"].Floats(3);
        return new(t, type, value, f)
        {
            Color = Color(custom),
            Ids = Ids(custom.Any("lightID", "_lightID")),
            Easing = custom.Any("easing", "_easing").Text(),
            Lerp = custom.Any("lerpType", "_lerpType").Text(),
            Gradient = start != null && end != null
                ? new((float)(clock.ToSeconds(beat + gradient!["_duration"].Num()) - clock.ToSeconds(beat)), start, end, gradient["_easing"].Text()) : null,
            Speed = Maybe(custom.Any("speed", "_preciseSpeed", "_speed")),
            Rotation = Maybe(custom.Any("rotation", "_rotation")),
            Step = Maybe(custom.Any("step", "_step")),
            Prop = Maybe(custom.Any("prop", "_prop")),
            Direction = custom.Any("direction", "_direction") is JsonValue d ? d.Int() : null,
            Lock = custom.Any("lockRotation", "_lockPosition") is JsonValue kept && kept.TryGetValue(out bool stays) && stays,
        };
    }

    static float? Maybe(JsonNode? node) => node is JsonValue ? (float)node.Num() : null;

    static int[]? Ids(JsonNode? node) => node switch
    {
        JsonArray array => [.. array.Select(v => v.Int())],
        JsonValue => [node.Int()],
        _ => null,
    };

    static float[]? Color(JsonNode? custom) => custom.Any("color", "_color").Floats(3);

    /// <summary>Lane and row. Noodle positions count from the middle, so they are moved to the game's 0 to 3 lanes.</summary>
    static (float x, float y) Position(JsonNode? custom, int x, int y) =>
        custom.Any("coordinates", "_position").Floats(2) is { } at ? (at[0] + 2, at[1]) : (Lane(x), Lane(y));

    // Mapping extensions: 1000s are exact positions
    static float Lane(int value) => value >= 1000 ? value / 1000f - 1 : value <= -1000 ? value / 1000f + 1 : value;

    static SceneWall Wall(JsonNode? custom, float t, float duration, int x, int y, int w, int h)
    {
        var at = Position(custom, x, y);
        var size = custom.Any("size", "_scale").Floats(1);
        return new(t, duration, at.x, at.y, size?[0] ?? w, size is { Length: > 1 } ? size[1] : h, Color(custom));
    }

    static void AddScheme(Lightshow lights, JsonNode? scheme, bool unit)
    {
        (string Name, string[] Keys)[] names =
        [
            ("left", ["saberAColor", "saberAColor"]), ("right", ["saberBColor", "saberBColor"]), ("wall", ["obstaclesColor", "obstaclesColor"]),
            ("envLeft", ["environmentColor0", "environmentColor0"]), ("envRight", ["environmentColor1", "environmentColor1"]),
            ("envLeftBoost", ["environmentColor0Boost", "environmentColor0Boost"]), ("envRightBoost", ["environmentColor1Boost", "environmentColor1Boost"]),
        ];
        foreach (var (name, keys) in names)
        {
            var color = scheme.Any(keys);
            // v4 writes "#RRGGBBAA", v2 writes {r, g, b, a}
            if (unit && color.Text() is { Length: >= 7 } hex && uint.TryParse(hex[1..7], System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
            {
                lights.Colors[name] = [(rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1];
            }
            else if (color is JsonObject) lights.Colors[name] = Rgb(color);
        }
    }

    static void AddCustomColors(Lightshow lights, JsonNode? custom)
    {
        foreach (var (name, key) in new[] { ("left", "colorLeft"), ("right", "colorRight"), ("envLeft", "envColorLeft"), ("envRight", "envColorRight"),
                     ("envLeftBoost", "envColorLeftBoost"), ("envRightBoost", "envColorRightBoost"), ("wall", "obstacleColor") })
        {
            if (custom.Any("_" + key, key) is JsonObject color) lights.Colors[name] = Rgb(color);
        }
    }

    static float[] Rgb(JsonNode color) => [(float)color["r"].Num(), (float)color["g"].Num(), (float)color["b"].Num(), 1];
}
