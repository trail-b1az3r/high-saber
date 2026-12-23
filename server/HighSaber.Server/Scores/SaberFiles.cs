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
    const int MostJson = 4 * 1024 * 1024, MostModel = 1024 * 1024, MostModels = 2 * 1024 * 1024, LongestName = 60;
    /// <summary>What a preset can be for.</summary>
    public static readonly string[] Kinds = ["sabers", "notes", "bombs"];
    static readonly JsonDocumentOptions Deep = new() { MaxDepth = 128 };

    /// <param name="Hands">Which sabers it is for: "left", "right". Notes and bombs have none.</param>
    public sealed record Preset(string Part, string Name, string[] Hands);

    readonly Lock writing = new();

    /// <summary>What a player keeps on their profile: the kind to the preset's name.</summary>
    public Dictionary<string, string> Of(long player)
    {
        var found = new Dictionary<string, string>();
        foreach (string kind in Kinds) if (PathOf(player, kind) is { } path) found[kind] = NameOf(path, player, kind);
        return found;
    }

    /// <summary>What is wrong with it, or null when it was saved.</summary>
    public string? Save(long player, string name, byte[] file)
    {
        if (Open(file) is not { } preset) return "This isn't a ReeSabers preset. Choose a .reesaber or .json file.";
        if (KindOf(preset.Json) is not { } kind) return "This preset isn't for sabers, notes or bombs.";
        Directory.CreateDirectory(folder);
        lock (writing)
        {
            string to = Path.Combine(folder, $"{player}-{kind}-{Clean(name)}.reesaber"), temporary = Path.Combine(folder, $"{player}-{kind}.tmp");
            File.WriteAllBytes(temporary, file);
            Remove(player, kind);
            File.Move(temporary, to, true);
        }
        log.LogInformation("Player {Player} has a new ReeSabers preset for {Kind}", player, kind);
        return null;
    }

    public void Remove(long player, string kind)
    {
        lock (writing) while (PathOf(player, kind) is { } path) File.Delete(path);
    }

    /// <summary>The presets a replay is shown with: its own, or else the player's.</summary>
    public Preset[] For(byte[]? section, long player)
    {
        if (Recorded(section) is not { } root) return [.. Of(player).Select(p => new Preset(p.Key, p.Value, p.Key == "sabers" ? ["left", "right"] : []))];
        var found = new List<Preset>();
        // Without its own entry, the right hand has the same as the left
        void Add(string part, params string[] hands) { if (root[part] is JsonObject one && one["preset"] is JsonObject) found.Add(new(part, Name(one), hands)); }
        if (root.ContainsKey("right")) { Add("left", "left"); Add("right", "right"); } else Add("left", "left", "right");
        Add("notes");
        Add("bombs");
        return [.. found];
    }

    /// <summary>One of <see cref="For"/> as a file.</summary>
    public byte[]? Pack(byte[]? section, long player, string part)
    {
        if (Recorded(section) is not { } root) return PathOf(player, part) is { } path ? File.ReadAllBytes(path) : null;
        if (root[part] is not JsonObject one || one["preset"] is not JsonObject preset) return null;
        // The file on the profile has the pictures too
        string kind = part is "left" or "right" ? "sabers" : part;
        if (Kinds.Contains(kind) && PathOf(player, kind) is { } same && NameOf(same, player, kind) == Clean(Name(one))) return File.ReadAllBytes(same);
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            void Write(string name, byte[] content) { using var to = zip.CreateEntry(name, CompressionLevel.Fastest).Open(); to.Write(content); }
            Write("preset.json", JsonSerializer.SerializeToUtf8Bytes(preset));
            foreach (var (name, model) in one["models"] as JsonObject ?? [])
                if (name.Length <= 200 && !name.Split('/', '\\').Contains("..") && model is JsonValue text && text.TryGetValue(out string? packed) && BytesOf(packed) is { } content) Write("geometry/" + name, content);
        }
        return bytes.ToArray();
    }

    /// <summary>The section to draw from: the recording's, or else one made of the player's files.</summary>
    public byte[]? SectionOf(byte[]? section, long player)
    {
        if (Recorded(section) != null) return section;
        var root = new JsonObject();
        int room = MostModels;
        foreach (string kind in Kinds)
        {
            if (PathOf(player, kind) is not { } path || Open(File.ReadAllBytes(path), room) is not { } one) continue;
            room -= one.Models.Sum(m => m.Value.Length);
            root[kind == "sabers" ? "left" : kind] = new JsonObject
            {
                ["preset"] = one.Json, ["models"] = new JsonObject(one.Models.Select(m => KeyValuePair.Create(m.Key, (JsonNode?)Convert.ToBase64String(m.Value)))),
            };
        }
        return root.Count == 0 ? null : JsonSerializer.SerializeToUtf8Bytes(root);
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

    string? PathOf(long player, string kind) => Kinds.Contains(kind) && Directory.Exists(folder) ? Directory.EnumerateFiles(folder, $"{player}-{kind}-*.reesaber").FirstOrDefault() : null;
    static string NameOf(string path, long player, string kind) => Path.GetFileNameWithoutExtension(path)[$"{player}-{kind}-".Length..];

    static string? KindOf(JsonObject preset)
    {
        static int? TypeOf(JsonNode? of) => (of as JsonObject)?["Type"] is JsonValue type && type.TryGetValue(out int number) ? number : null;
        // Older files don't say it and are always sabers
        int type = TypeOf(preset["RootSettings"]) ?? ((preset["Roots"] as JsonArray)?.Select(TypeOf).FirstOrDefault(t => t != null) ?? 0);
        return type switch { 0 => "sabers", 12 => "bombs", >= 7 and <= 13 => "notes", _ => null };
    }

    /// <summary>Reads a .reesaber (a zip, or plain JSON when it is from an older version). Every length in it may be a lie.</summary>
    static (JsonObject Json, Dictionary<string, byte[]> Models)? Open(byte[] file, int room = 0)
    {
        var models = new Dictionary<string, byte[]>();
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
            return JsonNode.Parse(json, documentOptions: Deep) is JsonObject preset && (preset["Modules"] is JsonArray || preset["Roots"] is JsonArray) ? (preset, models) : null;
        }
        catch (Exception wrong) when (wrong is JsonException or InvalidDataException or ArgumentException or NotSupportedException) { return null; }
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
