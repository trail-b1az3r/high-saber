using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HighSaber.Server.Accounts;
using HighSaber.Server.Community;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;
using Microsoft.Data.Sqlite;

namespace HighSaber.Server.Data;

/// <summary>Ranked: maps that earned pp. Accuracy: average over those.</summary>
public sealed record Player(long Id, string Name, double Pp, int Rank, int Plays, int Ranked = 0, double Accuracy = 0, double TopPp = 0, Look? Look = null, Badge? Badge = null, Roles? Roles = null, List<ClanTag>? Clans = null, string Country = "", int CountryRank = 0);

/// <summary>Admin: may use the tools of this server. Ranker: decides which requested maps get ranked. Manager: makes events and news posts.</summary>
public sealed record Roles(bool Admin, bool Ranker, bool Manager = false);

/// <summary>Until: 0 for good.</summary>
public sealed record Ban(long Player, string Name, long Until, string Reason, string? By, long At);

/// <summary>Kind: "owner" or "first".</summary>
public sealed record Badge(string Kind, string Text);

/// <summary>How a player wants to appear. Picture and Banner count up with each new one, so that browsers don't keep the old one; 0: none.</summary>
public sealed record Look(string Bio, string Color, string Frame, long Picture, long Banner);

public sealed record MapFilter(string Search = "", string Sort = "", string Difficulty = "", double? From = null, double? To = null, bool Played = false, string Status = "");

public sealed record PpRelease(string Name, long Day);
/// <summary>Until: when they are no longer shown.</summary>
public sealed record OldStars(double Stars, long Until);
public sealed record OtherDifficulty(string Mode, string Difficulty, double Stars, string State, bool LightShow = false);

/// <summary>State: "ranked", "rated" (a song of the game that has stars but gives no pp), "unrated" (one nobody has cleared yet), "unranked" (not on BeatSaver, or too few notes) "pending" (is about to be rated) or "unrequested" (nobody who may rank it has looked at it, and no request was approved).</summary>
public sealed record Difficulty(long Id, string Hash, string Mode, string Name, string State, int MaxScore, int Notes, double Njs,
    double Stars, Dictionary<string, SpeedRating> Ratings, long CheckedAt, SongInfo Song)
{
    /// <summary>A difficulty that is only lights. It can never be ranked.</summary>
    public bool LightShow { get; init; }
    /// <summary>The stars before the newest PP version, for a week after it came (Store.CompareFor). Null otherwise, or when there were none.</summary>
    public OldStars? Was { get; init; }
    /// <summary>"tech", "speed", "acc" or "stamina". Null while it isn't ranked.</summary>
    public bool HasStars => State is "ranked" or "rated";
    public string? Type => HasStars && Ratings.TryGetValue("none", out var rating) ? MapTypes.Of(rating) : null;
    public List<MapSign> Signs => HasStars && Ratings.TryGetValue("none", out var rating) ? MapTypes.Signs(rating) : [];
}

/// <summary>Whether a score counts. Only the first one does; the numbers are stored.</summary>
public enum Validity { Counts, NotWhole, TooMuch }

/// <summary>A score of more than 100%, as admins see it.</summary>
public sealed record Suspect(long Player, string Name, long Score, string Song, double Accuracy, long At);

public sealed record NewScore(long PlayerId, long DifficultyId, string Fingerprint, long SetAt, int BaseScore, int ReplayMaxScore,
    double Accuracy, double Pp, ScorePp Parts, string Modifiers, bool Failed, int Misses, int BadCuts, int Bombs, int Walls, int Pauses,
    int MaxCombo, bool FullCombo, string Hmd, string Controller, string Ending = "", int PausePenalty = 0, long PlayedAt = 0, Validity Validity = Validity.Counts, long Held = 0);

/// <summary>What a posted score did for its player. CountryRank: 0 without a country.</summary>
public sealed record Change(double PpBefore, double Pp, int RankBefore, int Rank, int CountryRankBefore, int CountryRank, string Country);
/// <summary>Where a score stands that an event holds. Rank: of the map, among the runs of the event. Beats: it replaces the player's best when the event ends.</summary>
public sealed record EventResult(string Id, string Name, long Ends, int Rank, bool Beats);

/// <summary>PausePenalty: how many percent long pauses took off BaseScore. Ending: "" for a clear, or "failed", "quit", "restart" or "lower", a clear that didn't beat the player's best. Those have Failed set and are attempts: only their player sees them, unless Shared. Reached is about how much of the map they got through. HeldUntil: until then only an event's leaderboard has it, 0 when it counts everywhere. Change and Event are only in the answer to the headset.</summary>
public sealed record ScoreRow(long Id, long PlayerId, string PlayerName, long DifficultyId, string Hash, string Mode, string Difficulty, string Song,
    string Author, string Mapper, string Cover, double Stars, string State, long SetAt, int BaseScore, int ReplayMaxScore, double Accuracy, double Pp,
    double PassPp, double AccPp, double TechPp, string Modifiers, bool Failed, int Misses, int BadCuts, int Bombs, int Walls, int Pauses,
    int MaxCombo, bool FullCombo, string Hmd, string Controller, int Rank, bool Imported = false, double StaminaPp = 0, double ReadingPp = 0, bool Replay = false, string Ending = "", double Reached = 0, int PausePenalty = 0, bool Shared = false, long HeldUntil = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Change? Change = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EventResult? Event = null);

/// <summary>SQLite storage. Every call opens a pooled connection, so it can be used from any thread.</summary>
public sealed partial class Store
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
            CREATE TABLE IF NOT EXISTS accounts (
                provider TEXT NOT NULL, id TEXT NOT NULL, player INTEGER NOT NULL REFERENCES players(id), PRIMARY KEY (provider, id), UNIQUE (provider, player));
            CREATE TABLE IF NOT EXISTS sessions (
                hash TEXT PRIMARY KEY, player INTEGER NOT NULL REFERENCES players(id), until INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS looks (
                player INTEGER PRIMARY KEY REFERENCES players(id), bio TEXT NOT NULL DEFAULT '', color TEXT NOT NULL DEFAULT '', frame TEXT NOT NULL DEFAULT '',
                picture INTEGER NOT NULL DEFAULT 0, banner INTEGER NOT NULL DEFAULT 0);
            -- 0: still open, 1: came from BeatLeader, 2: chosen here
            CREATE TABLE IF NOT EXISTS carried (player INTEGER PRIMARY KEY REFERENCES players(id), bio INTEGER NOT NULL DEFAULT 0, picture INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS secrets (player INTEGER PRIMARY KEY REFERENCES players(id), version INTEGER NOT NULL, mark TEXT NOT NULL UNIQUE);
            CREATE TABLE IF NOT EXISTS secretTokens (hash TEXT PRIMARY KEY, player INTEGER NOT NULL REFERENCES players(id));
            CREATE TABLE IF NOT EXISTS wantedImports (player INTEGER PRIMARY KEY REFERENCES players(id));
            CREATE TABLE IF NOT EXISTS imported (score INTEGER PRIMARY KEY REFERENCES scores(id) ON DELETE CASCADE, replay TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS roles (player INTEGER PRIMARY KEY REFERENCES players(id), admin INTEGER NOT NULL, ranker INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS requests (
                hash TEXT NOT NULL, mode TEXT NOT NULL, name TEXT NOT NULL, song TEXT NOT NULL, player INTEGER NOT NULL REFERENCES players(id),
                at INTEGER NOT NULL, state TEXT NOT NULL DEFAULT 'open', judge INTEGER REFERENCES players(id), judged INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (hash, mode, name));
            -- until 0: for good
            CREATE TABLE IF NOT EXISTS bans (player INTEGER PRIMARY KEY REFERENCES players(id), until INTEGER NOT NULL, reason TEXT NOT NULL, judge INTEGER REFERENCES players(id), at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS blocks (player INTEGER NOT NULL REFERENCES players(id), blocked INTEGER NOT NULL REFERENCES players(id), PRIMARY KEY (player, blocked));
            CREATE TABLE IF NOT EXISTS passwords (player INTEGER PRIMARY KEY REFERENCES players(id), salt BLOB NOT NULL, hash BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS playlists (
                id INTEGER PRIMARY KEY AUTOINCREMENT, player INTEGER NOT NULL REFERENCES players(id), name TEXT NOT NULL, about TEXT NOT NULL, created INTEGER NOT NULL, changed INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS playlistMaps (
                playlist INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE, place INTEGER NOT NULL, difficulty INTEGER NOT NULL REFERENCES difficulties(id), PRIMARY KEY (playlist, difficulty));
            -- What the ranking rules say about a map, whether or not somebody played it
            -- Rank admins who want a map ranked although the checker says it breaks the rules
            CREATE TABLE IF NOT EXISTS overrules (hash TEXT NOT NULL, player INTEGER NOT NULL REFERENCES players(id), at INTEGER NOT NULL, PRIMARY KEY (hash, player));
            CREATE TABLE IF NOT EXISTS checks (
                hash TEXT NOT NULL, mode TEXT NOT NULL, name TEXT NOT NULL, version INTEGER NOT NULL, breaks INTEGER NOT NULL, report TEXT NOT NULL, PRIMARY KEY (hash, mode, name));
            -- How events ended
            CREATE TABLE IF NOT EXISTS endedEvents (event TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS eventPlaces (
                event TEXT NOT NULL, player INTEGER NOT NULL REFERENCES players(id), pp REAL NOT NULL, cleared INTEGER NOT NULL, accuracy REAL NOT NULL, PRIMARY KEY (event, player));
            CREATE TABLE IF NOT EXISTS sheets (difficulty INTEGER PRIMARY KEY REFERENCES difficulties(id), version INTEGER NOT NULL, sheet TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS votes (hash TEXT NOT NULL, player INTEGER NOT NULL REFERENCES players(id), PRIMARY KEY (hash, player));
            """);
        // Played in an event: until it ends, the run is on the event's leaderboard only
        AddColumn("scores", "held INTEGER NOT NULL DEFAULT 0");
        AddColumn("scores", "staminaPp REAL NOT NULL DEFAULT 0");
        // PPv1.1: reading took the place of song length. The formula works every score out again
        if (List("SELECT 1 FROM pragma_table_info('scores') WHERE name = 'lengthPp'", r => 1).Count > 0) Run("ALTER TABLE scores RENAME COLUMN lengthPp TO readingPp");
        AddColumn("scores", "readingPp REAL NOT NULL DEFAULT 0");
        AddColumn("difficulties", "lightshow INTEGER NOT NULL DEFAULT 0");
        Run("UPDATE difficulties SET lightshow = 1, state = CASE state WHEN 'ranked' THEN 'unranked' ELSE state END WHERE mode = 'Lightshow'");
        // How a run that isn't a clear ended. All of them have failed = 1, so none ever counts
        AddColumn("scores", "ending TEXT NOT NULL DEFAULT ''");
        AddColumn("scores", "pausePenalty INTEGER NOT NULL DEFAULT 0");
        // Attempts their player lets everybody see
        AddColumn("scores", "shared INTEGER NOT NULL DEFAULT 0");
        // When the run began, by its recording. 0: it doesn't say. setAt is when it came here, which can be much later
        AddColumn("scores", "playedAt INTEGER NOT NULL DEFAULT 0");
        Run("UPDATE scores SET ending = 'failed' WHERE failed = 1 AND ending = ''");
        // Whether a play from BeatLeader beat an older one of the same map. -1: not asked yet
        AddColumn("imported", "improved INTEGER NOT NULL DEFAULT -1");
        // The pp formula the stored stars and pp come from
        AddColumn("difficulties", "formula INTEGER NOT NULL DEFAULT 0");
        // An ISO code or "". Its origin is 0: still open, 1: came from BeatLeader, 2: chosen here
        AddColumn("players", "country TEXT NOT NULL DEFAULT ''");
        AddColumn("players", "countryFrom INTEGER NOT NULL DEFAULT 0");
        Run("CREATE TABLE IF NOT EXISTS bios (player INTEGER PRIMARY KEY REFERENCES players(id), html TEXT NOT NULL, css TEXT NOT NULL, js TEXT NOT NULL, at INTEGER NOT NULL)");
        MakeDeletionTable();
        MakeClanNewsTables();
        MakeRenderTable();
        MakeEmailTables();
        MakeClanTables();
        // The day each PP version first ran here, for the graph on profiles
        Run("CREATE TABLE IF NOT EXISTS ppReleases (name TEXT PRIMARY KEY, at INTEGER NOT NULL)");
        Run("CREATE TABLE IF NOT EXISTS oldStars (difficulty INTEGER PRIMARY KEY, stars REAL NOT NULL)");
        StartRelease(PpV1.Release);
        MakeRunTables();
        MakeEventTables();
        MakeModTables();
        MakeDownloadTables();
        MakeRewindTables();
        // Those who already helped to rank maps when event managers came are the first of them
        if (List("SELECT 1 FROM pragma_table_info('roles') WHERE name = 'manager'", r => 1).Count == 0) Run("ALTER TABLE roles ADD COLUMN manager INTEGER NOT NULL DEFAULT 0; UPDATE roles SET manager = 1 WHERE ranker = 1");
    }

    // ---- plumbing ----

    /// <summary>For databases made before the column existed.</summary>
    void AddColumn(string table, string column)
    {
        if (List($"SELECT 1 FROM pragma_table_info('{table}') WHERE name = $name", r => 1, ("$name", column.Split(' ')[0])).Count == 0) Run($"ALTER TABLE {table} ADD COLUMN {column}");
    }

    SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>The connection of what this thread is changing together, if it is.</summary>
    readonly ThreadLocal<SqliteConnection?> together = new();

    /// <summary>What it changes shows up all at once, or not at all when it fails. Only for work that waits for nothing, as nobody else can write until then.</summary>
    public void Together(Action change)
    {
        if (together.Value != null) { change(); return; }
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        together.Value = connection;
        try { change(); }
        finally { together.Value = null; }
        transaction.Commit();
    }

    T With<T>(Func<SqliteConnection, T> work)
    {
        if (together.Value is { } held) return work(held);
        using var connection = Open();
        return work(connection);
    }

    static SqliteCommand Command(SqliteConnection connection, string sql, (string, object?)[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    int Run(string sql, params (string, object?)[] values) => With(connection =>
    {
        using var command = Command(connection, sql, values);
        return command.ExecuteNonQuery();
    });

    /// <summary>All of it or nothing.</summary>
    void RunTogether(string sql, params (string, object?)[] values)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = Command(connection, sql, values);
        command.Transaction = transaction;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    long? Number(string sql, params (string, object?)[] values) => With(connection =>
    {
        using var command = Command(connection, sql, values);
        return command.ExecuteScalar() is long value ? value : (long?)null;
    });

    List<T> List<T>(string sql, Func<SqliteDataReader, T> read, params (string, object?)[] values) => With(connection =>
    {
        using var command = Command(connection, sql, values);
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read()) result.Add(read(reader));
        return result;
    });

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    // ---- players ----

    /// <summary>The player with this name, made if new, with a fresh token for one headset.</summary>
    public (long Id, string Token) LinkPlayer(string name)
    {
        Run("INSERT OR IGNORE INTO players (name, created) VALUES ($name, $now)", ("$name", name), ("$now", Now));
        long id = Number("SELECT id FROM players WHERE name = $name", ("$name", name))!.Value;
        return (id, AddToken(id));
    }

    /// <summary>A token for one more headset of this player.</summary>
    public string AddToken(long player)
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Run("INSERT INTO tokens (hash, player, created) VALUES ($hash, $id, $now)", ("$hash", TokenHash(token)), ("$id", player), ("$now", Now));
        return token;
    }

    public int? SecretVersion(long player) => (int?)Number("SELECT version FROM secrets WHERE player = $id", ("$id", player));
    public void SetSecret(long player, int version, string mark) => Run("INSERT INTO secrets (player, version, mark) VALUES ($id, $version, $mark) ON CONFLICT (player) DO UPDATE SET version = $version, mark = $mark", ("$id", player), ("$version", version), ("$mark", mark));
    public long? PlayerOfSecret(string mark) => Number("SELECT player FROM secrets WHERE mark = $mark", ("$mark", mark));

    /// <summary>A token for a headset that knew the player's secret. It ends when the secret changes.</summary>
    public string AddSecretToken(long player)
    {
        string token = AddToken(player);
        Run("INSERT INTO secretTokens (hash, player) VALUES ($hash, $id)", ("$hash", TokenHash(token)), ("$id", player));
        return token;
    }

    public void DropSecretTokens(long player) => Run("DELETE FROM tokens WHERE hash IN (SELECT hash FROM secretTokens WHERE player = $id); DELETE FROM secretTokens WHERE player = $id", ("$id", player));

    // ---- signing in on the website ----

    static readonly TimeSpan SessionLength = TimeSpan.FromDays(30);

    /// <summary>A new player. Someone else may have the name already: then it gets a number.</summary>
    public long AddPlayer(string name)
    {
        name = string.Concat(name.Where(c => !char.IsControl(c))).Trim();
        if (name.Length > 36) name = name[..(char.IsHighSurrogate(name[35]) ? 35 : 36)].Trim();
        if (name.Length == 0) name = "Player";
        for (int i = 1; ; i++)
            if (Number("INSERT INTO players (name, created) VALUES ($name, $now) ON CONFLICT DO NOTHING RETURNING id", ("$name", i == 1 ? name : $"{name} {i}"), ("$now", Now)) is { } id) return id;
    }

    public string? NameOf(long player) => List("SELECT shown FROM players WHERE id = $id", r => r.GetString(0), ("$id", player)).FirstOrDefault();
    public long? PlayerOfAccount(string provider, string id) => Number("SELECT player FROM accounts WHERE provider = $provider AND id = $id", ("$provider", provider), ("$id", id));
    public string? AccountOf(long player, string provider) => List("SELECT id FROM accounts WHERE provider = $provider AND player = $player", r => r.GetString(0), ("$provider", provider), ("$player", player)).FirstOrDefault();

    /// <summary>False when the account, or another one of this provider, is already connected.</summary>
    public bool AddAccount(string provider, string id, long player) =>
        Run("INSERT OR IGNORE INTO accounts (provider, id, player) VALUES ($provider, $id, $player)", ("$provider", provider), ("$id", id), ("$player", player)) > 0;

    public string AddSession(long player)
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Run("DELETE FROM sessions WHERE until < $now; INSERT INTO sessions (hash, player, until) VALUES ($hash, $player, $until)",
            ("$now", Now), ("$hash", TokenHash(token)), ("$player", player), ("$until", Now + (long)SessionLength.TotalSeconds));
        return token;
    }

    public long? PlayerOfSession(string token) => Number("SELECT player FROM sessions WHERE hash = $hash AND until > $now AND player NOT IN (SELECT player FROM bans WHERE until = 0 OR until > $now)", ("$hash", TokenHash(token)), ("$now", Now));
    public void EndSession(string token) => Run("DELETE FROM sessions WHERE hash = $hash", ("$hash", TokenHash(token)));

    /// <summary>False when somebody else has the name.</summary>
    public bool Rename(long player, string name) => !IsUnknown(name) && Run("UPDATE OR IGNORE players SET name = $name WHERE id = $id", ("$name", name), ("$id", player)) > 0;

    public void SetLook(long player, string? bio, string? color, string? frame) =>
        Run("""
            INSERT OR IGNORE INTO looks (player) VALUES ($id);
            UPDATE looks SET bio = COALESCE($bio, bio), color = COALESCE($color, color), frame = COALESCE($frame, frame) WHERE player = $id
            """, ("$id", player), ("$bio", bio), ("$color", color), ("$frame", frame));

    public void SetImage(long player, string kind, bool here)
    {
        string column = kind == "banner" ? "banner" : "picture";
        Run($"INSERT OR IGNORE INTO looks (player) VALUES ($id); UPDATE looks SET {column} = CASE WHEN $here THEN MAX({column} + 1, $now) ELSE 0 END WHERE player = $id", ("$id", player), ("$here", here), ("$now", Now));
    }

    public Dictionary<long, Look> Looks() => List("SELECT player, bio, color, frame, picture, banner FROM looks",
        r => (r.GetInt64(0), new Look(r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), r.GetInt64(5)))).ToDictionary(r => r.Item1, r => r.Item2);

    static string Part(string part) => part == "picture" ? "picture" : "bio";

    /// <summary>Remembers where a part of the look came from. The first answer stays.</summary>
    public void Settle(long player, string part, int from) =>
        Run($"INSERT OR IGNORE INTO carried (player) VALUES ($id); UPDATE carried SET {Part(part)} = $from WHERE player = $id AND {Part(part)} = 0", ("$id", player), ("$from", from));

    public bool IsOpen(long player, string part) => List($"SELECT 1 FROM carried WHERE player = $id AND {Part(part)} != 0 UNION ALL SELECT 1 FROM looks WHERE player = $id AND {Part(part)} NOT IN ('', 0)", r => r.GetInt32(0), ("$id", player)).Count == 0;

    public List<long> NotCarried() => List("SELECT DISTINCT player FROM accounts WHERE player NOT IN (SELECT player FROM carried) OR player IN (SELECT id FROM players WHERE countryFrom = 0) ORDER BY player", r => r.GetInt64(0));

    /// <summary>Brings a country over, unless the player chose one here.</summary>
    public void CarryCountry(long player, string country) => Run("UPDATE players SET country = CASE WHEN $country = '' THEN country ELSE $country END, countryFrom = 1 WHERE id = $id AND countryFrom < 2", ("$id", player), ("$country", country));
    public void SetCountry(long player, string country) => Run("UPDATE players SET country = $country, countryFrom = 2 WHERE id = $id AND country != $country", ("$id", player), ("$country", country));

    // ---- bios ----

    public void SetBio(long player, BioPage? page) => Run(page == null ? "DELETE FROM bios WHERE player = $id" :
        "INSERT INTO bios (player, html, css, js, at) VALUES ($id, $html, $css, $js, $now) ON CONFLICT (player) DO UPDATE SET html = $html, css = $css, js = $js, at = MAX(at + 1, $now)",
        ("$id", player), ("$html", page?.Html ?? ""), ("$css", page?.Css ?? ""), ("$js", page?.Js ?? ""), ("$now", Now));
    public BioPage? BioOf(long player) => List("SELECT html, css, js FROM bios WHERE player = $id", r => new BioPage(r.GetString(0), r.GetString(1), r.GetString(2)), ("$id", player)).FirstOrDefault();
    /// <summary>Counts up with each change. Null when there is none, or the player may not have one any more.</summary>
    long? BioAt(long player, double pp) => Number("SELECT at FROM bios WHERE player = $id", ("$id", player)) is { } at && !IsLeaving(player) && MayHaveBio(pp, player, AllRoles()) ? at : null;

    // ---- accounts with a password ----

    public bool IsTaken(string name) => IsUnknown(name) || Number("SELECT 1 FROM players WHERE name = $name", ("$name", name)) != null;

    /// <summary>Null when somebody else has the name.</summary>
    public long? AddPasswordPlayer(string name, byte[] salt, byte[] hash)
    {
        if (Number("INSERT INTO players (name, created) VALUES ($name, $now) ON CONFLICT DO NOTHING RETURNING id", ("$name", name), ("$now", Now)) is not { } id) return null;
        SetPassword(id, salt, hash);
        return id;
    }

    public void SetPassword(long player, byte[] salt, byte[] hash) => Run("INSERT OR REPLACE INTO passwords (player, salt, hash) VALUES ($id, $salt, $hash)", ("$id", player), ("$salt", salt), ("$hash", hash));
    public bool HasPassword(long player) => Number("SELECT 1 FROM passwords WHERE player = $id", ("$id", player)) != null;
    public (long Player, byte[] Salt, byte[] Hash)? PasswordOf(long player) => NameOf(player) is { } name ? PasswordOf(name) : null;
    public (long Player, byte[] Salt, byte[] Hash)? PasswordOf(string name) => List("SELECT p.id, w.salt, w.hash FROM players p JOIN passwords w ON w.player = p.id WHERE p.name = $name",
        r => ((long, byte[], byte[])?)(r.GetInt64(0), r.GetFieldValue<byte[]>(1), r.GetFieldValue<byte[]>(2)), ("$name", name)).FirstOrDefault();

    /// <summary>Whether Steam or BeatLeader is connected.</summary>
    public bool HasAccount(long player) => Number("SELECT 1 FROM accounts WHERE player = $id LIMIT 1", ("$id", player)) != null;
    public void EndSessions(long player) => Run("DELETE FROM sessions WHERE player = $id", ("$id", player));

    // ---- playlists ----

    const string PlaylistRows = """
        SELECT l.id, l.player, p.shown, l.name, l.about, l.changed, (SELECT COUNT(*) FROM playlistMaps m WHERE m.playlist = l.id),
            (SELECT d.song FROM playlistMaps m JOIN difficulties d ON d.id = m.difficulty WHERE m.playlist = l.id ORDER BY m.place LIMIT 1)
        FROM playlists l JOIN players p ON p.id = l.player
        """;
    static Playlist ReadPlaylist(SqliteDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5), r.GetInt32(6),
        r.IsDBNull(7) ? "" : JsonSerializer.Deserialize<SongInfo>(r.GetString(7))!.Cover);

    public Playlist? FindPlaylist(long id) => List(PlaylistRows + $" WHERE l.id = $id AND l.player NOT IN {Hidden}", ReadPlaylist, ("$id", id)).FirstOrDefault();
    public List<Playlist> PlaylistsOf(long player) => List(PlaylistRows + $" WHERE l.player = $id AND l.player NOT IN {Hidden} ORDER BY l.changed DESC, l.id DESC", ReadPlaylist, ("$id", player));

    /// <summary>The latest that have maps, without those of players who blocked the one who looks.</summary>
    public List<Playlist> LatestPlaylists(long? viewer, int count, int skip) => List(PlaylistRows + $"""
         WHERE l.player NOT IN {Hidden} AND EXISTS (SELECT 1 FROM playlistMaps m WHERE m.playlist = l.id) AND l.player NOT IN (SELECT player FROM blocks WHERE blocked = $viewer)
        ORDER BY l.changed DESC, l.id DESC LIMIT $count OFFSET $skip
        """, ReadPlaylist, ("$viewer", viewer), ("$count", count), ("$skip", skip));

    public List<Difficulty> MapsOfPlaylist(long id) => List($"SELECT {DifficultyColumns} FROM playlistMaps m JOIN difficulties d ON d.id = m.difficulty WHERE m.playlist = $id ORDER BY m.place", ReadDifficulty, ("$id", id));

    /// <summary>All of a change or nothing of it.</summary>
    public long SavePlaylist(long player, long? id, string? name, string? about, List<long>? maps)
    {
        using var connection = Open();
        using var change = connection.BeginTransaction();
        long? Do(string sql, params (string, object?)[] values)
        {
            using var command = Command(connection, sql, values);
            command.Transaction = change;
            return command.ExecuteScalar() as long?;
        }
        long list = id == null ? Do("INSERT INTO playlists (player, name, about, created, changed) VALUES ($player, $name, $about, $now, $now) RETURNING id", ("$player", player), ("$name", name), ("$about", about ?? ""), ("$now", Now))!.Value
            : Do("UPDATE playlists SET name = COALESCE($name, name), about = COALESCE($about, about), changed = $now WHERE id = $id RETURNING id", ("$id", id), ("$name", name), ("$about", about), ("$now", Now))!.Value;
        if (maps != null)
        {
            Do("DELETE FROM playlistMaps WHERE playlist = $id", ("$id", list));
            for (int i = 0; i < maps.Count; i++) Do("INSERT INTO playlistMaps (playlist, place, difficulty) VALUES ($id, $place, $map)", ("$id", list), ("$place", i), ("$map", maps[i]));
        }
        change.Commit();
        return list;
    }

    public void DeletePlaylist(long id) => Run("DELETE FROM playlists WHERE id = $id", ("$id", id));

    // ---- plays from BeatLeader ----

    public List<long> WantedImports() => List("SELECT player FROM wantedImports", r => r.GetInt64(0));
    public void WantImport(long player, bool wanted) => Run(wanted ? "INSERT OR IGNORE INTO wantedImports (player) VALUES ($id)" : "DELETE FROM wantedImports WHERE player = $id", ("$id", player));

    /// <summary>Stores a play from BeatLeader. It replaces the player's older one of the map, and gives way to the same run sent by the headset.</summary>
    /// <returns>Scores that are gone. Their ids can be used again, so their files must go too.</returns>
    public List<long> AddImported(NewScore s, string replay)
    {
        var values = new (string, object?)[] { ("$player", s.PlayerId), ("$difficulty", s.DifficultyId), ("$score", s.BaseScore) };
        if (Number("SELECT id FROM scores WHERE player = $player AND difficulty = $difficulty AND baseScore = $score AND id NOT IN (SELECT score FROM imported) LIMIT 1", values) != null) return [];
        // While an event holds this one, the older one still counts
        var gone = List($"SELECT s.id FROM scores s WHERE s.player = $player AND s.difficulty = $difficulty AND s.id IN (SELECT score FROM imported){(s.Held > Now ? $" AND NOT {Free}" : "")}", r => r.GetInt64(0), values[..2]);
        gone.ForEach(DeleteScore);
        if (AddScore(s) is { } id) Run("INSERT INTO imported (score, replay) VALUES ($id, $replay)", ("$id", id), ("$replay", replay));
        return gone;
    }

    /// <summary>The headset sent the run itself, with more in it than BeatLeader has.</summary>
    public List<long> DropImported(long player, long difficulty, int baseScore)
    {
        var gone = List("SELECT id FROM scores WHERE player = $player AND difficulty = $difficulty AND baseScore = $score AND id IN (SELECT score FROM imported)", r => r.GetInt64(0),
            ("$player", player), ("$difficulty", difficulty), ("$score", baseScore));
        gone.ForEach(DeleteScore);
        return gone;
    }

    /// <summary>Imported plays, newest first, of which it isn't known yet whether they beat an older one. Each by its fingerprint.</summary>
    public List<string> UnknownImprovements(int count) =>
        List("SELECT s.fingerprint FROM imported i JOIN scores s ON s.id = i.score WHERE i.improved < 0 ORDER BY s.setAt DESC LIMIT $count", r => r.GetString(0), ("$count", count));

    public void SetImproved(string fingerprint, bool improved) =>
        Run("UPDATE imported SET improved = $improved WHERE score = (SELECT id FROM scores WHERE fingerprint = $f)", ("$improved", improved), ("$f", fingerprint));

    public string? ReplayAddress(long score) => List("SELECT replay FROM imported WHERE score = $id", r => r.GetString(0), ("$id", score)).FirstOrDefault();
    public void ForgetReplay(long score) => Run("UPDATE imported SET replay = '' WHERE score = $id", ("$id", score));

    public long? PlayerOf(string token) => Number("SELECT player FROM tokens WHERE hash = $hash", ("$hash", TokenHash(token)));

    const string Free = "s.held <= unixepoch()";
    // Best score of each player on each difficulty. Failed and rejected runs never count, and those of an event not before it ends.
    const string Best = $"""
        best AS (
            SELECT s.*, ROW_NUMBER() OVER (PARTITION BY s.player, s.difficulty ORDER BY s.pp DESC, s.accuracy DESC, s.setAt) AS place
            FROM scores s WHERE s.failed = 0 AND s.rejected = 0 AND {Free})
        """;

    /// <summary>Set by the program, which knows whose server this is.</summary>
    public Func<long, Badge?> BadgeOf { get; set; } = _ => null;

    /// <summary>Runs that began and came here in this time.</summary>
    const string During = "s.setAt >= $from AND s.setAt < $until AND (s.playedAt = 0 OR s.playedAt >= $from)";

    /// <summary>The player's total.</summary>
    public double PpOf(long player) => PpV1.PlayerTotal(List($"WITH {Best} SELECT pp FROM best WHERE place = 1 AND player = $id", r => r.GetDouble(0), ("$id", player)));

    /// <summary>Everybody's best clear of each of these maps, out of those set from one time until before another.</summary>
    public List<(long Player, string Name, double Pp, double Accuracy)> BestBetween(List<long> maps, long from, long until) => List($"""
        SELECT player, name, pp, accuracy FROM (
            SELECT s.player, p.shown AS name, s.pp, s.accuracy, ROW_NUMBER() OVER (PARTITION BY s.player, s.difficulty ORDER BY s.pp DESC, s.accuracy DESC, s.setAt) AS place
            FROM scores s JOIN players p ON p.id = s.player WHERE s.failed = 0 AND s.rejected = 0 AND {During}
                AND s.difficulty IN (SELECT value FROM json_each($maps)) AND s.player NOT IN {Hidden}) WHERE place = 1
        """, r => (r.GetInt64(0), r.GetString(1), r.GetDouble(2), r.GetDouble(3)), ("$from", from), ("$until", until), ("$maps", JsonSerializer.Serialize(maps)));

    public bool HasEnded(string plan) => Number("SELECT 1 FROM endedEvents WHERE event = $event", ("$event", plan)) != null;

    /// <summary>Keeps the places as they were when an event ended. The first time counts.</summary>
    public void EndEvent(string plan, List<EventPlace> places) => Run("""
        INSERT OR IGNORE INTO eventPlaces (event, player, pp, cleared, accuracy)
            SELECT $event, value ->> 'Player', value ->> 'Pp', value ->> 'Cleared', value ->> 'Accuracy' FROM json_each($places) WHERE NOT EXISTS (SELECT 1 FROM endedEvents WHERE event = $event);
        INSERT OR IGNORE INTO endedEvents (event) VALUES ($event)
        """, ("$event", plan), ("$places", JsonSerializer.Serialize(places)));

    public List<EventPlace> PlacesOf(string plan) => List($"SELECT e.player, p.shown, e.pp, e.cleared, e.accuracy FROM eventPlaces e JOIN players p ON p.id = e.player WHERE e.event = $event AND e.player NOT IN {Hidden}",
        r => new EventPlace(0, r.GetInt64(0), r.GetString(1), r.GetDouble(2), r.GetInt32(3), r.GetDouble(4)), ("$event", plan));

    /// <summary>The pp from which a player can have a banner of their own. Admins always can.</summary>
    public const double BannerFrom = 8005;
    bool MayHaveBanner(double pp, long player, Dictionary<long, Roles> roles) => pp >= BannerFrom || BadgeOf(player)?.Kind == "owner" || roles.GetValueOrDefault(player)?.Admin == true;
    bool MayHaveBio(double pp, long player, Dictionary<long, Roles> roles) => pp > Bios.Above || BadgeOf(player) != null || roles.GetValueOrDefault(player) is { Admin: true } or { Ranker: true } or { Manager: true };
    public bool MayHaveBio(long player) => !IsLeaving(player) && MayHaveBio(PpOf(player), player, AllRoles());
    public bool MayHaveBanner(long player) => MayHaveBanner(PpOf(player), player, AllRoles());

    /// <summary>The pp from which the larger networks move a player's avatar in replays, and the previews they watch.</summary>
    public double PlusFrom { get; set; } = 7750;
    public bool HasPlus(long player) => PpOf(player) >= PlusFrom;

    public List<Player> Players()
    {
        var pps = List($"WITH {Best} SELECT player, pp, accuracy FROM best WHERE place = 1", r => (Id: r.GetInt64(0), Pp: r.GetDouble(1), Accuracy: r.GetDouble(2))).ToLookup(r => r.Id);
        var plays = List("SELECT player, COUNT(*) FROM scores WHERE rejected = 0 AND failed = 0 GROUP BY player", r => (r.GetInt64(0), r.GetInt32(1))).ToDictionary(r => r.Item1, r => r.Item2);
        var looks = Looks();
        var roles = AllRoles();
        var clans = ClanTags();
        // Earned with pp, or by helping
        Look? Shown(long id, double pp) => looks.GetValueOrDefault(id) is { } look ? look with { Banner = MayHaveBanner(pp, id, roles) ? look.Banner : 0 } : null;
        var places = new Dictionary<string, int>();
        int PlaceIn(string country) => country == "" ? 0 : places[country] = places.GetValueOrDefault(country) + 1;
        return List($"SELECT id, shown, country, id IN (SELECT player FROM deletions) FROM players WHERE id NOT IN {Hidden}", r => (Id: r.GetInt64(0), Name: r.GetString(1), Country: r.GetBoolean(3) ? "" : r.GetString(2), Gone: r.GetBoolean(3)))
            .Select(p => (p.Id, p.Name, p.Country, p.Gone, Pp: PpV1.PlayerTotal(pps[p.Id].Select(s => s.Pp)), Ranked: pps[p.Id].Where(s => s.Pp > 0).ToList())).OrderByDescending(p => p.Pp).ThenBy(p => p.Id)
            .Select((p, i) => new Player(p.Id, p.Name, p.Pp, i + 1, plays.GetValueOrDefault(p.Id), p.Ranked.Count, p.Ranked.Select(s => s.Accuracy).DefaultIfEmpty().Average(), p.Ranked.Select(s => s.Pp).DefaultIfEmpty().Max(), p.Gone ? null : Shown(p.Id, p.Pp), p.Gone ? null : BadgeOf(p.Id), p.Gone ? null : roles.GetValueOrDefault(p.Id), p.Gone ? null : clans.GetValueOrDefault(p.Id), p.Country, PlaceIn(p.Country))).ToList();
    }

    // ---- bans and blocks ----

    /// <summary>Who is banned for good is in no ranking.</summary>
    const string Hidden = "(SELECT player FROM bans WHERE until = 0)";

    /// <summary>Signs the player out everywhere, and unlinks their headsets.</summary>
    public void Kick(long player) => Run("DELETE FROM sessions WHERE player = $id; DELETE FROM secretTokens WHERE player = $id; DELETE FROM tokens WHERE player = $id", ("$id", player));

    /// <summary>Until: 0 for good. Headsets stay linked, but nothing they send is taken meanwhile.</summary>
    public void SetBan(long player, long until, string reason, long judge) =>
        Run("INSERT OR REPLACE INTO bans (player, until, reason, judge, at) VALUES ($id, $until, $reason, $judge, $now); DELETE FROM sessions WHERE player = $id",
            ("$id", player), ("$until", until), ("$reason", reason), ("$judge", judge), ("$now", Now));

    public void Unban(long player) => Run("DELETE FROM bans WHERE player = $id", ("$id", player));

    /// <summary>The bans in force: all of them, or of one player.</summary>
    public List<Ban> Bans(long? player = null) => List("""
            SELECT b.player, p.shown, b.until, b.reason, j.shown, b.at FROM bans b JOIN players p ON p.id = b.player LEFT JOIN players j ON j.id = b.judge
            WHERE (b.until = 0 OR b.until > $now) AND ($id IS NULL OR b.player = $id) ORDER BY b.at DESC
            """, r => new Ban(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5)), ("$now", Now), ("$id", player));

    public Ban? BanOf(long player) => Bans(player).FirstOrDefault();

    public void SetBlock(long player, long other, bool block) =>
        Run(block ? "INSERT OR IGNORE INTO blocks (player, blocked) VALUES ($id, $other)" : "DELETE FROM blocks WHERE player = $id AND blocked = $other", ("$id", player), ("$other", other));

    public bool HasBlocked(long player, long other) => Number("SELECT 1 FROM blocks WHERE player = $id AND blocked = $other", ("$id", player), ("$other", other)) != null;
    public Dictionary<long, string> BlockedBy(long player) => List("SELECT p.id, p.shown FROM blocks b JOIN players p ON p.id = b.blocked WHERE b.player = $id ORDER BY p.shown", r => (r.GetInt64(0), r.GetString(1)), ("$id", player)).ToDictionary(r => r.Item1, r => r.Item2);

    // ---- roles and requests ----

    public Dictionary<long, Roles> AllRoles() => List("SELECT player, admin, ranker, manager FROM roles WHERE admin OR ranker OR manager", r => (r.GetInt64(0), new Roles(r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3)))).ToDictionary(r => r.Item1, r => r.Item2);
    public Roles RolesOf(long player) => AllRoles().GetValueOrDefault(player) ?? new(false, false);
    public void SetRoles(long player, Roles roles) => Run("INSERT OR REPLACE INTO roles (player, admin, ranker, manager) VALUES ($id, $admin, $ranker, $manager)", ("$id", player), ("$admin", roles.Admin), ("$ranker", roles.Ranker), ("$manager", roles.Manager));

    /// <summary>Counts the player once for this map. False when they already asked for all of this, or when it was declined.</summary>
    public bool AddRequest(long player, List<BatchMap> map)
    {
        string hash = map[0].Song.Hash;
        int fresh = map.Sum(m => Run("INSERT OR IGNORE INTO requests (hash, mode, name, song, player, at) VALUES ($hash, $mode, $name, $song, $player, $now)",
            ("$hash", hash), ("$mode", m.Mode), ("$name", m.Difficulty), ("$song", JsonSerializer.Serialize(m.Song)), ("$player", player), ("$now", Now)));
        if (fresh == 0 && Number("SELECT 1 FROM requests WHERE hash = $hash AND state != 'declined'", ("$hash", hash)) == null) return false;
        return Run("INSERT OR IGNORE INTO votes (hash, player) VALUES ($hash, $player)", ("$hash", hash), ("$player", player)) + fresh > 0;
    }

    public void SaveCheck(string hash, string mode, string name, RuleReport report) =>
        Run("INSERT OR REPLACE INTO checks (hash, mode, name, version, breaks, report) VALUES ($hash, $mode, $name, $version, $breaks, $report)",
            ("$hash", hash), ("$mode", mode), ("$name", name), ("$version", report.Version), ("$breaks", report.Breaks), ("$report", JsonSerializer.Serialize(report)));

    public RuleReport? CheckOf(string hash, string mode, string name) => List("SELECT report FROM checks WHERE hash = $hash AND mode = $mode AND name = $name",
        r => JsonSerializer.Deserialize<RuleReport>(r.GetString(0))!, ("$hash", hash), ("$mode", mode), ("$name", name)).FirstOrDefault();

    /// <summary>Its stars are kept, so it can come back.</summary>
    public void Unrank(long id) => Run("UPDATE difficulties SET state = 'unranked', checked = $now WHERE id = $id", ("$now", Now), ("$id", id));

    /// <summary>The difficulties of one requested map that the rules of this version haven't seen.</summary>
    public List<BatchMap> NextUnchecked(int version)
    {
        var waiting = List("""
            SELECT r.song, r.mode, r.name FROM requests r WHERE r.state IN ('open', 'approved')
                AND NOT EXISTS (SELECT 1 FROM checks c WHERE c.hash = r.hash AND c.mode = r.mode AND c.name = r.name AND c.version = $version) ORDER BY r.at, r.hash
            """, r => new BatchMap(BeatLeaderBatches.Linked, JsonSerializer.Deserialize<SongInfo>(r.GetString(0))!, r.GetString(1), r.GetString(2)), ("$version", version));
        return [.. waiting.TakeWhile(m => m.Song.Hash == waiting[0].Song.Hash)];
    }

    /// <summary>Opens again what older rules declined, so that the rules of this version look at it again. What a person declined stays.</summary>
    public int ReopenRuleDeclined(int version) => Run("""
        UPDATE requests SET state = 'open', judged = 0 WHERE state = 'declined' AND judge IS NULL
            AND NOT EXISTS (SELECT 1 FROM checks c WHERE c.hash = requests.hash AND c.mode = requests.mode AND c.name = requests.name AND c.version = $version)
        """, ("$version", version));

    /// <summary>Declines what the rules of this version don't allow, unless enough rank admins overruled the checker. Nobody is named as the judge.</summary>
    public int DeclineBroken(int version, int votes)
    {
        var hashes = List("""
            SELECT DISTINCT r.hash FROM requests r JOIN checks c
                ON c.hash = r.hash AND c.mode = r.mode AND c.name = r.name
            WHERE r.state IN ('open', 'approved') AND c.version = $version AND c.breaks = 1
            """, r => r.GetString(0), ("$version", version));
        int changed = 0;
        foreach (string hash in hashes)
            if (OverruleCount(hash) < votes)
                changed += Run("""
                    UPDATE requests SET state = 'declined', judge = NULL, judged = $now
                    WHERE hash = $hash AND state IN ('open', 'approved')
                        AND EXISTS (SELECT 1 FROM checks c WHERE c.hash = requests.hash AND c.mode = requests.mode AND c.name = requests.name AND c.version = $version AND c.breaks = 1)
                    """, ("$now", Now), ("$hash", hash), ("$version", version));
        return changed;
    }

    /// <summary>Whether the checker, and not a person, declined something of this map.</summary>
    public bool DeclinedByRules(string hash) => Number("SELECT 1 FROM requests WHERE hash = $hash AND state = 'declined' AND judge IS NULL", ("$hash", hash)) != null;

    /// <summary>A rank admin's vote to overrule the checker on this map. Gives how many have voted.</summary>
    public int Overrule(string hash, long player)
    {
        Run("INSERT OR IGNORE INTO overrules (hash, player, at) VALUES ($hash, $player, $now)", ("$hash", hash), ("$player", player), ("$now", Now));
        return OverruleCount(hash);
    }

    public int OverruleCount(string hash)
    {
        // The owner is one person and one stored vote, but it carries the weight of all three required votes.
        return List("SELECT player FROM overrules WHERE hash = $hash", r => r.GetInt64(0), ("$hash", hash))
            .Sum(player => BadgeOf(player)?.Kind == "owner" ? OverruleVotesForOwner : 1);
    }

    const int OverruleVotesForOwner = 3;

    /// <summary>Who voted to overrule the checker, for each map.</summary>
    public Dictionary<string, List<OverruleVote>> Overrules() => List("SELECT o.hash, o.player, coalesce(p.shown, '') FROM overrules o LEFT JOIN players p ON p.id = o.player ORDER BY o.at",
        r => (Hash: r.GetString(0), Vote: new OverruleVote(r.GetInt64(1), r.GetString(2), BadgeOf(r.GetInt64(1))?.Kind == "owner" ? OverruleVotesForOwner : 1)))
        .GroupBy(v => v.Hash).ToDictionary(g => g.Key, g => g.Select(v => v.Vote).ToList());

    /// <summary>Opens again what the checker declined of the maps that enough rank admins overruled it on.</summary>
    public int ReopenOverruled(int votes)
    {
        var hashes = List("SELECT DISTINCT hash FROM requests WHERE state = 'declined' AND judge IS NULL", r => r.GetString(0));
        int changed = 0;
        foreach (string hash in hashes)
            if (OverruleCount(hash) >= votes)
                changed += Run("UPDATE requests SET state = 'open', judged = 0 WHERE hash = $hash AND state = 'declined' AND judge IS NULL", ("$hash", hash));
        return changed;
    }

    /// <summary>How many players asked for the map.</summary>
    public int RequestCount(string hash) => (int)(Number("SELECT COUNT(*) FROM votes WHERE hash = $hash", ("$hash", hash)) ?? 0);

    /// <summary>When a person last declined something of this map, or null. The rules' own answers don't count.</summary>
    public long? DeclinedAt(string hash) => Number("SELECT MAX(judged) FROM requests WHERE hash = $hash AND state = 'declined' AND judge IS NOT NULL", ("$hash", hash));

    /// <summary>Drops what was declined, so that the map can be asked for like a new one.</summary>
    public void ForgetDeclined(string hash)
    {
        Run("DELETE FROM requests WHERE hash = $hash AND state = 'declined' AND judge IS NOT NULL", ("$hash", hash));
        Run("DELETE FROM votes WHERE hash = $hash AND NOT EXISTS (SELECT 1 FROM requests r WHERE r.hash = votes.hash)", ("$hash", hash));
    }

    /// <summary>Drops one difficulty that was asked for, so that it can be asked for like a new one.</summary>
    public void DropRequest(string hash, string mode, string name)
    {
        Run("DELETE FROM requests WHERE hash = $hash AND mode = $mode AND name = $name", ("$hash", hash), ("$mode", mode), ("$name", name));
        Run("DELETE FROM votes WHERE hash = $hash AND NOT EXISTS (SELECT 1 FROM requests r WHERE r.hash = votes.hash)", ("$hash", hash));
    }

    /// <summary>Whether the player got to the end of this difficulty, without No Fail's help.</summary>
    public bool HasPassed(long player, long difficulty) => Number("SELECT 1 FROM scores WHERE player = $player AND difficulty = $map AND failed = 0 AND rejected = 0 AND ',' || modifiers || ',' NOT LIKE '%,NF,%' LIMIT 1", ("$player", player), ("$map", difficulty)) != null;

    /// <summary>The same for any difficulty of a map.</summary>
    public bool HasPassed(long player, string hash) => List("SELECT id FROM difficulties WHERE hash = $hash", r => r.GetInt64(0), ("$hash", hash)).Any(id => HasPassed(player, id));

    /// <summary>Whether this difficulty is requested, and by how many. Null when it isn't.</summary>
    public RequestState? RequestOf(Difficulty map, long? player) => List("""
            SELECT state, (SELECT COUNT(*) FROM votes v WHERE v.hash = r.hash), EXISTS (SELECT 1 FROM votes v WHERE v.hash = r.hash AND v.player = $player)
            FROM requests r WHERE hash = $hash AND mode = $mode AND name = $name
            """, r => new RequestState(r.GetString(0), r.GetInt32(1), r.GetBoolean(2)), ("$hash", map.Hash), ("$mode", map.Mode), ("$name", map.Name), ("$player", player)).FirstOrDefault();

    /// <summary>What got ranked without an answer, such as through a batch or because somebody played it.</summary>
    public void CloseRanked() => Run("UPDATE requests SET state = 'done' WHERE state IN ('open', 'approved') AND EXISTS (SELECT 1 FROM difficulties d WHERE d.hash = requests.hash AND d.mode = requests.mode AND d.name = requests.name AND d.state = 'ranked')");

    public int OpenRequestsOf(long player) => (int)(Number("SELECT COUNT(DISTINCT r.hash) FROM requests r JOIN votes v ON v.hash = r.hash WHERE r.state = 'open' AND v.player = $id", ("$id", player)) ?? 0);
    public int OpenRequests() => (int)(Number("SELECT COUNT(DISTINCT hash) FROM requests WHERE state = 'open'") ?? 0);
    public bool WasDeclined(string hash) => Number("SELECT 1 FROM requests WHERE hash = $hash AND state = 'declined'", ("$hash", hash)) != null;

    /// <summary>Answers what is in this state. Until a map is rated, the answer can be changed.</summary>
    public bool JudgeRequest(string hash, string from, bool approve, long judge) =>
        Run("UPDATE requests SET state = $state, judge = $judge, judged = $now WHERE hash = $hash AND state = $from AND state NOT IN ('done', $state)", ("$hash", hash), ("$from", from), ("$state", approve ? "approved" : "declined"), ("$judge", judge), ("$now", Now)) > 0;

    /// <summary>The approved difficulties of the most wanted map that was approved before this time.</summary>
    public List<BatchMap> NextApproved(long before) => List("SELECT song, mode, name FROM requests WHERE state = 'approved' AND judged < $before AND hash = (SELECT hash FROM requests r WHERE state = 'approved' AND judged < $before ORDER BY (SELECT COUNT(*) FROM votes v WHERE v.hash = r.hash) DESC, judged, hash LIMIT 1)",
        r => new BatchMap(BeatLeaderBatches.Linked, JsonSerializer.Deserialize<SongInfo>(r.GetString(0))!, r.GetString(1), r.GetString(2)), ("$before", before));

    public void FinishRequest(string hash, string mode, string name) => Run("UPDATE requests SET state = 'done' WHERE hash = $hash AND mode = $mode AND name = $name AND state = 'approved'", ("$hash", hash), ("$mode", mode), ("$name", name));

    /// <summary>Requests, those most players asked for first: of one player, or everyone's in one state. A map is in several when its difficulties are.</summary>
    public List<MapRequest> Requests(long? player, string? state = null, int most = 100) => List("""
            SELECT r.hash, r.song, r.state, r.at, r.player, p.shown, j.shown, r.mode, r.name, d.state, COALESCE(d.stars, 0), (SELECT COUNT(*) FROM votes v WHERE v.hash = r.hash) AS votes, c.report FROM requests r
            LEFT JOIN checks c ON c.hash = r.hash AND c.mode = r.mode AND c.name = r.name
            JOIN players p ON p.id = r.player LEFT JOIN players j ON j.id = r.judge LEFT JOIN difficulties d ON d.hash = r.hash AND d.mode = r.mode AND d.name = r.name
            WHERE ($player IS NULL OR EXISTS (SELECT 1 FROM votes v WHERE v.hash = r.hash AND v.player = $player)) AND ($state IS NULL OR r.state = $state) ORDER BY votes DESC, r.at DESC, r.rowid
            """, r => (Hash: r.GetString(0), State: r.GetString(2), Request: new MapRequest(JsonSerializer.Deserialize<SongInfo>(r.GetString(1))!, r.GetString(2), r.GetInt32(11), r.GetInt64(3), r.GetInt64(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6),
                [new(r.GetString(7), r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9), r.GetDouble(10), r.IsDBNull(12) ? null : JsonSerializer.Deserialize<RuleReport>(r.GetString(12)))])), ("$player", player), ("$state", state))
        .GroupBy(r => (r.Hash, r.State)).Take(most).Select(g => g.First().Request with { Difficulties = [.. g.SelectMany(r => r.Request.Difficulties)] }).ToList();

    // ---- maps ----

    public List<string> RankedDifficulties() =>
        List("SELECT hash, name, stars, mode FROM difficulties WHERE state = 'ranked' ORDER BY hash, mode, id", r => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{r.GetString(0)} {r.GetString(1)} {r.GetDouble(2):0.00} {r.GetString(3)}\n"));

    const string DifficultyColumns = "d.id, d.hash, d.mode, d.name, d.state, d.maxScore, d.notes, d.njs, d.stars, d.ratings, d.checked, d.song, d.lightshow, "
        + "(SELECT o.stars FROM oldStars o WHERE o.difficulty = d.id AND (SELECT MAX(at) FROM ppReleases) + 604800 > unixepoch()), (SELECT MAX(at) FROM ppReleases)";

    static Difficulty ReadDifficulty(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        r.GetInt32(5), r.GetInt32(6), r.GetDouble(7), r.GetDouble(8), JsonSerializer.Deserialize<Dictionary<string, SpeedRating>>(r.GetString(9))!,
        r.GetInt64(10), JsonSerializer.Deserialize<SongInfo>(r.GetString(11))!) { LightShow = r.GetBoolean(12), Was = r.IsDBNull(13) ? null : new(r.GetDouble(13), r.GetInt64(14) + (long)CompareFor.TotalSeconds) };

    public Difficulty? FindDifficulty(string hash, string mode, string name) =>
        List($"SELECT {DifficultyColumns} FROM difficulties d WHERE hash = $hash AND mode = $mode AND name = $name", ReadDifficulty,
            ("$hash", hash), ("$mode", mode), ("$name", name)).FirstOrDefault();

    public List<Difficulty> DifficultiesOf(string hash) => List($"SELECT {DifficultyColumns} FROM difficulties d WHERE hash = $hash ORDER BY id", ReadDifficulty, ("$hash", hash));

    public bool HasMap(string hash) =>
        List("SELECT id FROM difficulties WHERE hash = $hash LIMIT 1", r => r.GetInt64(0), ("$hash", hash.ToLowerInvariant())).Count > 0;

    /// <summary>Songs of the game that came from its list: only those name their pack.</summary>
    public List<Difficulty> ListedSongs() => List($"SELECT {DifficultyColumns} FROM difficulties d WHERE LENGTH(hash) <> 40 AND state IN ('ranked', 'rated') AND COALESCE(json_extract(song, '$.Pack'), '') <> ''", ReadDifficulty);

    /// <summary>Forgets a difficulty, unless somebody played it or put it in a playlist.</summary>
    public bool Forget(long id)
    {
        if (Number("SELECT EXISTS (SELECT 1 FROM scores WHERE difficulty = $id) OR EXISTS (SELECT 1 FROM playlistMaps WHERE difficulty = $id)", ("$id", id)) != 0) return false;
        Run("DELETE FROM sheets WHERE difficulty = $id; DELETE FROM eventRatings WHERE difficulty = $id; DELETE FROM difficulties WHERE id = $id", ("$id", id));
        return true;
    }

    public Difficulty? GetDifficulty(long id) => List($"SELECT {DifficultyColumns} FROM difficulties d WHERE id = $id", ReadDifficulty, ("$id", id)).FirstOrDefault();

    /// <summary>Rank: it is to be rated. Otherwise a new one waits until somebody requests it.</summary>
    public Difficulty AddDifficulty(string hash, string mode, string name, SongInfo song, bool rank = true)
    {
        Run("INSERT OR IGNORE INTO difficulties (hash, mode, name, state, song, songName) VALUES ($hash, $mode, $name, $state, $song, $songName)"
            + (rank ? "; UPDATE difficulties SET state = 'pending' WHERE hash = $hash AND mode = $mode AND name = $name AND state = 'unrequested'" : ""),
            ("$state", rank ? "pending" : "unrequested"), ("$hash", hash), ("$mode", mode), ("$name", name), ("$song", JsonSerializer.Serialize(song)), ("$songName", song.Name));
        return FindDifficulty(hash, mode, name)!;
    }

    /// <summary>Names the song of a difficulty that has no name yet.</summary>
    public Difficulty NameSong(string hash, string mode, string name, SongInfo song)
    {
        Run("UPDATE difficulties SET song = $song, songName = $songName WHERE hash = $hash AND mode = $mode AND name = $name AND songName = ''",
            ("$hash", hash), ("$mode", mode), ("$name", name), ("$song", JsonSerializer.Serialize(song)), ("$songName", song.Name));
        return FindDifficulty(hash, mode, name)!;
    }

    public void SetSong(long id, SongInfo song) => Run("UPDATE difficulties SET song = $song, songName = $songName WHERE id = $id", ("$song", JsonSerializer.Serialize(song)), ("$songName", song.Name), ("$id", id));

    public void SetRating(long id, string state, SongInfo song, RatedMap? map)
    {
        if (map?.Sheet is { } sheet) SaveSheet(id, sheet);
        Run("""
            UPDATE difficulties SET lightshow = mode = 'Lightshow' OR $empty, state = CASE WHEN (mode = 'Lightshow' OR $empty) AND $state = 'ranked' THEN 'unranked' ELSE $state END, version = $version, formula = $formula, checked = $now, maxScore = $max, notes = $notes, njs = $njs,
                stars = $stars, ratings = $ratings, song = $song, songName = $songName WHERE id = $id
            """,
            ("$state", state), ("$empty", map is { Notes: 0 }), ("$version", PpV1.MeasureVersion), ("$formula", PpV1.FormulaVersion), ("$now", Now), ("$max", map?.MaxScore ?? 0), ("$notes", map?.Notes ?? 0), ("$njs", map?.Njs ?? 0),
            ("$stars", map?.Ratings.GetValueOrDefault("none")?.Stars ?? 0), ("$ratings", JsonSerializer.Serialize(map?.Ratings ?? [])),
            ("$song", JsonSerializer.Serialize(song)), ("$songName", song.Name), ("$id", id));
    }

    /// <summary>Null for a map that has no sheet, so that nobody looks for it again.</summary>
    public void SaveSheet(long id, MapSheet? sheet) => Run("INSERT OR REPLACE INTO sheets (difficulty, version, sheet) VALUES ($id, $version, $sheet)", ("$id", id), ("$version", MapSheet.Version), ("$sheet", JsonSerializer.Serialize(sheet)));

    /// <summary>Null when nobody has looked yet.</summary>
    public (MapSheet? Sheet, bool Known)? SheetOf(long id) =>
        List("SELECT sheet FROM sheets WHERE difficulty = $id AND version = $version", r => ((MapSheet?, bool)?)(JsonSerializer.Deserialize<MapSheet?>(r.GetString(0)), true), ("$id", id), ("$version", MapSheet.Version)).FirstOrDefault();

    /// <summary>What a run was played with, once its replay says it.</summary>
    public void SetGear(long id, string hmd, string controller) => Run("UPDATE scores SET hmd = $hmd, controller = $controller WHERE id = $id AND hmd = '' AND controller = ''", ("$hmd", hmd), ("$controller", controller), ("$id", id));

    /// <summary>Difficulties to rate again: BeatSaver was out of reach, or what is measured changed.</summary>
    public List<Difficulty> Unfinished() =>
        List($"SELECT {DifficultyColumns} FROM difficulties d WHERE state = 'pending' OR (version <> $version AND state <> 'unrequested')", ReadDifficulty, ("$version", PpV1.MeasureVersion));

    /// <summary>Rated with an older pp formula.</summary>
    public List<Difficulty> OldFormula() =>
        List($"SELECT {DifficultyColumns} FROM difficulties d WHERE state IN ('ranked', 'rated') AND formula <> $formula", ReadDifficulty, ("$formula", PpV1.FormulaVersion));

    public void SetFormula(long id, Dictionary<string, SpeedRating> ratings) =>
        Run("UPDATE difficulties SET formula = $formula, stars = $stars, ratings = $ratings WHERE id = $id", ("$formula", PpV1.FormulaVersion),
            ("$stars", ratings.GetValueOrDefault("none")?.Stars ?? 0), ("$ratings", JsonSerializer.Serialize(ratings)), ("$id", id));

    /// <summary>The map can't be measured again (it left BeatSaver), so what is known stays.</summary>
    public void KeepRating(long id) => Run("UPDATE difficulties SET version = $version, checked = $now WHERE id = $id", ("$version", PpV1.MeasureVersion), ("$now", Now), ("$id", id));

    /// <summary>Marks every map as out of date. Everything stays as it is until its turn comes.</summary>
    public void WantRerank(bool measure) => Run("UPDATE difficulties SET formula = 0" + (measure ? ", version = 0" : "") + " WHERE state NOT IN ('pending', 'unrequested')");

    /// <summary>Rated maps, and those somebody has played.</summary>
    public (List<(Difficulty Map, int Players)> Rows, long Total) Maps(MapFilter filter, int page, int size)
    {
        string order = filter.Sort switch { "stars" => "d.stars DESC", "easiest" => "d.stars", "played" => "players DESC", "new" => "d.checked DESC", _ => "latest DESC" };
        // SQLite puts maps without plays last when sorting downwards
        string where = "(d.songName LIKE $search ESCAPE '\\' OR d.song LIKE $search ESCAPE '\\') AND (d.state IN ('ranked', 'rated') OR s.id IS NOT NULL)"
            + (filter.Status != "unranked-played" && (filter.Sort == "easiest" || filter.From != null || filter.To != null) ? " AND d.state IN ('ranked', 'rated')" : "")
            + (filter.From != null ? " AND d.stars >= $from" : "") + (filter.To != null ? " AND d.stars <= $to" : "")
            + (filter.Difficulty.Length > 0 ? " AND d.name = $difficulty" : "")
            + (filter.Played ? " AND s.id IS NOT NULL" : "")
            + (filter.Status == "ranked" ? " AND d.state = 'ranked'" : filter.Status == "unranked-played" ? " AND d.state != 'ranked' AND s.id IS NOT NULL" : "");
        var values = new List<(string, object?)> { ("$search", "%" + filter.Search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%") };
        if (filter.From != null) values.Add(("$from", filter.From));
        if (filter.To != null) values.Add(("$to", filter.To));
        if (filter.Difficulty.Length > 0) values.Add(("$difficulty", filter.Difficulty));
        const string From = "FROM difficulties d LEFT JOIN scores s ON s.difficulty = d.id AND s.rejected = 0 AND s.failed = 0";
        long total = Number($"SELECT COUNT(DISTINCT d.id) {From} WHERE {where}", [.. values]) ?? 0;
        var rows = List($"SELECT {DifficultyColumns}, COUNT(DISTINCT s.player) AS players, MAX(s.setAt) AS latest {From} WHERE {where} GROUP BY d.id ORDER BY {order}, d.id DESC LIMIT $size OFFSET $skip",
            r => (ReadDifficulty(r), r.GetInt32(r.GetOrdinal("players"))), [.. values, ("$size", size), ("$skip", (long)(page - 1) * size)]);
        return (rows, total);
    }

    /// <summary>The map's rated or played difficulties, itself included, from easy to hard.</summary>
    public List<OtherDifficulty> OtherDifficulties(Difficulty map) =>
        List("""
            SELECT d.mode, d.name, d.stars, d.state, d.lightshow FROM difficulties d WHERE d.hash = $hash AND (d.state IN ('ranked', 'rated') OR d.id = $id OR EXISTS (SELECT 1 FROM scores s WHERE s.difficulty = d.id AND s.rejected = 0 AND s.failed = 0))
            ORDER BY d.mode <> 'Standard', d.mode, CASE d.name WHEN 'Easy' THEN 1 WHEN 'Normal' THEN 2 WHEN 'Hard' THEN 3 WHEN 'Expert' THEN 4 ELSE 5 END
            """, r => new OtherDifficulty(r.GetString(0), r.GetString(1), r.GetDouble(2), r.GetString(3), r.GetBoolean(4)), ("$hash", map.Hash), ("$id", map.Id));

    /// <summary>What search engines may list: players who aren't banned for good or leaving, rated or played maps, clans,
    /// playlists with maps, and plays that count. Failed runs and attempts stay out, also those made public.</summary>
    public (List<long> Players, List<(string Hash, string Mode, string Name)> Maps, List<long> Clans, List<long> Playlists, List<long> Plays) Listed() => (
        List($"SELECT id FROM players WHERE id NOT IN {Hidden} AND id NOT IN (SELECT player FROM deletions) ORDER BY id", r => r.GetInt64(0)),
        List("SELECT DISTINCT d.hash, d.mode, d.name FROM difficulties d WHERE d.state IN ('ranked', 'rated') OR EXISTS (SELECT 1 FROM scores s WHERE s.difficulty = d.id AND s.rejected = 0 AND s.failed = 0) ORDER BY d.hash, d.mode, d.name",
            r => (r.GetString(0), r.GetString(1), r.GetString(2))),
        List("SELECT id FROM clans ORDER BY id", r => r.GetInt64(0)),
        List($"SELECT l.id FROM playlists l WHERE l.player NOT IN {Hidden} AND EXISTS (SELECT 1 FROM playlistMaps m WHERE m.playlist = l.id) ORDER BY l.id", r => r.GetInt64(0)),
        List($"SELECT id FROM scores WHERE rejected = 0 AND failed = 0 AND player NOT IN {Hidden} AND player NOT IN (SELECT player FROM deletions) ORDER BY id", r => r.GetInt64(0)));

    public object Counts() => new
    {
        maps = Number("SELECT COUNT(DISTINCT hash) FROM difficulties WHERE state = 'ranked'") ?? 0,
        difficulties = Number("SELECT COUNT(*) FROM difficulties WHERE state = 'ranked'") ?? 0,
        players = Number("SELECT COUNT(*) FROM players") ?? 0,
        plays = Number("SELECT COUNT(*) FROM scores WHERE rejected = 0 AND failed = 0") ?? 0,
    };

    /// <summary>The player with what their page shows about all their ranked plays.</summary>
    public object Profile(Player p, List<Award> awards)
    {
        var best = List($"WITH {Best} SELECT accuracy, pp, fullCombo, passPp, accPp, techPp, staminaPp, readingPp FROM best WHERE place = 1 AND player = $id AND pp > 0 ORDER BY pp DESC",
            r => (Accuracy: r.GetDouble(0), Pp: r.GetDouble(1), Clean: r.GetBoolean(2), Parts: new ScorePp(r.GetDouble(1), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7))), ("$id", p.Id));
        var history = History(p.Id);
        int Between(double from, double below) => best.Count(b => b.Accuracy >= from && b.Accuracy < below);
        return new
        {
            p.Id, p.Name, p.Pp, p.Rank, p.Plays, p.Ranked, p.Accuracy, p.TopPp, p.Look, p.Badge, p.Roles, p.Clans, eyes = Eyes.IsIn(p), p.Country, p.CountryRank, bio = BioAt(p.Id, p.Pp), moved = MovedBy(p.Id), awards, sharedAttempts = Number("SELECT COUNT(*) FROM scores WHERE player = $id AND failed = 1 AND shared = 1 AND rejected = 0", ("$id", p.Id)) ?? 0, numbers = Numbers(p, history), pinned = Pinned(p.Id), fullCombos = best.Count(b => b.Clean),
            skills = Skills.Of(best.Select(b => b.Parts)),
            level = Levels.Of(List("SELECT baseScore, failed FROM scores WHERE player = $id AND rejected = 0 AND ending IN ('', 'failed')", r => Levels.Xp(r.GetInt32(0), r.GetBoolean(1)), ("$id", p.Id)).Sum()),
            grades = new[] { new { name = "SSS", count = Between(1, 2) }, new { name = "SS+", count = Between(.95, 1) }, new { name = "SS", count = Between(.9, .95) }, new { name = "S+", count = Between(.85, .9) }, new { name = "S", count = Between(.8, .85) }, new { name = "A", count = Between(0, .8) } },
        };
    }

    /// <summary>The player's pp and new best scores, day by day. All of it with the pp formula of today.</summary>
    /// <summary>Day: days since 1970 in UTC, as in a player's history.</summary>
    /// <summary>How long a new PP version's stars are shown beside the old ones.</summary>
    public static readonly TimeSpan CompareFor = TimeSpan.FromDays(7);

    /// <summary>Marks the day a PP version first runs here, and keeps the stars of every map from before it. Nothing happens the next times.</summary>
    internal void StartRelease(string name) => Run("""
        BEGIN IMMEDIATE;
        DELETE FROM oldStars WHERE NOT EXISTS (SELECT 1 FROM ppReleases WHERE name = $name);
        INSERT INTO oldStars (difficulty, stars) SELECT id, stars FROM difficulties WHERE state IN ('ranked', 'rated') AND stars > 0 AND NOT EXISTS (SELECT 1 FROM ppReleases WHERE name = $name);
        INSERT OR IGNORE INTO ppReleases (name, at) VALUES ($name, $now);
        COMMIT;
        """, ("$name", name), ("$now", Now));

    public List<PpRelease> PpReleases() => List("SELECT name, at FROM ppReleases ORDER BY at", r => new PpRelease(r.GetString(0), r.GetInt64(1) / 86400));

    public List<HistoryDay> History(long player)
    {
        // What an event held came in when that ended
        var days = PlayerHistory.Of(List($"SELECT MAX(s.setAt, s.held), s.difficulty, s.pp, s.accuracy, d.state = 'ranked', COALESCE(i.improved, 0) = 1, d.beatLeader FROM scores s JOIN difficulties d ON d.id = s.difficulty LEFT JOIN imported i ON i.score = s.id WHERE s.player = $id AND s.failed = 0 AND s.rejected = 0 AND {Free} ORDER BY 1, s.id",
            r => new HistoryPlay(r.GetInt64(0), r.GetInt64(1), r.GetDouble(2), r.GetDouble(3), r.GetBoolean(4), r.GetBoolean(5), r.GetBoolean(6)), ("$id", player)));
        return PlayerHistory.WithRanks(days, RankDays(player));
    }

    /// <summary>The player's kinds of pp and level, month by month.</summary>
    public List<SkillMonth> SkillMonths(long player) =>
        SkillHistory.Of(List("SELECT s.setAt, s.difficulty, s.pp, s.passPp, s.accPp, s.techPp, s.staminaPp, s.readingPp, s.baseScore, s.failed, COALESCE(i.improved, 0) = 1, s.held > unixepoch() FROM scores s LEFT JOIN imported i ON i.score = s.id WHERE s.player = $id AND s.rejected = 0 AND s.ending IN ('', 'failed') ORDER BY s.setAt, s.id",
            r => new SkillPlay(r.GetInt64(0), r.GetInt64(1), new(r.GetDouble(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7)), Levels.Xp(r.GetInt32(8), r.GetBoolean(9)), r.GetBoolean(9) || r.GetBoolean(11), r.GetBoolean(10)), ("$id", player)), DateTimeOffset.UtcNow);

    // ---- scores ----

    const string ScoreColumns = """
        s.id, s.player, p.shown, s.difficulty, d.hash, d.mode, d.name, d.song, d.stars, d.state, s.setAt, s.baseScore, s.replayMaxScore, s.accuracy,
        s.pp, s.passPp, s.accPp, s.techPp, s.modifiers, s.failed, s.misses, s.badCuts, s.bombs, s.walls, s.pauses, s.maxCombo, s.fullCombo, s.hmd, s.controller,
        (SELECT i.replay FROM imported i WHERE i.score = s.id), s.staminaPp, s.readingPp, s.ending, d.maxScore, s.pausePenalty, s.shared, CASE WHEN s.held > unixepoch() THEN s.held ELSE 0 END
        """;
    const string ScoreJoins = "JOIN players p ON p.id = s.player JOIN difficulties d ON d.id = s.difficulty";

    /// <summary>Set by the program, which keeps the files.</summary>
    public Func<long, bool> HasReplay { get; set; } = _ => false;

    ScoreRow ReadScore(SqliteDataReader r, int rank)
    {
        var song = JsonSerializer.Deserialize<SongInfo>(r.GetString(7))!;
        return new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6), song.Name, song.Author,
            song.Mapper, song.Cover, r.GetDouble(8), r.GetString(9), r.GetInt64(10), r.GetInt32(11), r.GetInt32(12), r.GetDouble(13), r.GetDouble(14),
            r.GetDouble(15), r.GetDouble(16), r.GetDouble(17), r.GetString(18), r.GetBoolean(19), r.GetInt32(20), r.GetInt32(21), r.GetInt32(22),
            r.GetInt32(23), r.GetInt32(24), r.GetInt32(25), r.GetBoolean(26), Gear.Headset(r.GetString(27)), r.GetString(28), rank, !r.IsDBNull(29), r.GetDouble(30), r.GetDouble(31),
            // One from BeatLeader is fetched when somebody opens it
            !r.IsDBNull(29) && r.GetString(29).Length > 0 || HasReplay(r.GetInt64(0)),
            r.GetString(32), r.GetBoolean(19) && r.GetInt32(33) > 0 ? Math.Min(1, r.GetInt32(12) / (double)r.GetInt32(33)) : 0, r.GetInt32(34), r.GetBoolean(35), r.GetInt64(36));
    }

    /// <summary>Null when the same recording is already stored.</summary>
    public long? AddScore(NewScore s) => Number("""
        INSERT INTO scores (player, difficulty, fingerprint, setAt, baseScore, replayMaxScore, accuracy, pp, passPp, accPp, techPp, staminaPp, readingPp, modifiers, failed,
            misses, badCuts, bombs, walls, pauses, maxCombo, fullCombo, hmd, controller, ending, pausePenalty, playedAt, rejected, held)
        VALUES ($player, $difficulty, $fingerprint, $setAt, $score, $max, $accuracy, $pp, $pass, $acc, $tech, $stamina, $length, $modifiers, $failed,
            $misses, $badCuts, $bombs, $walls, $pauses, $combo, $fc, $hmd, $controller, $ending, $penalty, $played, $rejected, $held)
        ON CONFLICT (fingerprint) DO NOTHING RETURNING id
        """,
        ("$player", s.PlayerId), ("$difficulty", s.DifficultyId), ("$fingerprint", s.Fingerprint), ("$setAt", s.SetAt), ("$score", s.BaseScore),
        ("$max", s.ReplayMaxScore), ("$accuracy", s.Accuracy), ("$pp", s.Pp), ("$pass", s.Parts.Pass), ("$acc", s.Parts.Acc), ("$tech", s.Parts.Tech), ("$stamina", s.Parts.Stamina), ("$length", s.Parts.Reading),
        ("$modifiers", s.Modifiers), ("$failed", s.Failed), ("$misses", s.Misses), ("$badCuts", s.BadCuts), ("$bombs", s.Bombs), ("$walls", s.Walls),
        ("$pauses", s.Pauses), ("$combo", s.MaxCombo), ("$fc", s.FullCombo), ("$hmd", s.Hmd), ("$controller", s.Controller), ("$ending", s.Ending), ("$penalty", s.PausePenalty), ("$played", s.PlayedAt), ("$rejected", (int)s.Validity), ("$held", s.Held));

    public long? FindFingerprint(string fingerprint) => Number("SELECT id FROM scores WHERE fingerprint = $f", ("$f", fingerprint));

    /// <summary>True for a recording that turned out not to be the whole map.</summary>
    public bool IsRejected(long id) => Number("SELECT rejected FROM scores WHERE id = $id", ("$id", id)) == 1;

    public void Rescore(long id, double accuracy, ScorePp pp, Validity validity) =>
        Run("UPDATE scores SET accuracy = $accuracy, pp = $pp, passPp = $pass, accPp = $acc, techPp = $tech, staminaPp = $stamina, readingPp = $length, rejected = $rejected WHERE id = $id",
            ("$accuracy", accuracy), ("$pp", pp.Total), ("$pass", pp.Pass), ("$acc", pp.Acc), ("$tech", pp.Tech), ("$stamina", pp.Stamina), ("$length", pp.Reading), ("$rejected", (int)validity), ("$id", id));

    /// <summary>The scores of more than 105% that were sent here, the newest first. What BeatLeader said is no proof.</summary>
    public List<Suspect> Suspects() =>
        List("SELECT s.player, p.shown, s.id, d.song ->> 'Name', s.accuracy, s.setAt FROM scores s JOIN players p ON p.id = s.player JOIN difficulties d ON d.id = s.difficulty WHERE s.rejected = 2 AND s.id NOT IN (SELECT score FROM imported) ORDER BY s.setAt DESC, s.id DESC LIMIT 200",
            r => new Suspect(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetDouble(4), r.GetInt64(5)));

    /// <summary>The maps with scores that were judged as too much but are under the line now, so that they are judged again.</summary>
    public List<long> ForgivableTooMuch(double line) =>
        List("SELECT DISTINCT difficulty FROM scores WHERE rejected = 2 AND accuracy <= $line", r => r.GetInt64(0), ("$line", line));

    public void DeleteScore(long id) => Run("DELETE FROM coaching WHERE score = $id; DELETE FROM scores WHERE id = $id", ("$id", id));

    public List<ScoreRow> ScoresOf(long difficulty) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.difficulty = $id", r => ReadScore(r, 0), ("$id", difficulty));

    public List<ScoreRow> Leaderboard(long difficulty, BoardFilter? filter = null)
    {
        // Each player's best among the runs of this kind, which can be another than their best of all
        string kind = filter?.Kind switch { "nomods" => " AND s.modifiers = ''", "nopause" => " AND s.pauses = 0", "scpm" => " AND s.modifiers LIKE '%SC%' AND s.modifiers LIKE '%PM%'", _ => "" };
        if (filter?.During != null) kind += $" AND {During}";
        // An event's own leaderboard has its runs while it is on
        string free = filter?.During != null ? "" : " AND " + Free;
        string only = filter?.Only == null ? "" : " AND s.player IN (SELECT value FROM json_each($only))";
        return List($"""
            WITH {Best.Replace($" AND {Free})", free + " AND s.difficulty = $id" + kind + ")")} SELECT {ScoreColumns}, RANK() OVER (ORDER BY s.pp DESC, s.accuracy DESC) FROM best s {ScoreJoins}
            WHERE s.place = 1 AND s.player NOT IN {Hidden}{only} ORDER BY s.pp DESC, s.accuracy DESC, s.setAt
            """, r => ReadScore(r, r.GetInt32(37)), ("$id", difficulty), ("$only", JsonSerializer.Serialize(filter?.Only)), ("$from", filter?.During?.From ?? 0), ("$until", filter?.During?.Until ?? 0));
    }

    /// <summary>One of more than 100% can still be looked at. It just has no place.</summary>
    public ScoreRow? GetScore(long id)
    {
        var score = List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.id = $id AND s.rejected <> 1", r => ReadScore(r, 0), ("$id", id)).FirstOrDefault();
        if (score == null || score.Failed) return score;
        return score with { Rank = Leaderboard(score.DifficultyId).FirstOrDefault(s => s.Id == id)?.Rank ?? 0 };
    }

    /// <summary>The player's best score on each map: highest pp first.</summary>
    public List<ScoreRow> TopPlays(long player, int count, int skip = 0) =>
        List($"""
            WITH {Best} SELECT {ScoreColumns} FROM best s {ScoreJoins} WHERE s.place = 1 AND s.player = $id AND s.pp > 0
            ORDER BY s.pp DESC, s.id LIMIT $count OFFSET $skip
            """, r => ReadScore(r, 0), ("$id", player), ("$count", count), ("$skip", skip));

    static readonly Dictionary<string, string> PlayOrders = new() { ["accuracy"] = "s.accuracy DESC", ["stars"] = "d.stars DESC", ["mistakes"] = "s.misses + s.badCuts + s.bombs + s.walls, s.pp DESC" };
    public static bool IsPlayOrder(string? sort) => sort != null && PlayOrders.ContainsKey(sort);

    /// <summary>The player's best score on each ranked map, in one of the other orders.</summary>
    public List<ScoreRow> PlaysBy(string sort, long player, int count, int skip = 0) =>
        List($"WITH {Best} SELECT {ScoreColumns} FROM best s {ScoreJoins} WHERE s.place = 1 AND s.player = $id AND s.pp > 0 ORDER BY {PlayOrders[sort]}, s.id LIMIT $count OFFSET $skip",
            r => ReadScore(r, 0), ("$id", player), ("$count", count), ("$skip", skip));

    /// <summary>The player's lowest accuracy runs, failed ones included. A quick restart says nothing.</summary>
    public List<ScoreRow> WorstPlays(long player, int count) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.player = $id AND s.rejected = 0 AND s.ending IN ('', 'failed') ORDER BY s.accuracy, s.id LIMIT $count",
            r => ReadScore(r, 0), ("$id", player), ("$count", count));

    /// <summary>What the player failed, quit, restarted or didn't beat their best with, newest first. Others only see what is shared.</summary>
    public List<ScoreRow> Attempts(long player, bool shared, int count, int skip = 0) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.player = $id AND s.failed = 1{(shared ? " AND s.shared = 1 AND s.rejected = 0" : "")} ORDER BY s.setAt DESC, s.id DESC LIMIT $count OFFSET $skip",
            r => ReadScore(r, 0), ("$id", player), ("$count", count), ("$skip", skip));

    /// <summary>The runs of the player on one map that count.</summary>
    public List<ScoreRow> Clears(long player, long difficulty) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.player = $id AND s.difficulty = $difficulty AND s.rejected = 0 AND s.failed = 0",
            r => ReadScore(r, 0), ("$id", player), ("$difficulty", difficulty));

    /// <summary>Every run of the player on one map, clears included, newest first.</summary>
    public List<ScoreRow> Runs(long player, long difficulty, int count, int skip = 0) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.player = $id AND s.difficulty = $difficulty AND s.rejected = 0 ORDER BY s.setAt DESC, s.id DESC LIMIT $count OFFSET $skip",
            r => ReadScore(r, 0), ("$id", player), ("$difficulty", difficulty), ("$count", count), ("$skip", skip));

    /// <summary>The runs that aren't clears, beyond the newest ones to keep.</summary>
    public List<long> OldAttempts(long player, long difficulty, int keep) =>
        List("SELECT id FROM scores WHERE player = $id AND difficulty = $difficulty AND failed = 1 ORDER BY setAt DESC, id DESC LIMIT -1 OFFSET $keep", r => r.GetInt64(0), ("$id", player), ("$difficulty", difficulty), ("$keep", keep));

    /// <summary>Whether only the player who played it may see this run.</summary>
    public bool IsPrivate(long score) => Number("SELECT failed = 1 AND shared = 0 FROM scores WHERE id = $id", ("$id", score)) == 1;

    /// <summary>Lets everybody see an attempt, or only its player again.</summary>
    public void Share(long score, bool on) => Run("UPDATE scores SET shared = $on WHERE id = $id AND failed = 1", ("$on", on), ("$id", score));

    public bool IsAttempt(long score) => Number("SELECT failed FROM scores WHERE id = $id", ("$id", score)) == 1;

    /// <summary>The player's best clear of a map.</summary>
    public long? BestOf(long player, long difficulty) => Number($"WITH {Best} SELECT id FROM best WHERE place = 1 AND player = $id AND difficulty = $difficulty", ("$id", player), ("$difficulty", difficulty));

    public List<ScoreRow> RecentPlays(long player, int count, int skip = 0) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.player = $id AND s.rejected = 0 AND s.failed = 0 ORDER BY s.setAt DESC, s.id DESC LIMIT $count OFFSET $skip",
            r => ReadScore(r, 0), ("$id", player), ("$count", count), ("$skip", skip));

    /// <summary>Everybody's latest finished runs.</summary>
    public List<ScoreRow> LatestPlays(int count) =>
        List($"SELECT {ScoreColumns} FROM scores s {ScoreJoins} WHERE s.rejected = 0 AND s.failed = 0 AND s.player NOT IN {Hidden} ORDER BY s.setAt DESC, s.id DESC LIMIT $count", r => ReadScore(r, 0), ("$count", count));

    public long? PlayerOfScore(long score) => Number("SELECT player FROM scores WHERE id = $id", ("$id", score));

    public string? Coaching(long score) => List("SELECT report FROM coaching WHERE score = $id", r => r.GetString(0), ("$id", score)).FirstOrDefault();

    public void SaveCoaching(long score, string report) =>
        Run("INSERT OR REPLACE INTO coaching (score, report) VALUES ($id, $report)", ("$id", score), ("$report", report));
}

public sealed record OverruleVote(long Player, string Name, int Weight = 1);
