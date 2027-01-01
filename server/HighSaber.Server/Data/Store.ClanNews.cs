namespace HighSaber.Server.Data;

/// <summary>Something that happened to a clan. Kind: started, ended, joined, left, leader, took, lost, overtook. Other: the clan a map was taken from, or that was passed. Count: how many maps; Song: of one of them. Only the number of a player is kept, so that the name goes when they do.</summary>
public sealed record ClanEvent(long Id, long At, string Kind, long Clan, string Tag, string Name, string Color, long PlayerId = 0, string Player = "", string Other = "", int Count = 0, string Song = "");

/// <summary>How the clans stood when they were last looked at.</summary>
public sealed record ClanSeen(long Id, string Tag, string Name, string Color, long Leader, int Rank, List<long> Players);

// What changed among the clans, and who follows it on Discord
public sealed partial class Store
{
    void MakeClanNewsTables() => Run("""
        CREATE TABLE IF NOT EXISTS clanEvents (id INTEGER PRIMARY KEY AUTOINCREMENT, at INTEGER NOT NULL, kind TEXT NOT NULL, clan INTEGER NOT NULL, tag TEXT NOT NULL, name TEXT NOT NULL, color TEXT NOT NULL,
            player INTEGER NOT NULL DEFAULT 0, other TEXT NOT NULL DEFAULT '', count INTEGER NOT NULL DEFAULT 0, song TEXT NOT NULL DEFAULT '');
        CREATE TABLE IF NOT EXISTS clansSeen (id INTEGER PRIMARY KEY CHECK (id = 1), clans TEXT NOT NULL, maps TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS discordPlayers (discord TEXT PRIMARY KEY, player INTEGER NOT NULL UNIQUE REFERENCES players(id), name TEXT NOT NULL, at INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS discordFeeds (channel TEXT PRIMARY KEY, guild TEXT NOT NULL, clan INTEGER NOT NULL DEFAULT 0, after INTEGER NOT NULL, batch INTEGER NOT NULL DEFAULT 0);
        """);

    public (List<ClanSeen> Clans, Dictionary<long, long> Maps)? ClansSeen() => List("SELECT clans, maps FROM clansSeen", r =>
        (System.Text.Json.JsonSerializer.Deserialize<List<ClanSeen>>(r.GetString(0))!, System.Text.Json.JsonSerializer.Deserialize<Dictionary<long, long>>(r.GetString(1))!)).Select(r => ((List<ClanSeen>, Dictionary<long, long>)?)r).FirstOrDefault();

    /// <summary>Writes down what happened and how it stands now, both or neither.</summary>
    public void SeeClans(List<ClanSeen> clans, Dictionary<long, long> maps, List<ClanEvent> events) => RunTogether("""
        INSERT INTO clanEvents (at, kind, clan, tag, name, color, player, other, count, song)
            SELECT value ->> 'At', value ->> 'Kind', value ->> 'Clan', value ->> 'Tag', value ->> 'Name', value ->> 'Color', value ->> 'PlayerId', value ->> 'Other', value ->> 'Count', value ->> 'Song' FROM json_each($events) ORDER BY key;
        INSERT OR REPLACE INTO clansSeen (id, clans, maps) VALUES (1, $clans, $maps);
        """, ("$events", System.Text.Json.JsonSerializer.Serialize(events)), ("$clans", System.Text.Json.JsonSerializer.Serialize(clans)), ("$maps", System.Text.Json.JsonSerializer.Serialize(maps)));

    /// <summary>Clan: 0 for all of them. Newest first, or from the oldest after this one on.</summary>
    public List<ClanEvent> ClanEvents(long clan, int count, long after = -1) => List($"SELECT id, at, kind, clan, tag, name, color, player, COALESCE((SELECT shown FROM players p WHERE p.id = e.player), ''), other, count, song FROM clanEvents e WHERE ($clan = 0 OR clan = $clan) AND id > $after ORDER BY id {(after < 0 ? "DESC" : "")} LIMIT $count",
        r => new ClanEvent(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetInt64(7), r.GetString(8), r.GetString(9), r.GetInt32(10), r.GetString(11)), ("$clan", clan), ("$after", after), ("$count", count));
    public long LastClanEvent() => Number("SELECT MAX(id) FROM clanEvents") ?? 0;

    // ---- Discord ----

    /// <summary>One account each way: whatever either was linked to before is let go.</summary>
    public void LinkDiscord(string discord, long player, string name) => RunTogether("""
        DELETE FROM discordPlayers WHERE discord = $discord OR player = $player;
        INSERT INTO discordPlayers (discord, player, name, at) VALUES ($discord, $player, $name, $now);
        """, ("$discord", discord), ("$player", player), ("$name", name), ("$now", Now));
    public long? PlayerOnDiscord(string discord) => Number("SELECT player FROM discordPlayers WHERE discord = $id", ("$id", discord));
    public string? DiscordOf(long player) => List("SELECT name FROM discordPlayers WHERE player = $id", r => r.GetString(0), ("$id", player)).FirstOrDefault();
    public bool UnlinkDiscord(long player) => Run("DELETE FROM discordPlayers WHERE player = $id", ("$id", player)) > 0;

    /// <summary>Clan: 0 for all. After: the newest clan event that was sent. Batch: the newest batch that was.</summary>
    public void Follow(string channel, string guild, long clan, int batch) => Run("INSERT OR REPLACE INTO discordFeeds (channel, guild, clan, after, batch) VALUES ($channel, $guild, $clan, $after, $batch)",
        ("$channel", channel), ("$guild", guild), ("$clan", clan), ("$after", LastClanEvent()), ("$batch", batch));
    /// <summary>Guild: only if the channel belongs to this server.</summary>
    public bool Unfollow(string channel, string? guild = null) => Run("DELETE FROM discordFeeds WHERE channel = $id AND ($guild IS NULL OR guild = $guild)", ("$id", channel), ("$guild", guild)) > 0;
    public int FeedsOf(string guild) => (int)(Number("SELECT COUNT(*) FROM discordFeeds WHERE guild = $id", ("$id", guild)) ?? 0);
    public List<(string Channel, long Clan, long After, int Batch)> Feeds() => List("SELECT channel, clan, after, batch FROM discordFeeds ORDER BY channel", r => (r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt32(3)));
    public void FeedSent(string channel, long after, int batch) => Run("UPDATE discordFeeds SET after = $after, batch = $batch WHERE channel = $id", ("$id", channel), ("$after", after), ("$batch", batch));
}
