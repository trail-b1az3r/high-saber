using System.Text.Json;

namespace HighSaber.Server.Scores;

/// <summary>
/// Reads the ReeSabers presets of a recording (section REES, docs/BSRP.md) and leaves what the viewer draws: blades and trails.
/// Everything in it comes from a player, so only numbers get through, and only so many of them.
/// </summary>
public static class SaberLook
{
    public const int MaxBytes = 4 * 1024 * 1024;
    const int MaxParts = 48, MaxPoints = 48, MaxDepth = 12;

    /// <param name="Way">From the saber's handle to the part: position, rotation in degrees, scale and degrees a second, 3 numbers each.</param>
    /// <param name="Shape">Time and value, flat. Times go from 0 at the bottom or the newest end to 1.</param>
    /// <param name="Colors">Time, red, green, blue and how solid it is, flat. 0 only adds light.</param>
    /// <param name="Own">It takes the hue of the player's saber.</param>
    /// <param name="Side">Which side isn't drawn. 0: both are, 1: the front, 2: the back.</param>
    public sealed record Part(string Kind, float[][] Way, float[] Size, float[] Shape, float[] Colors, float[] Alpha, bool Own, int Side, int Order);

    public sealed record Hands(Part[]? Left, Part[]? Right);

    /// <summary>Null when it is no ReeSabers section.</summary>
    public static Hands? Read(byte[]? section)
    {
        if (section == null || section.Length > MaxBytes) return null;
        try
        {
            using var json = JsonDocument.Parse(section, new JsonDocumentOptions { MaxDepth = 128 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var left = Hand(root, "left");
            // Without its own entry, the right hand has the same as the left
            var right = root.TryGetProperty("right", out _) ? Hand(root, "right") : left;
            return left == null && right == null ? null : new(left, right);
        }
        catch (JsonException) { return null; }
    }

    static Part[]? Hand(JsonElement root, string name)
    {
        var preset = At(At(root, name), "preset");
        var modules = At(preset, "Modules");
        // Newer files can also hold notes, bombs and places. Sabers are type 0
        if (modules.ValueKind != JsonValueKind.Array)
            foreach (var one in List(At(preset, "Roots"))) if (At(one, "Type") is { ValueKind: JsonValueKind.Number } type && type.TryGetInt32(out int kind) && kind == 0) { modules = At(one, "Modules"); break; }
        if (modules.ValueKind != JsonValueKind.Array) return null;
        var parts = new List<Part>();
        int seen = 0;
        Walk(modules, modules, [WayOf(At(preset, "LocalTransform"), default)], parts, 0, ref seen);
        return parts.Count == 0 ? null : [.. parts];
    }

    static void Walk(JsonElement modules, JsonElement all, float[][] way, List<Part> parts, int depth, ref int seen)
    {
        if (depth >= MaxDepth) return;
        foreach (var module in List(modules))
        {
            if (parts.Count >= MaxParts || ++seen > 512) return;
            var config = At(module, "Config");
            // What hangs on a part that is off isn't there either
            if (At(config, "Enabled").ValueKind == JsonValueKind.False) continue;
            var here = way.Append(WayOf(At(config, "LocalTransform"), At(config, "RotationSpeed"))).Where(w => w.Length > 0).ToArray();
            switch (Text(module, "ModuleId"))
            {
                case "reezonate.blur-saber": parts.Add(Blade(config, here)); break;
                case "reezonate.simple-trail": parts.Add(Trail(config, here)); break;
                case "reezonate.vanilla-saber": parts.Add(new("game", here, [], [], [], [], true, 0, 0)); break;
                case "reezonate.clone" when Find(all, Text(At(config, "Reference"), "Absolute")) is { } original: Walk(original, all, here, parts, depth + 1, ref seen); break;
            }
            Walk(At(module, "Children"), all, here, parts, depth + 1, ref seen);
        }
    }

    static Part Blade(JsonElement config, float[][] way)
    {
        var mesh = At(config, "MeshSettings");
        if (mesh.ValueKind != JsonValueKind.Object) mesh = At(config, "SaberSettings");
        var material = At(config, "MaterialSettings");
        var mask = At(material, "maskSettings");
        if (mask.ValueKind != JsonValueKind.Object) mask = At(mesh, "maskSettings");
        var blade = At(mask, "bladeMappings");
        float thick = At(mesh, "radius").ValueKind == JsonValueKind.Number ? Number(mesh, "radius", .013f, 0, 1) : Number(mesh, "thickness", 1, 0, 20) * .0132f;
        float[] colors = Colors(At(blade, "colorOverValue"));
        return new("blade", way, [Number(mesh, "zOffsetFrom", 0, -3, 3), Number(mesh, "zOffsetTo", 1, -3, 3), thick], Curve(At(mesh, "saberProfile")), colors, Curve(At(blade, "alphaOverValue")),
            TakesOwnColor(config, colors), (int)Number(material, "cullMode", 0, 0, 2), (int)Number(material, "renderQueue", 3000, 2000, 4000));
    }

    static Part Trail(JsonElement config, float[][] way)
    {
        var mesh = At(config, "MeshSettings");
        var material = At(config, "MaterialSettings");
        var along = At(At(material, "maskSettings"), "lengthMappings");
        float[] colors = Colors(At(along, "colorOverValue"));
        return new("trail", way, [Number(mesh, "TrailLength", .1f, 0, 1), Number(material, "width", .02f, 0, 2), Number(material, "offset", 1, -3, 3)], Curve(At(along, "scaleOverValue")), colors, Curve(At(along, "alphaOverValue")),
            TakesOwnColor(config, colors), 0, (int)Number(At(material, "generalSettings"), "renderQueue", 3000, 2000, 4000));
    }

    /// <summary>
    /// ReeSabers can turn a part to the hue of the player's saber: when the part asks for it (mode 3, forced), and mostly for presets in plain red,
    /// which is what its editor starts with. Which mode a player chose for a whole preset isn't in the preset.
    /// </summary>
    static bool TakesOwnColor(JsonElement config, float[] colors)
    {
        if (At(config, "ForceColorOverride").ValueKind == JsonValueKind.True) return Number(At(config, "ColorOverride"), "type", 0, 0, 100) == 3;
        for (int i = 0; i < colors.Length; i += 5) if (colors[i + 1] <= 0 || colors[i + 2] != 0 || colors[i + 3] != 0) return false;
        return true;
    }

    static float[] WayOf(JsonElement transform, JsonElement spin)
    {
        float[] way = [.. Three(At(transform, "Position"), 0, 10), .. Three(At(transform, "Rotation"), 0, 3600), .. Three(At(transform, "Scale"), 1, 100), .. Three(spin, 0, 7200)];
        return way.AsSpan().SequenceEqual([0, 0, 0, 0, 0, 0, 1, 1, 1, 0, 0, 0]) ? [] : way;
    }

    static float[] Three(JsonElement v, float otherwise, float limit) => [Number(v, "x", otherwise, -limit, limit), Number(v, "y", otherwise, -limit, limit), Number(v, "z", otherwise, -limit, limit)];

    /// <summary>"0/2/1": the module's place in the tree, as a list of one.</summary>
    static JsonElement? Find(JsonElement modules, string path)
    {
        string[] steps = path.Split('/', MaxDepth + 1);
        if (steps.Length > MaxDepth) return null;
        var list = modules;
        JsonElement found = default;
        foreach (string step in steps)
        {
            if (!int.TryParse(step, out int index) || index < 0 || list.ValueKind != JsonValueKind.Array || index >= list.GetArrayLength()) return null;
            found = list[index];
            list = At(found, "Children");
        }
        // Its own place doesn't count for a copy, but what hangs on it does
        return JsonSerializer.SerializeToElement(new[] { found });
    }

    static float[] Curve(JsonElement curve) => Points(curve, 1, value => [Finite(value, 1, -100, 100)]);

    static float[] Colors(JsonElement curve) => Points(curve, 4, value => [Number(value, "r", 1, 0, 20), Number(value, "g", 1, 0, 20), Number(value, "b", 1, 0, 20), Number(value, "a", 1, 0, 1)]);

    /// <summary>Straight lines between points: what the curve jumps at gets two points, and what eases gets a few on the way.</summary>
    static float[] Points(JsonElement curve, int width, Func<JsonElement, float[]> read)
    {
        var keys = List(At(curve, "controlPoints")).Take(MaxPoints).Select(p => (Time: Number(p, "time", 0, 0, 1), Value: read(At(p, "value")))).OrderBy(p => p.Time).ToArray();
        if (keys.Length == 0) return [0, .. Enumerable.Repeat(1f, width)];
        int how = (int)Number(curve, "interpolationType", 1, 0, 3);
        var points = new List<float>();
        void Add(float time, IEnumerable<float> value) { if (points.Count < 4 * MaxPoints * (width + 1)) { points.Add(time); points.AddRange(value); } }
        Add(keys[0].Time, keys[0].Value);
        for (int i = 1; i < keys.Length; i++)
        {
            var (a, b) = (keys[i - 1], keys[i]);
            if (how == 2) Add(b.Time, a.Value);
            if (how == 3 && b.Time > a.Time) foreach (float t in new[] { .25f, .5f, .75f }) Add(a.Time + (b.Time - a.Time) * t, a.Value.Zip(b.Value, (x, y) => x + (y - x) * t * t * (3 - 2 * t)));
            Add(b.Time, b.Value);
        }
        return [.. points];
    }

    static JsonElement At(JsonElement v, string name) => v.ValueKind == JsonValueKind.Object && v.TryGetProperty(name, out var found) ? found : default;
    static IEnumerable<JsonElement> List(JsonElement v) => v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
    static string Text(JsonElement v, string name) => At(v, name) is { ValueKind: JsonValueKind.String } text ? text.GetString()! : "";
    static float Number(JsonElement v, string name, float otherwise, float low, float high) => Finite(At(v, name), otherwise, low, high);
    static float Finite(JsonElement v, float otherwise, float low, float high) => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double n) && double.IsFinite(n) ? (float)Math.Clamp(n, low, high) : otherwise;
}
