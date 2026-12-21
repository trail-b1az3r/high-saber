using System.Collections.Concurrent;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Scores;

/// <summary>Keeps difficulties rated and the pp of their scores up to date.</summary>
public sealed class RankingService(Store store, IMapSource source, MapRater rater, ReplayFiles files, ILogger<RankingService> log) : BackgroundService
{
    static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(5);
    const long RecheckUnranked = 60 * 60;
    readonly ConcurrentDictionary<long, SemaphoreSlim> locks = new();

    /// <summary>
    /// A cleared replay must hold the whole map: its possible score may differ from the map's by 2%.
    /// </summary>
    public static bool IsWholeMap(int replayMaxScore, int mapMaxScore) => Math.Abs(replayMaxScore - mapMaxScore) <= mapMaxScore * 0.02;

    /// <summary>Rates the difficulty when it needs it. Leaves it pending when BeatSaver is out of reach.</summary>
    public async Task<Difficulty> EnsureRatedAsync(Difficulty difficulty, CancellationToken cancel, bool force = false)
    {
        var gate = locks.GetOrAdd(difficulty.Id, _ => new(1));
        await gate.WaitAsync(cancel);
        try
        {
            difficulty = store.GetDifficulty(difficulty.Id)!;
            bool due = difficulty.State == "pending" || force
                || difficulty.State == "unranked" && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - difficulty.CheckedAt > RecheckUnranked;
            if (!due) return difficulty;
            RatedMap? map = null;
            var song = difficulty.Song;
            try
            {
                if (await source.GetSongAsync(difficulty.Hash, cancel) is { } found)
                {
                    song = found;
                    if (await source.GetFolderAsync(difficulty.Hash, cancel) is { } folder)
                    {
                        map = await Task.Run(() => rater.Rate(folder, difficulty.Mode, difficulty.Name), cancel);
                    }
                }
            }
            catch (MapUnavailableException e)
            {
                log.LogInformation("{Hash} will be tried again: {Reason}", difficulty.Hash, e.Message);
                return difficulty;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // A map the engine can't read stays unranked
                log.LogWarning(e, "{Hash} {Mode} {Difficulty} could not be rated", difficulty.Hash, difficulty.Mode, difficulty.Name);
            }
            store.SetRating(difficulty.Id, map?.Ratings.ContainsKey("none") == true ? "ranked" : "unranked", song, map);
            difficulty = store.GetDifficulty(difficulty.Id)!;
            Rescore(difficulty);
            return difficulty;
        }
        finally { gate.Release(); }
    }

    void Rescore(Difficulty map)
    {
        foreach (var score in store.ScoresOf(map.Id))
        {
            var (accuracy, pp, rejected) = Judge(map, score.BaseScore, score.ReplayMaxScore, score.Modifiers, score.Failed);
            store.Rescore(score.Id, accuracy, pp, rejected);
        }
    }

    public static (double Accuracy, ScorePp Pp, bool Rejected) Judge(Difficulty map, int baseScore, int replayMaxScore, string modifiers, bool failed)
    {
        bool rejected = !failed && map.MaxScore > 0 && !IsWholeMap(replayMaxScore, map.MaxScore);
        // A failed run is measured over what was played
        double accuracy = Math.Clamp(baseScore / (double)(failed || map.MaxScore == 0 ? replayMaxScore : map.MaxScore), 0, 1);
        var pp = failed || rejected || map.State != "ranked" ? new(0, 0, 0, 0) : PpV1.Score(accuracy, modifiers, map.Ratings);
        return (accuracy, pp, rejected);
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(RetryEvery);
        do
        {
            foreach (var difficulty in store.Unfinished())
            {
                bool had = source.HasFolder(difficulty.Hash);
                try { await EnsureRatedAsync(difficulty, stopping, force: true); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "{Hash} could not be updated", difficulty.Hash); }
                if (!had) source.Forget(difficulty.Hash);
            }
            files.DeleteLeftovers();
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }
}
