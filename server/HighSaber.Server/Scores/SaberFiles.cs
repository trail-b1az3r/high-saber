using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HighSaber.Server.Scores;

/// <summary>
/// ReeSabers presets as files: those in a recording (section REES, docs/BSRP.md) packed back into a .reesaber for BeatLeader's viewer,
/// and those that players keep on their profile for replays without any.
/// Presets come from players. They are only handed on as downloads, to a viewer that reads them in WebAssembly.
/// </summary>
public sealed class SaberFiles(string folder, ILogger<SaberFiles> log)
{
    public const int MostBytes = 8 * 1024 * 1024;
    const int MostJson = 4 * 1024 * 1024, MostModel = 4 * 1024 * 1024, MostModels = 16 * 1024 * 1024, LongestName = 60;
    /// <summary>What a preset can be for.</summary>
    public static readonly string[] Kinds = ["sabers", "notes", "bombs"];
    /// <summary>Sabers and notes a player can keep, and what all the sabers can weigh.</summary>
    public const int Most = 4, MostSaberBytes = 24_100 * 1024;
    /// <summary>Where a preset can be used, and the kind it takes.</summary>
    static readonly Dictionary<string, string> Places = new()
    {
        ["leftSaber"] = "sabers", ["rightSaber"] = "sabers", ["leftArrow"] = "notes", ["rightArrow"] = "notes", ["leftDot"] = "notes", ["rightDot"] = "notes", ["bomb"] = "bombs",
    };
    static readonly JsonDocumentOptions Deep = new() { MaxDepth = 128 };
    static readonly JsonSerializerOptions Whole = new() { MaxDepth = 256 };

    /// <param name="Hands">Which sabers it is for: "left", "right". Notes and bombs have none.</param>
    public sealed record Preset(string Part, string Name, string[] Hands);

    readonly Lock writing = new();

    /// <param name="Check">How a saber did when it was tried on a map: a state of <see cref="SaberCheck.Result"/>, or "waiting". Null for notes and bombs.</param>
    public sealed record Kept(string Name, long Bytes, string? Check = null);

    /// <param name="Picks">What is shown where, null for the game's own.</param>
    public sealed record Shelf(Kept[] Sabers, Kept[] Notes, Kept[] Bombs, Dictionary<string, string?> Picks);

    /// <summary>What a player keeps on their profile, and where each is used.</summary>
    public Shelf Of(long player)
    {
        Kept[] List(string kind) => [.. PathsOf(player, kind).Select(path => new Kept(NameOf(path, player, kind), new FileInfo(path).Length, kind == "sabers" ? CheckOf(path)?.State ?? Waiting(path) : null))];
        return new(List("sabers"), List("notes"), List("bombs"), Places.Keys.ToDictionary(place => place, place => PickOf(player, place) is { } path ? NameOf(path, player, Places[place]) : null));
    }

    /// <summary>What is wrong with it, or null when it was saved. One with the name of another takes its place.</summary>
    public string? Save(long player, string name, byte[] file)
    {
        if (Open(file) is not { } preset) return "This isn't a ReeSabers preset. Choose a .reesaber or .json file.";
        if (KindOf(preset.Json) is not { } kind) return "This preset isn't for sabers, notes or bombs.";
        Directory.CreateDirectory(folder);
        lock (writing)
        {
            string to = Path.Combine(folder, $"{player}-{kind}-{Clean(name)}.reesaber"), temporary = Path.Combine(folder, $"{player}-{kind}.tmp");
            // There is only ever one for the bombs, so a new one takes its place
            string[] others = [.. PathsOf(player, kind).Where(path => path != to)];
            if (kind != "bombs" && others.Length >= Most) return $"You already have {Most} presets for {kind}. Remove one first.";
            if (kind == "sabers" && others.Sum(path => new FileInfo(path).Length) + file.Length > MostSaberBytes) return "Your sabers can take up 24.1 MB together. Remove one first.";
            File.WriteAllBytes(temporary, file);
            File.Delete(CheckPath(to));
            File.Move(temporary, to, true);
            if (kind == "bombs") foreach (string old in others) File.Delete(old);
        }
        if (kind == "sabers") foreach (string path in PathsOf(player, kind)) if (CheckOf(path) == null) Waiting(path);
        log.LogInformation("Player {Player} has a new ReeSabers preset for {Kind}", player, kind);
        return null;
    }

    public void Remove(long player, string kind, string name)
    {
        lock (writing) foreach (string path in PathsOf(player, kind).Where(path => NameOf(path, player, kind) == name)) { File.Delete(path); File.Delete(CheckPath(path)); }
    }

    /// <summary>All presets of an account that is deleted.</summary>
    public void RemoveAll(long player)
    {
        if (!Directory.Exists(folder)) return;
        lock (writing) foreach (string file in Directory.EnumerateFiles(folder, $"{player}-*").ToList()) File.Delete(file);
    }

    // ---- the test of new sabers ----

    readonly HashSet<string> testing = [];
    readonly SemaphoreSlim one = new(1);

    static string CheckPath(string path) => Path.ChangeExtension(path, ".check.json");

    static SaberCheck.Result? CheckOf(string path)
    {
        try { return File.Exists(CheckPath(path)) ? JsonSerializer.Deserialize<SaberCheck.Result>(File.ReadAllBytes(CheckPath(path))) : null; }
        catch (Exception wrong) when (wrong is JsonException or IOException) { return null; }
    }

    /// <summary>Tries a saber in the background, unless that is happening already.</summary>
    string Waiting(string path)
    {
        lock (testing) if (!testing.Add(path)) return "waiting";
        _ = Task.Run(async () =>
        {
            await one.WaitAsync();
            try { while (!Test(path)) { } }
            catch (Exception wrong) { log.LogWarning(wrong, "The preset {File} couldn't be tried", Path.GetFileName(path)); }
            finally { one.Release(); lock (testing) testing.Remove(path); }
        });
        return "waiting";
    }

    /// <summary>False when another file has taken its place in the meantime.</summary>
    bool Test(string path)
    {
        if (!File.Exists(path)) return true;
        byte[] file = File.ReadAllBytes(path);
        var look = Open(file, MostModels) is { } preset ? SaberLook.Of(Element(preset), null, null, null, null, null, null) : null;
        var found = SaberCheck.Of(look?.Left ?? [], look?.Meshes);
        lock (writing)
        {
            if (!File.Exists(path)) return true;
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(file)) return false;
            string temporary = CheckPath(path) + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(found));
            File.Move(temporary, CheckPath(path), true);
        }
        log.LogInformation("The preset {File} cuts {Cut} of {Notes} notes: {State}", Path.GetFileName(path), found.Cut, found.Notes, found.State);
        return true;
    }

    static JsonElement Element((JsonObject Json, Dictionary<string, byte[]> Models, Dictionary<string, byte[]> Pictures) preset) => JsonSerializer.SerializeToElement(new
    {
        preset = preset.Json, models = preset.Models.ToDictionary(m => m.Key, m => Convert.ToBase64String(m.Value)), pictures = preset.Pictures.ToDictionary(p => p.Key, p => Convert.ToBase64String(p.Value)),
    }, Whole);

    /// <summary>Uses a preset in a place, null for the game's own. Says what is wrong, or null.</summary>
    public string? Pick(long player, string place, string? name)
    {
        if (!Places.TryGetValue(place, out string? kind)) return "There is no such place for a preset.";
        lock (writing)
        {
            if (name != null && !PathsOf(player, kind).Any(path => NameOf(path, player, kind) == name)) return "You don't have this preset any more.";
            var picks = PicksOf(player);
            picks[place] = name;
            Directory.CreateDirectory(folder);
            string temporary = Path.Combine(folder, $"{player}-picks.tmp");
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(picks));
            File.Move(temporary, PicksPath(player), true);
        }
        return null;
    }

    /// <summary>The presets a replay is shown with: its own, or else the player's.</summary>
    public Preset[] For(byte[]? section, long player)
    {
        if (Recorded(section) is not { } root) return OnProfile(player);
        var found = new List<Preset>();
        // Without its own entry, the right hand has the same as the left
        void Add(string part, params string[] hands) { if (root[part] is JsonObject one && one["preset"] is JsonObject) found.Add(new(part, Name(one), hands)); }
        if (root.ContainsKey("right")) { Add("left", "left"); Add("right", "right"); } else Add("left", "left", "right");
        Add("notes");
        Add("bombs");
        return [.. found];
    }

    /// <summary>BeatLeader's viewer has one preset for all notes: the one for arrows.</summary>
    Preset[] OnProfile(long player)
    {
        var found = new List<Preset>();
        void Add(string place, string part, params string[] hands) { if (PickOf(player, place) is { } path) found.Add(new(part, NameOf(path, player, Places[place]), hands)); }
        if (PickOf(player, "leftSaber") == PickOf(player, "rightSaber")) Add("leftSaber", "left", "left", "right"); else { Add("leftSaber", "left", "left"); Add("rightSaber", "right", "right"); }
        Add(PickOf(player, "leftArrow") == null ? "rightArrow" : "leftArrow", "notes");
        Add("bomb", "bombs");
        return [.. found];
    }

    /// <summary>One of <see cref="For"/> as a file.</summary>
    public byte[]? Pack(byte[]? section, long player, string part)
    {
        if (Recorded(section) is not { } root)
        {
            string? path = part switch { "left" => PickOf(player, "leftSaber"), "right" => PickOf(player, "rightSaber"), "notes" => PickOf(player, "leftArrow") ?? PickOf(player, "rightArrow"), "bombs" => PickOf(player, "bomb"), _ => null };
            return path == null ? null : File.ReadAllBytes(path);
        }
        if (root[part] is not JsonObject one || one["preset"] is not JsonObject preset) return null;
        // The file on the profile has the pictures too
        string kind = part is "left" or "right" ? "sabers" : part;
        if (PathsOf(player, kind).FirstOrDefault(path => NameOf(path, player, kind) == Clean(Name(one))) is { } same) return File.ReadAllBytes(same);
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            void Write(string name, byte[] content) { using var to = zip.CreateEntry(name, CompressionLevel.Fastest).Open(); to.Write(content); }
            Write("preset.json", JsonSerializer.SerializeToUtf8Bytes(preset));
            foreach (var (name, model) in one["models"] as JsonObject ?? [])
                if (name.Length <= 200 && !name.Split('/', '\\').Contains("..") && model is JsonValue text && text.TryGetValue(out string? packed) && BytesOf(packed) is { } content) Write("geometry/" + name, content);
            foreach (var (name, picture) in one["pictures"] as JsonObject ?? [])
                if (name.Length <= 200 && !name.Split('/', '\\').Contains("..") && picture is JsonValue text && text.TryGetValue(out string? packed) && BytesOf(packed) is { } content) Write("textures/" + name, content);
        }
        return bytes.ToArray();
    }

    /// <summary>What a replay is drawn with: its recording's presets, or else the player's.</summary>
    public SaberLook.Hands? LookOf(byte[]? section, long player)
    {
        if (Recorded(section) is { } recorded)
        {
            // Older recordings have no pictures, but the same preset on the profile does
            foreach (var (part, kind) in new[] { ("left", "sabers"), ("right", "sabers"), ("notes", "notes"), ("bombs", "bombs") })
            {
                if (recorded[part] is not JsonObject one || one["preset"] is not JsonObject preset || one["pictures"] is JsonObject { Count: > 0 } || PicturesOf(preset).Count == 0) continue;
                if (PathsOf(player, kind).FirstOrDefault(path => NameOf(path, player, kind) == Clean(Name(one))) is { } same && Open(File.ReadAllBytes(same), MostModels) is { } file)
                    one["pictures"] = JsonSerializer.SerializeToNode(file.Pictures.ToDictionary(p => p.Key, p => Convert.ToBase64String(p.Value)));
            }
            return SaberLook.Read(JsonSerializer.SerializeToElement(recorded, Whole));
        }
        var read = new Dictionary<string, JsonElement>();
        int room = MostModels;
        JsonElement? Given(string place)
        {
            if (PickOf(player, place) is not { } path) return null;
            if (read.TryGetValue(path, out var known)) return known;
            if (Open(File.ReadAllBytes(path), room) is not { } one) return null;
            room -= one.Models.Sum(m => m.Value.Length);
            return read[path] = Element(one);
        }
        // A saber's preset can bring notes and bombs of its own. Those are used while the player keeps none
        JsonElement? Or(string place) => Given(place) ?? (PathsOf(player, Places[place]).Length == 0 ? Given("leftSaber") : null);
        var look = SaberLook.Of(Given("leftSaber"), Given("rightSaber"), Or("leftArrow"), Or("rightArrow"), Or("leftDot"), Or("rightDot"), Or("bomb"));
        SaberLook.Part[]? Right(SaberLook.Part[]? parts, string place) => parts == null || PickOf(player, place) is not { } path ? parts : SaberCheck.Apply(parts, CheckOf(path));
        return look == null ? null : look with { Left = Right(look.Left, "leftSaber"), Right = Right(look.Right, "rightSaber") };
    }

    static JsonObject? Recorded(byte[]? section)
    {
        if (section == null || section.Length > SaberLook.MaxBytes) return null;
        try { return JsonNode.Parse(section, documentOptions: Deep) as JsonObject; }
        catch (JsonException) { return null; }
    }

    static byte[]? BytesOf(string? text) { try { return text == null ? null : Convert.FromBase64String(text); } catch (FormatException) { return null; } }
    static string Name(JsonObject preset) => preset["name"] is JsonValue name && name.TryGetValue(out string? text) && text.Length > 0 ? text : "Preset";

    /// <summary>A name that can be a part of a file's name.</summary>
    static string Clean(string name)
    {
        foreach (string ending in new[] { ".reesaber", ".json" }) if (name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) name = name[..^ending.Length];
        name = string.Concat(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' or '(' or ')')).Trim();
        return name.Length == 0 ? "Preset" : name.Length > LongestName ? name[..LongestName].Trim() : name;
    }

    /// <summary>The oldest first.</summary>
    string[] PathsOf(long player, string kind) => !Kinds.Contains(kind) || !Directory.Exists(folder) ? [] : [.. Directory.EnumerateFiles(folder, $"{player}-{kind}-*.reesaber").OrderBy(File.GetCreationTimeUtc).ThenBy(path => path, StringComparer.Ordinal)];
    string PicksPath(long player) => Path.Combine(folder, $"{player}-picks.json");

    Dictionary<string, string?> PicksOf(long player)
    {
        try { return File.Exists(PicksPath(player)) ? JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllBytes(PicksPath(player))) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    /// <summary>The file for a place: the picked one, the first one as long as nothing was picked, or null for the game's own.</summary>
    string? PickOf(long player, string place)
    {
        string kind = Places[place];
        string[] all = PathsOf(player, kind);
        if (!PicksOf(player).TryGetValue(place, out string? name)) return all.FirstOrDefault();
        return name == null ? null : all.FirstOrDefault(path => NameOf(path, player, kind) == name) ?? all.FirstOrDefault();
    }

    static string NameOf(string path, long player, string kind) => Path.GetFileNameWithoutExtension(path)[$"{player}-{kind}-".Length..];

    static string? KindOf(JsonObject preset)
    {
        static int? TypeOf(JsonNode? of) => (of as JsonObject)?["Type"] is JsonValue type && type.TryGetValue(out int number) ? number : null;
        // Older files don't say it and are always sabers
        int type = TypeOf(preset["RootSettings"]) ?? ((preset["Roots"] as JsonArray)?.Select(TypeOf).FirstOrDefault(t => t != null) ?? 0);
        return type switch { 0 => "sabers", 12 => "bombs", >= 7 and <= 13 => "notes", _ => null };
    }

    /// <summary>Reads a .reesaber (a zip, or plain JSON when it is from an older version). Every length in it may be a lie.</summary>
    static (JsonObject Json, Dictionary<string, byte[]> Models, Dictionary<string, byte[]> Pictures)? Open(byte[] file, int room = 0)
    {
        Dictionary<string, byte[]> models = [], pictures = [];
        try
        {
            byte[]? json = file;
            if (file.AsSpan().StartsWith("PK"u8))
            {
                using var zip = new ZipArchive(new MemoryStream(file));
                json = zip.GetEntry("preset.json") is { } entry ? Unpack(entry, MostJson) : null;
                foreach (var one in zip.Entries.Where(e => e.FullName.StartsWith("geometry/", StringComparison.Ordinal) && room > 0).Take(32))
                    if (Unpack(one, Math.Min(room, MostModel)) is { Length: > 0 } model) { models[one.FullName["geometry/".Length..]] = model; room -= model.Length; }
            }
            if (json == null || json.Length > MostJson) return null;
            if (json.AsSpan().StartsWith("\uFEFF"u8)) json = json[3..];
            if (JsonNode.Parse(json, documentOptions: Deep) is not JsonObject preset || preset["Modules"] is not JsonArray && preset["Roots"] is not JsonArray) return null;
            if (room > 0 && file.AsSpan().StartsWith("PK"u8))
            {
                using var zip = new ZipArchive(new MemoryStream(file));
                foreach (string name in PicturesOf(preset)) if (zip.GetEntry("textures/" + name) is { } one && Unpack(one, SaberLook.MaxPicture) is { Length: > 0 } picture) pictures[name] = picture;
            }
            return (preset, models, pictures);
        }
        catch (Exception wrong) when (wrong is JsonException or InvalidDataException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>The pictures that its trails use.</summary>
    static HashSet<string> PicturesOf(JsonObject preset)
    {
        var found = new HashSet<string>();
        void Walk(JsonNode? at, bool trail)
        {
            if (at is JsonArray list) foreach (var inside in list) Walk(inside, trail);
            if (at is not JsonObject one) return;
            if (one["ModuleId"] is JsonValue id && id.TryGetValue(out string? module)) trail = module.EndsWith("trail", StringComparison.Ordinal);
            foreach (var (key, inside) in one)
                if (key is not ("customTextureId" or "opacityTextureId")) Walk(inside, trail);
                else if (trail && found.Count < 16 && inside is JsonValue text && text.TryGetValue(out string? name) && name is not ("" or "None")) found.Add(name);
        }
        Walk(preset, false);
        return found;
    }

    static byte[]? Unpack(ZipArchiveEntry entry, int most)
    {
        using var from = entry.Open();
        using var to = new MemoryStream();
        var buffer = new byte[81920];
        for (int read; (read = from.Read(buffer)) > 0; to.Write(buffer, 0, read)) if (to.Length + read > most) return null;
        return to.ToArray();
    }
}
