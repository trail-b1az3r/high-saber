using HighSaber.Server.Community;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Scores;

/// <summary>Runs that aren't clears.</summary>
public sealed class AttemptOptions
{
    /// <summary>How many each player keeps of one difficulty. The oldest go first. 0: all.</summary>
    public int PerMap { get; set; } = 50;
    /// <summary>Of players with this much pp every run is kept, also a clear that isn't their best, and each with its whole BSRP. 0: of nobody.</summary>
    public double KeepAllPp { get; set; } = 6500;
}

/// <summary>Checks an uploaded recording, scores it and stores it.</summary>
public sealed class ScoreService(Store store, RankingService ranking, ReplayFiles files, IMapSource source, Accounts.BeatLeaderOptions accounts, Accounts.PasswordService passwords, AttemptOptions attempts, StorageService storage, SaberFiles presets, Events events, Community.Tiers tiers, ILogger<ScoreService> log)
{
    /// <summary>The longest a headset waits for other websites in all, such as when this PC's internet hardly works. Its score is safe without them.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(8);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static readonly string[] Endings = ["failed", "quit", "restart"];
    /// <summary>The ending of a whole run that didn't beat the player's best. It is kept as an attempt.</summary>
    public const string Lower = "lower";

    /// <summary>Whether every run of this player is kept, with everything the headset sent.</summary>
    public bool KeepsAll(long player) => attempts.KeepAllPp > 0 && store.PpOf(player) >= attempts.KeepAllPp;

    /// <summary>A clear, or a failed run from a mod before r10.</summary>
    public Task<ScoreRow> SubmitAsync(long player, byte[] upload, CancellationToken cancel)
    {
        BsrpFile file;
        try { file = BsrpFile.Read(upload); }
        catch (BsrpException e) { throw new RejectedException(e.Message); }
        return AddAsync(player, file, file[BsrpFile.Bsor] ?? throw new RejectedException("The file has no recording."), "", cancel);
    }

    /// <summary>A run that was failed, quit or restarted, as a BSOR or a BSRP.</summary>
    public Task<ScoreRow> AttemptAsync(long player, byte[] upload, string ending, CancellationToken cancel)
    {
        if (!BsrpFile.HasMagic(upload)) return AddAsync(player, new() { [BsrpFile.Bsor] = upload }, upload, ending, cancel);
        BsrpFile file;
        try { file = BsrpFile.Read(upload); }
        catch (BsrpException e) { throw new RejectedException(e.Message); }
        return AddAsync(player, file, file[BsrpFile.Bsor] ?? throw new RejectedException("The file has no recording."), ending, cancel);
    }

    async Task<ScoreRow> AddAsync(long player, BsrpFile file, byte[] bsor, string ending, CancellationToken cancel)
    {
        // Before this score can lift them over the limit
        bool limited = passwords.IsLimited(player), all = KeepsAll(player);
        string fingerprint = Convert.ToHexString(SHA256.HashData(bsor));
        // The headset sends a score again when it didn't get the answer
        if (store.FindFingerprint(fingerprint) is { } known) return Known(known, player);

        var (replay, statistic) = ReplayReader.Read(bsor);
        var info = replay.info;
        if (info.speed > 0 || info.startTime > 0) throw new RejectedException("Practice runs don't count.");
        string hash = (info.hash ?? "").ToLowerInvariant(), mode = info.mode ?? "", difficulty = info.difficulty ?? "";
        if (!IsName(hash, 100) || !IsName(mode, 60) || !MapRater.IsDifficulty(difficulty)) throw new RejectedException("The replay doesn't say which map it is.");

        int score = statistic.winTracker.totalScore, max = statistic.winTracker.maxScore;
        if (Claimed(file) is { } claimed && Math.Abs(claimed - score) > Math.Max(score * 0.01, 1000))
        {
            // More than there is to get is no mistake of the headset. It is kept for the admins to see, and never counts
            if (claimed > max * 1.05 + 1000) score = (int)Math.Min(claimed, 1_000_000_000);
            else
            throw new RejectedException("The score doesn't match the replay.");
        }
        int penalty = PausePenalty.Percent(replay);
        // No pause brings a made-up score back under 100%
        if (score <= max) score = PausePenalty.Apply(score, penalty);
        string modifiers = CleanModifiers(info.modifiers);
        if (ending == "" && info.failTime > 0.01) ending = "failed";
        bool failed = ending != "";

        bool rank = accounts.RanksAtOnce(player, store);
        var map = store.FindDifficulty(hash, mode, difficulty);
        // Somebody without PP doesn't put new maps on HighSaber
        if (map == null && !rank && !GameSongs.Is(hash) && tiers.Refusal(player, Community.Tiers.AddMaps) != null)
            throw new RejectedException("This map isn't on HighSaber yet. Set a score with PP on a ranked map first.");
        if (map == null || map.Song.Name == "" || rank && map.State == "unrequested")
        {
            // What the replay calls the song, until BeatSaver says it
            store.AddDifficulty(hash, mode, difficulty, new(hash, "", "", "", "", "", 0, 0), rank);
            // Of the game's own songs, the mod says who made the music
            bool own = GameSongs.Is(hash);
            map = store.NameSong(hash, mode, difficulty, new(hash, "", Shorten(info.songName), own ? Shorten(info.mapper) : "", own ? "" : Shorten(info.mapper), "", 0, 0));
        }
        // Not cancelled with the wait: what comes too late for this answer is there for the next one
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        patience.CancelAfter(Patience);
        var rating = map.State == "unrequested" && !GameSongs.Is(hash) ? ranking.EnsureNamedAsync(map, CancellationToken.None) : ranking.EnsureRatedAsync(map, CancellationToken.None);
        bool late = false;
        try { map = await rating.WaitAsync(patience.Token); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            late = true;
            map = store.GetDifficulty(map.Id)!;
            log.LogInformation("{Hash} takes too long to rate now, so the score is stored first", hash);
        }
        if (!failed && score <= max) map = await ranking.LearnAsync(map, player, replay, file[BsrpFile.Info], max, modifiers, cancel);
        var (accuracy, pp, validity) = RankingService.Judge(map, score, max, modifiers, failed);
        if (validity == Validity.NotWhole) throw new RejectedException("The replay doesn't cover the whole map.");

        // A clear that beats nothing is an attempt, which has no place anywhere and which the player can show or not
        bool cleared = !failed;
        if (cleared && all && validity == Validity.Counts && !Improves(player, map, score, modifiers).Send) (failed, ending) = (true, Lower);

        var hits = statistic.hitTracker;
        int misses = hits.leftMiss + hits.rightMiss, badCuts = hits.leftBadCuts + hits.rightBadCuts, bombs = hits.leftBombs + hits.rightBombs;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), playedAt = PlayedAt(info.timestamp);
        var plan = cleared ? events.HolderOf(map, now, playedAt) : null;
        var made = new NewScore(player, map.Id, fingerprint, now, score, max, accuracy, pp.Total, pp, modifiers, failed,
            misses, badCuts, bombs, replay.walls.Count, statistic.winTracker.nbOfPause, hits.maxCombo, misses + badCuts + bombs + replay.walls.Count == 0 && cleared,
            Shorten(info.hmd), Shorten(info.controller), ending, penalty, playedAt, validity, plan == null ? 0 : events.TimeOf(plan).Ends);
        // What can't be shown isn't worth its room
        if (file[BsrpFile.Sabers] is { } sabers && SaberLook.Read(sabers) == null) file[BsrpFile.Sabers] = null;
        // Beside an event, the player's best stays what it is. Only the one it beats in the event is replaced
        ScoreRow? InEvent() => store.Leaderboard(map.Id, new("", During: events.TimeOf(plan!))).FirstOrDefault(s => s.PlayerId == player);
        var before = plan == null ? store.BestOf(player, map.Id) : InEvent() is { HeldUntil: > 0 } other ? other.Id : null;
        bool counts = !failed && plan == null && map.State == "ranked" && validity == Validity.Counts;
        var stood = counts ? store.Players().FirstOrDefault(p => p.Id == player) : null;
        if (store.AddScore(made) is not { } id) return Known(store.FindFingerprint(fingerprint)!.Value, player);
        var held = plan == null ? null : InEvent();
        bool isBest = plan == null ? store.BestOf(player, map.Id) == id : held?.Id == id;
        // The rating can have come in just before the score, and would have missed it
        if (late) _ = RescoreAfterAsync(rating, map.Id);
        store.SaveMetrics(id, MetricsOf(statistic));
        store.SaveEffort(id, Movement.Of(replay));
        try
        {
            // The recording proved the score. Of a new account, nothing more is kept
            if (limited) { if (isBest && before is { } earlier) files.MakePlain(earlier); }
            else if (!storage.MakeRoom(player, bsor.Length, id)) log.LogInformation("The replay of score {Id} isn't kept: player {Player} has no room left", id, player);
            else if (!all && !isBest) files.SavePlain(id, bsor);
            else
            {
                // Without them, they are made when somebody first watches it
                try { await AddSceneAsync(file, map, patience.Token); }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
                files.Save(id, file);
                // The one it beats is an attempt from now on
                if (!all && before is { } beaten) files.MakePlain(beaten);
            }
        }
        catch
        {
            store.DeleteScore(id);
            throw;
        }
        if (validity == Validity.TooMuch) log.LogWarning("Score {Id} of player {Player} says {Accuracy:P2}, so it doesn't count", id, player, accuracy);
        else if (!failed) store.DropImported(player, map.Id, score).ForEach(files.Delete);
        else if (attempts.PerMap > 0) foreach (long old in store.OldAttempts(player, map.Id, attempts.PerMap)) { store.KeepTimeOf(old); store.DeleteScore(old); files.Delete(old); }
        log.LogInformation("Score {Id}: player {Player}, {Song} {Difficulty}, {Accuracy:P2}, {Pp:F1}pp{Ending}", id, player, map.Song.Name, map.Name, accuracy, pp.Total, failed ? ", " + ending : "");
        var row = store.GetScore(id)!;
        if (plan != null && validity == Validity.Counts)
        {
            var best = store.BestOf(player, map.Id) is { } old ? store.GetScore(old) : null;
            return row with { Event = new(plan.Id, plan.Name, events.TimeOf(plan).Ends, isBest ? held!.Rank : 0, isBest && (best == null || (row.Pp, row.Accuracy).CompareTo((best.Pp, best.Accuracy)) > 0)) };
        }
        // Banned players have no place
        return stood != null && store.Players().FirstOrDefault(p => p.Id == player) is { } stands
            ? row with { Change = new(stood.Pp, stands.Pp, stood.Rank, stands.Rank, stood.CountryRank, stands.CountryRank, stands.Country) } : row;
    }

    async Task RescoreAfterAsync(Task rating, long map)
    {
        try { await rating; await ranking.RescoreAsync(map); }
        catch (Exception e) { log.LogWarning(e, "The scores of map {Id} could not be brought up to date", map); }
    }

    /// <summary>Numbers a replay can't really have are left out, as they would spoil the player's averages.</summary>
    public static RunMetrics MetricsOf(ReplayDecoder.ScoreStatistic s)
    {
        static double Fine(double value, double most) => double.IsFinite(value) ? Math.Clamp(value, 0, most) : 0;
        return new(Fine(s.accuracyTracker.accLeft, 115), Fine(s.accuracyTracker.accRight, 115), Fine(s.hitTracker.leftTiming, 1), Fine(s.hitTracker.rightTiming, 1), Math.Max(0, s.hitTracker.maxStreak ?? 0), Fine(s.accuracyTracker.fcAcc, 1));
    }

    /// <summary>
    /// Whether a finished run is better than what the player has on this map, so that it is worth sending: more pp, or on a map without pp a higher
    /// score than their runs with the same modifiers. In doubt it is, and always for those of whom every run is kept.
    /// </summary>
    public (bool Send, ScoreRow? Best) Beats(long player, string hash, string mode, string difficulty, int score, int longPauses, string modifiers)
    {
        // Nothing is known about it yet, or it is more than there is to get, which the admins want to see
        if (store.FindDifficulty(hash, mode, difficulty) is not { } map || map.State == "pending" || map.State == "ranked" && map.MaxScore == 0 || map.MaxScore > 0 && score > map.MaxScore) return (true, null);
        var (better, best) = Improves(player, map, PausePenalty.Apply(score, PausePenalty.Percent(longPauses)), CleanModifiers(modifiers));
        return (better || KeepsAll(player), best);
    }

    (bool Send, ScoreRow? Best) Improves(long player, Difficulty map, int score, string modifiers)
    {
        if (map.State != "ranked")
        {
            // It may be ranked one day, and then a run with modifiers can be worth more than one with a higher score without
            var same = store.Clears(player, map.Id).Where(s => s.Modifiers == modifiers).MaxBy(s => s.BaseScore);
            return (same == null || score > same.BaseScore || events.On(map).Any(), same);
        }
        var (accuracy, pp, _) = RankingService.Judge(map, score, map.MaxScore, modifiers, failed: false);
        bool Better(ScoreRow? than) => than == null || pp.Total > than.Pp || pp.Total == than.Pp && accuracy > than.Accuracy;
        var best = store.BestOf(player, map.Id) is { } id ? store.GetScore(id) : null;
        // An event counts only what was played while it is on, which can be less than an older best
        return (Better(best) || events.On(map).Any(e => Better(store.Leaderboard(map.Id, new("", [player], events.TimeOf(e))).FirstOrDefault())), best);
    }

    /// <summary>The map a headset is looking at. Before the launch, one that isn't ranked yet is rated in the background for a rank admin.</summary>
    public Difficulty? Look(long player, string hash, string mode, string difficulty)
    {
        hash = hash.ToLowerInvariant();
        if (store.FindDifficulty(hash, mode, difficulty) is { } known && known.State != "unrequested") return known;
        if (hash.Length != 40 || !hash.All(char.IsAsciiHexDigit) || !IsName(mode, 60) || !MapRater.IsDifficulty(difficulty)) return null;
        bool rank = accounts.RanksAtOnce(player, store);
        if (!rank && !GameSongs.Is(hash) && tiers.Refusal(player, Community.Tiers.AddMaps) != null) return null;
        var map = store.AddDifficulty(hash, mode, difficulty, new(hash, "", "", "", "", "", 0, 0), rank);
        if (!rank) return map;
        _ = Task.Run(async () =>
        {
            try { await ranking.EnsureRatedAsync(map, CancellationToken.None); }
            catch (Exception e) { log.LogWarning(e, "{Hash} could not be rated", hash); }
        });
        return map;
    }

    /// <summary>When a recording says it was made. 0 when that can't be true.</summary>
    static long PlayedAt(string? timestamp) => long.TryParse(timestamp, out long at) && at > 1_500_000_000 && at <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? at : 0;

    ScoreRow Known(long id, long player) =>
        store.GetScore(id) is { } score && score.PlayerId == player ? score : throw new RejectedException("This replay was already sent.");

    /// <summary>Lights and objects of the score's map. Made when first asked for if the map wasn't there at upload.</summary>
    public async Task<(byte[] Lights, byte[] Objects, Dictionary<string, float[]> Played, SaberLook.Hands? Sabers, Tricks.Hands? Tricks, AvatarFiles.Note? Avatar)?> SceneAsync(ScoreRow score, CancellationToken cancel)
    {
        if (files.Load(score.Id) is not { } file) return null;
        if (file[BsrpFile.Lights] == null || file[BsrpFile.MapObjects] == null)
        {
            if (!await AddSceneAsync(file, store.GetDifficulty(score.DifficultyId)!, cancel)) return null;
            if (!files.IsPlain(score.Id)) files.Save(score.Id, file);
        }
        return (file[BsrpFile.Lights]!, file[BsrpFile.MapObjects]!, PlayedColors(file), presets.LookOf(file[BsrpFile.Sabers], score.PlayerId), Tricks.Read(file[BsrpFile.SaberTricks]), AvatarFiles.Note.Read(file[BsrpFile.Info]));
    }

    /// <summary>The avatar the player wore, as far as the recording says.</summary>
    public AvatarFiles.Note? WornIn(ScoreRow score) => AvatarFiles.Note.Read(files.Load(score.Id)?[BsrpFile.Info]);

    async Task<bool> AddSceneAsync(BsrpFile file, Difficulty map, CancellationToken cancel)
    {
        try
        {
            // Never what the upload brought: the server's own reading of the map
            file[BsrpFile.Lights] = file[BsrpFile.MapObjects] = null;
            if (GameSongs.Is(map.Hash))
            {
                // Nobody but the player has the map, so what is seen is what the run says
                using var chart = new ReplayChart(ReplayReader.Read(file[BsrpFile.Bsor]!).Replay, file[BsrpFile.Info], map.Mode, map.Name, map.Njs, map.Song.Bpm);
                if (MapSceneReader.Read(chart.Folder, map.Mode, map.Name) is not { } seen) return false;
                file[BsrpFile.Lights] = JsonSerializer.SerializeToUtf8Bytes(seen.Lights, Json);
                file[BsrpFile.MapObjects] = JsonSerializer.SerializeToUtf8Bytes(seen.Objects, Json);
                return true;
            }
            if (await source.GetFolderAsync(map.Hash, cancel) is not { } folder || MapSceneReader.Read(folder, map.Mode, map.Name) is not { } scene) return false;
            file[BsrpFile.Lights] = JsonSerializer.SerializeToUtf8Bytes(scene.Lights, Json);
            file[BsrpFile.MapObjects] = JsonSerializer.SerializeToUtf8Bytes(scene.Objects, Json);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("The lights of {Hash} could not be read: {Reason}", map.Hash, e.Message);
            return false;
        }
    }

    static readonly string[] ColorNames = ["left", "right", "envLeft", "envRight", "envLeftBoost", "envRightBoost", "wall"];

    /// <summary>The colours the headset showed, which can be the player's own instead of the map's. Only what is known, as the file comes from outside.</summary>
    static Dictionary<string, float[]> PlayedColors(BsrpFile file)
    {
        var played = new Dictionary<string, float[]>();
        try
        {
            if (file[BsrpFile.Environment] is not { } look || JsonNode.Parse(look)?["colors"] is not JsonObject colors) return played;
            foreach (string name in ColorNames)
                if (colors[name] is JsonArray { Count: >= 3 } parts) played[name] = [.. parts.Take(3).Select(p => Math.Clamp((float)p!.Num(), 0, 10))];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NullReferenceException) { played.Clear(); }
        return played;
    }

    static double? Claimed(BsrpFile file)
    {
        if (file[BsrpFile.Info] is not { } info) return null;
        try { return JsonNode.Parse(info)?["score"] is JsonValue value ? value.Num() : null; }
        catch (JsonException) { throw new RejectedException("The file's details are damaged."); }
        catch (InvalidOperationException) { throw new RejectedException("The file's details are damaged."); }
    }

    internal static string CleanModifiers(string text) =>
        string.Join(',', text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(m => m.Length == 2 && m.All(char.IsAsciiLetterUpper)).Distinct());

    internal static bool IsName(string value, int longest) => value.Length > 0 && value.Length <= longest && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ' ');

    internal static string Shorten(string? value) => string.IsNullOrWhiteSpace(value) ? "" : value.Length > 200 ? value[..200] : value;
}
