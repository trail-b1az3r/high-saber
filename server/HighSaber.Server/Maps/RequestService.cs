using System.Collections.Concurrent;
using HighSaber.Server.Data;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Maps;

/// <summary>State: "open", "approved" (waits for this PC), "declined" or "done".</summary>
public sealed record MapRequest(SongInfo Song, string State, long At, long Player, string PlayerName, string? JudgeName, List<RequestedDifficulty> Difficulties);
public sealed record RequestedDifficulty(string Mode, string Name, string? State, double Stars);

/// <summary>Takes requests to rank a map, and rates the approved ones while no other ranking is going on.</summary>
public sealed class RequestService(Store store, IBatchSource source, IMapSource maps, RankingService ranking, BatchService batches, ILogger<RequestService> log) : BackgroundService
{
    public const int MostOpen = 20;
    static readonly TimeSpan Look = TimeSpan.FromSeconds(10), Again = TimeSpan.FromMinutes(5);
    readonly ConcurrentDictionary<long, bool> asking = new();
    readonly SemaphoreSlim wanted = new(0, 1);

    /// <summary>Whether approved maps are rated right now, rather than after the ranking that is going on.</summary>
    public bool Ready => batches.State is null or { State: "done" } && ranking.Rerank == null;

    /// <summary>The song that was asked for, or what is wrong.</summary>
    public async Task<(SongInfo? Song, int Status, string? Problem)> AskAsync(long player, string link, CancellationToken cancel)
    {
        link = link.Trim();
        if (BeatLeaderBatches.AddressOf(link) == null) return (null, 400, "Paste a link to a map on beatsaver.com or to a leaderboard on beatleader.com.");
        // One at a time, so nobody makes this PC ask BeatSaver without end
        if (!asking.TryAdd(player, true)) return (null, 429, "Your last request is still being looked up.");
        try
        {
            if (store.OpenRequestsOf(player) >= MostOpen) return (null, 429, $"{MostOpen} of your requests are waiting for an answer. Ask for more once some are answered.");
            List<BatchMap> found;
            try { found = await source.GetLinkedAsync(link, cancel); }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is TaskCanceledException && !cancel.IsCancellationRequested)
            {
                log.LogInformation("A requested map could not be looked up: {Reason}", e.Message);
                return (null, 503, "The map couldn't be looked up. Try again in a few minutes.");
            }
            if (found.Count == 0) return (null, 404, "There is no map behind this link.");
            var left = found.Where(m => store.FindDifficulty(m.Song.Hash, m.Mode, m.Difficulty)?.State != "ranked").ToList();
            if (left.Count == 0) return (null, 409, "This map is already ranked.");
            if (store.AddRequest(player, left)) return (found[0].Song, 200, null);
            return (null, 409, store.WasDeclined(found[0].Song.Hash) ? "This map was declined." : "This map has already been requested.");
        }
        finally { asking.TryRemove(player, out _); }
    }

    /// <summary>False when there is no such request, or it is already answered that way.</summary>
    public bool Judge(string hash, string from, bool approve, long judge)
    {
        if (!store.JudgeRequest(hash, from, approve, judge)) return false;
        log.LogInformation("Player {Player} {Did} {Hash}", judge, approve ? "approved" : "declined", hash);
        lock (wanted) if (wanted.CurrentCount == 0) wanted.Release();
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        // The batches say first whether they have work
        await Task.Delay(TimeSpan.FromSeconds(1), stopping);
        while (!stopping.IsCancellationRequested)
        {
            var wait = Look;
            try
            {
                if (Ready && store.NextApproved() is { Count: > 0 } map)
                {
                    if (await RateAsync(map, stopping)) continue;
                    wait = Again;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "An approved map could not be rated");
                wait = Again;
            }
            await wanted.WaitAsync(wait, stopping);
        }
    }

    /// <summary>False when BeatSaver doesn't answer.</summary>
    async Task<bool> RateAsync(List<BatchMap> map, CancellationToken cancel)
    {
        string hash = map[0].Song.Hash;
        bool had = maps.HasFolder(hash), all = true;
        foreach (var one in map)
        {
            var after = await ranking.EnsureRatedAsync(store.AddDifficulty(hash, one.Mode, one.Difficulty, one.Song), cancel);
            if (after.State == "pending") all = false;
            else store.FinishRequest(hash, one.Mode, one.Difficulty);
        }
        if (!had) maps.Forget(hash);
        if (all) log.LogInformation("The requested map {Hash} is rated", hash);
        return all;
    }
}
