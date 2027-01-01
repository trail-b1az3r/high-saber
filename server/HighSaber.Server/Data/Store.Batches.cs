using System.Globalization;
using System.Text.Json;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Data;

/// <summary>Number: 1 for the first month that had one. From: when the one before began, in seconds. What was approved since then until Began is in it.</summary>
public sealed record MonthlyBatch(int Number, string Month, long From, long Began);
/// <summary>A song of a batch and its difficulties. Map: null while it waits to be rated.</summary>
public sealed record BatchSong(SongInfo Song, int Votes, List<BatchDifficulty> Difficulties);
public sealed record BatchDifficulty(string Mode, string Name, Difficulty? Map, int Players);

// The maps that were ranked together in a month
public sealed partial class Store
{
    /// <summary>Every monthly batch so far, oldest first. The first month written down is the one in which HighSaber began, before there were any.</summary>
    public List<MonthlyBatch> MonthlyBatches(Func<DateTime, long> began)
    {
        var months = List("SELECT month FROM filledBatches ORDER BY month", r => r.GetString(0)).Select(m => (Name: m, Began: began(DateTime.ParseExact(m, "yyyy-MM", CultureInfo.InvariantCulture)))).ToList();
        return [.. months.Skip(1).Select((m, i) => new MonthlyBatch(i + 1, m.Name, months[i].Began, m.Began))];
    }

    /// <summary>The songs approved from one moment until another, those most asked for first. What was ranked without an answer is in no batch.</summary>
    public List<BatchSong> BatchSongs(long from, long until)
    {
        var rows = List($"""
            SELECT {DifficultyColumns}, r.song AS asked, r.mode AS askedMode, r.name AS askedName, (SELECT COUNT(*) FROM votes v WHERE v.hash = r.hash) AS votes,
                (SELECT COUNT(DISTINCT s.player) FROM scores s WHERE s.difficulty = d.id AND s.rejected = 0 AND s.failed = 0) AS players
            FROM requests r LEFT JOIN difficulties d ON d.hash = r.hash AND d.mode = r.mode AND d.name = r.name
            WHERE r.state IN ('approved', 'done') AND r.judged >= $from AND r.judged < $until
            ORDER BY votes DESC, r.at, r.hash, r.mode <> 'Standard', r.mode, CASE r.name WHEN 'Easy' THEN 1 WHEN 'Normal' THEN 2 WHEN 'Hard' THEN 3 WHEN 'Expert' THEN 4 ELSE 5 END
            """, r => (Song: JsonSerializer.Deserialize<SongInfo>(r.GetString(r.GetOrdinal("asked")))!, Votes: r.GetInt32(r.GetOrdinal("votes")),
                One: new BatchDifficulty(r.GetString(r.GetOrdinal("askedMode")), r.GetString(r.GetOrdinal("askedName")), r.IsDBNull(0) ? null : ReadDifficulty(r), r.GetInt32(r.GetOrdinal("players")))),
            ("$from", from), ("$until", until));
        return [.. rows.GroupBy(r => r.Song.Hash).Select(g => new BatchSong(g.First().Song, g.First().Votes, [.. g.Select(r => r.One)]))];
    }

    /// <summary>Ranked maps that most players have played since then.</summary>
    public List<(Difficulty Map, int Players)> Trending(long since, int count) => List($"""
        SELECT {DifficultyColumns}, COUNT(DISTINCT s.player) AS players, COUNT(*) AS plays FROM difficulties d JOIN scores s ON s.difficulty = d.id
        WHERE s.rejected = 0 AND s.failed = 0 AND s.setAt >= $since AND d.state IN ('ranked', 'rated') AND s.player NOT IN {Hidden}
        GROUP BY d.id ORDER BY players DESC, plays DESC, MAX(s.setAt) DESC LIMIT $count
        """, r => (ReadDifficulty(r), r.GetInt32(r.GetOrdinal("players"))), ("$since", since), ("$count", count));
}
