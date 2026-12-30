using System.Collections.Concurrent;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Scores;

/// <summary>Step: "formula" (from what is stored) or "maps" (each map is fetched and measured again).</summary>
public sealed record RerankState(string Step, int Done, int Total);

/// <summary>Keeps difficulties rated and the pp of their scores up to date.</summary>
public sealed class RankingService(Store store, IMapSource source, MapRater rater, ReplayFiles files, RuleService rules, GameSongs songs, ILogger<RankingService> log) : BackgroundService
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
            if (GameSongs.Is(difficulty.Hash)) return Settle(difficulty, force);
            bool due = difficulty.State == "pending" || force
                || difficulty.State == "unranked" && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - difficulty.CheckedAt > RecheckUnranked;
            // The rules' answer never changes, so there is no need to download it again
            if (!due || difficulty.State == "unranked" && rules.Broken(difficulty) != null) return difficulty;
            RatedMap? map = null;
            bool few = false;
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
                        if (!rules.IsRemoved(difficulty) && (difficulty.State == "ranked" || !rules.InForce || rules.IsOverruled(difficulty.Hash) || !(await rules.CheckAsync(difficulty.Hash, difficulty.Mode, difficulty.Name, cancel)).Breaks)
                            && !(few = difficulty.State != "ranked" && await rules.TooFewLikesAsync(difficulty.Hash, cancel) != null))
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
            return Change(difficulty.Id, () => store.SetRating(difficulty.Id, map?.Ratings.ContainsKey("none") == true ? "ranked" : few ? "unrequested" : "unranked", song, map));
        }
        finally { gate.Release(); }
    }

    /// <summary>Gives a song of the game what the list says. One that isn't in it keeps what a run said, or waits for one.</summary>
    Difficulty Settle(Difficulty map, bool force)
    {
        if (rules.IsRemoved(map)) return map;
        if (songs.Find(map.Hash, map.Mode, map.Name) is { } known)
        {
            if (map.State == known.State && map.Song == known.Song && map.MaxScore == known.Map.MaxScore && Math.Abs(map.Stars - known.Map.Ratings["none"].Stars) < .001)
            {
                if (force) store.KeepRating(map.Id);
            }
            else
            {
                Change(map.Id, () => store.SetRating(map.Id, known.State, known.Song, known.Map));
            }
        }
        // Rated from a run, or not at all yet. With a pack it was in the list before
        else if (map.State is "rated" or "unrated" && map.Song.Pack == "")
        {
            if (force) store.KeepRating(map.Id);
        }
        else
        {
            Change(map.Id, () => store.SetRating(map.Id, "unrated", map.Song with { Pack = "" }, null));
        }
        return store.GetDifficulty(map.Id)!;
    }

    /// <summary>
    /// Rates a song of the game that isn't in the list from the notes of a whole run, as only its owners have the files. Such songs never give pp, so there
    /// is nothing to win with a made-up run. Until a second player has cleared it, a run with other notes corrects it.
    /// </summary>
    public async Task<Difficulty> LearnAsync(Difficulty map, long player, ReplayDecoder.Replay replay, byte[]? details, int maxScore, string modifiers, CancellationToken cancel)
    {
        // No Arrows hides which way the notes go
        if (!GameSongs.Is(map.Hash) || songs.Find(map.Hash, map.Mode, map.Name) != null || rules.IsRemoved(map) || modifiers.Contains("NA")) return map;
        var gate = locks.GetOrAdd(map.Id, _ => new(1));
        await gate.WaitAsync(cancel);
        try
        {
            map = store.GetDifficulty(map.Id)!;
            if (map.MaxScore > 0 && (IsWholeMap(maxScore, map.MaxScore) || store.Leaderboard(map.Id).Count(s => s.PlayerId != player) > 1)) return map;
            using var chart = new ReplayChart(replay, details, map.Mode, map.Name);
            var rated = await Task.Run(() => rater.Rate(chart.Folder, map.Mode, map.Name), cancel);
            if (rated == null) return map;
            var song = map.Song with { Bpm = chart.Bpm, Duration = chart.Duration > 0 ? chart.Duration : replay.notes.Max(n => n.spawnTime) };
            // What counts is the score that was possible in the run. The sheet would only know the walls and bombs that were hit
            long id = map.Id;
            map = Change(id, () => store.SetRating(id, rated.Ratings.ContainsKey("none") ? "rated" : "unrated", song, rated with { MaxScore = maxScore, Sheet = null }));
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "{Hash} {Mode} {Difficulty} could not be rated from a run", map.Hash, map.Mode, map.Name); }
        finally { gate.Release(); }
        return map;
    }

    /// <summary>Puts the songs in the list on the server, and gives them what it says today.</summary>
    async Task AddSongsAsync(CancellationToken stopping)
    {
        // What left the list
        foreach (var map in store.ListedSongs().Where(m => songs.Find(m.Hash, m.Mode, m.Name) == null))
            if (!store.Forget(map.Id)) await EnsureRatedAsync(map, stopping);
        foreach (var song in songs.All) await EnsureRatedAsync(store.AddDifficulty(song.Song.Hash, song.Mode, song.Difficulty, song.Song), stopping);
    }

    /// <summary>What BeatSaver knows about the song of a map that isn't to be rated yet.</summary>
    public async Task<Difficulty> EnsureNamedAsync(Difficulty difficulty, CancellationToken cancel)
    {
        if (difficulty.Song.Key != "") return difficulty;
        try { if (await source.GetSongAsync(difficulty.Hash, cancel) is { } song) store.SetSong(difficulty.Id, song); }
        catch (MapUnavailableException e) { log.LogInformation("{Hash} keeps the name from the replay: {Reason}", difficulty.Hash, e.Message); }
        return store.GetDifficulty(difficulty.Id)!;
    }

    /// <summary>Judges the scores of a map again, once nobody is rating it.</summary>
    public async Task RescoreAsync(long id)
    {
        var gate = locks.GetOrAdd(id, _ => new(1));
        await gate.WaitAsync();
        try { if (store.GetDifficulty(id) is { } map) Rescore(map); }
        finally { gate.Release(); }
    }

    /// <summary>Changes how a map is rated together with its scores, so that nobody sees a ranked map whose scores have no pp yet.</summary>
    Difficulty Change(long id, Action change)
    {
        Difficulty map = null!;
        store.Together(() => { change(); map = store.GetDifficulty(id)!; Rescore(map); });
        return map;
    }

    void Rescore(Difficulty map)
    {
        foreach (var score in store.ScoresOf(map.Id))
        {
            var (accuracy, pp, validity) = Judge(map, score.BaseScore, score.ReplayMaxScore, score.Modifiers, score.Failed && score.Ending != ScoreService.Lower);
            store.Rescore(score.Id, accuracy, pp, validity);
        }
    }

    /// <summary>Up to this share of what the map has, a score counts as 100%: a little over is more likely the map's count than cheating.</summary>
    public const double MostBelievable = 1.05;

    /// <summary>Much more points than the map has can't be real: over 105%, a score is worth nothing, whatever it says, and its player is a possible cheater.</summary>
    public static (double Accuracy, ScorePp Pp, Validity Validity) Judge(Difficulty map, int baseScore, int replayMaxScore, string modifiers, bool failed)
    {
        int most = failed || map.MaxScore == 0 ? replayMaxScore : map.MaxScore;
        var validity = !failed && map.MaxScore > 0 && !IsWholeMap(replayMaxScore, map.MaxScore) ? Validity.NotWhole : baseScore > most * MostBelievable ? Validity.TooMuch : Validity.Counts;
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
                Forgive();
                await AddSongsAsync(stopping);
                ApplyFormula(stopping);
                await MeasureAsync(stopping);
                files.DeleteLeftovers();
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The ranking could not be brought up to date"); }
            finally { Rerank = null; }
            await wanted.WaitAsync(RetryEvery, stopping);
        }
    }

    /// <summary>Scores that were over 100% but not over 105% were taken for cheating before. They count now, as 100%.</summary>
    void Forgive()
    {
        var maps = store.ForgivableTooMuch(MostBelievable);
        foreach (long id in maps)
        {
            var gate = locks.GetOrAdd(id, _ => new(1));
            gate.Wait();
            try { if (store.GetDifficulty(id) is { } map) Rescore(map); }
            finally { gate.Release(); }
        }
        if (maps.Count > 0) log.LogInformation("Judged the scores of {Count} difficulties again with the 105% line", maps.Count);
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
                Change(map.Id, () => store.Unrank(map.Id));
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
                if (!map.HasStars) continue;
                Change(map.Id, () => store.SetFormula(map.Id, PpV1.Refresh(map.Ratings, map.Notes, map.Song.Duration)));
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
