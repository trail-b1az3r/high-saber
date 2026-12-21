using System.Text.Json.Nodes;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Viewer;

/// <summary>
/// ArcViewer knows the classic lights with Chroma's light ids, but not the light groups of v3 and v4 maps. This plays the groups
/// on the lights of a classic environment: every group gets lights of its own and keeps its timing, colours and brightness.
/// How single lights turn and move can't be shown that way; the rings spin instead.
/// </summary>
public static class GroupLights
{
    /// <summary>An environment of ArcViewer with many lights that can be addressed one by one.</summary>
    public const string Stage = "BigMirrorEnvironment";
    // Event type and how many ids it has there: road, rings, back, left and right lasers
    static readonly (int Type, int Ids)[] Places = [(4, 16), (1, 40), (0, 10), (2, 5), (3, 5)];
    const int MaxStrobes = 40_000;
    static readonly string?[] Easings = [null, "easeInQuad", "easeOutQuad", "easeInOutQuad"];

    public static bool Has(Lightshow show) => show.Groups.Any(g => g.Kind == "color");

    /// <summary>v3 basic events. Times are beats of a map without tempo changes.</summary>
    public static JsonArray Events(Lightshow show, double bpm)
    {
        var found = new Dictionary<(float T, int Type, int Value, float F, string? Easing), SortedSet<int>>();
        var groups = show.Groups.Where(g => g.Kind == "color").GroupBy(g => g.Group).OrderBy(g => g.Key).ToList();
        int strobes = 0;
        for (int order = 0; order < groups.Count; order++)
        {
            var (type, ids) = Places[order % Places.Length];
            // Groups that share a place split its lights
            int sharing = (groups.Count - 1 - order % Places.Length) / Places.Length + 1, part = order / Places.Length;
            int first = ids * part / sharing, room = Math.Max(1, ids * (part + 1) / sharing - first);
            var lines = Lines(groups[order]);
            for (int slot = 0; slot < room; slot++)
            {
                // Fewer lights here than in the group: take them evenly. More: neighbours show the same.
                var line = lines[slot * lines.Length / room];
                int id = Math.Min(ids, first + slot + 1);
                for (int i = 0; i < line.Count; i++)
                {
                    var e = line[i];
                    var next = i + 1 < line.Count ? line[i + 1] : null;
                    Add(e.T, e.Color, e.V, e.Ease >= 0 && i > 0, next is { Ease: >= 0 and <= 3 } ? Easings[next.Ease] : null);
                    if (e.Strobe <= 0) continue;
                    double half = 30 / bpm / e.Strobe, end = Math.Min(next?.T ?? e.T + 4, e.T + 30);
                    for (int n = 1; e.T + n * half < end - .001 && strobes < MaxStrobes; n++, strobes++) Add((float)(e.T + n * half), e.Color, n % 2 == 1 ? e.StrobeV : e.V, false, null);
                }

                void Add(float t, int color, float v, bool move, string? easing)
                {
                    // On is 1, 5 or 9, a move to the value 3 more
                    int value = (color switch { 0 => 5, 1 => 1, _ => 9 }) + (move ? 3 : 0);
                    var key = (t, type, value, Math.Max(0, MathF.Round(v, 3)), easing);
                    if (!found.TryGetValue(key, out var lights)) found[key] = lights = [];
                    lights.Add(id);
                }
            }
        }

        var events = found.Select(e =>
        {
            var custom = new JsonObject { ["lightID"] = new JsonArray([.. e.Value.Select(id => (JsonNode)id)]) };
            if (e.Key.Easing != null) custom["easing"] = e.Key.Easing;
            return (Beat: e.Key.T * bpm / 60, Json: Event(e.Key.T * bpm / 60, e.Key.Type, e.Key.Value, e.Key.F, custom));
        }).ToList();
        double last = double.MinValue;
        foreach (var turn in show.Groups.Where(g => g.Kind == "rotation").OrderBy(g => g.T))
        {
            double beat = turn.T * bpm / 60;
            if (beat - last < 1) continue;
            events.Add((beat, Event(beat, 8, 0, 1, null)));
            last = beat;
        }
        return new JsonArray([.. events.OrderBy(e => e.Beat).Select(e => (JsonNode)e.Json)]);
    }

    public static JsonObject Event(double beat, int type, int value, float f, JsonObject? custom)
    {
        var made = new JsonObject { ["b"] = beat, ["et"] = type, ["i"] = value, ["f"] = f };
        if (custom is { Count: > 0 }) made["customData"] = custom;
        return made;
    }

    /// <summary>Per light of the group: what reaches it, in order of time.</summary>
    static List<GroupEvent>[] Lines(IEnumerable<LightGroup> group)
    {
        var boxes = group.SelectMany(g => g.Boxes).ToList();
        // The map doesn't say how many lights there are
        int size = Math.Clamp(boxes.Where(b => b.Filter.Type == 2).Select(b => b.Filter.P0 + 1).DefaultIfEmpty(0).Max(), 8, 24);
        var lines = Enumerable.Range(0, size).Select(_ => new List<GroupEvent>()).ToArray();
        foreach (var box in boxes)
        {
            var chosen = Chosen(box.Filter, size);
            for (int n = 0; n < chosen.Count; n++)
                for (int k = 0; k < box.Events.Count; k++)
                {
                    float delay = box.DelayType == 2 ? box.Delay * n : box.Delay * n / chosen.Count;
                    float spread = k == 0 && !box.SpreadFirst ? 0 : box.SpreadType == 2 ? box.Spread * n : box.Spread * n / Math.Max(1, chosen.Count - 1);
                    lines[chosen[n]].Add(box.Events[k] with { T = box.Events[k].T + delay, V = box.Events[k].V + spread });
                }
        }
        foreach (var line in lines)
        {
            var sorted = line.OrderBy(e => e.T).ToList();
            for (int i = 1; i < sorted.Count; i++)
                if (sorted[i].Extend) sorted[i] = sorted[i] with { V = sorted[i - 1].V, Color = sorted[i - 1].Color, Ease = -1 };
            line.Clear();
            line.AddRange(sorted);
        }
        return lines;
    }

    static List<int> Chosen(LightFilter f, int size)
    {
        var all = Enumerable.Range(0, size).ToList();
        if (f.Reverse) all.Reverse();
        List<int> list;
        if (f.Type == 2) list = f.P1 <= 0 ? [.. all.Skip(f.P0).Take(1)] : [.. all.Where((_, i) => i >= f.P0 && (i - f.P0) % f.P1 == 0)];
        else
        {
            int each = (int)Math.Ceiling(size / (double)Math.Clamp(f.P0, 1, size));
            list = [.. all.Skip((int)Math.Min(size, (long)Math.Max(0, f.P1) * each)).Take(each)];
            if (list.Count == 0) list = [all[Math.Abs(f.P1 % size)]];
        }
        return f.Limit is > 0 and < 1 && list.Count > 0 ? list[..Math.Max(1, (int)Math.Round(list.Count * f.Limit))] : list;
    }
}
