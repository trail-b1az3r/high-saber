using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace HighSaber.Server.Maps;

/// <summary>What BeatSaver would say about a map it no longer lists, read from the map's own files.</summary>
public static class RemovedMap
{
    static string? Find(string folder, string? name) =>
        name != null && name == Path.GetFileName(name) ? Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)) : null;

    static JsonNode? Info(string folder)
    {
        try { return Find(folder, "Info.dat") is { } file ? JsonNode.Parse(File.ReadAllText(file)) : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>The map's hash as the game counts it: Info.dat and the files it names, in its order. Null when one is missing.</summary>
    public static string? HashOf(string folder)
    {
        if (Info(folder) is not { } info) return null;
        List<string?> names = ["Info.dat"];
        if (info["difficultyBeatmaps"] != null)
        {
            names.Add(info["audio"]?["audioDataFilename"].Text());
            foreach (var map in info["difficultyBeatmaps"].Items()) names.AddRange([map["beatmapDataFilename"].Text(), map["lightshowDataFilename"].Text()]);
        }
        else names.AddRange(info["_difficultyBeatmapSets"].Items().SelectMany(s => s["_difficultyBeatmaps"].Items()).Select(d => d["_beatmapFilename"].Text()));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        foreach (string? name in names)
        {
            if (Find(folder, name) is not { } file) return null;
            hash.AppendData(File.ReadAllBytes(file));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static SongInfo? Song(string folder, string hash)
    {
        if (Info(folder) is not { } info) return null;
        var (song, audio) = (info["song"], info["audio"]);
        string name = string.Join(' ', new[] { (info["_songName"] ?? song?["title"]).Text(), (info["_songSubName"] ?? song?["subTitle"]).Text() }.Where(s => !string.IsNullOrWhiteSpace(s)));
        hash = hash.ToLowerInvariant();
        return new(hash, "", name, (info["_songAuthorName"] ?? song?["author"]).Text() ?? "",
            (info["_levelAuthorName"] ?? info["difficultyBeatmaps"].Items().FirstOrDefault()?["beatmapAuthors"]?["mappers"].Items().FirstOrDefault()).Text() ?? "",
            $"https://cdn.beatsaver.com/{hash}.jpg", (info["_beatsPerMinute"] ?? audio?["bpm"]).Num(), (audio?["songDuration"]).Num());
    }
}
