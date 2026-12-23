using System.Text.Json;

namespace HighSaber.Server.Scores;

/// <summary>
/// Reads the ReeSabers presets of a recording (section REES, docs/BSRP.md) and leaves what the viewer draws: blades, trails and models, of sabers, notes and bombs.
/// Everything in it comes from a player, so only numbers get through, and only so many of them.
/// </summary>
public static class SaberLook
{
    public const int MaxBytes = 4 * 1024 * 1024, MaxPicture = 5 * 1024 * 1024 / 2, MaxPictures = 4 * 1024 * 1024;
    const int MaxParts = 48, MaxPoints = 48, MaxDepth = 12, MaxMeshes = 16, MaxCorners = 30000, MoreMeshes = 48, MoreCorners = 90000;

    /// <param name="Way">From the saber's handle to the part: position, rotation in degrees, scale and degrees a second, 3 numbers each.</param>
    /// <param name="Shape">Time and value, flat. Times go from 0 at the bottom or the newest end to 1.</param>
    /// <param name="Colors">Time, red, green, blue and how solid it is, flat. 0 only adds light.</param>
    /// <param name="Own">It takes the hue of the player's saber.</param>
    /// <param name="Side">Which side isn't drawn. 0: both are, 1: the front, 2: the back.</param>
    public sealed record Part(string Kind, float[][] Way, float[] Size, float[] Shape, float[] Colors, float[] Alpha, bool Own, int Side, int Order, Model? Model = null, Band? Band = null);

    /// <summary>What a trail has besides. Its shape, colours and alpha are along it, these are across it, from its tip to the hand.</summary>
    /// <param name="Faces">It turns to whoever looks, with its middle at the offset. Otherwise it lies in the blade, from the offset towards the hand.</param>
    /// <param name="Mix">0 adds its light to what is behind it, 1 takes it away, 2 covers it.</param>
    /// <param name="Picture">Gives its colours.</param>
    /// <param name="Opacity">How much of it is seen: its red.</param>
    public sealed record Band(bool Faces, int Mix, float[] Shape, float[] Colors, float[] Alpha, Picture? Picture, Picture? Opacity);

    /// <param name="File">Which of <see cref="Hands.Pictures"/>.</param>
    /// <param name="Place">How often it is repeated and where it starts, each along and across.</param>
    /// <param name="Moves">How far it moves in a second.</param>
    /// <param name="Sheet">For one with several pictures in it: how many, how many in a row and in a column, and how long each is shown.</param>
    public sealed record Picture(int File, float[] Place, float[] Moves, float[] Sheet);

    /// <param name="Mesh">Which of <see cref="Hands.Meshes"/>.</param>
    /// <param name="Grown">Meters that every corner is moved out.</param>
    /// <param name="Turned">Its faces look the other way.</param>
    /// <param name="Solid">Drawn like a note, with light and shadow. Otherwise it is light and glass.</param>
    /// <param name="Covers">What is behind it isn't seen.</param>
    public sealed record Model(int Mesh, float Grown, bool Turned, bool Solid, bool Covers);

    /// <summary>What notes and bombs are drawn with. Null for what the preset leaves to the game.</summary>
    /// <param name="DotNote">For the notes with a dot, where those have their own. Empty for the game's.</param>
    public sealed record Things(Part[]? Note, Part[]? Arrow, Part[]? Dot, Part[]? Head, Part[]? Link, Part[]? Bomb, Part[]? DotNote = null);

    /// <param name="RightNotes">For the right hand, where that has its own.</param>
    /// <param name="Pictures">PNG or JPEG files in base64.</param>
    public sealed record Hands(Part[]? Left, Part[]? Right, Things? Notes = null, SaberModels.Mesh[]? Meshes = null, Things? RightNotes = null, string[]? Pictures = null);

    /// <summary>The models of one preset, and those that are used.</summary>
    sealed class Shelf(JsonElement models, JsonElement pictures, List<SaberModels.Mesh> used, List<string> shown, Dictionary<string, int> known, bool more)
    {
        public int? Picture(string name)
        {
            if (At(pictures, name) is not { ValueKind: JsonValueKind.String } file || file.GetString() is not { Length: > 0 and <= MaxPicture / 3 * 4 + 4 } text) return null;
            if (shown.IndexOf(text) is >= 0 and var before) return before;
            // PNG and JPEG
            if (shown.Sum(p => p.Length) + text.Length > MaxPictures / 3 * 4 || !(text.StartsWith("iVBORw0KGgo", StringComparison.Ordinal) || text.StartsWith("/9j/", StringComparison.Ordinal)) || !System.Buffers.Text.Base64.IsValid(text)) return null;
            // A small file can say that it is a huge picture
            if (Accounts.Profiles.ImageOf(Convert.FromBase64String(text)) is not { Width: <= 8192, Height: <= 8192 } size || size.Width * size.Height > 4096 * 4096) return null;
            shown.Add(text);
            return shown.Count - 1;
        }

        public int? Find(string name)
        {
            var file = At(models, name);
            if (file.ValueKind != JsonValueKind.String || file.GetString() is not { Length: > 0 } text) return null;
            if (known.TryGetValue(text, out int index)) return index < 0 ? null : index;
            var mesh = used.Count < (more ? MoreMeshes : MaxMeshes) && file.TryGetBytesFromBase64(out byte[]? bytes) ? SaberModels.Read(bytes) : null;
            if (mesh != null && used.Sum(m => m.Points.Length) + mesh.Points.Length > (more ? MoreCorners : MaxCorners) * 3) mesh = null;
            if (mesh == null) { known[text] = -1; return null; }
            used.Add(mesh);
            return known[text] = used.Count - 1;
        }
    }

    /// <summary>Null when it is no ReeSabers section.</summary>
    public static Hands? Read(byte[]? section)
    {
        if (section == null || section.Length > MaxBytes) return null;
        try
        {
            using var json = JsonDocument.Parse(section, new JsonDocumentOptions { MaxDepth = 128 });
            return Read(json.RootElement);
        }
        catch (JsonException) { return null; }
    }

    public static Hands? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var meshes = new List<SaberModels.Mesh>();
        var pictures = new List<string>();
        var known = new Dictionary<string, int>();
        Part[]? Hand(string name) => Parts(At(root, name), 0, meshes, pictures, known);
        var left = Hand("left");
        // Without its own entry, the right hand has the same as the left
        var right = root.TryGetProperty("right", out _) ? Hand("right") : left;
        // Which of the presets dress notes and bombs, they say themselves
        Part[]? One(params int[] kinds) => kinds.SelectMany(kind => new[] { "notes", "bombs", "left", "right" }.Select(name => Parts(At(root, name), kind, meshes, pictures, known))).FirstOrDefault(parts => parts != null);
        var notes = new Things(One(7), One(8), One(9), One(10), One(11, 13), One(12));
        if (notes == new Things(null, null, null, null, null, null)) notes = null;
        return left == null && right == null && notes == null ? null : new(left, right, notes, meshes.Count == 0 ? null : [.. meshes], Pictures: pictures.Count == 0 ? null : [.. pictures]);
    }

    /// <summary>From presets that a player picked for each place. One that isn't there leaves its place to the game.</summary>
    public static Hands? Of(JsonElement? left, JsonElement? right, JsonElement? leftArrow, JsonElement? rightArrow, JsonElement? leftDot, JsonElement? rightDot, JsonElement? bomb)
    {
        var meshes = new List<SaberModels.Mesh>();
        var pictures = new List<string>();
        var known = new Dictionary<string, int>();
        Part[]? One(JsonElement? from, params int[] kinds) => from is { } given ? kinds.Select(kind => Parts(given, kind, meshes, pictures, known, true)).FirstOrDefault(parts => parts != null) : null;
        Things Notes(JsonElement? arrow, JsonElement? dot) => new(One(arrow, 7), One(arrow, 8), One(dot, 9), One(arrow, 10), One(arrow, 11, 13), One(bomb, 12), One(dot, 7) ?? []);
        var hands = new Hands(One(left, 0), One(right, 0), Notes(leftArrow, leftDot), null, Notes(rightArrow, rightDot));
        static bool Nothing(Things of) => of is { Note: null, Arrow: null, Dot: null, Head: null, Link: null, Bomb: null, DotNote.Length: 0 };
        if (Nothing(hands.Notes!) && Nothing(hands.RightNotes!)) hands = hands with { Notes = null, RightNotes = null };
        return hands is { Left: null, Right: null, Notes: null } ? null : hands with { Meshes = meshes.Count == 0 ? null : [.. meshes], Pictures = pictures.Count == 0 ? null : [.. pictures] };
    }

    /// <summary>One kind of thing out of a preset. 0: sabers, 7: notes, 8: arrows, 9: dots, 10: the first note of a chain, 11 and 13: its links, 12: bombs.</summary>
    static Part[]? Parts(JsonElement given, int wanted, List<SaberModels.Mesh> meshes, List<string> pictures, Dictionary<string, int> known, bool more = false)
    {
        var preset = At(given, "preset");
        var modules = At(preset, "Modules");
        static bool Is(JsonElement of, int kind) => At(of, "Type") is { ValueKind: JsonValueKind.Number } type && type.TryGetInt32(out int found) && found == kind;
        // Older files are always sabers. Newer ones can hold notes, bombs and places
        if (modules.ValueKind == JsonValueKind.Array) { if (wanted != 0 && !Is(At(preset, "RootSettings"), wanted)) return null; }
        else foreach (var one in List(At(preset, "Roots"))) if (Is(one, wanted)) { modules = At(one, "Modules"); break; }
        if (modules.ValueKind != JsonValueKind.Array) return null;
        var parts = new List<Part>();
        int seen = 0;
        Walk(modules, modules, [WayOf(At(preset, "LocalTransform"), default)], parts, 0, ref seen, new(At(given, "models"), At(given, "pictures"), meshes, pictures, known, more), wanted);
        return parts.Count == 0 ? null : [.. parts];
    }

    static void Walk(JsonElement modules, JsonElement all, float[][] way, List<Part> parts, int depth, ref int seen, Shelf shelf, int wanted)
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
                case "reezonate.simple-trail": if (Trail(config, here, shelf) is { } trail) parts.Add(trail); break;
                case "reezonate.vanilla-saber": parts.Add(new("game", here, [], [], [], [], true, 0, 0)); break;
                case "reezonate.custom-model" when shelf.Find(Text(At(config, "MeshSettings"), "modelId")) is { } mesh: parts.Add(Drawn(config, here, mesh, wanted)); break;
                case "reezonate.clone" when Find(all, Text(At(config, "Reference"), "Absolute")) is { } original: Walk(original, all, here, parts, depth + 1, ref seen, shelf, wanted); break;
            }
            Walk(At(module, "Children"), all, here, parts, depth + 1, ref seen, shelf, wanted);
        }
    }

    static Part Drawn(JsonElement config, float[][] way, int mesh, int wanted)
    {
        var how = At(config, "MeshSettings");
        var material = At(config, "MaterialSettings");
        var color = At(material, "color");
        float scale = Number(how, "scale", 1, -1000, 1000);
        float Side(string axis) => At(how, "mirror" + axis).ValueKind == JsonValueKind.True ? -scale : scale;
        float[] size = [Side("X"), Side("Y"), Side("Z")];
        float[] colors = [0, Number(color, "r", 1, 0, 20), Number(color, "g", 1, 0, 20), Number(color, "b", 1, 0, 20), Number(color, "a", 1, 0, 1)];
        // One preset is for the notes of both hands, so its colour can only stand for theirs. Bombs belong to nobody
        bool forced = At(config, "ForceColorOverride").ValueKind == JsonValueKind.True, own = wanted != 12 && (wanted != 0 && !forced || TakesOwnColor(config, colors));
        // Presets are made with 0 hiding the back, 1 the front as for outlines. The colour's alpha is how much it glows, not how solid it is
        int side = (int)Number(material, "cullMode", 0, 0, 2) switch { 0 => 2, 1 => 1, _ => 0 };
        float solid = Number(material, "opacity", 1, 0, 1);
        return new("model", size is [1, 1, 1] ? way : [.. way, [0, 0, 0, 0, 0, 0, .. size, 0, 0, 0]], [], [], colors, [0, solid], own, side, (int)Number(material, "renderQueue", 3000, 2000, 4000),
            new(mesh, Number(how, "inflate", 0, -1000, 1000) / 1000, At(how, "flipNormals").ValueKind == JsonValueKind.True, solid > .99f, At(material, "depthWrite").ValueKind == JsonValueKind.True));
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

    static Part? Trail(JsonElement config, float[][] way, Shelf shelf)
    {
        var mesh = At(config, "MeshSettings");
        var material = At(config, "MaterialSettings");
        var along = At(At(material, "maskSettings"), "lengthMappings");
        var across = At(At(material, "maskSettings"), "widthMappings");
        var general = At(material, "generalSettings");
        float[] colors = Colors(At(along, "colorOverValue"));
        bool faces = Number(material, "trailType", 0, 0, 1) == 0, lost = false;
        Picture? Shown(string name, string tiles, string moves)
        {
            string file = Text(general, name);
            if (file is "" or "None") return null;
            if (shelf.Picture(file) is not { } index) { lost = true; return null; }
            var tile = At(general, tiles);
            var scroll = At(general, moves);
            var sheet = At(general, "animationLayout");
            return new(index, [Number(tile, "x", 1, -100, 100), Number(tile, "y", 1, -100, 100), Number(tile, "z", 0, -100, 100), Number(tile, "w", 0, -100, 100)], [Number(scroll, "x", 0, -100, 100), Number(scroll, "y", 0, -100, 100)],
                [(int)Number(sheet, "totalFrames", 1, 1, 4096), (int)Number(sheet, "framesPerRow", 1, 1, 64), (int)Number(sheet, "framesPerColumn", 1, 1, 64), Number(sheet, "frameDuration", 1, .001f, 1000)]);
        }
        var band = new Band(faces, (int)Number(general, "blendingMode", 0, 0, 2), Curve(At(across, "scaleOverValue")), Colors(At(across, "colorOverValue")), Curve(At(across, "alphaOverValue")),
            Shown("customTextureId", "tilingLayout", "uvScroll"), Shown("opacityTextureId", "opacityTilingLayout", "opacityUvScroll"));
        // Recordings can come without pictures. A wide one is mostly empty in its picture, and would be a plain sheet of light without
        if (lost && !faces && Number(material, "width", .02f, 0, 2) > .25f) return null;
        return new("trail", way, [Number(mesh, "TrailLength", .1f, 0, 1), Number(material, "width", .02f, 0, 2), Number(material, "offset", 1, -3, 3)], Curve(At(along, "scaleOverValue")), colors, Curve(At(along, "alphaOverValue")),
            TakesOwnColor(config, colors), 0, (int)Number(general, "renderQueue", 3000, 2000, 4000), Band: band);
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
