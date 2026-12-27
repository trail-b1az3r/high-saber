using HighSaber.Server.Community;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Data;

// Clans, and who is friends with whom
public sealed partial class Store
{
    void MakeClanTables()
    {
        Run("""
        CREATE TABLE IF NOT EXISTS clans (
            id INTEGER PRIMARY KEY AUTOINCREMENT, tag TEXT NOT NULL UNIQUE, name TEXT NOT NULL COLLATE NOCASE UNIQUE, color TEXT NOT NULL, about TEXT NOT NULL,
            leader INTEGER NOT NULL UNIQUE REFERENCES players(id), created INTEGER NOT NULL, picture INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS clanPlayers (
            clan INTEGER NOT NULL REFERENCES clans(id) ON DELETE CASCADE, player INTEGER NOT NULL REFERENCES players(id), at INTEGER NOT NULL, PRIMARY KEY (clan, player));
        CREATE INDEX IF NOT EXISTS clansByPlayer ON clanPlayers (player, at);
        -- invited 1: the clan waits for the player, 0: the player waits for the clan
        CREATE TABLE IF NOT EXISTS clanWaits (
            clan INTEGER NOT NULL REFERENCES clans(id) ON DELETE CASCADE, player INTEGER NOT NULL REFERENCES players(id), invited INTEGER NOT NULL, at INTEGER NOT NULL, PRIMARY KEY (clan, player));
        CREATE TABLE IF NOT EXISTS friends (player INTEGER NOT NULL REFERENCES players(id), friend INTEGER NOT NULL REFERENCES players(id), PRIMARY KEY (player, friend));
        """);
        AddColumn("clans", "outline INTEGER NOT NULL DEFAULT 1");
        AddColumn("clans", "discord TEXT NOT NULL DEFAULT ''");
        AddColumn("clans", "discordName TEXT NOT NULL DEFAULT ''");
        AddColumn("clans", "discordAt INTEGER NOT NULL DEFAULT 0");
        AddColumn("clans", "discordIcon BLOB");
        // Who started a clan, which stays when somebody else leads it. Before this was kept, the leader counts
        AddColumn("clans", "founder INTEGER NOT NULL DEFAULT 0");
        Run("UPDATE clans SET founder = leader WHERE founder = 0");
    }

    /// <summary>All clans, without what they hold.</summary>
    public List<Clan> Clans()
    {
        var members = List("SELECT clan, player FROM clanPlayers", r => (Clan: r.GetInt64(0), Player: r.GetInt64(1))).ToLookup(m => m.Clan, m => m.Player);
        var players = Players().ToDictionary(p => p.Id);
        return List("SELECT c.id, c.tag, c.name, c.color, c.about, c.leader, p.shown, c.created, c.picture, c.outline, c.discord, c.discordName, c.discordAt, c.discordIcon IS NOT NULL FROM clans c JOIN players p ON p.id = c.leader", r =>
        {
            var here = members[r.GetInt64(0)].Select(m => players.GetValueOrDefault(m)).OfType<Player>().ToList();
            return new Clan(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5), r.GetString(6), r.GetInt64(7), r.GetInt64(8), here.Count,
                PpV1.PlayerTotal(here.Select(p => p.Pp)), 0, 0, here.Where(p => p.Ranked > 0).Select(p => p.Accuracy).DefaultIfEmpty().Average(), r.GetBoolean(9), r.GetString(10) is { Length: > 0 } invite ? new ClanDiscord(invite, r.GetString(11), r.GetInt64(12), r.GetBoolean(13)) : null);
        });
    }

    /// <summary>What every clan is called.</summary>
    public List<(long Id, string Tag, string Name)> ClanNames() => List("SELECT id, tag, name FROM clans", r => (r.GetInt64(0), r.GetString(1), r.GetString(2)));

    /// <summary>Everybody's clans, the one they joined first in front.</summary>
    public Dictionary<long, List<ClanTag>> ClanTags() => List("SELECT m.player, c.id, c.tag, c.color FROM clanPlayers m JOIN clans c ON c.id = m.clan ORDER BY m.at, m.clan",
        r => (Player: r.GetInt64(0), Clan: new ClanTag(r.GetInt64(1), r.GetString(2), r.GetString(3)))).GroupBy(r => r.Player).ToDictionary(g => g.Key, g => g.Select(r => r.Clan).ToList());

    public List<long> ClansOf(long player) => List("SELECT clan FROM clanPlayers WHERE player = $id", r => r.GetInt64(0), ("$id", player));
    public HashSet<long> Members(long clan) => [.. List("SELECT player FROM clanPlayers WHERE clan = $id", r => r.GetInt64(0), ("$id", clan))];
    public long? LedBy(long player) => Number("SELECT id FROM clans WHERE leader = $id", ("$id", player));

    public bool HasFounded(long player) => Number("SELECT id FROM clans WHERE founder = $id LIMIT 1", ("$id", player)) != null;
    public Dictionary<long, long> Founders() => List("SELECT founder, id FROM clans", r => (r.GetInt64(0), r.GetInt64(1))).GroupBy(r => r.Item1).ToDictionary(g => g.Key, g => g.First().Item2);

    /// <summary>Every player's best score on every ranked map, each map's leaderboard from the top.</summary>
    public List<RankedBest> RankedBests() => List($"""
        WITH {Best} SELECT s.difficulty, s.player, s.pp, s.accuracy, s.baseScore, s.passPp, s.accPp, s.techPp, s.staminaPp, s.readingPp FROM best s JOIN difficulties d ON d.id = s.difficulty
        WHERE s.place = 1 AND s.pp > 0 AND d.state = 'ranked' AND s.player NOT IN {Hidden} ORDER BY s.difficulty, s.pp DESC, s.accuracy DESC, s.setAt
        """, r => new RankedBest(r.GetInt64(0), r.GetInt64(1), r.GetDouble(2), r.GetDouble(3), r.GetInt32(4), new ScorePp(r.GetDouble(2), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7), r.GetDouble(8), r.GetDouble(9))));

    /// <summary>Null when the tag or the name is taken.</summary>
    public long? AddClan(long leader, string tag, string name, string color, string about)
    {
        if (Number("INSERT INTO clans (tag, name, color, about, leader, founder, created) VALUES ($tag, $name, $color, $about, $leader, $leader, $now) ON CONFLICT DO NOTHING RETURNING id",
            ("$tag", tag), ("$name", name), ("$color", color), ("$about", about), ("$leader", leader), ("$now", Now)) is not { } id) return null;
        AddMember(id, leader);
        return id;
    }

    public bool ChangeClan(long id, ClanChange c) => Run("UPDATE OR IGNORE clans SET tag = COALESCE($tag, tag), name = COALESCE($name, name), color = COALESCE($color, color), about = COALESCE($about, about), outline = COALESCE($outline, outline) WHERE id = $id",
        ("$id", id), ("$tag", c.Tag), ("$name", c.Name), ("$color", c.Color), ("$about", c.About), ("$outline", c.Outline)) > 0;

    /// <summary>The Discord server of a clan, or null for none.</summary>
    public void SetClanDiscord(long id, string? invite, DiscordServer? server) => Run("UPDATE clans SET discord = $invite, discordName = $name, discordAt = $now, discordIcon = $icon WHERE id = $id",
        ("$id", id), ("$invite", invite ?? ""), ("$name", server?.Name ?? ""), ("$icon", server?.Icon), ("$now", Now));
    public byte[]? ClanDiscordIcon(long id) => List("SELECT discordIcon FROM clans WHERE id = $id AND discordIcon IS NOT NULL", r => (byte[])r.GetValue(0), ("$id", id)).FirstOrDefault();

    public void SetClanPicture(long id, bool here) => Run("UPDATE clans SET picture = CASE WHEN $here THEN MAX(picture + 1, $now) ELSE 0 END WHERE id = $id", ("$id", id), ("$here", here), ("$now", Now));
    public void SetLeader(long id, long player) => Run("UPDATE clans SET leader = $player WHERE id = $id", ("$id", id), ("$player", player));
    public long? NextLeader(long clan) => Number("SELECT m.player FROM clanPlayers m JOIN clans c ON c.id = m.clan WHERE m.clan = $id AND m.player != c.leader AND m.player NOT IN (SELECT leader FROM clans) AND m.player NOT IN (SELECT player FROM deletions) ORDER BY m.at, m.player LIMIT 1", ("$id", clan));
    public void DeleteClan(long id) => Run("DELETE FROM clans WHERE id = $id", ("$id", id));

    public void AddMember(long clan, long player) => Run("INSERT OR IGNORE INTO clanPlayers (clan, player, at) VALUES ($clan, $player, $now); DELETE FROM clanWaits WHERE clan = $clan AND player = $player", ("$clan", clan), ("$player", player), ("$now", Now));
    public void RemoveMember(long clan, long player) => Run("DELETE FROM clanPlayers WHERE clan = $clan AND player = $player; DELETE FROM clanWaits WHERE clan = $clan AND player = $player", ("$clan", clan), ("$player", player));

    /// <summary>True: invited, false: asked to join, null: neither.</summary>
    public bool? WaitOf(long clan, long player) => Number("SELECT invited FROM clanWaits WHERE clan = $clan AND player = $player", ("$clan", clan), ("$player", player)) is { } invited ? invited == 1 : null;
    public void SetWait(long clan, long player, bool invited) => Run("INSERT OR IGNORE INTO clanWaits (clan, player, invited, at) VALUES ($clan, $player, $invited, $now)", ("$clan", clan), ("$player", player), ("$invited", invited), ("$now", Now));
    public List<(long Player, string Name, bool Invited)> Waits(long clan) => List("SELECT w.player, p.shown, w.invited FROM clanWaits w JOIN players p ON p.id = w.player WHERE w.clan = $id ORDER BY w.at", r => (r.GetInt64(0), r.GetString(1), r.GetBoolean(2)), ("$id", clan));
    public List<ClanTag> InvitationsOf(long player) => List("SELECT c.id, c.tag, c.color FROM clanWaits w JOIN clans c ON c.id = w.clan WHERE w.player = $id AND w.invited = 1 ORDER BY w.at", r => new ClanTag(r.GetInt64(0), r.GetString(1), r.GetString(2)), ("$id", player));

    /// <summary>The best score of every clan's members on every ranked map.</summary>
    public List<ClanScore> ClanScores() => List($"""
        WITH {Best} SELECT m.clan, s.difficulty, s.player, s.pp FROM best s JOIN clanPlayers m ON m.player = s.player JOIN difficulties d ON d.id = s.difficulty
        WHERE s.place = 1 AND s.pp > 0 AND d.state = 'ranked' AND s.player NOT IN {Hidden}
        """, r => new ClanScore(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetDouble(3)));

    public List<Difficulty> Difficulties(IEnumerable<long> ids) =>
        List($"SELECT {DifficultyColumns} FROM difficulties d WHERE d.id IN (SELECT value FROM json_each($ids))", ReadDifficulty, ("$ids", System.Text.Json.JsonSerializer.Serialize(ids)));

    public long RankedCount() => Number("SELECT COUNT(*) FROM difficulties WHERE state = 'ranked'") ?? 0;

    public void SetFriend(long player, long friend, bool on) => Run(on ? "INSERT OR IGNORE INTO friends (player, friend) VALUES ($id, $friend)" : "DELETE FROM friends WHERE player = $id AND friend = $friend", ("$id", player), ("$friend", friend));
    public HashSet<long> FriendsOf(long player) => [.. List("SELECT friend FROM friends WHERE player = $id", r => r.GetInt64(0), ("$id", player))];
}
