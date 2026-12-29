using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Accounts;

public sealed record BeatLeaderPlayer(string Id, string Name, bool Banned, string Avatar = "", long BioAt = 0, string Country = "");

/// <summary>One play as BeatLeader lists it. Its pp isn't here: HighSaber works out its own.</summary>
public sealed record BeatLeaderPlay(string Id, SongInfo Song, string Mode, string Difficulty, long SetAt, int BaseScore, int MaxScore, string Modifiers,
    int Misses, int BadCuts, int Bombs, int Walls, int Pauses, int MaxCombo, bool FullCombo, string Replay, Data.RunMetrics? Metrics = null);

/// <summary>What is public at BeatLeader and Steam.</summary>
public interface IPlayerSource
{
    /// <summary>Null when BeatLeader doesn't know the id. Steam ids lead to the account they are linked to.</summary>
    Task<BeatLeaderPlayer?> GetPlayerAsync(string id, CancellationToken cancel);
    Task<List<BeatLeaderPlay>> GetPlaysAsync(string id, int page, int count, CancellationToken cancel);
    Task<string?> GetSteamNameAsync(string id, CancellationToken cancel);
    /// <summary>Whether this score beat an older one of the same player and map.</summary>
    Task<bool> IsImprovementAsync(string score, CancellationToken cancel);
    /// <summary>The web page a player made about themselves. Null when it is gone or huge.</summary>
    Task<string?> GetBioAsync(string id, long at, CancellationToken cancel);
    /// <summary>Null when it is gone, too large or somewhere else than at BeatLeader or Steam.</summary>
    Task<byte[]?> GetPictureAsync(string address, int most, CancellationToken cancel);
    /// <summary>Null when the replay is gone.</summary>
    Task<byte[]?> GetReplayAsync(string address, CancellationToken cancel);
    /// <summary>Where the replays of some of the best runs on a leaderboard are, those without modifiers first.</summary>
    Task<List<string>> GetRunsAsync(string board, int most, CancellationToken cancel) => Task.FromResult<List<string>>([]);
}

public sealed class BeatLeaderApi(IHttpClientFactory clients) : IPlayerSource
{
    const int MostReplayBytes = 64 * 1024 * 1024, MostBioBytes = 16 * 1024 * 1024;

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
        return player?["id"].Text() is { Length: > 0 } main ? new(main, player["name"].Text() ?? "", player["banned"]?.GetValue<bool>() == true, player["avatar"].Text() ?? "", (long)player["richBioTimeset"].Num(), Countries.Clean(player["country"].Text())) : null;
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
            Int("missedNotes"), Int("badCuts"), Int("bombCuts"), Int("wallsHit"), Int("pauses"), Int("maxCombo"), s["fullCombo"]?.GetValue<bool>() == true, Text(s, "replay"),
            s["accLeft"].Num() + s["accRight"].Num() > 0 ? new(s["accLeft"].Num(), s["accRight"].Num(), s["leftTiming"].Num(), s["rightTiming"].Num(), Math.Max(0, Int("maxStreak")), s["fcAccuracy"].Num()) : null);
    })];

    public async Task<string?> GetSteamNameAsync(string id, CancellationToken cancel) =>
        await GetAsync($"https://steamcommunity.com/profiles/{Uri.EscapeDataString(id)}?xml=1", cancel) is { } text ? XDocument.Parse(text).Root?.Element("steamID")?.Value : null;

    public async Task<bool> IsImprovementAsync(string score, CancellationToken cancel) =>
        await GetAsync($"https://api.beatleader.com/score/{Uri.EscapeDataString(score)}", cancel) is { } text && IsImprovement(JsonNode.Parse(text));

    /// <summary>It names the time of the run that was beaten.</summary>
    internal static bool IsImprovement(JsonNode? score) => long.TryParse(Text(score?["scoreImprovement"], "timeset"), out long beaten) && beaten > 0;

    public static bool IsReplay(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri is { Scheme: "https", Host: "cdn.replays.beatleader.com", IsDefaultPort: true };

    public async Task<byte[]?> GetReplayAsync(string address, CancellationToken cancel)
    {
        return IsReplay(address) ? await GetFileAsync(address, MostReplayBytes, cancel) : null;
    }

    public async Task<List<string>> GetRunsAsync(string board, int most, CancellationToken cancel)
    {
        if (await GetAsync($"https://api.beatleader.com/leaderboard/{Uri.EscapeDataString(board)}?page=1&count=20", cancel) is not { } text) return [];
        // The list leaves the addresses out. Each score has its own
        var runs = new List<string>();
        foreach (long id in JsonNode.Parse(text)?["scores"].Items().Where(s => !Text(s, "modifiers").Contains("NA")).OrderBy(s => Text(s, "modifiers").Length).Take(most).Select(s => (long)s["id"].Num()).ToList() ?? [])
            if (await GetAsync($"https://api.beatleader.com/score/{id}", cancel) is { } score && Text(JsonNode.Parse(score), "replay") is var address && IsReplay(address)) runs.Add(address);
        return runs;
    }

    public async Task<string?> GetBioAsync(string id, long at, CancellationToken cancel)
    {
        try { return await GetFileAsync($"https://cdn.assets.beatleader.com/player-{Uri.EscapeDataString(id)}-richbio-{at}.html", MostBioBytes, cancel) is { } page ? System.Text.Encoding.UTF8.GetString(page) : null; }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded) { return null; }
    }

    // Anything else could make this PC ask for addresses in its own network
    internal static bool IsPicture(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri is { Scheme: "https", IsDefaultPort: true } &&
        (uri.Host == "cdn.assets.beatleader.com" || uri.Host.EndsWith(".steamstatic.com", StringComparison.Ordinal));

    public async Task<byte[]?> GetPictureAsync(string address, int most, CancellationToken cancel)
    {
        if (!IsPicture(address)) return null;
        try { return await GetFileAsync(address, most, cancel); }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded) { return null; }
    }

    async Task<byte[]?> GetFileAsync(string address, int most, CancellationToken cancel)
    {
        using var http = clients.CreateClient("accounts");
        http.MaxResponseContentBufferSize = most;
        using var response = await http.GetAsync(address, cancel);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancel);
    }
}
