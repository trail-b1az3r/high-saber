using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Accounts;

public sealed record BeatLeaderPlayer(string Id, string Name, bool Banned);

/// <summary>One play as BeatLeader lists it. Its pp isn't here: HighSaber works out its own.</summary>
public sealed record BeatLeaderPlay(string Id, SongInfo Song, string Mode, string Difficulty, long SetAt, int BaseScore, int MaxScore, string Modifiers,
    int Misses, int BadCuts, int Bombs, int Walls, int Pauses, int MaxCombo, bool FullCombo, string Replay);

/// <summary>What is public at BeatLeader and Steam.</summary>
public interface IPlayerSource
{
    /// <summary>Null when BeatLeader doesn't know the id. Steam ids lead to the account they are linked to.</summary>
    Task<BeatLeaderPlayer?> GetPlayerAsync(string id, CancellationToken cancel);
    Task<List<BeatLeaderPlay>> GetPlaysAsync(string id, int page, int count, CancellationToken cancel);
    Task<string?> GetSteamNameAsync(string id, CancellationToken cancel);
    /// <summary>Null when the replay is gone.</summary>
    Task<byte[]?> GetReplayAsync(string address, CancellationToken cancel);
}

public sealed class BeatLeaderApi(IHttpClientFactory clients) : IPlayerSource
{
    const int MostReplayBytes = 64 * 1024 * 1024;

    async Task<string?> GetAsync(string address, CancellationToken cancel)
    {
        using var http = clients.CreateClient("accounts");
        using var response = await http.GetAsync(address, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancel);
    }

    public async Task<BeatLeaderPlayer?> GetPlayerAsync(string id, CancellationToken cancel)
    {
        // The profile page makes up a player for every Steam account, this doesn't
        string address = "https://api.beatleader.com/player/" + Uri.EscapeDataString(id);
        if (await GetAsync(address + "/exists", cancel) == null || await GetAsync(address + "?stats=false", cancel) is not { } text) return null;
        var player = JsonNode.Parse(text);
        return player?["id"].Text() is { Length: > 0 } main ? new(main, player["name"].Text() ?? "", player["banned"]?.GetValue<bool>() == true) : null;
    }

    public async Task<List<BeatLeaderPlay>> GetPlaysAsync(string id, int page, int count, CancellationToken cancel)
    {
        string? text = await GetAsync($"https://api.beatleader.com/player/{Uri.EscapeDataString(id)}/scores?sortBy=pp&order=desc&thenSortBy=date&thenOrder=desc&page={page}&count={count}", cancel);
        return text == null ? [] : Read(JsonNode.Parse(text)!);
    }

    static string Text(JsonNode? of, string name) => of?[name].Text() ?? "";

    internal static SongInfo Song(JsonNode? song) => new(Text(song, "hash").ToLowerInvariant(), Text(song, "id"), $"{Text(song, "name")} {Text(song, "subName")}".Trim(),
        Text(song, "author"), Text(song, "mapper"), Text(song, "coverImage"), (song?["bpm"]).Num(), (song?["duration"]).Num());

    internal static List<BeatLeaderPlay> Read(JsonNode page) => [.. page["data"].Items().Select(s =>
    {
        var song = s["leaderboard"]?["song"];
        var map = s["leaderboard"]?["difficulty"];
        int Int(string name) => (int)s[name].Num();
        return new BeatLeaderPlay(((long)s["id"].Num()).ToString(CultureInfo.InvariantCulture),
            Song(song),
            Text(map, "modeName"), Text(map, "difficultyName"), (long)s["timepost"].Num(), Int("baseScore"), (int)(map?["maxScore"]).Num(), Text(s, "modifiers"),
            Int("missedNotes"), Int("badCuts"), Int("bombCuts"), Int("wallsHit"), Int("pauses"), Int("maxCombo"), s["fullCombo"]?.GetValue<bool>() == true, Text(s, "replay"));
    })];

    public async Task<string?> GetSteamNameAsync(string id, CancellationToken cancel) =>
        await GetAsync($"https://steamcommunity.com/profiles/{Uri.EscapeDataString(id)}?xml=1", cancel) is { } text ? XDocument.Parse(text).Root?.Element("steamID")?.Value : null;

    public static bool IsReplay(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri is { Scheme: "https", Host: "cdn.replays.beatleader.com", IsDefaultPort: true };

    public async Task<byte[]?> GetReplayAsync(string address, CancellationToken cancel)
    {
        if (!IsReplay(address)) return null;
        using var http = clients.CreateClient("accounts");
        http.MaxResponseContentBufferSize = MostReplayBytes;
        using var response = await http.GetAsync(address, cancel);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancel);
    }
}
