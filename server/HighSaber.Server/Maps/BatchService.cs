using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HighSaber.Server.Data;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Maps;

public sealed class BatchOptions
{
    /// <summary>BeatLeader's weekly ranked batches to rate ahead of time, such as "1-48" or "12". "all": every ranked map, also those of no batch. Empty: none.</summary>
    public string Range { get; set; } = "";
    public double PauseSeconds { get; set; } = 60;
    /// <summary>Links to BeatLeader leaderboards and BeatSaver maps, separated by commas. They are rated after the range.</summary>
    public string Links { get; set; } = "";
    /// <summary>Vivify maps with more upvotes on BeatSaver than this are rated after everything else, without those made by AI. Negative: none.</summary>
    public int VivifyAbove { get; set; } = -1;
}

public sealed record BatchMap(int Batch, SongInfo Song, string Mode, string Difficulty);

/// <summary>State: "running", "done" or "waiting" (BeatLeader or BeatSaver is out of reach). Batch is the one being rated.</summary>
public sealed record BatchState(string State, int Batch, int First, int Last, int Done, int Total);

public interface IBatchSource
{
    /// <summary>Everything BeatLeader ranked in these batches, oldest first.</summary>
    Task<List<BatchMap>> GetAsync(int first, int last, CancellationToken cancel);
    /// <summary>The leaderboard, or all difficulties of the map, behind a link. Empty when it leads nowhere.</summary>
    Task<List<BatchMap>> GetLinkedAsync(string link, CancellationToken cancel);
    /// <summary>All difficulties of the map with this hash. Empty when BeatSaver doesn't have it.</summary>
    Task<List<BatchMap>> GetMapAsync(string hash, CancellationToken cancel);
    /// <summary>All difficulties of BeatSaver's Vivify maps with more upvotes than this, without those made by AI.</summary>
    Task<List<BatchMap>> GetVivifyAsync(int upvotes, CancellationToken cancel) => Task.FromResult(new List<BatchMap>());
}

public sealed partial class BeatLeaderBatches(IHttpClientFactory clients) : IBatchSource
{
    /// <summary>Stands for everything ranked before batch 1 began.</summary>
    public const int Before = 0;
    /// <summary>Stands for the maps that were asked for by link, which come after the batches.</summary>
    public const int Linked = int.MaxValue - 1;
    /// <summary>Stands for BeatSaver's Vivify maps, which come last.</summary>
    public const int Vivify = int.MaxValue;
    const long Week = 7 * 24 * 60 * 60, Known = 1762509600;
    const int KnownBatch = 169, Size = 100, MostPages = 200;

    /// <summary>As beatleader.com counts them: a new one each Friday at 10:00 UTC. The maps it started with belong to none.</summary>
    public static int? BatchOf(long rankedTime) => rankedTime <= 0 ? null : KnownBatch + (int)Math.Floor((rankedTime - Known) / (double)Week);

    public async Task<List<BatchMap>> GetAsync(int first, int last, CancellationToken cancel)
    {
        using var http = clients.CreateClient("accounts");
        var found = new List<BatchMap>();
        for (int page = 1; page <= MostPages; page++)
        {
            var maps = JsonNode.Parse(await http.GetStringAsync($"https://api.beatleader.com/leaderboards?type=ranked&sortBy=timestamp&order=asc&page={page}&count={Size}", cancel))?["data"].Items().ToList() ?? [];
            found.AddRange(Read(maps).Where(m => m.Batch >= first && m.Batch <= last));
            if (maps.Count < Size || BatchOf((long)(maps[^1]["difficulty"]?["rankedTime"]).Num()) is { } at && at > last) break;
        }
        return found;
    }

    [GeneratedRegex(@"^https://(?:www\.)?beatleader\.(?:com|xyz)/leaderboard/\w+/(\w+)")] private static partial Regex LeaderboardLink();
    [GeneratedRegex(@"^https://(?:www\.)?beatsaver\.com/maps/([0-9a-fA-F]+)")] private static partial Regex MapLink();

    /// <summary>Where to ask about a link. Null when it is neither kind.</summary>
    internal static string? AddressOf(string link) =>
        LeaderboardLink().Match(link) is { Success: true } board ? $"https://api.beatleader.com/leaderboard/{board.Groups[1].Value}?count=0"
        : MapLink().Match(link) is { Success: true } map ? "https://api.beatsaver.com/maps/id/" + map.Groups[1].Value.ToLowerInvariant() : null;

    public async Task<List<BatchMap>> GetLinkedAsync(string link, CancellationToken cancel)
    {
        if (AddressOf(link) is not { } address) return [];
        var found = ReadLinked(await AskAsync(address, cancel));
        return found.Count > 0 || MapLink().Match(link) is not { Success: true } map ? found : await GetRemovedAsync(map.Groups[1].Value.ToLowerInvariant(), cancel);
    }

    /// <summary>BeatLeader still knows maps that left BeatSaver. Its leaderboards are named key, difficulty, mode.</summary>
    async Task<List<BatchMap>> GetRemovedAsync(string key, CancellationToken cancel)
    {
        foreach (int difficulty in (int[])[9, 7, 5, 3, 1])
        {
            if (ReadRemoved(await AskAsync($"https://api.beatleader.com/leaderboard/{key}{difficulty}1?count=0", cancel), key) is { Count: > 0 } found) return found;
        }
        return [];
    }

    internal static List<BatchMap> ReadRemoved(JsonNode? board, string key)
    {
        if (board?["song"] is not { } about || about["id"].Text() != key) return [];
        var song = Accounts.BeatLeaderApi.Song(about);
        return [.. about["difficulties"].Items().Select(d => new BatchMap(Linked, song, d["modeName"].Text() ?? "", d["difficultyName"].Text() ?? ""))
            .Where(m => BeatSaverSource.IsHash(song.Hash) && ScoreService.IsName(m.Mode, 60) && MapRater.IsDifficulty(m.Difficulty))];
    }

    public async Task<List<BatchMap>> GetMapAsync(string hash, CancellationToken cancel) =>
        BeatSaverSource.IsHash(hash) ? ReadLinked(await AskAsync("https://api.beatsaver.com/maps/hash/" + hash, cancel), hash) : [];

    public async Task<List<BatchMap>> GetVivifyAsync(int upvotes, CancellationToken cancel)
    {
        var found = new List<BatchMap>();
        for (int page = 0; page < MostPages; page++)
        {
            var maps = (await AskAsync($"https://api.beatsaver.com/search/text/{page}?vivify=true&order=Latest&pageSize={Size}", cancel))?["docs"].Items().ToList() ?? [];
            if (maps.Count == 0) break;
            found.AddRange(ReadVivify(maps, upvotes));
        }
        // A map that was published meanwhile moves the others to the next page
        return [.. found.Distinct()];
    }

    internal static IEnumerable<BatchMap> ReadVivify(IEnumerable<JsonNode> maps, int upvotes) => maps
        .Where(m => (m["stats"]?["upvotes"]).Num() > upvotes && m["automapper"]?.GetValueKind() != JsonValueKind.True && (m["declaredAi"].Text() ?? "None") == "None")
        .SelectMany(m => ReadLinked(m)).Select(m => m with { Batch = Vivify });

    async Task<JsonNode?> AskAsync(string address, CancellationToken cancel)
    {
        using var http = clients.CreateClient("accounts");
        using var response = await http.GetAsync(address, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel));
    }

    internal static List<BatchMap> ReadLinked(JsonNode? found, string? hash = null)
    {
        // BeatLeader answers with one difficulty, BeatSaver with a map in versions
        if (found?["song"] != null) return [.. Read([found]).Select(m => m with { Batch = Linked })];
        var about = found?["metadata"];
        var version = found?["versions"].Items().FirstOrDefault(v => hash == null ? v["state"].Text() == "Published" : hash.Equals(v["hash"].Text(), StringComparison.OrdinalIgnoreCase));
        var song = new SongInfo((version?["hash"].Text() ?? "").ToLowerInvariant(), found?["id"].Text() ?? "", about?["songName"].Text() ?? "", about?["songAuthorName"].Text() ?? "",
            about?["levelAuthorName"].Text() ?? "", version?["coverURL"].Text() ?? "", (about?["bpm"]).Num(), (about?["duration"]).Num());
        return [.. (version?["diffs"].Items() ?? []).Select(d => new BatchMap(Linked, song, d["characteristic"].Text() ?? "", d["difficulty"].Text() ?? ""))
            .Where(m => BeatSaverSource.IsHash(song.Hash) && ScoreService.IsName(m.Mode, 60) && MapRater.IsDifficulty(m.Difficulty))];
    }

    internal static IEnumerable<BatchMap> Read(IEnumerable<JsonNode> maps)
    {
        foreach (var map in maps)
        {
            var set = map["difficulty"];
            int batch = Math.Max(Before, BatchOf((long)(set?["rankedTime"]).Num()) ?? Before);
            var song = Accounts.BeatLeaderApi.Song(map["song"]);
            string mode = (set?["modeName"]).Text() ?? "", name = (set?["difficultyName"]).Text() ?? "";
            if (BeatSaverSource.IsHash(song.Hash) && ScoreService.IsName(mode, 60) && MapRater.IsDifficulty(name)) yield return new(batch, song, mode, name);
        }
    }
}

/// <summary>
/// Rates BeatLeader's ranked batches with HighSaber's own stars, one batch after the other with a pause between them.
/// A range without an end, such as "all", goes on: each monthly batch of HighSaber also ranks what BeatLeader ranked in its batches since.
/// </summary>
public sealed class BatchService(Store store, IBatchSource source, IMapSource maps, RankingService ranking, BatchOptions options, TimeProvider time, ILogger<BatchService> log) : BackgroundService
{
    static readonly TimeSpan Again = TimeSpan.FromMinutes(5);
    /// <summary>So many maps in a row without an answer: BeatSaver is down or wants a break.</summary>
    const int GiveUpAfter = 10;
    public BatchState? State { get; private set; }

    public static (int First, int Last)? Parse(string range)
    {
        if (range.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)) return (BeatLeaderBatches.Before, int.MaxValue);
        var parts = range.Split('-', StringSplitOptions.TrimEntries);
        return parts.Length is 1 or 2 && int.TryParse(parts[0], out int first) && int.TryParse(parts[^1], out int last) && first >= 1 && last >= first ? (first, last) : null;
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (options.Range.Trim().Length == 0) return;
        if (Parse(options.Range) is not var (first, last))
        {
            log.LogError("Batches:Range must look like 1-48 or all, not {Range}", options.Range);
            return;
        }
        State = new("running", first, first, last, 0, 0);
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                if (await RunAsync(first, last, stopping))
                {
                    if (last != int.MaxValue) return;
                    // The maps BeatLeader adds meanwhile come with the next monthly batch. A minute late, so that it has surely begun on this PC's clock
                    var next = RequestService.MonthOf(time, 1);
                    log.LogInformation("BeatLeader's new ranked maps are ranked with the next batch, on {Day:yyyy-MM-dd}", next);
                    await Task.Delay(next - time.GetUtcNow() + TimeSpan.FromMinutes(1), time, stopping);
                    log.LogInformation("The batch of {Month:yyyy-MM} ranks what BeatLeader ranked since the last one", next);
                    continue;
                }
            }
            catch (Exception e) when (!stopping.IsCancellationRequested) { log.LogWarning("The batches will go on in {Minutes} minutes: {Reason}", Again.TotalMinutes, e.Message); }
            State = State with { State = "waiting" };
            await Task.Delay(Again, time, stopping);
        }
    }

    /// <summary>False when some maps have to be tried again.</summary>
    async Task<bool> RunAsync(int first, int last, CancellationToken cancel)
    {
        var all = await source.GetAsync(first, last, cancel);
        if (first == BeatLeaderBatches.Before && last == int.MaxValue) store.SetBeatLeaderRanked(all);
        int done = 0, pending = 0, silent = 0;
        if (last == int.MaxValue) last = all.Select(m => m.Batch).DefaultIfEmpty(first).Max();
        foreach (string link in options.Links.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var linked = await source.GetLinkedAsync(link, cancel);
            if (linked.Count == 0) log.LogWarning("There is no map behind {Link}", link);
            all.AddRange(linked);
        }
        if (options.VivifyAbove >= 0) all.AddRange((await source.GetVivifyAsync(options.VivifyAbove, cancel)).ExceptBy(all.Select(m => (m.Song.Hash, m.Mode, m.Difficulty)), m => (m.Song.Hash, m.Mode, m.Difficulty)));
        State = new("running", first, first, last, 0, all.Count);
        foreach (var batch in all.GroupBy(m => m.Batch).OrderBy(g => g.Key))
        {
            State = State with { State = "running", Batch = batch.Key };
            int rated = 0, unranked = 0;
            // The difficulties of a map together, so that it is downloaded once
            foreach (var map in batch.GroupBy(m => m.Song.Hash))
            {
                bool had = maps.HasFolder(map.Key);
                foreach (var one in map)
                {
                    var difficulty = store.AddDifficulty(one.Song.Hash, one.Mode, one.Difficulty, one.Song);
                    // What a restart or a player's own scores already took care of
                    if (difficulty.State == "pending")
                    {
                        difficulty = await ranking.EnsureRatedAsync(difficulty, cancel);
                        rated += difficulty.State == "ranked" ? 1 : 0;
                        unranked += difficulty.State == "unranked" ? 1 : 0;
                        pending += difficulty.State == "pending" ? 1 : 0;
                        silent = difficulty.State == "pending" ? silent + 1 : 0;
                    }
                    State = State with { Done = difficulty.State == "pending" ? done : ++done };
                }
                if (!had) maps.Forget(map.Key);
                if (silent >= GiveUpAfter) return false;
            }
            if (rated + unranked == 0) continue;
            log.LogInformation("{Batch} of {Last}: {Rated} rated, {Unranked} can't be rated, {Done} of {Total} done", batch.Key switch { BeatLeaderBatches.Linked => "Links", BeatLeaderBatches.Vivify => "Vivify maps", var number => "Batch " + number }, last, rated, unranked, done, all.Count);
            if (batch.Key < last) await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, options.PauseSeconds)), cancel);
        }
        if (pending > 0) return false;
        State = State with { State = "done", Batch = last };
        log.LogInformation("Batches {First} to {Last} are done", first, last);
        return true;
    }
}
