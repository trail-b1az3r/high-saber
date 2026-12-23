using System.Text.Json;
using System.Text.Json.Nodes;
using beatleader_parser;
using Parser.Map;
using Parser.Map.Difficulty.V3.Grid;

namespace HighSaber.Server.Maps;

/// <summary>
/// Noodle Extensions maps hold notes that are only there to be looked at, and notes far off the grid. The rating engine knows neither,
/// so this leaves what a player really cuts, on the grid it knows. It only looks at the map's files: the same map always gives the same notes.
/// </summary>
public static class NoodleNotes
{
    /// <summary>Notes of one hand this close together, going the same way, are one sweep of the saber (seconds).</summary>
    const double Sweep = 0.045;
    /// <summary>Nobody begins two swings with one hand faster than this (seconds): 13 a second.</summary>
    const double FastestSwing = 0.075;
    const double SameWay = 60;
    /// <summary>Lanes from the middle, and rows, that a player can still get to.</summary>
    const double ReachAside = 4, ReachDown = -2, ReachUp = 5;

    /// <summary>Scored: everything that counts for the score. Cut: what can be hit, which decides the difficulty. Placed: the same before sweeps became one note each.</summary>
    public sealed record Loaded(BeatmapV3 Map, DifficultySet Scored, DifficultySet Cut, List<Note> Placed);

    /// <summary>Null when this difficulty doesn't need Noodle Extensions, or can't be read.</summary>
    public static Loaded? Load(string folder, string mode, string difficulty)
    {
        string path = Path.Combine(folder, "Info.dat");
        if (!File.Exists(path)) path = Path.Combine(folder, "info.dat");
        if (!File.Exists(path)) return null;
        string info = File.ReadAllText(path);
        if (!info.Contains("Noodle Extensions", StringComparison.Ordinal)) return null;
        JsonNode? root;
        try { root = JsonNode.Parse(info); } catch (JsonException) { return null; }
        if (Entry(root, mode, difficulty) is not { } entry || !NeedsNoodle(entry)) return null;

        string? Read(string? name) => name != null && Path.GetFileName(name) == name && File.Exists(Path.Combine(folder, name)) ? File.ReadAllText(Path.Combine(folder, name)) : null;
        string? file = entry.Any("_beatmapFilename", "beatmapDataFilename").Text();
        if (Read(file) is not { } json) return null;
        string? audio = root?["audio"]?["audioDataFilename"].Text();

        (BeatmapV3, DifficultySet)? Parse(string map)
        {
            List<(string, string)> files = [("info.dat", info), (file!, map)];
            if (Read(audio) is { } clock) files.Add((audio!, clock));
            var made = new Parse().TryLoadString(files, 0);
            return made?.Difficulties.FirstOrDefault(d => d.Characteristic == mode && d.Difficulty == difficulty) is { } set ? (made, set) : null;
        }

        JsonNode? notes;
        try { notes = JsonNode.Parse(json); } catch (JsonException) { return null; }
        if (notes is not JsonObject scored) return null;
        RemoveFakes(scored);
        if (Parse(scored.ToJsonString()) is not { } whole) return null;
        double? speed = KeepCuttable(scored);
        if (Parse(scored.ToJsonString()) is not { } cut) return null;
        if (speed is { } njs)
        {
            cut.Item2.BeatMap._noteJumpMovementSpeed = (float)njs;
            foreach (var note in cut.Item2.Data.Notes) note.njs = (float)njs;
        }
        var placed = cut.Item2.Data.Notes;
        cut.Item2.Data.Notes = Swings(placed);
        return new(whole.Item1, whole.Item2, cut.Item2, placed);
    }

    /// <summary>What Info.dat says about a difficulty.</summary>
    public static JsonNode? EntryOf(string folder, string mode, string difficulty)
    {
        string path = Path.Combine(folder, "Info.dat");
        if (!File.Exists(path)) path = Path.Combine(folder, "info.dat");
        try { return File.Exists(path) ? Entry(JsonNode.Parse(File.ReadAllText(path)), mode, difficulty) : null; } catch (JsonException) { return null; }
    }

    static JsonNode? Entry(JsonNode? info, string mode, string difficulty) => info?["_difficultyBeatmapSets"] != null
        ? info["_difficultyBeatmapSets"].Items().Where(s => s["_beatmapCharacteristicName"].Text() == mode).SelectMany(s => s["_difficultyBeatmaps"].Items()).FirstOrDefault(d => d["_difficulty"].Text() == difficulty)
        : info?["difficultyBeatmaps"].Items().FirstOrDefault(d => d["characteristic"].Text() == mode && d["difficulty"].Text() == difficulty);

    static bool NeedsNoodle(JsonNode entry) =>
        entry.Any("_customData", "customData").Any("_requirements", "requirements") is JsonArray needs && needs.Any(n => n.Text() == "Noodle Extensions");

    static JsonNode? Custom(JsonNode thing) => thing.Any("_customData", "customData");

    static void Keep(JsonObject map, string list, Func<JsonObject, bool> keep)
    {
        if (map[list] is not JsonArray all) return;
        for (int i = all.Count - 1; i >= 0; i--) if (all[i] is JsonObject thing && !keep(thing)) all.RemoveAt(i);
    }

    /// <summary>Fake notes don't count for the score (v3 keeps them in a list of their own, which nothing reads).</summary>
    static void RemoveFakes(JsonObject map)
    {
        foreach (string list in new[] { "_notes", "_obstacles", "_sliders" }) Keep(map, list, o => Custom(o)?["_fake"].Num() is null or 0);
    }

    /// <summary>Leaves what a saber can cut, and moves it to the lane, row and direction it really has. Gives the usual jump speed when most notes have their own.</summary>
    static double? KeepCuttable(JsonObject map)
    {
        var tracks = new Tracks(map);
        foreach (string list in new[] { "_notes", "_obstacles", "colorNotes", "bombNotes", "obstacles", "burstSliders" }) Keep(map, list, o => tracks.CanTouch(o));
        foreach (string list in new[] { "_notes", "colorNotes" })
        {
            var links = new HashSet<string>();
            // One cut takes every note of a link
            Keep(map, list, o => tracks.InReach(o) && (Custom(o)?["link"].Text() is not { } link || links.Add(link)));
        }
        foreach (string list in new[] { "_notes", "colorNotes", "bombNotes", "burstSliders", "sliders" })
            foreach (var thing in map[list].Items()) Place(thing);

        var cuts = map["_notes"].Items().Where(n => n["_type"].Int() is 0 or 1).Concat(map["colorNotes"].Items()).ToList();
        var speeds = cuts.Select(n => Custom(n).Any("_noteJumpMovementSpeed", "noteJumpMovementSpeed").Num()).Where(s => s > 0).Order().ToList();
        return speeds.Count * 2 > cuts.Count ? speeds[speeds.Count / 2] : null;
    }

    static int Snap(double at, int most) => (int)Math.Clamp(Math.Floor(at + 0.5), 0, most);

    static void Place(JsonObject thing)
    {
        if (Custom(thing) is not { } custom) return;
        bool old = thing.ContainsKey("_lineIndex");
        void Set(JsonNode? at, string x, string y)
        {
            if (at is not JsonArray { Count: >= 2 } spot || !thing.ContainsKey(x)) return;
            // Counted from the middle of the four lanes
            if (IsNumber(spot[0])) thing[x] = Snap(spot[0].Num() + 2, 3);
            if (IsNumber(spot[1])) thing[y] = Snap(spot[1].Num(), 2);
        }
        Set(custom.Any("_position", "coordinates"), old ? "_lineIndex" : "x", old ? "_lineLayer" : "y");
        Set(custom["tailCoordinates"], "tx", "ty");
        // Degrees from down, against the clock
        if (old && IsNumber(custom["_cutDirection"]) && thing["_cutDirection"].Int() != 8)
            thing["_cutDirection"] = new[] { 1, 7, 3, 5, 0, 4, 2, 6 }[(int)Math.Floor(Turn(custom["_cutDirection"].Num()) / 45 + 0.5) % 8];
    }

    static double Turn(double degrees) => (degrees % 360 + 360) % 360;
    static bool IsNumber(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number;

    /// <summary>Pictures and trails made of notes: whatever one sweep of the saber takes along becomes that one swing.</summary>
    static List<Note> Swings(List<Note> notes)
    {
        var kept = new List<Note>();
        foreach (var hand in notes.GroupBy(n => n.Color).OrderBy(g => g.Key))
        {
            var swing = new List<Note>();
            double? way = null;
            foreach (var note in hand.OrderBy(n => n.Seconds).ThenBy(n => n.x).ThenBy(n => n.y).ThenBy(n => n.CutDirection).ThenBy(n => n.AngleOffset))
            {
                double? goes = Way(note);
                bool same = swing.Count > 0 && (note.Seconds - swing[0].Seconds < FastestSwing
                    || note.Seconds - swing[^1].Seconds < Sweep && (way == null || goes == null || Apart(way.Value, goes.Value) < SameWay));
                if (!same) { Finish(swing, kept); swing.Clear(); way = null; }
                swing.Add(note);
                way = goes ?? way;
            }
            Finish(swing, kept);
        }
        return [.. kept.OrderBy(n => n.Seconds).ThenBy(n => n.Color).ThenBy(n => n.x).ThenBy(n => n.y)];
    }

    static double? Way(Note note) => note.CutDirection is >= 0 and < 8 ? Turn(new[] { 90, 270, 180, 0, 135, 45, 225, 315 }[note.CutDirection] + note.AngleOffset) : null;
    static double Apart(double a, double b) { double off = Math.Abs(a - b) % 360; return Math.Min(off, 360 - off); }

    static void Finish(List<Note> swing, List<Note> kept)
    {
        if (swing.Count == 0) return;
        var head = swing[0];
        // What the engine sees as one swing with the head: a stack, or a slider along the cut
        bool Joins(Note n)
        {
            if (n.x == head.x && n.y == head.y) return false;
            double after = n.Seconds - head.Seconds;
            if (after < 0.001) return true;
            if (after * n.njs >= 1.2) return false;
            double path = Turn(Math.Atan2(n.y - head.y, n.x - head.x) * 180 / Math.PI);
            return (Way(head) is not { } a || Apart(a, path) < SameWay) && (Way(n) is not { } b || Apart(b, path) < SameWay);
        }
        kept.Add(head);
        var rest = swing.Skip(1).ToList();
        if (rest.Count <= 3 && rest.All(Joins) && rest.DistinctBy(n => (n.x, n.y)).Count() == rest.Count) kept.AddRange(rest);
        else if (rest.Where(Joins).MaxBy(n => (n.x - head.x) * (n.x - head.x) + (n.y - head.y) * (n.y - head.y)) is { } tail) kept.Add(tail);
    }

    /// <summary>What the map's animations say about when a note can be touched.</summary>
    sealed class Tracks
    {
        readonly Dictionary<string, JsonNode?> points = [];
        readonly Dictionary<string, List<(double Beat, double Length, JsonNode Value, bool Path)>> touch = [];
        /// <summary>The player or whole tracks are moved around: where a note is on its own says nothing.</summary>
        readonly bool moving;

        public Tracks(JsonObject map)
        {
            var custom = Custom(map);
            if (custom?["_pointDefinitions"] is JsonArray old) foreach (var p in old.Items()) points[p["_name"].Text() ?? ""] = p["_points"];
            if (custom?["pointDefinitions"] is JsonObject named) foreach (var (name, p) in named) points[name] = p;
            foreach (var e in custom.Any("_customEvents", "customEvents").Items())
            {
                string type = e.Any("_type", "t").Text() ?? "";
                if (type is "AssignPlayerToTrack" or "AssignTrackParent") moving = true;
                var data = e.Any("_data", "d");
                if (type is not ("AnimateTrack" or "AssignPathAnimation") || data.Any("_interactable", "interactable") is not { } value) continue;
                foreach (string track in Names(data.Any("_track", "track")))
                {
                    if (!touch.TryGetValue(track, out var list)) touch[track] = list = [];
                    list.Add((e.Any("_time", "b").Num(), data.Any("_duration", "duration").Num(), value, type == "AssignPathAnimation"));
                }
            }
            foreach (var list in touch.Values) list.Sort((a, b) => a.Beat.CompareTo(b.Beat));
        }

        static IEnumerable<string> Names(JsonNode? track) => track is JsonArray many ? many.Select(t => t.Text()).OfType<string>() : track.Text() is { } one ? [one] : [];

        public bool CanTouch(JsonObject thing)
        {
            if (Custom(thing) is not { } custom) return true;
            if (custom["uninteractable"].Num() != 0 || custom["_interactable"].Num(1) == 0) return false;
            // Halfway through its life a note is at the player. Below 1 it can't be touched
            if (custom.Any("_animation", "animation").Any("_interactable", "interactable") is { } own) return (At(own, 0.5, 0, 1) ?? 1) >= 1;
            double beat = thing.Any("_time", "b").Num();
            foreach (string track in Names(custom.Any("_track", "track")))
            {
                if (!touch.TryGetValue(track, out var events)) continue;
                foreach (bool path in new[] { false, true })
                {
                    var last = events.LastOrDefault(e => e.Path == path && e.Beat <= beat);
                    if (last.Value == null) continue;
                    double when = path ? 0.5 : last.Length > 0 ? Math.Min(1, (beat - last.Beat) / last.Length) : 1;
                    if ((At(last.Value, when, 0, 1) ?? 1) < 1) return false;
                }
            }
            return true;
        }

        public bool InReach(JsonObject note)
        {
            if (moving || Custom(note) is not { } custom) return true;
            var spot = custom.Any("_position", "coordinates");
            var shift = custom.Any("_animation", "animation").Any("_position", "offsetPosition");
            double x = (IsNumber(spot.At(0)) ? spot.At(0).Num() + 2 : note.Any("_lineIndex", "x").Num()) + (At(shift, 0.5, 0, 3) ?? 0);
            double y = (IsNumber(spot.At(1)) ? spot.At(1).Num() : note.Any("_lineLayer", "y").Num()) + (At(shift, 0.5, 1, 3) ?? 0);
            return Math.Abs(x - 1.5) <= ReachAside && y is >= ReachDown and <= ReachUp;
        }

        /// <summary>One value of an animation at a time from 0 to 1. A point is its values, then its time. Null when it can't be told.</summary>
        double? At(JsonNode? animation, double when, int value, int values)
        {
            if (animation.Text() is { } name) points.TryGetValue(name, out animation);
            if (IsNumber(animation)) return animation.Num();
            if (animation is not JsonArray { Count: > 0 } all) return null;
            var line = all[0] is JsonArray ? all.OfType<JsonArray>().ToList() : [all];
            double? before = null;
            double from = 0;
            foreach (var point in line)
            {
                if (point.Count <= value || !IsNumber(point[value])) return null;
                double here = point[value].Num(), time = IsNumber(point.At(values)) ? point.At(values).Num() : 0;
                if (time >= when) return before is { } start && time > from ? start + (here - start) * (when - from) / (time - from) : here;
                (before, from) = (here, time);
            }
            return before;
        }
    }
}
