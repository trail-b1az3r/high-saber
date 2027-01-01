using System.Collections.Concurrent;
using System.Threading.Channels;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Accounts;

/// <summary>State: "waiting", "running", "done", "none" (Steam account that BeatLeader doesn't know), "banned" or "failed".</summary>
public sealed record ImportState(string State, int Done = 0, int Total = 0, long At = 0);

/// <summary>
/// Brings a player's BeatLeader plays over. BeatLeader says what was played; stars, pp and ranks are HighSaber's own. One player at a time,
/// because every map nobody has played here has to be downloaded and rated.
/// </summary>
public sealed class ImportService(Store store, IPlayerSource source, IMapSource maps, RankingService ranking, ReplayFiles files, BeatLeaderOptions options, Community.Events events, TimeProvider time, ILogger<ImportService> log) : BackgroundService
{
    const int PageSize = 100, PauseSeconds = 300;
    readonly Channel<long> queue = Channel.CreateUnbounded<long>();
    readonly ConcurrentDictionary<long, ImportState> states = new();
    readonly ConcurrentDictionary<long, SemaphoreSlim> replays = new();

    public ImportState? StateOf(long player) => states.GetValueOrDefault(player);

    /// <summary>False when it is already waiting or running, or was done a moment ago.</summary>
    public bool Start(long player)
    {
        lock (states)
        {
            if (states.GetValueOrDefault(player) is { } last && (last.State is "waiting" or "running" || time.GetUtcNow().ToUnixTimeSeconds() - last.At < PauseSeconds)) return false;
            states[player] = new("waiting");
        }
        store.WantImport(player, true);
        return queue.Writer.TryWrite(player);
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        // Those a restart interrupted
        foreach (long player in store.WantedImports()) Start(player);
        await foreach (long player in queue.Reader.ReadAllAsync(stopping))
        {
            try
            {
                states[player] = await RunAsync(player, stopping) with { At = time.GetUtcNow().ToUnixTimeSeconds() };
                store.WantImport(player, false);
            }
            catch (Exception e) when (!stopping.IsCancellationRequested)
            {
                log.LogWarning(e, "The plays of player {Player} could not be brought over", player);
                states[player] = states[player] with { State = "failed" };
            }
            log.LogInformation("Import of player {Player}: {State}, {Done} of {Total} plays", player, states[player].State, states[player].Done, states[player].Total);
        }
    }

    async Task<ImportState> RunAsync(long player, CancellationToken cancel)
    {
        string? id = store.AccountOf(player, SignIn.BeatLeader) ?? store.AccountOf(player, SignIn.Steam);
        if (id == null || await source.GetPlayerAsync(id, cancel) is not { } found) return new("none");
        if (found.Banned) return new("banned");
        // Remembers which BeatLeader player a Steam account belongs to
        store.AddAccount(SignIn.BeatLeader, found.Id, player);
        if (store.PlayerOfAccount(SignIn.BeatLeader, found.Id) != player) return new("none");

        var plays = new List<BeatLeaderPlay>();
        for (int page = 1; plays.Count < options.MostPlays; page++)
        {
            var some = await source.GetPlaysAsync(found.Id, page, PageSize, cancel);
            plays.AddRange(some.Take(options.MostPlays - plays.Count));
            if (some.Count < PageSize) break;
        }
        int done = 0;
        states[player] = new("running", 0, plays.Count);
        foreach (var play in plays)
        {
            await AddAsync(player, play, cancel);
            states[player] = new("running", ++done, plays.Count);
        }
        return new("done", done, plays.Count);
    }

    async Task AddAsync(long player, BeatLeaderPlay play, CancellationToken cancel)
    {
        string fingerprint = "BL:" + play.Id;
        if (!BeatSaverSource.IsHash(play.Song.Hash) || !ScoreService.IsName(play.Mode, 60) || !MapRater.IsDifficulty(play.Difficulty) || play.MaxScore <= 0 || play.BaseScore < 0) return;
        if (store.FindFingerprint(fingerprint) is { } here)
        {
            // Brought over before HighSaber kept these
            if (play.Metrics is { } late && store.MetricsOf(here) == null) store.SaveMetrics(here, late);
            return;
        }
        bool had = maps.HasFolder(play.Song.Hash);
        var map = store.AddDifficulty(play.Song.Hash, play.Mode, play.Difficulty, play.Song, options.RanksAtOnce(player, store));
        // Leaves the map waiting when BeatSaver is out of reach; its scores get their pp later
        if (map.State == "pending") map = await ranking.EnsureRatedAsync(map, cancel);
        string modifiers = ScoreService.CleanModifiers(play.Modifiers);
        var (accuracy, pp, validity) = RankingService.Judge(map, play.BaseScore, play.MaxScore, modifiers, failed: false);
        if (validity == Validity.Counts) store.AddImported(new(player, map.Id, fingerprint, play.SetAt, play.BaseScore, play.MaxScore, accuracy, pp.Total, pp, modifiers, false,
            play.Misses, play.BadCuts, play.Bombs, play.Walls, play.Pauses, play.MaxCombo, play.FullCombo, "", "", Held: events.HeldUntil(map, play.SetAt, 0)), BeatLeaderApi.IsReplay(play.Replay) ? play.Replay : "").ForEach(files.Delete);
        if (play.Metrics is { } metrics && store.FindFingerprint(fingerprint) is { } made) store.SaveMetrics(made, metrics);
        // Thousands of songs would fill the disk. It comes back when someone watches a replay
        if (!had) maps.Forget(play.Song.Hash);
    }

    /// <summary>Fetches the replay of an imported score the first time somebody wants to see it.</summary>
    public async Task NeedReplayAsync(long score, CancellationToken cancel)
    {
        if (files.Has(score) || store.ReplayAddress(score) is not { Length: > 0 } address) return;
        var gate = replays.GetOrAdd(score, _ => new(1));
        await gate.WaitAsync(cancel);
        try
        {
            if (files.Has(score)) return;
            if (await source.GetReplayAsync(address, cancel) is { } bsor)
            {
                store.SaveEffort(score, Movement.Of(ReplayReader.Read(bsor).Replay));
                files.Save(score, new BsrpFile { [BsrpFile.Bsor] = bsor });
            }
            else store.ForgetReplay(score);
        }
        catch (RejectedException e)
        {
            log.LogWarning("The replay of score {Score} can't be read: {Reason}", score, e.Message);
            store.ForgetReplay(score);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested) { log.LogWarning("The replay of score {Score} could not be fetched: {Reason}", score, e.Message); }
        finally { gate.Release(); replays.TryRemove(score, out _); }
    }
}
