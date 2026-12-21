using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using Microsoft.Data.Sqlite;

namespace HighSaber.Server.Data;

public sealed record Player(long Id, string Name, double Pp, int Rank, int Plays);

/// <summary>State: "ranked", "unranked" (not on BeatSaver, or too few notes) or "pending" (BeatSaver couldn't be reached yet).</summary>
public sealed record Difficulty(long Id, string Hash, string Mode, string Name, string State, int MaxScore, int Notes, double Njs,
    double Stars, Dictionary<string, SpeedRating> Ratings, long CheckedAt, SongInfo Song);

public sealed record NewScore(long PlayerId, long DifficultyId, string Fingerprint, long SetAt, int BaseScore, int ReplayMaxScore,
    double Accuracy, double Pp, ScorePp Parts, string Modifiers, bool Failed, int Misses, int BadCuts, int Bombs, int Walls, int Pauses,
    int MaxCombo, bool FullCombo, string Hmd, string Controller);

public sealed record ScoreRow(long Id, long PlayerId, string PlayerName, long DifficultyId, string Hash, string Mode, string Difficulty, string Song,
    string Author, string Mapper, string Cover, double Stars, string State, long SetAt, int BaseScore, int ReplayMaxScore, double Accuracy, double Pp,
    double PassPp, double AccPp, double TechPp, string Modifiers, bool Failed, int Misses, int BadCuts, int Bombs, int Walls, int Pauses,
    int MaxCombo, bool FullCombo, string Hmd, string Controller, int Rank);

/// <summary>SQLite storage. Every call opens a pooled connection, so it can be used from any thread.</summary>
public sealed class Store
{
    readonly string connectionString;

    public Store(string file)
    {
        connectionString = new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, DefaultTimeout = 30 }.ToString();
        Run("""
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS players (
                id INTEGER PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE UNIQUE, created INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS tokens (
                hash TEXT PRIMARY KEY, player INTEGER NOT NULL REFERENCES players(id), created INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS difficulties (
                id INTEGER PRIMARY KEY, hash TEXT NOT NULL, mode TEXT NOT NULL, name TEXT NOT NULL,
                state TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 0, checked INTEGER NOT NULL DEFAULT 0,
                maxScore INTEGER NOT NULL DEFAULT 0, notes INTEGER NOT NULL DEFAULT 0, njs REAL NOT NULL DEFAULT 0,
                stars REAL NOT NULL DEFAULT 0, ratings TEXT NOT NULL DEFAULT '{}', song TEXT NOT NULL, songName TEXT NOT NULL,
                UNIQUE (hash, mode, name));
            CREATE TABLE IF NOT EXISTS scores (
                id INTEGER PRIMARY KEY, player INTEGER NOT NULL REFERENCES players(id),
                difficulty INTEGER NOT NULL REFERENCES difficulties(id), fingerprint TEXT NOT NULL UNIQUE, setAt INTEGER NOT NULL,
                baseScore INTEGER NOT NULL, replayMaxScore INTEGER NOT NULL, accuracy REAL NOT NULL,
                pp REAL NOT NULL, passPp REAL NOT NULL, accPp REAL NOT NULL, techPp REAL NOT NULL,
                modifiers TEXT NOT NULL, failed INTEGER NOT NULL, rejected INTEGER NOT NULL DEFAULT 0,
                misses INTEGER NOT NULL, badCuts INTEGER NOT NULL, bombs INTEGER NOT NULL, walls INTEGER NOT NULL,
                pauses INTEGER NOT NULL, maxCombo INTEGER NOT NULL, fullCombo INTEGER NOT NULL, hmd TEXT NOT NULL, controller TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS scoresByDifficulty ON scores (difficulty, player);
            CREATE INDEX IF NOT EXISTS scoresByPlayer ON scores (player, setAt);
            CREATE TABLE IF NOT EXISTS coaching (score INTEGER PRIMARY KEY REFERENCES scores(id), report TEXT NOT NULL);
            """);
    }

    // ---- plumbing ----

    SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    static SqliteCommand Command(SqliteConnection connection, string sql, (string, object?)[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    int Run(string sql, params (string, object?)[] values)
    {
        using var connection = Open();
        using var command = Command(connection, sql, values);
        return command.ExecuteNonQuery();
    }

    long? Number(string sql, params (string, object?)[] values)
    {
        using var connection = Open();
        using var command = Command(connection, sql, values);
        return command.ExecuteScalar() is long value ? value : null;
    }

    List<T> List<T>(string sql, Func<SqliteDataReader, T> read, params (string, object?)[] values)
    {
        using var connection = Open();
        using var command = Command(connection, sql, values);
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read()) result.Add(read(reader));
        return result;
    }

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    // ---- players ----

    /// <summary>The player with this name, made if new, with a fresh token for one headset.</summary>
    public (long Id, string Token) LinkPlayer(string name)
    {
        Run("INSERT OR IGNORE INTO players (name, created) VALUES ($name, $now)", ("$name", name), ("$now", Now));
        long id = Number("SELECT id FROM players WHERE name = $name", ("$name", name))!.Value;
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Run("INSERT INTO tokens (hash, player, created) VALUES ($hash, $id, $now)", ("$hash", TokenHash(token)), ("$id", id), ("$now", Now));
        return (id, token);
    }

    public long? PlayerOf(string token) => Number("SELECT player FROM tokens WHERE hash = $hash", ("$hash", TokenHash(token)));

    // Best score of each player on each difficulty. Failed and rejected runs never count.
    const string Best = """
        best AS (
            SELECT s.*, ROW_NUMBER() OVER (PARTITION BY s.player, s.difficulty ORDER BY s.pp DESC, s.accuracy DESC, s.setAt) AS place
            FROM scores s WHERE s.failed = 0 AND s.rejected = 0)
        """;

    public List<Player> Players()
    {
        var pps = List($"WITH {Best} SELECT player, pp FROM best WHERE place = 1", r => (Id: r.GetInt64(0), Pp: r.GetDouble(1))).ToLookup(r => r.Id, r => r.Pp);
        var plays = List("SELECT player, COUNT(*) FROM scores WHERE rejected = 0 GROUP BY player", r => (r.GetInt64(0), r.GetInt32(1))).ToDictionary(r => r.Item1, r => r.Item2);
        return List("SELECT id, name FROM players", r => (Id: r.GetInt64(0), Name: r.GetString(1)))
            .Select(p => (p.Id, p.Name, Pp: PpV1.PlayerTotal(pps[p.Id]))).OrderByDescending(p => p.Pp).ThenBy(p => p.Id)
            .Select((p, i) => new Player(p.Id, p.Name, p.Pp, i + 1, plays.GetValueOrDefault(p.Id))).ToList();
    }

    // ---- maps ----

    const string DifficultyColumns = "d.id, d.hash, d.mode, d.name, d.state, d.maxScore, d.notes, d.njs, d.stars, d.ratings, d.checked, d.song";

    static Difficulty ReadDifficulty(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        r.GetInt32(5), r.GetInt32(6), r.GetDouble(7), r.GetDouble(8), JsonSerializer.Deserialize<Dictionary<string, SpeedRating>>(r.GetString(9))!,
        r.GetInt64(10), JsonSerializer.Deserialize<SongInfo>(r.GetString(11))!);

    public Difficulty? FindDifficulty(string hash, string mode, string name) =>
        List($"SELECT {DifficultyColumns} FROM difficulties d WHERE hash = $hash AND mode = $mode AND name = $name", ReadDifficulty,
            ("$hash", hash), ("$mode", mode), ("$name", name)).FirstOrDefault();

    public Difficulty? GetDifficulty(long id) => List($"SELECT {DifficultyColumns} FROM difficulties d WHERE id = $id", ReadDifficulty, ("$id", id)).FirstOrDefault();

    public Difficulty AddDifficulty(string hash, string mode, string name, SongInfo song)
    {
        Run("INSERT OR IGNORE INTO difficulties (hash, mode, name, state, song, songName) VALUES ($hash, $mode, $name, 'pending', $song, $songName)",
            ("$hash", hash), ("$mode", mode), ("$name", name), ("$song", JsonSerializer.Serialize(song)), ("$songName", song.Name));
        return FindDifficulty(hash, mode, name)!;
    }

    /// <summary>Names the song of a difficulty that has no name yet.</summary>
    public Difficulty NameSong(string hash, string mode, string name, SongInfo song)
    {
        Run("UPDATE difficulties SET song = $song, songName = $songName WHERE hash = $hash AND mode = $mode AND name = $name AND songName = ''",
            ("$hash", hash), ("$mode", mode), ("$name", name), ("$song", JsonSerializer.Serialize(song)), ("$songName", song.Name));
        return FindDifficulty(hash, mode, name)!;
    }

    public void SetRating(long id, string state, SongInfo song, RatedMap? map) =>
        Run("""
            UPDATE difficulties SET state = $state, version = $version, checked = $now, maxScore = $max, notes = $notes, njs = $njs,
                stars = $stars, ratings = $ratings, song = $song, songName = $songName WHERE id = $id
            """,
            ("$state", state), ("$version", PpV1.Version), ("$now", Now), ("$max", map?.MaxScore ?? 0), ("$notes", map?.Notes ?? 0), ("$njs", map?.Njs ?? 0),
            ("$stars", map?.Ratings.GetValueOrDefault("none")?.Stars ?? 0), ("$ratings", JsonSerializer.Serialize(map?.Ratings ?? [])),
            ("$song", JsonSerializer.Serialize(song)), ("$songName", song.Name), ("$id", id));

    /// <summary>Difficulties to rate again: BeatSaver was out of reach, or the pp formula changed.</summary>
    public List<Difficulty> Unfinished() =>
        List($"SELECT {DifficultyColumns} FROM difficulties d WHERE state = 'pending' OR version <> $version", ReadDifficulty, ("$version", PpV1.Version));

    public (List<(Difficulty Map, int Players)> Rows, long Total) Maps(string search, string sort, int page, int size)
    {
        string order = sort switch { "stars" => "d.stars DESC", "easiest" => "d.stars", "played" => "players DESC", _ => "latest DESC" };
        string where = "(d.songName LIKE $search ESCAPE '\\' OR d.song LIKE $search ESCAPE '\\')" + (sort == "easiest" ? " AND d.state = 'ranked'" : "");
        var pattern = ("$search", (object?)("%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%"));
        var rows = List($"""
            SELECT {DifficultyColumns}, COUNT(DISTINCT s.player) AS players, MAX(s.setAt) AS latest
            FROM difficulties d JOIN scores s ON s.difficulty = d.id AND s.rejected = 0
            WHERE {where} GROUP BY d.id ORDER BY {order}, d.id DESC LIMIT $size OFFSET $skip
            """, r => (ReadDifficulty(r), r.GetInt32(12)), pattern, ("$size", size), ("$skip", (long)(page - 1) * size));
        long total = Number($"SELECT COUNT(DISTINCT d.id) FROM difficulties d JOIN scores s ON s.difficulty = d.id AND s.rejected = 0 WHERE {where}", pattern) ?? 0;
        return (rows, total);
    }

    // ---- scores ----

    const string ScoreColumns = """
        s.id, s.player, p.name, s.difficulty, d.hash, d.mode, d.name, d.song, d.stars, d.state, s.setAt, s.baseScore, s.replayMaxScore, s.accuracy,
        s.pp, s.passPp, s.accPp, s.techPp, s.modifiers, s.failed, s.misses, s.badCuts, s.bombs, s.walls, s.pauses, s.maxCombo, s.fullCombo, s.hmd, s.controller
        """;
    const string ScoreJoins = "JOIN players p ON p.id = s.player JOIN difficulties d ON d.id = s.difficulty";

    static ScoreRow ReadScore(SqliteDataReader r, int rank)
    {
        var song = JsonSerializer.Deserialize<SongInfo>(r.GetString(7))!;
        return new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6), song.Name, song.Author,
            song.Mapper, song.Cover, r.GetDouble(8), r.GetString(9), r.GetInt64(10), r.GetInt32(11), r.GetInt32(12), r.GetDouble(13), r.GetDouble(14),
            r.GetDouble(15), r.GetDouble(16), r.GetDouble(17), r.GetString(18), r.GetBoolean(19), r.GetInt32(20), r.GetInt32(21), r.GetInt32(22),
            r.GetInt32(23), r.GetInt32(24), r.GetInt32(25), r.GetBoolean(26), r.GetString(27), r.GetString(28), rank);
    }

    /// <summary>Null when the same recording is already stored.</summary>
    public long? AddScore(NewScore s) => Number("""
        INSERT INTO scores (player, difficulty, fingerprint, setAt, baseScore, replayMaxScore, accuracy, pp, passPp, accPp, techPp, modifiers, failed,
            misses, badCuts, bombs, walls, pauses, maxCombo, fullCombo, hmd, controller)
        VALUES ($player, $difficulty, $fingerprint, $setAt, $score, $max, $accuracy, $pp, $pass, $acc, $tech, $modifiers, $failed,
            $misses, $badCuts, $bombs, $walls, $pauses, $combo, $fc, $hmd, $controller)
        ON CONFLICT (fingerprint) DO NOTHING RETURNING id
        """,
        ("$player", s.PlayerId), ("$difficulty", s.DifficultyId), ("$fingerprint", s.Fingerprint), ("$setAt", s.SetAt), ("$score", s.BaseScore),
        ("$max", s.ReplayMaxScore), ("$accuracy", s.Accuracy), ("$pp", s.Pp), ("$pass", s.Parts.Pass), ("$acc", s.Parts.Acc), ("$tech", s.Parts.Tech),
        ("$modifiers", s.Modifiers), ("$failed", s.Failed), ("$misses", s.Misses), ("$badCuts", s.BadCuts), ("$bombs", s.Bombs), ("$walls", s.Walls),
        ("$pauses", s.Pauses), ("$combo", s.MaxCombo), ("$fc", s.FullCombo), ("$hmd", s.Hmd), ("$controller", s.Controller));

    public long? FindFingerprint(string fingerprint) => Number("SELECT id FROM scores WHERE fingerprint = $f", ("$f", fingerprint));

    /// <summary>True for a recording that turned out not to be the whole map.</summary>
    public bool IsRejected(long id) => Number("SELECT rejected FROM scores WHERE id = $id", ("$id", id)) == 1;

    public void Rescore(long id, double accuracy, ScorePp pp, bool rejected) =>
        Run("UPDATE scores SET accuracy = $accuracy, pp = $pp, passPp = $pass, accPp = $acc, techPp = $tech, rejected = $rejected WHERE id = $id",
            ("$accuracy", accuracy), ("$pp", pp.Total), ("$pass", pp.Pass), ("$acc", pp.Acc), ("$tech", pp.Tech), ("$rejected", rejected), ("$id", id));

    public void DeleteScore(long id) => Run("DELETE FROM coaching WHERE score = $id; DELETE FROM scores WHERE id = $id", ("$id", id));

    public List<ScoreRow> ScoresOf(long difficulty) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.difficulty = $id", r => ReadScore(r, 0), ("$id", difficulty));

    public List<ScoreRow> Leaderboard(long difficulty) =>
        List($"""
            WITH {Best} SELECT {ScoreColumns}, RANK() OVER (ORDER BY s.pp DESC, s.accuracy DESC) FROM best s {ScoreJoins}
            WHERE s.place = 1 AND s.difficulty = $id ORDER BY s.pp DESC, s.accuracy DESC, s.setAt
            """, r => ReadScore(r, r.GetInt32(29)), ("$id", difficulty));

    public ScoreRow? GetScore(long id)
    {
        var score = List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.id = $id AND s.rejected = 0", r => ReadScore(r, 0), ("$id", id)).FirstOrDefault();
        if (score == null || score.Failed) return score;
        return score with { Rank = Leaderboard(score.DifficultyId).FirstOrDefault(s => s.Id == id)?.Rank ?? 0 };
    }

    /// <summary>The player's best score on each map: highest pp first.</summary>
    public List<ScoreRow> TopPlays(long player, int count, int skip = 0) =>
        List($"""
            WITH {Best} SELECT {ScoreColumns} FROM best s {ScoreJoins} WHERE s.place = 1 AND s.player = $id AND s.pp > 0
            ORDER BY s.pp DESC, s.id LIMIT $count OFFSET $skip
            """, r => ReadScore(r, 0), ("$id", player), ("$count", count), ("$skip", skip));

    /// <summary>The player's lowest accuracy attempts, failed ones included.</summary>
    public List<ScoreRow> WorstPlays(long player, int count) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.player = $id AND s.rejected = 0 ORDER BY s.accuracy, s.id LIMIT $count",
            r => ReadScore(r, 0), ("$id", player), ("$count", count));

    public List<ScoreRow> RecentPlays(long player, int count, int skip = 0) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.player = $id AND s.rejected = 0 ORDER BY s.setAt DESC, s.id DESC LIMIT $count OFFSET $skip",
            r => ReadScore(r, 0), ("$id", player), ("$count", count), ("$skip", skip));

    public string? Coaching(long score) => List("SELECT report FROM coaching WHERE score = $id", r => r.GetString(0), ("$id", score)).FirstOrDefault();

    public void SaveCoaching(long score, string report) =>
        Run("INSERT OR REPLACE INTO coaching (score, report) VALUES ($id, $report)", ("$id", score), ("$report", report));
}
