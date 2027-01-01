using System.Collections.Concurrent;
using HighSaber.Server.Data;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Maps;

/// <summary>State: "open", "approved" (waits for this PC), "declined" or "done".</summary>
public sealed record MapRequest(SongInfo Song, string State, int Count, long At, long Player, string PlayerName, string? JudgeName, List<RequestedDifficulty> Difficulties);
/// <summary>Until: when a map that a person declined can be asked for again, 0 for any other.</summary>
public sealed record RequestState(string State, int Count, bool Mine, long Until = 0);
public sealed record RequestedDifficulty(string Mode, string Name, string? State, double Stars, RuleReport? Check = null);

public sealed class MonthlyOptions
{
    /// <summary>A monthly batch with fewer approved maps than this is filled up with the most requested ones. 0: never, and then only its month is written down, for its number.</summary>
    public int LeastMaps { get; set; } = 14;
}

/// <summary>Takes requests to rank a map, and rates the approved ones together, once a month.</summary>
public sealed class RequestService(Store store, IBatchSource source, IMapSource maps, RankingService ranking, BatchService batches, RuleService rules, MonthlyOptions monthly, ReplayFiles files, TimeProvider time, ILogger<RequestService> log) : BackgroundService
{
    public const int MostOpen = 20, MonthsDeclined = 6;
    /// <summary>How many weighted rank-admin votes are needed to bypass a checker decline or BeatSaver's like minimum.</summary>
    public const int OverruleVotes = 3;
    static readonly TimeSpan Look = TimeSpan.FromSeconds(10), Again = TimeSpan.FromMinutes(5);
    readonly ConcurrentDictionary<long, bool> asking = new();

    /// <summary>The start of this month on this PC's clock. What was approved before then is in the batch that began there, also when this PC was off that day.</summary>
    DateTimeOffset Began => MonthOf(time, 0);
    public DateTimeOffset Next => MonthOf(time, 1);
    public bool Running => store.NextApproved(Began.ToUnixTimeSeconds()).Count > 0;

    /// <summary>When a monthly batch begins: that of this month, or of one so many months later.</summary>
    public static DateTimeOffset MonthOf(TimeProvider time, int months)
    {
        var now = time.GetLocalNow();
        var day = new DateTime(now.Year, now.Month, 1).AddMonths(months);
        return new(day, time.LocalTimeZone.GetUtcOffset(day));
    }

    /// <summary>When a map that a person declined can be asked for again. Null when nobody declined it, or that is over.</summary>
    DateTimeOffset? DeclinedUntil(string hash) =>
        store.DeclinedAt(hash) is { } at && DateTimeOffset.FromUnixTimeSeconds(at).AddMonths(MonthsDeclined) is var until && until > time.GetUtcNow() ? until : null;

    /// <summary>What to show for a difficulty that isn't ranked. Null when nobody asked for it, also when it was declined long ago.</summary>
    public RequestState? StateOf(Difficulty map, long? player)
    {
        var state = store.RequestOf(map, player);
        if (state is { State: "open" or "approved" or "done" }) return state;
        if (DeclinedUntil(map.Hash) is { } until) return (state ?? new("declined", 0, false)) with { Until = until.ToUnixTimeSeconds() };
        return state != null && store.DeclinedAt(map.Hash) != null ? null : state;
    }

    /// <summary>One ranking at a time.</summary>
    bool Ready => batches.State is null or { State: "done" } && ranking.Rerank == null;

    /// <summary>
    /// Asks for the map behind a link, or with this hash. Gives the song and how many players want it, or what is wrong.
    /// Only who has passed one of its difficulties may ask, apart from rank admins.
    /// </summary>
    public async Task<(SongInfo? Song, int Count, int Status, string? Problem)> AskAsync(long player, string link, string? hash, bool ranker, CancellationToken cancel)
    {
        link = link.Trim();
        hash = hash?.ToLowerInvariant();
        if (hash != null ? !BeatSaverSource.IsHash(hash) : BeatLeaderBatches.AddressOf(link) == null) return (null, 0, 400, "Paste a link to a map on beatsaver.com or to a leaderboard on beatleader.com.");
        if (!asking.TryAdd(player, true)) return (null, 0, 429, "Your last request is still being looked up.");
        try
        {
            if (store.OpenRequestsOf(player) >= MostOpen) return (null, 0, 429, $"{MostOpen} of your requests are waiting for an answer. Ask for more once some are answered.");
            List<BatchMap> found;
            try { found = hash != null ? await source.GetMapAsync(hash, cancel) : await source.GetLinkedAsync(link, cancel); }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is TaskCanceledException && !cancel.IsCancellationRequested)
            {
                log.LogInformation("A requested map could not be looked up: {Reason}", e.Message);
                return (null, 0, 503, "The map couldn't be looked up. Try again in a few minutes.");
            }
            if (found.Count == 0) return (null, 0, 404, hash != null ? "BeatSaver doesn't have this map." : "There is no map behind this link.");
            found = [.. found.Where(m => !IsLightShow(m.Mode))];
            if (found.Count == 0) return (null, 0, 409, "Light shows can't be ranked.");
            var left = found.Where(m => store.FindDifficulty(m.Song.Hash, m.Mode, m.Difficulty)?.State != "ranked").ToList();
            if (left.Count == 0) return (null, 0, 409, "This map is already ranked.");
            hash = found[0].Song.Hash;
            if (DeclinedUntil(hash) is { } until) return (null, 0, 409, $"A rank admin declined this map. It can be requested again from {until.UtcDateTime.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)}.");
            if (!ranker && !store.HasPassed(player, hash)) return (null, 0, 403, "Pass this map first. A run that No Fail saved doesn't count.");
            try
            {
                if (!store.WasDeclined(hash) && !rules.IsOverruled(hash) && await rules.TooFewLikesAsync(hash, cancel) is { } few)
                    return (null, 0, 409, few);
            }
            catch (MapUnavailableException e)
            {
                log.LogInformation("The likes of a requested map could not be looked up: {Reason}", e.Message);
                return (null, 0, 503, "The map couldn't be looked up. Try again in a few minutes.");
            }
            store.ForgetDeclined(hash);
            if (store.AddRequest(player, left)) return (found[0].Song, store.RequestCount(hash), 200, null);
            return (null, 0, 409, store.WasDeclined(hash) ? "This map breaks the ranking rules." : "You have already requested this map.");
        }
        finally { asking.TryRemove(player, out _); }
    }

    public static bool IsLightShow(string mode) => mode.Equals("Lightshow", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the rules allow none of what is asked for in this state.</summary>
    public bool IsBroken(string hash, string from) => rules.InForce && store.OverruleCount(hash) < OverruleVotes && store.Requests(null, from, int.MaxValue).FirstOrDefault(r => r.Song.Hash == hash)?.Difficulties.All(d => d.Check is { Breaks: true, Version: RankingRules.Version }) == true;

    /// <summary>A rank admin votes to bypass the checker or BeatSaver's like minimum. Null for an invalid map hash.</summary>
    public int? Overrule(string hash, long judge)
    {
        if (!BeatSaverSource.IsHash(hash)) return null;
        int votes = store.Overrule(hash, judge);
        log.LogInformation("Player {Player} voted to overrule the checker or BeatSaver's like minimum on {Hash} ({Votes} of {Needed})", judge, hash, votes, OverruleVotes);
        if (votes >= OverruleVotes && store.ReopenOverruled(OverruleVotes) > 0) log.LogInformation("The checker is overruled on {Hash}: its requests wait for an answer again", hash);
        return votes;
    }

    /// <summary>Resolves a BeatSaver map ID to its hash before recording a rank-admin vote.</summary>
    public async Task<int?> OverruleByBeatSaverIdAsync(string id, long judge, CancellationToken cancel)
    {
        id = id.Trim();
        if (id.Length == 0 || id.Length > 32 || id.Any(c => !char.IsAsciiLetterOrDigit(c))) return null;
        var found = await source.GetLinkedAsync($"https://beatsaver.com/maps/{Uri.EscapeDataString(id)}", cancel);
        var hash = found.FirstOrDefault()?.Song.Hash;
        if (hash is not { Length: 40 } || Overrule(hash, judge) is not { } votes) return null;
        if (votes >= OverruleVotes) ApproveOverruled(found, judge);
        return votes;
    }

    /// <summary>The override stands for a request and its approval, so the map waits for the next batch without anyone having to pass it first.</summary>
    void ApproveOverruled(List<BatchMap> found, long judge)
    {
        var left = found.Where(m => !IsLightShow(m.Mode) && store.FindDifficulty(m.Song.Hash, m.Mode, m.Difficulty)?.State != "ranked").ToList();
        // What a person declined stays declined for its time
        if (left.Count == 0 || DeclinedUntil(left[0].Song.Hash) != null) return;
        store.ForgetDeclined(left[0].Song.Hash);
        store.AddRequest(judge, left);
        Judge(left[0].Song.Hash, "open", true, judge);
    }

    /// <summary>False when there is no such request, or it is already answered that way.</summary>
    public bool Judge(string hash, string from, bool approve, long judge)
    {
        if (!store.JudgeRequest(hash, from, approve, judge)) return false;
        log.LogInformation("Player {Player} {Did} {Hash}", judge, approve ? "approved" : "declined", hash);
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        await Task.Delay(TimeSpan.FromSeconds(1), stopping);
        while (!stopping.IsCancellationRequested)
        {
            var wait = Look;
            try
            {
                store.CloseRanked();
                RemoveReplays();
                if (store.ReopenRuleDeclined(RankingRules.Version) is > 0 and var reopened) log.LogInformation("{Count} requested difficulties are checked again against new rules", reopened);
                if (rules.InForce && store.DeclineBroken(RankingRules.Version, OverruleVotes) is > 0 and var count) log.LogInformation("{Count} requested difficulties break the ranking rules", count);
                if (store.NextUnchecked(RankingRules.Version) is { Count: > 0 } fresh)
                {
                    if (await CheckAsync(fresh, stopping)) continue;
                    wait = Again;
                }
                else Fill();
                if (Ready && store.NextApproved(Began.ToUnixTimeSeconds()) is { Count: > 0 } map)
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
            await Task.Delay(wait, stopping);
        }
    }

    void Fill()
    {
        var began = Began;
        var more = store.FillBatch(began.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), began.ToUnixTimeSeconds(), monthly.LeastMaps);
        if (more.Count > 0) log.LogInformation("The batch had fewer than {Least} maps. Added the {Count} most requested", monthly.LeastMaps, more.Count);
    }

    /// <summary>The replays that rank admins marked before this batch began. Their scores stay.</summary>
    void RemoveReplays()
    {
        foreach (long score in store.DueRemovals(Began.ToUnixTimeSeconds()))
        {
            files.Delete(score);
            store.ForgetReplay(score);
            store.SetRemoval(score, 0, false);
            log.LogInformation("The replay of score {Score} was removed with the batch", score);
        }
    }

    /// <summary>Tells rank admins and players early what the rules say. False when BeatSaver doesn't answer.</summary>
    async Task<bool> CheckAsync(List<BatchMap> map, CancellationToken cancel)
    {
        string hash = map[0].Song.Hash;
        bool had = maps.HasFolder(hash);
        try { foreach (var one in map) await rules.CheckAsync(hash, one.Mode, one.Difficulty, cancel); }
        catch (MapUnavailableException e)
        {
            log.LogInformation("{Hash} will be checked later: {Reason}", hash, e.Message);
            return false;
        }
        finally { if (!had) maps.Forget(hash); }
        return true;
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
            else if (after.State == "unrequested") store.DropRequest(hash, one.Mode, one.Difficulty);
            else store.FinishRequest(hash, one.Mode, one.Difficulty);
        }
        if (!had) maps.Forget(hash);
        if (all) log.LogInformation("The requested map {Hash} is rated", hash);
        return all;
    }
}