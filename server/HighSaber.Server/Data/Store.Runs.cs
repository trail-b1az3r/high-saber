using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Data;

/// <summary>What a replay says about a run beyond its score. Cuts are out of 115, timing is in seconds. Streak: 115 cuts in a row.</summary>
public sealed record RunMetrics(double LeftCut, double RightCut, double LeftTiming, double RightTiming, int Streak, double FcAccuracy);

/// <summary>Which scores a leaderboard shows. Kind: "", "nomods", "nopause" or "scpm" (small notes and pro mode). Only: these players.</summary>
public sealed record BoardFilter(string Kind = "", IReadOnlyCollection<long>? Only = null, (long From, long Until)? During = null)
{
    public static readonly string[] Kinds = ["", "nomods", "nopause", "scpm", "event"];
}

// What is kept about runs besides the score, and what is worked out of all of a player's runs
public sealed partial class Store
{
    void MakeRunTables()
    {
        Run("""
            CREATE TABLE IF NOT EXISTS metrics (
                score INTEGER PRIMARY KEY REFERENCES scores(id) ON DELETE CASCADE, leftCut REAL NOT NULL, rightCut REAL NOT NULL, leftTiming REAL NOT NULL, rightTiming REAL NOT NULL, streak INTEGER NOT NULL, fcAccuracy REAL NOT NULL);
            CREATE TABLE IF NOT EXISTS effort (score INTEGER PRIMARY KEY REFERENCES scores(id) ON DELETE CASCADE, metres REAL NOT NULL, seconds REAL NOT NULL);
            CREATE TABLE IF NOT EXISTS watched (score INTEGER PRIMARY KEY REFERENCES scores(id) ON DELETE CASCADE, times INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS pins (score INTEGER PRIMARY KEY REFERENCES scores(id) ON DELETE CASCADE, at INTEGER NOT NULL);
            -- Replays a rank admin wants gone. They go when the next monthly batch begins
            CREATE TABLE IF NOT EXISTS removals (score INTEGER PRIMARY KEY REFERENCES scores(id) ON DELETE CASCADE, judge INTEGER NOT NULL REFERENCES players(id), at INTEGER NOT NULL);
            -- Each player's rank when a day ended. Day: days since 1970 in UTC
            CREATE TABLE IF NOT EXISTS ranks (player INTEGER NOT NULL REFERENCES players(id), day INTEGER NOT NULL, rank INTEGER NOT NULL, PRIMARY KEY (player, day));
            """);
        AddColumn("difficulties", "beatLeader INTEGER NOT NULL DEFAULT 0");
        // Months whose batch has been filled up. The month this began in is left alone
        if (List("SELECT 1 FROM sqlite_master WHERE name = 'filledBatches'", r => 1).Count == 0)
            Run("CREATE TABLE filledBatches (month TEXT PRIMARY KEY); INSERT INTO filledBatches (month) VALUES ($month)", ("$month", DateTime.Now.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)));
    }

    public void SaveMetrics(long score, RunMetrics m) => Run("INSERT OR REPLACE INTO metrics (score, leftCut, rightCut, leftTiming, rightTiming, streak, fcAccuracy) SELECT id, $lc, $rc, $lt, $rt, $streak, $fc FROM scores WHERE id = $id",
        ("$id", score), ("$lc", m.LeftCut), ("$rc", m.RightCut), ("$lt", m.LeftTiming), ("$rt", m.RightTiming), ("$streak", m.Streak), ("$fc", m.FcAccuracy));

    public RunMetrics? MetricsOf(long score) => List("SELECT leftCut, rightCut, leftTiming, rightTiming, streak, fcAccuracy FROM metrics WHERE score = $id",
        r => new RunMetrics(r.GetDouble(0), r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetInt32(4), r.GetDouble(5)), ("$id", score)).FirstOrDefault();

    public void SaveEffort(long score, Movement e) => Run("INSERT OR REPLACE INTO effort (score, metres, seconds) SELECT id, $metres, $seconds FROM scores WHERE id = $id", ("$id", score), ("$metres", e.Metres), ("$seconds", e.Seconds));
    public List<long> Unmeasured() => List("SELECT id FROM scores WHERE id NOT IN (SELECT score FROM effort) ORDER BY id", r => r.GetInt64(0));

    /// <summary>How far the player's hands moved in all runs HighSaber knows, and what that burned. Clears without a replay count as what their map takes; Measured is how many had one.</summary>
    object MovedBy(long player)
    {
        double metres = 0, seconds = 0;
        int runs = 0, measured = 0;
        foreach (var (effort, known) in List("""
            SELECT e.metres, e.seconds, d.notes, d.song ->> 'Duration', s.modifiers, s.failed FROM scores s JOIN difficulties d ON d.id = s.difficulty LEFT JOIN effort e ON e.score = s.id WHERE s.player = $id AND s.rejected = 0
            """, r => r.IsDBNull(0) ? (r.GetBoolean(5) || r.IsDBNull(3) ? null : Movement.Expected(r.GetInt32(2), r.GetDouble(3) / Movement.SpeedOf(r.GetString(4))), false) : (new Movement(r.GetDouble(0), r.GetDouble(1)), true), ("$id", player)))
        {
            if (effort == null) continue;
            metres += effort.Metres; seconds += effort.Seconds; runs++;
            if (known) measured++;
        }
        return new { metres, seconds, kcal = Movement.KcalOf(metres, seconds), moon = metres / Movement.MoonAndBack, runs, measured };
    }

    public void CountWatch(long score) => Run("INSERT INTO watched (score, times) SELECT id, 1 FROM scores WHERE id = $id ON CONFLICT (score) DO UPDATE SET times = times + 1", ("$id", score));
    public int TimesWatched(long score) => (int)(Number("SELECT times FROM watched WHERE score = $id", ("$id", score)) ?? 0);

    public const int MostPins = 3;
    /// <summary>False when the player already shows the most.</summary>
    public bool Pin(long player, long score, bool on)
    {
        if (!on) { Run("DELETE FROM pins WHERE score = $id", ("$id", score)); return true; }
        return Run("INSERT OR IGNORE INTO pins (score, at) SELECT $id, $now WHERE (SELECT COUNT(*) FROM pins p JOIN scores s ON s.id = p.score WHERE s.player = $player AND s.id != $id) < $most", ("$id", score), ("$now", Now), ("$player", player), ("$most", MostPins)) > 0 || IsPinned(score);
    }
    public bool IsPinned(long score) => Number("SELECT 1 FROM pins WHERE score = $id", ("$id", score)) != null;
    public List<ScoreRow> Pinned(long player) => List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} JOIN pins n ON n.score = s.id WHERE s.player = $id AND s.rejected = 0 AND s.failed = 0 ORDER BY n.at", r => ReadScore(r, 0), ("$id", player));

    // ---- replays to remove ----

    public void SetRemoval(long score, long judge, bool on) => Run(on ? "INSERT OR IGNORE INTO removals (score, judge, at) VALUES ($id, $judge, $now)" : "DELETE FROM removals WHERE score = $id", ("$id", score), ("$judge", judge), ("$now", Now));
    public bool WillBeRemoved(long score) => Number("SELECT 1 FROM removals WHERE score = $id", ("$id", score)) != null;
    public List<long> DueRemovals(long before) => List("SELECT score FROM removals WHERE at < $before", r => r.GetInt64(0), ("$before", before));

    // ---- monthly batches ----

    public bool IsFilled(string month) => Number("SELECT 1 FROM filledBatches WHERE month = $month", ("$month", month)) != null;

    /// <summary>
    /// Approves the most requested maps until the batch of this month has enough, once. Only requests from before it began, and no map the rules turn down.
    /// </summary>
    public List<string> FillBatch(string month, long began, int least)
    {
        if (IsFilled(month)) return [];
        var here = List("SELECT DISTINCT hash FROM requests WHERE state = 'approved' AND judged < $began", r => r.GetString(0), ("$began", began));
        var more = here.Count >= least ? [] : List("""
            SELECT r.hash FROM requests r WHERE r.state = 'open' AND r.at < $began AND r.hash NOT IN (SELECT hash FROM requests WHERE state = 'approved' AND judged < $began)
            GROUP BY r.hash ORDER BY (SELECT COUNT(*) FROM votes v WHERE v.hash = r.hash) DESC, MIN(r.at), r.hash LIMIT $count
            """, r => r.GetString(0), ("$began", began), ("$count", least - here.Count));
        foreach (string hash in more) Run("UPDATE requests SET state = 'approved', judge = NULL, judged = $at WHERE hash = $hash AND state = 'open'", ("$hash", hash), ("$at", began - 1));
        Run("INSERT OR IGNORE INTO filledBatches (month) VALUES ($month)", ("$month", month));
        return more;
    }

    // ---- what BeatLeader ranks ----

    public void SetBeatLeaderRanked(IEnumerable<BatchMap> maps) => Run("UPDATE difficulties SET beatLeader = (hash || ' ' || mode || ' ' || name) IN (SELECT value FROM json_each($maps))",
        ("$maps", System.Text.Json.JsonSerializer.Serialize(maps.Select(m => $"{m.Song.Hash} {m.Mode} {m.Difficulty}"))));

    // ---- a player's numbers ----

    /// <summary>Remembers today's ranks. Asked often, the last one of a day stays.</summary>
    public void KeepRanks(long day) => Run("INSERT OR REPLACE INTO ranks (player, day, rank) SELECT value ->> 'Id', $day, value ->> 'Rank' FROM json_each($players)",
        ("$day", day), ("$players", System.Text.Json.JsonSerializer.Serialize(Players().Where(p => p.Pp > 0).Select(p => new { p.Id, p.Rank }))));

    public Dictionary<long, int> RankDays(long player) => List("SELECT day, rank FROM ranks WHERE player = $id", r => (r.GetInt64(0), r.GetInt32(1)), ("$id", player)).ToDictionary(r => r.Item1, r => r.Item2);

    sealed record BestRun(double Accuracy, double Pp, bool Ranked, long Score, long SetAt, string Hmd, int Rank, RunMetrics? Metrics, ScorePp Parts);

    /// <summary>What BeatLeader's profile lists as well. Averages are over the best score on each map; null where there is nothing to say.</summary>
    object Numbers(Player player, List<HistoryDay> history)
    {
        var best = List($"""
            WITH {Best}, placed AS (SELECT s.*, RANK() OVER (PARTITION BY s.difficulty ORDER BY s.pp DESC, s.accuracy DESC) AS standing FROM best s
                WHERE s.place = 1 AND s.player NOT IN {Hidden} AND s.difficulty IN (SELECT difficulty FROM scores WHERE player = $id))
            SELECT s.accuracy, s.pp, d.state = 'ranked', s.baseScore, s.setAt, s.hmd, s.standing, m.leftCut, m.rightCut, m.leftTiming, m.rightTiming, m.streak, m.fcAccuracy, s.passPp, s.accPp, s.techPp, s.staminaPp, s.readingPp
            FROM placed s JOIN difficulties d ON d.id = s.difficulty LEFT JOIN metrics m ON m.score = s.id WHERE s.player = $id ORDER BY s.pp DESC, s.accuracy DESC
            """, r => new BestRun(r.GetDouble(0), r.GetDouble(1), r.GetBoolean(2), r.GetInt64(3), r.GetInt64(4), Gear.Headset(r.GetString(5)), r.GetInt32(6),
                r.IsDBNull(7) ? null : new(r.GetDouble(7), r.GetDouble(8), r.GetDouble(9), r.GetDouble(10), r.GetInt32(11), r.GetDouble(12)), new(r.GetDouble(1), r.GetDouble(13), r.GetDouble(14), r.GetDouble(15), r.GetDouble(16), r.GetDouble(17))), ("$id", player.Id));
        var ranked = best.Where(b => b.Ranked && b.Pp > 0).ToList();
        var measured = best.Select(b => b.Metrics).OfType<RunMetrics>().ToList();
        static double? Average(IEnumerable<double> values) => values.Select(v => (double?)v).Average();
        // A hand without cuts says nothing
        static double? Hand(IEnumerable<double> values) => Average(values.Where(v => v != 0));
        static double? Weighted(List<BestRun> runs, Func<BestRun, double> value)
        {
            if (runs.Count == 0) return null;
            double sum = 0, all = 0, weight = 1;
            foreach (var run in runs) { sum += value(run) * weight; all += weight; weight *= PpV1.Weight; }
            return sum / all;
        }
        double? Middle(List<BestRun> runs)
        {
            var sorted = runs.Select(r => r.Accuracy).Order().ToList();
            return sorted.Count == 0 ? null : (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
        }
        var times = List("SELECT MIN(setAt), MAX(setAt), COALESCE(SUM(w.times), 0) FROM scores s LEFT JOIN watched w ON w.score = s.id WHERE s.player = $id AND s.rejected = 0 AND s.failed = 0",
            r => (First: r.IsDBNull(0) ? (long?)null : r.GetInt64(0), Last: r.IsDBNull(1) ? (long?)null : r.GetInt64(1), Watched: r.GetInt64(2)), ("$id", player.Id))[0];
        double? Top(Func<ScorePp, double> part) => ranked.Count == 0 ? null : ranked.Max(r => part(r.Parts));
        return new
        {
            totalScore = best.Sum(b => b.Score), rankedScore = ranked.Sum(b => b.Score), rankedMaps = ranked.Count, unrankedMaps = best.Count - ranked.Count,
            improvements = history.Sum(d => d.RankedImproved + d.UnrankedImproved + d.BlRankedImproved),
            averageAccuracy = Average(best.Select(b => b.Accuracy)), rankedAccuracy = Average(ranked.Select(b => b.Accuracy)), weightedAccuracy = Weighted(ranked, r => r.Accuracy), medianAccuracy = Middle(ranked), topAccuracy = ranked.Count == 0 ? null : (double?)ranked.Max(r => r.Accuracy),
            averageRank = Average(ranked.Select(b => (double)b.Rank)), weightedRank = Weighted(ranked, r => r.Rank), firstPlaces = ranked.Count(b => b.Rank == 1), firstPlacesUnranked = best.Count(b => !b.Ranked && b.Rank == 1),
            peakRank = Number("SELECT MIN(rank) FROM ranks WHERE player = $id", ("$id", player.Id)) is { } peak ? Math.Min(peak, player.Rank) : player.Pp > 0 ? player.Rank : (long?)null,
            topPass = Top(p => p.Pass), topAcc = Top(p => p.Acc), topTech = Top(p => p.Tech), topStamina = Top(p => p.Stamina), topReading = Top(p => p.Reading),
            leftCut = Hand(measured.Select(m => m.LeftCut)), rightCut = Hand(measured.Select(m => m.RightCut)), leftTiming = Hand(measured.Select(m => m.LeftTiming)), rightTiming = Hand(measured.Select(m => m.RightTiming)),
            streak = measured.Count == 0 ? null : (int?)measured.Max(m => m.Streak),
            firstPlay = times.First, lastPlay = times.Last, replaysWatched = times.Watched,
            headset = best.Where(b => b.Hmd != "").GroupBy(b => b.Hmd).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key,
        };
    }

    /// <summary>Everybody's scores by number, for saying whose files are whose. Imported: BeatLeader keeps the replay as well.</summary>
    public Dictionary<long, (long Player, bool Imported, bool Attempt)> Owners() => List("SELECT s.id, s.player, EXISTS (SELECT 1 FROM imported i WHERE i.score = s.id), s.failed FROM scores s",
        r => (r.GetInt64(0), (r.GetInt64(1), r.GetBoolean(2), r.GetBoolean(3)))).ToDictionary(r => r.Item1, r => r.Item2);

    /// <summary>What the player's own replays can do without first, in this order: attempts from the oldest on, then beaten runs. Best scores are never among them.</summary>
    public List<long> Spare(long player) => List($"""
        WITH {Best} SELECT s.id FROM scores s WHERE s.player = $id AND s.id NOT IN (SELECT id FROM best WHERE place = 1 AND player = $id) AND s.id NOT IN (SELECT score FROM pins)
            AND s.id NOT IN (SELECT score FROM imported) AND {Free} ORDER BY s.failed DESC, s.setAt, s.id
        """, r => r.GetInt64(0), ("$id", player));
}
