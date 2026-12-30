using System.Text.Json;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Data;

// What HighSaber Rewind is made of: runs by when they were played, genres, and who watched replays in which month
public sealed partial class Store
{
    void MakeRewindTables() => Run("""
        -- Viewer 0: nobody knows who
        CREATE TABLE IF NOT EXISTS watches (month TEXT NOT NULL, score INTEGER NOT NULL REFERENCES scores(id) ON DELETE CASCADE, viewer INTEGER NOT NULL, times INTEGER NOT NULL, PRIMARY KEY (month, score, viewer));
        CREATE INDEX IF NOT EXISTS watchesBy ON watches (viewer, month);
        CREATE INDEX IF NOT EXISTS watchesOf ON watches (score);
        -- A map's genres as BeatSaver tells them. Empty: it has none
        CREATE TABLE IF NOT EXISTS genres (hash TEXT PRIMARY KEY, names TEXT NOT NULL, at INTEGER NOT NULL);
        -- Attempts that were deleted because the player has too many on that map. Their time still counts
        CREATE TABLE IF NOT EXISTS goneRuns (player INTEGER NOT NULL REFERENCES players(id), day INTEGER NOT NULL, hour INTEGER NOT NULL, difficulty INTEGER NOT NULL REFERENCES difficulties(id),
            runs INTEGER NOT NULL, seconds REAL NOT NULL, metres REAL NOT NULL, notes INTEGER NOT NULL, PRIMARY KEY (player, day, hour, difficulty));
        CREATE TABLE IF NOT EXISTS countedSince (what TEXT PRIMARY KEY, at INTEGER NOT NULL);
        INSERT OR IGNORE INTO countedSince (what, at) VALUES ('watches', unixepoch());
        """);

    /// <summary>When it was played. The clock of a headset can be wrong, but nothing is played after it came here.</summary>
    const string PlayedWhen = "CASE WHEN s.playedAt > 0 AND s.playedAt <= s.setAt THEN s.playedAt ELSE s.setAt END";

    public long WatchesSince => Number("SELECT at FROM countedSince WHERE what = 'watches'") ?? 0;

    /// <param name="viewer">Null when nobody is signed in.</param>
    public void CountWatch(long score, long? viewer, DateTimeOffset at)
    {
        CountWatch(score);
        Run("INSERT INTO watches (month, score, viewer, times) SELECT $month, id, $viewer, 1 FROM scores WHERE id = $id ON CONFLICT (month, score, viewer) DO UPDATE SET times = times + 1",
            ("$month", Rewinds.Name(at.UtcDateTime)), ("$id", score), ("$viewer", viewer ?? 0));
    }

    /// <summary>How often others watched this player's replays in a month.</summary>
    public int WatchedIn(string month, long player) => (int)(Number("SELECT SUM(w.times) FROM watches w JOIN scores s ON s.id = w.score WHERE w.month = $month AND s.player = $id", ("$month", month), ("$id", player)) ?? 0);

    /// <summary>Whose replays this player watched in a month, the most watched first.</summary>
    public List<(long Player, string Name, int Times)> WatchedBy(string month, long viewer) => List($"""
        SELECT s.player, p.shown, SUM(w.times) FROM watches w JOIN scores s ON s.id = w.score JOIN players p ON p.id = s.player
        WHERE w.month = $month AND w.viewer = $id AND s.player NOT IN {Hidden} GROUP BY s.player ORDER BY SUM(w.times) DESC, s.player
        """, r => (r.GetInt64(0), r.GetString(1), r.GetInt32(2)), ("$month", month), ("$id", viewer));

    // ---- genres ----

    /// <summary>Played maps whose genres nobody asked for yet, then those asked for before this moment.</summary>
    public List<string> WithoutGenres(long before, int count) => List("""
        SELECT d.hash FROM difficulties d JOIN scores s ON s.difficulty = d.id LEFT JOIN genres g ON g.hash = d.hash
        WHERE length(d.hash) = 40 AND (g.at IS NULL OR g.at < $before) GROUP BY d.hash ORDER BY g.at IS NOT NULL, MAX(s.setAt) DESC LIMIT $count
        """, r => r.GetString(0), ("$before", before), ("$count", count));

    public void SaveGenres(string hash, IEnumerable<string> names, long at) =>
        Run("INSERT OR REPLACE INTO genres (hash, names, at) VALUES ($hash, $names, $at)", ("$hash", hash), ("$names", JsonSerializer.Serialize(names)), ("$at", at));

    public Dictionary<string, string[]> GenresOf(IEnumerable<string> hashes) => List("SELECT hash, names FROM genres WHERE hash IN (SELECT value FROM json_each($hashes))",
        r => (r.GetString(0), JsonSerializer.Deserialize<string[]>(r.GetString(1))!), ("$hashes", JsonSerializer.Serialize(hashes))).ToDictionary(g => g.Item1, g => g.Item2);

    // ---- runs ----

    /// <summary>Every run of a player in the order they were played.</summary>
    /// <param name="all">Also the attempts only the player may see.</param>
    public List<RewindRun> RewindRuns(long player, bool all) => List($"""
        SELECT s.id, {PlayedWhen}, s.difficulty, d.hash, d.stars, d.state = 'ranked', d.notes, d.song ->> 'Duration', s.accuracy, s.pp, s.passPp, s.accPp, s.techPp, s.staminaPp, s.readingPp,
            s.failed, s.misses + s.badCuts, s.fullCombo, s.modifiers, e.metres, e.seconds, s.replayMaxScore, d.maxScore, m.streak
        FROM scores s JOIN difficulties d ON d.id = s.difficulty LEFT JOIN effort e ON e.score = s.id LEFT JOIN metrics m ON m.score = s.id
        WHERE s.player = $id AND s.rejected = 0{(all ? "" : " AND (s.failed = 0 OR s.shared = 1)")} ORDER BY 2, s.id
        """, r =>
    {
        bool failed = r.GetBoolean(15);
        double reached = failed ? r.GetInt32(22) > 0 ? Math.Min(1, r.GetInt32(21) / (double)r.GetInt32(22)) : 0 : 1;
        // Without a replay: what that much of the map takes
        var moved = r.IsDBNull(19) ? r.IsDBNull(7) ? null : Movement.Expected((int)(r.GetInt32(6) * reached), r.GetDouble(7) * reached / Movement.SpeedOf(r.GetString(18))) : new Movement(r.GetDouble(19), r.GetDouble(20));
        return new RewindRun(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetDouble(4), r.GetBoolean(5), Math.Max(0, (int)(r.GetInt32(6) * reached) - r.GetInt32(16)), r.GetDouble(8),
            new(r.GetDouble(9), r.GetDouble(10), r.GetDouble(11), r.GetDouble(12), r.GetDouble(13), r.GetDouble(14)), failed, r.GetBoolean(17), moved?.Metres ?? 0, moved?.Seconds ?? 0, r.IsDBNull(23) ? 0 : r.GetInt32(23));
    }, ("$id", player));

    /// <summary>Before an attempt is deleted to make room: what it adds to its month stays.</summary>
    public void KeepTimeOf(long score) => Run($"""
        INSERT INTO goneRuns (player, day, hour, difficulty, runs, seconds, metres, notes)
            SELECT s.player, {PlayedWhen} / 86400, {PlayedWhen} / 3600 % 24, s.difficulty, 1, e.seconds, e.metres, MAX(0, CAST(d.notes * MIN(1.0, s.replayMaxScore * 1.0 / MAX(1, d.maxScore)) AS INTEGER) - s.misses - s.badCuts)
            FROM scores s JOIN difficulties d ON d.id = s.difficulty JOIN effort e ON e.score = s.id WHERE s.id = $id AND s.rejected = 0
        ON CONFLICT (player, day, hour, difficulty) DO UPDATE SET runs = runs + 1, seconds = seconds + excluded.seconds, metres = metres + excluded.metres, notes = notes + excluded.notes
        """, ("$id", score));

    public List<GoneRuns> GoneRunsOf(long player) => List("SELECT g.day, g.hour, g.difficulty, d.hash, g.runs, g.seconds, g.metres, g.notes FROM goneRuns g JOIN difficulties d ON d.id = g.difficulty WHERE g.player = $id",
        r => new GoneRuns(r.GetInt64(0), r.GetInt32(1), r.GetInt64(2), r.GetString(3), r.GetInt32(4), r.GetDouble(5), r.GetDouble(6), r.GetInt32(7)), ("$id", player));

    public Dictionary<long, RewindMap> RewindMaps(IEnumerable<long> difficulties) => List("SELECT id, hash, mode, name, song FROM difficulties WHERE id IN (SELECT value FROM json_each($ids))",
        r => (Id: r.GetInt64(0), Map: new RewindMap(r.GetString(1), r.GetString(2), r.GetString(3), JsonSerializer.Deserialize<SongInfo>(r.GetString(4))!)), ("$ids", JsonSerializer.Serialize(difficulties))).ToDictionary(m => m.Id, m => m.Map);

    /// <summary>How many maps each player finished between two moments.</summary>
    public Dictionary<long, int> FinishedBetween(long from, long until) => List($"""
        SELECT s.player, COUNT(*) FROM scores s WHERE s.failed = 0 AND s.rejected = 0 AND s.setAt >= $from AND {PlayedWhen} >= $from AND {PlayedWhen} < $until AND s.player NOT IN {Hidden} GROUP BY s.player
        """, r => (r.GetInt64(0), r.GetInt32(1)), ("$from", from), ("$until", until)).ToDictionary(r => r.Item1, r => r.Item2);
}
