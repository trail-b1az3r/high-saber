namespace HighSaber.Server.Data;

// Players' own email addresses, to sign in with and to reset a password. Nobody else ever sees them
public sealed partial class Store
{
    void MakeEmailTables()
    {
        Run("CREATE TABLE IF NOT EXISTS emails (player INTEGER PRIMARY KEY REFERENCES players(id), address TEXT NOT NULL COLLATE NOCASE UNIQUE, at INTEGER NOT NULL)");
        // Links that were mailed. Address: the one to confirm, or empty for a new password. Only the hash of what is in the link
        Run("CREATE TABLE IF NOT EXISTS emailLinks (hash TEXT PRIMARY KEY, player INTEGER NOT NULL REFERENCES players(id), address TEXT NOT NULL, until INTEGER NOT NULL)");
    }

    public string? EmailOf(long player) => List("SELECT address FROM emails WHERE player = $id", r => r.GetString(0), ("$id", player)).FirstOrDefault();
    /// <summary>Whose confirmed address this is. Nobody's when they deleted their account.</summary>
    public long? PlayerOfEmail(string address) => Number("SELECT player FROM emails WHERE address = $address AND player NOT IN (SELECT player FROM deletions)", ("$address", address));
    /// <summary>False when somebody else has the address.</summary>
    public bool SetEmail(long player, string address)
    {
        if (Number("SELECT player FROM emails WHERE address = $address", ("$address", address)) is { } whose && whose != player) return false;
        Run("INSERT OR REPLACE INTO emails (player, address, at) VALUES ($id, $address, $now)", ("$id", player), ("$address", address), ("$now", Now));
        return true;
    }
    public void RemoveEmail(long player) => RunTogether("DELETE FROM emails WHERE player = $id; DELETE FROM emailLinks WHERE player = $id;", ("$id", player));

    /// <summary>A newer link takes the place of an older one of the same kind.</summary>
    public void AddEmailLink(string hash, long player, string address, long until) => RunTogether("""
        DELETE FROM emailLinks WHERE until < $now OR (player = $id AND (address = '') = ($address = ''));
        INSERT INTO emailLinks (hash, player, address, until) VALUES ($hash, $id, $address, $until);
        """, ("$hash", hash), ("$id", player), ("$address", address), ("$until", until), ("$now", Now));
    /// <summary>Whom a link is for. It works once.</summary>
    public (long Player, string Address)? TakeEmailLink(string hash, bool confirms) => List("DELETE FROM emailLinks WHERE hash = $hash AND until > $now AND (address != '') = $confirms AND player NOT IN (SELECT player FROM deletions) RETURNING player, address",
        r => ((long, string)?)(r.GetInt64(0), r.GetString(1)), ("$hash", hash), ("$now", Now), ("$confirms", confirms ? 1 : 0)).FirstOrDefault();
    public void ForgetEmailLinks(long player) => Run("DELETE FROM emailLinks WHERE player = $id", ("$id", player));

    public const double EmailAbove = 5000;
    public bool MayHaveEmail(long player) => !IsLeaving(player) && (PpOf(player) > EmailAbove || BadgeOf(player)?.Kind == "owner" || AllRoles().GetValueOrDefault(player)?.Admin == true);
}
