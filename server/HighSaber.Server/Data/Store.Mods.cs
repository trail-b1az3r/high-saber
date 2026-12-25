namespace HighSaber.Server.Data;

/// <summary>A request to put a mod on Mods Before Sunday, as admins see it. State: "open", "approved" or "declined".</summary>
public sealed record ModRequest(long Id, string Name, string ModId, string Version, string Game, string Download, string Source, string Author, string About,
    string Contact, long At, string State, string? JudgeName, long Judged);

// Requests from mods.mbs. to put a mod on Mods Before Sunday's list. Approved ones are on it
public sealed partial class Store
{
    void MakeModTables()
    {
        Run("""
            -- address: who sent it, only to count how many each sends. contact: how to answer them, if they gave one
            CREATE TABLE IF NOT EXISTS modRequests (
                id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, modId TEXT NOT NULL, version TEXT NOT NULL, game TEXT NOT NULL, download TEXT NOT NULL,
                source TEXT NOT NULL, author TEXT NOT NULL, about TEXT NOT NULL, contact TEXT NOT NULL, address TEXT NOT NULL, at INTEGER NOT NULL,
                state TEXT NOT NULL DEFAULT 'open', judge INTEGER REFERENCES players(id), judged INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS modRequestsByState ON modRequests (state, at);
            """);
    }

    const string ModRequestColumns = """
        SELECT r.id, r.name, r.modId, r.version, r.game, r.download, r.source, r.author, r.about, r.contact, r.at, r.state, j.shown, r.judged
        FROM modRequests r LEFT JOIN players j ON j.id = r.judge
        """;
    static ModRequest ReadModRequest(Microsoft.Data.Sqlite.SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8), r.GetString(9), r.GetInt64(10), r.GetString(11), r.IsDBNull(12) ? null : r.GetString(12), r.GetInt64(13));

    public long AddModRequest(ModRequestWish wish, string address) => Number("""
        INSERT INTO modRequests (name, modId, version, game, download, source, author, about, contact, address, at)
        VALUES ($name, $id, $version, $game, $download, $source, $author, $about, $contact, $address, $at) RETURNING id
        """, ("$name", wish.Name), ("$id", wish.Id), ("$version", wish.Version), ("$game", wish.Game), ("$download", wish.Download), ("$source", wish.Source),
        ("$author", wish.Author), ("$about", wish.About), ("$contact", wish.Contact ?? ""), ("$address", address), ("$at", Now))!.Value;

    /// <summary>How many requests came from this address in the last day.</summary>
    public long ModRequestsFrom(string address) => Number("SELECT COUNT(*) FROM modRequests WHERE address = $address AND at > $since", ("$address", address), ("$since", Now - 24 * 3600)) ?? 0;

    public long OpenModRequests() => Number("SELECT COUNT(*) FROM modRequests WHERE state = 'open'") ?? 0;

    /// <summary>Whether this version of the mod for this game was asked for already and isn't declined.</summary>
    public bool HasModRequest(string id, string version, string game) =>
        Number("SELECT 1 FROM modRequests WHERE modId = $id AND version = $version AND game = $game AND state != 'declined'", ("$id", id), ("$version", version), ("$game", game)) != null;

    /// <summary>The newest first. Most: how many.</summary>
    public List<ModRequest> ModRequests(string state, int most = 200) =>
        List(ModRequestColumns + " WHERE r.state = $state ORDER BY " + (state == "open" ? "r.at" : "r.judged DESC") + " LIMIT $most", ReadModRequest, ("$state", state), ("$most", most));

    /// <summary>False when it isn't open any more.</summary>
    public bool JudgeModRequest(long id, bool approve, long judge) => Run("UPDATE modRequests SET state = $state, judge = $judge, judged = $at WHERE id = $id AND state = 'open'",
        ("$state", approve ? "approved" : "declined"), ("$judge", judge), ("$at", Now), ("$id", id)) == 1;

    /// <summary>Takes an approved mod off the list again.</summary>
    public bool WithdrawModRequest(long id, long judge) => Run("UPDATE modRequests SET state = 'declined', judge = $judge, judged = $at WHERE id = $id AND state = 'approved'",
        ("$judge", judge), ("$at", Now), ("$id", id)) == 1;
}
