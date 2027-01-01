using System.Text.Json;
using HighSaber.Server.Community;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Data;

// Events and news posts that event managers made on the website
public sealed partial class Store
{
    void MakeEventTables()
    {
        Run("""
            -- Slug: the event's name in addresses, which never changes. Picture counts up with each new one, 0: none
            CREATE TABLE IF NOT EXISTS made (
                id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, slug TEXT NOT NULL, title TEXT NOT NULL, text TEXT NOT NULL, at INTEGER NOT NULL,
                maps TEXT NOT NULL, picture INTEGER NOT NULL DEFAULT 0, player INTEGER NOT NULL REFERENCES players(id));
            -- What maps that aren't ranked are worth in an event. No ratings: they can't be measured
            CREATE TABLE IF NOT EXISTS eventRatings (difficulty INTEGER PRIMARY KEY REFERENCES difficulties(id), maxScore INTEGER NOT NULL, ratings TEXT NOT NULL);
            """);
    }

    const string MadeColumns = "SELECT m.id, m.kind, m.slug, m.title, m.text, m.at, m.maps, m.picture, m.player, p.shown FROM made m JOIN players p ON p.id = m.player";
    static Made ReadMade(Microsoft.Data.Sqlite.SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5),
        JsonSerializer.Deserialize<List<MapRef>>(r.GetString(6))!, r.GetInt64(7), r.GetInt64(8), r.GetString(9));

    /// <summary>The newest first.</summary>
    public List<Made> AllMade(string kind) => List(MadeColumns + " WHERE m.kind = $kind ORDER BY m.at DESC, m.id DESC", ReadMade, ("$kind", kind));
    public Made? FindMade(long id) => List(MadeColumns + " WHERE m.id = $id", ReadMade, ("$id", id)).FirstOrDefault();

    public long AddMade(string kind, string slug, string title, string text, long at, List<MapRef> maps, long player)
    {
        long id = Number("INSERT INTO made (kind, slug, title, text, at, maps, player) VALUES ($kind, '', $title, $text, $at, $maps, $player) RETURNING id",
            ("$kind", kind), ("$title", title), ("$text", text), ("$at", at), ("$maps", JsonSerializer.Serialize(maps)), ("$player", player))!.Value;
        // With its number, two events can have the same title
        Run("UPDATE made SET slug = $slug WHERE id = $id", ("$slug", kind == Made.Event ? $"{slug}-{id}" : ""), ("$id", id));
        return id;
    }

    public void ChangeMade(long id, string title, string text, long at, List<MapRef> maps) => Run("UPDATE made SET title = $title, text = $text, at = $at, maps = $maps WHERE id = $id",
        ("$title", title), ("$text", text), ("$at", at), ("$maps", JsonSerializer.Serialize(maps)), ("$id", id));

    public void SetMadePicture(long id, long version) => Run("UPDATE made SET picture = $version WHERE id = $id", ("$version", version), ("$id", id));

    /// <summary>With it go the places and awards of its event.</summary>
    public void DeleteMade(long id) => Run("""
        DELETE FROM eventPlaces WHERE event = (SELECT slug FROM made WHERE id = $id AND kind = 'event');
        DELETE FROM endedEvents WHERE event = (SELECT slug FROM made WHERE id = $id AND kind = 'event');
        DELETE FROM made WHERE id = $id
        """, ("$id", id));

    public void SetEventRating(long difficulty, int maxScore, Dictionary<string, SpeedRating> ratings) => Run("INSERT OR REPLACE INTO eventRatings (difficulty, maxScore, ratings) VALUES ($id, $max, $ratings)",
        ("$id", difficulty), ("$max", maxScore), ("$ratings", JsonSerializer.Serialize(ratings)));

    /// <summary>Null when it hasn't been measured yet. Without ratings when it can't be.</summary>
    public (int MaxScore, Dictionary<string, SpeedRating> Ratings)? EventRatingOf(long difficulty) =>
        List("SELECT maxScore, ratings FROM eventRatings WHERE difficulty = $id", r => ((int, Dictionary<string, SpeedRating>)?)(r.GetInt32(0), JsonSerializer.Deserialize<Dictionary<string, SpeedRating>>(r.GetString(1))!), ("$id", difficulty)).FirstOrDefault();

    /// <summary>The runs that events hold now.</summary>
    public List<(long Id, long Difficulty, long SetAt, long PlayedAt, long Until)> Held() => List($"SELECT s.id, s.difficulty, s.setAt, s.playedAt, s.held FROM scores s WHERE NOT {Free}",
        r => (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4)));
    public void Hold(long score, long until) => Run("UPDATE scores SET held = $until WHERE id = $id", ("$id", score), ("$until", until));

    /// <summary>Every clear of one difficulty in this time, from players who can be seen.</summary>
    public List<(long Player, string Name, int BaseScore, int ReplayMaxScore, string Modifiers)> ClearsBetween(long difficulty, long from, long until) => List($"""
        SELECT s.player, p.shown, s.baseScore, s.replayMaxScore, s.modifiers FROM scores s JOIN players p ON p.id = s.player
            WHERE s.difficulty = $id AND s.failed = 0 AND s.rejected = 0 AND {During} AND s.player NOT IN {Hidden}
        """, r => (r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetString(4)), ("$id", difficulty), ("$from", from), ("$until", until));

    /// <summary>What to offer while somebody types: one difficulty of each song, those that begin with the words first.</summary>
    public (List<Difficulty> Maps, List<(long Id, string Name)> Players) Suggest(string words, int maps, int players)
    {
        string text = words.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        (string, object?)[] values = [("$begins", text + "%"), ("$word", "% " + text + "%"), ("$has", "%" + text + "%"), ("$maps", maps), ("$players", players)];
        string Place(string of) => $"CASE WHEN {of} LIKE $begins ESCAPE '\\' THEN 0 WHEN {of} LIKE $word ESCAPE '\\' THEN 1 WHEN {of} LIKE $has ESCAPE '\\' THEN 2 ELSE 3 END";
        // Ranked or played, as on the page of all maps
        var found = List($"""
            SELECT {DifficultyColumns} FROM (
                SELECT id, place, plays, ROW_NUMBER() OVER (PARTITION BY hash ORDER BY state NOT IN ('ranked', 'rated'), stars DESC, id) AS nth FROM (
                    SELECT x.id, x.hash, x.state, x.stars, {Place("x.songName")} AS place, (SELECT COUNT(*) FROM scores s JOIN difficulties o ON o.id = s.difficulty WHERE o.hash = x.hash AND s.failed = 0 AND s.rejected = 0) AS plays
                    FROM difficulties x WHERE (x.songName LIKE $has ESCAPE '\' OR x.song ->> 'Author' LIKE $has ESCAPE '\' OR x.song ->> 'Mapper' LIKE $has ESCAPE '\')) WHERE state IN ('ranked', 'rated') OR plays > 0
            ) f JOIN difficulties d ON d.id = f.id WHERE f.nth = 1 ORDER BY f.place, f.plays DESC, d.stars DESC, d.id LIMIT $maps
            """, ReadDifficulty, values);
        return (found, List($"SELECT id, shown FROM players WHERE id NOT IN (SELECT player FROM deletions) AND name LIKE $has ESCAPE '\\' AND id NOT IN {Hidden} ORDER BY {Place("name")}, id LIMIT $players", r => (r.GetInt64(0), r.GetString(1)), values));
    }
}
