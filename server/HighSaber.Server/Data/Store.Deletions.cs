namespace HighSaber.Server.Data;

// Players who deleted their account. Their scores stay under the name UNKNOWN
public sealed partial class Store
{
    public const string Unknown = "UNKNOWN";
    static bool IsUnknown(string name) => name.Trim().Equals(Unknown, StringComparison.OrdinalIgnoreCase);

    void MakeDeletionTable()
    {
        // Name: to give back until the monthly batch, which empties it. Done: the batch has been
        Run("CREATE TABLE IF NOT EXISTS deletions (player INTEGER PRIMARY KEY REFERENCES players(id), name TEXT NOT NULL, at INTEGER NOT NULL, done INTEGER NOT NULL DEFAULT 0)");
        // Names are unique, so theirs is UNKNOWN, a line break and their number. No other name can have a line break
        if (List("SELECT 1 FROM pragma_table_xinfo('players') WHERE name = 'shown'", r => 1).Count == 0)
            Run($"ALTER TABLE players ADD COLUMN shown TEXT GENERATED ALWAYS AS (CASE WHEN instr(name, char(10)) THEN '{Unknown}' ELSE name END) VIRTUAL");
    }

    /// <summary>Takes the name away, signs the player out everywhere and unlinks their headsets.</summary>
    public void Leave(long player)
    {
        RunTogether($"""
            INSERT OR IGNORE INTO deletions (player, name, at) SELECT id, name, $now FROM players WHERE id = $id;
            UPDATE players SET name = '{Unknown}' || char(10) || id WHERE id = $id;
            DELETE FROM secrets WHERE player = $id;
            DELETE FROM discordPlayers WHERE player = $id;
            DELETE FROM wantedImports WHERE player = $id;
            """, ("$id", player), ("$now", Now));
        Kick(player);
    }

    /// <summary>Whether the account is deleted, or will be with the next batch.</summary>
    public bool IsLeaving(long player) => Number("SELECT 1 FROM deletions WHERE player = $id", ("$id", player)) != null;

    /// <summary>Gives a deleted account back, while the batch hasn't been. Someone else may have the name by now: then it gets a number.</summary>
    public bool Return(long player)
    {
        if (List("SELECT name FROM deletions WHERE player = $id AND done = 0", r => r.GetString(0), ("$id", player)).FirstOrDefault() is not { } name) return false;
        for (int i = 1; Run("UPDATE OR IGNORE players SET name = $name WHERE id = $id", ("$name", i == 1 ? name : $"{name} {i}"), ("$id", player)) == 0; i++) { }
        Run("DELETE FROM deletions WHERE player = $id", ("$id", player));
        return true;
    }

    /// <summary>Who left before this moment and still has something here.</summary>
    public List<long> DueDeletions(long before) => List("SELECT player FROM deletions WHERE done = 0 AND at < $before", r => r.GetInt64(0), ("$before", before));
    public List<long> ScoreIdsOf(long player) => List("SELECT id FROM scores WHERE player = $id", r => r.GetInt64(0), ("$id", player));

    /// <summary>Removes everything about a player but their scores. Clans they led have to be handled before.</summary>
    public void Erase(long player) => RunTogether("""
        DELETE FROM accounts WHERE player = $id; DELETE FROM passwords WHERE player = $id; DELETE FROM emails WHERE player = $id; DELETE FROM emailLinks WHERE player = $id; DELETE FROM sessions WHERE player = $id;
        DELETE FROM secretTokens WHERE player = $id; DELETE FROM tokens WHERE player = $id; DELETE FROM secrets WHERE player = $id; DELETE FROM wantedImports WHERE player = $id;
        DELETE FROM looks WHERE player = $id; DELETE FROM carried WHERE player = $id; DELETE FROM bios WHERE player = $id; DELETE FROM roles WHERE player = $id;
        DELETE FROM friends WHERE player = $id OR friend = $id; DELETE FROM blocks WHERE player = $id OR blocked = $id;
        DELETE FROM clanPlayers WHERE player = $id; DELETE FROM clanWaits WHERE player = $id; DELETE FROM playlists WHERE player = $id;
        DELETE FROM coaching WHERE score IN (SELECT id FROM scores WHERE player = $id);
        DELETE FROM pins WHERE score IN (SELECT id FROM scores WHERE player = $id);
        DELETE FROM removals WHERE score IN (SELECT id FROM scores WHERE player = $id);
        INSERT INTO watches (month, score, viewer, times) SELECT month, score, 0, times FROM watches WHERE viewer = $id ON CONFLICT (month, score, viewer) DO UPDATE SET times = times + excluded.times;
        DELETE FROM watches WHERE viewer = $id; DELETE FROM goneRuns WHERE player = $id;
        UPDATE imported SET replay = '' WHERE score IN (SELECT id FROM scores WHERE player = $id);
        UPDATE players SET country = '', countryFrom = 2 WHERE id = $id;
        UPDATE deletions SET name = '', done = 1 WHERE player = $id;
        """, ("$id", player));
}
