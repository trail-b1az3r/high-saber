using System.Collections.Concurrent;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Scores;

/// <summary>Step: "formula" (from what is stored) or "maps" (each map is fetched and measured again).</summary>
public sealed record RerankState(string Step, int Done, int Total);

/// <summary>Keeps difficulties rated and the pp of their scores up to date.</summary>
public sealed class RankingService(Store store, IMapSource source, MapRater rater, ReplayFiles files, RuleService rules, ILogger<RankingService> log) : BackgroundService
{
    static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(5);
    /// <summary>So many maps in a row without an answer: BeatSaver is down or wants a break.</summary>
    const int GiveUpAfter = 5;
    const long RecheckUnranked = 60 * 60;
    readonly ConcurrentDictionary<long, SemaphoreSlim> locks = new();
    readonly SemaphoreSlim wanted = new(0, 1);
    public RerankState? Rerank { get; private set; }

    /// <summary>Works out all stars and pp again. False when that is already going on.</summary>
    public bool StartRerank(bool measure)
    {
        lock (wanted)
        {
            if (Rerank != null || wanted.CurrentCount > 0) return false;
            store.WantRerank(measure);
            wanted.Release();
            return true;
        }
    }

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
            // The rules' answer never changes, so there is no need to download it again
            if (!due || difficulty.State == "unranked" && rules.Broken(difficulty) != null) return difficulty;
            RatedMap? map = null;
            var song = difficulty.Song;
            try
            {
                if (await source.GetSongAsync(difficulty.Hash, cancel) is { } found)
                {
                    // A removed map has no key any more, and what was known of it before says more
                    song = found.Key == "" && song.Key != "" ? song : found;
                    if (await source.GetFolderAsync(difficulty.Hash, cancel) is { } folder)
                    {
                        // What was ranked before the rules stays ranked
                        if (!rules.IsRemoved(difficulty) && (difficulty.State == "ranked" || !rules.InForce || !(await rules.CheckAsync(difficulty.Hash, difficulty.Mode, difficulty.Name, cancel)).Breaks))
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
            if (map == null && difficulty.State == "ranked" && !rules.IsRemoved(difficulty))
            {
                store.KeepRating(difficulty.Id);
                return store.GetDifficulty(difficulty.Id)!;
            }
            store.SetRating(difficulty.Id, map?.Ratings.ContainsKey("none") == true ? "ranked" : "unranked", song, map);
            difficulty = store.GetDifficulty(difficulty.Id)!;
            Rescore(difficulty);
            return difficulty;
        }
        finally { gate.Release(); }
    }

    /// <summary>What BeatSaver knows about the song of a map that isn't to be rated yet.</summary>
    public async Task<Difficulty> EnsureNamedAsync(Difficulty difficulty, CancellationToken cancel)
    {
        if (difficulty.Song.Key != "") return difficulty;
        try { if (await source.GetSongAsync(difficulty.Hash, cancel) is { } song) store.SetSong(difficulty.Id, song); }
        catch (MapUnavailableException e) { log.LogInformation("{Hash} keeps the name from the replay: {Reason}", difficulty.Hash, e.Message); }
        return store.GetDifficulty(difficulty.Id)!;
    }

    void Rescore(Difficulty map)
    {
        foreach (var score in store.ScoresOf(map.Id))
        {
            var (accuracy, pp, validity) = Judge(map, score.BaseScore, score.ReplayMaxScore, score.Modifiers, score.Failed);
            store.Rescore(score.Id, accuracy, pp, validity);
        }
    }

    /// <summary>More points than the map has can't be real: such a score is worth nothing, whatever it says.</summary>
    public static (double Accuracy, ScorePp Pp, Validity Validity) Judge(Difficulty map, int baseScore, int replayMaxScore, string modifiers, bool failed)
    {
        int most = failed || map.MaxScore == 0 ? replayMaxScore : map.MaxScore;
        var validity = !failed && map.MaxScore > 0 && !IsWholeMap(replayMaxScore, map.MaxScore) ? Validity.NotWhole : baseScore > most ? Validity.TooMuch : Validity.Counts;
        // A failed run is measured over what was played
        double accuracy = Math.Clamp(baseScore / (double)most, 0, validity == Validity.TooMuch ? 10 : 1);
        var pp = failed || validity != Validity.Counts || map.State != "ranked" ? new(0, 0, 0, 0) : PpV1.Score(accuracy, modifiers, map.Ratings);
        return (accuracy, pp, validity);
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        await Task.Yield();
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                Unrank();
                ApplyFormula(stopping);
                await MeasureAsync(stopping);
                files.DeleteLeftovers();
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The ranking could not be brought up to date"); }
            finally { Rerank = null; }
            await wanted.WaitAsync(RetryEvery, stopping);
        }
    }

    /// <summary>Takes the maps off the ranking that the owner removed. Their scores stay, without pp.</summary>
    void Unrank()
    {
        var gone = rules.Removed.Select(r => store.FindDifficulty(r.Hash, r.Mode, r.Difficulty)).OfType<Difficulty>().Where(d => d.State == "ranked").ToList();
        foreach (var map in gone)
        {
            var gate = locks.GetOrAdd(map.Id, _ => new(1));
            gate.Wait();
            try
            {
                store.Unrank(map.Id);
                Rescore(store.GetDifficulty(map.Id)!);
            }
            finally { gate.Release(); }
        }
        if (gone.Count > 0) log.LogInformation("{Count} difficulties left the ranking", gone.Count);
    }

    void ApplyFormula(CancellationToken stopping)
    {
        var old = store.OldFormula();
        if (old.Count == 0) return;
        for (int i = 0; i < old.Count; i++)
        {
            stopping.ThrowIfCancellationRequested();
            Rerank = new("formula", i, old.Count);
            var gate = locks.GetOrAdd(old[i].Id, _ => new(1));
            gate.Wait(stopping);
            try
            {
                // It may have been rated since the list was made
                var map = store.GetDifficulty(old[i].Id)!;
                if (map.State != "ranked") continue;
                store.SetFormula(map.Id, PpV1.Refresh(map.Ratings, map.Notes, map.Song.Duration));
                Rescore(store.GetDifficulty(map.Id)!);
            }
            finally { gate.Release(); }
        }
        log.LogInformation("{Count} difficulties and their scores have the pp formula of today", old.Count);
    }

    async Task MeasureAsync(CancellationToken stopping)
    {
        // New maps first, then the ones that only get better numbers
        var due = store.Unfinished().OrderBy(d => d.State != "pending").ToList();
        int total = due.Count(d => d.State != "pending"), done = 0, silent = 0;
        // The difficulties of a map together, so that it is downloaded once
        foreach (var map in due.GroupBy(d => d.Hash))
        {
            bool had = source.HasFolder(map.Key);
            foreach (var difficulty in map)
            {
                if (total > 0) Rerank = new("maps", done, total);
                try
                {
                    var after = await EnsureRatedAsync(difficulty, stopping, force: true);
                    silent = after.CheckedAt == difficulty.CheckedAt ? silent + 1 : 0;
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "{Hash} could not be updated", difficulty.Hash); }
                if (difficulty.State != "pending") done++;
            }
            if (!had) source.Forget(map.Key);
            if (silent >= GiveUpAfter)
            {
                log.LogInformation("BeatSaver doesn't answer. The other maps follow in {Minutes} minutes", RetryEvery.TotalMinutes);
                return;
            }
        }
        if (total > 0) log.LogInformation("{Count} difficulties were measured again", total);
    }
}
