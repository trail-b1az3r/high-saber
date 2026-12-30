using System.Globalization;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Scores;

/// <summary>Notes: about how many were cut well.</summary>
public sealed record RewindRun(long Id, long At, long Difficulty, string Hash, double Stars, bool Ranked, int Notes, double Accuracy, ScorePp Pp, bool Failed, bool FullCombo, double Metres, double Seconds, int Streak);
/// <summary>Deleted attempts of one hour on one map. Day: days since 1970 in UTC.</summary>
public sealed record GoneRuns(long Day, int Hour, long Difficulty, string Hash, int Runs, double Seconds, double Metres, int Notes);
public sealed record RewindMap(string Hash, string Mode, string Difficulty, SongInfo Song);

public sealed record RewindMonth(string Month, int Runs, double Seconds);
/// <summary>Ready: the newest first. Next: the month that is still going on, and when it is over.</summary>
public sealed record RewindMonths(List<RewindMonth> Ready, RewindMonth Next, long NextAt);

public sealed record RewindSong(string Hash, string Mode, string Difficulty, string Name, string Author, string Mapper, string Cover, int Runs, double Seconds);
public sealed record RewindName(string Name, int Runs, double Seconds);
public sealed record RewindPlay(long Id, string Hash, string Mode, string Difficulty, string Name, string Author, string Cover, double Stars, double Accuracy, double Pp, bool Replay);
/// <summary>Days: the total when each day of the month ended.</summary>
public sealed record RewindPp(double Before, double After, List<double> Days, int NewMaps, int Improved);
/// <summary>Null where no rank was written down.</summary>
public sealed record RewindRank(int? Before, int? After, int? Best);
/// <summary>Whole: they were counted for all of the month. By: only for the player.</summary>
public sealed record RewindReplays(int Watched, bool Whole, List<RewindWatched>? By);
public sealed record RewindWatched(long Id, string Name, Look? Look, int Times);

/// <summary>
/// One month of a player. Private: attempts that only the player sees are counted in it. Days: seconds played on each. Hours: seconds by the hour, on the player's own clock and only for them.
/// Genres share a map's time when it has more than one; Tagged is the share of the time that has any.
/// </summary>
public sealed record Rewind(long Player, string Name, Look? Look, string Month, bool Private, double Seconds, double SecondsBefore, int Runs, int Finished, List<double> Days, int ActiveDays, int Streak, List<double>? Hours,
    int SongCount, int NewSongs, List<RewindSong> Songs, List<RewindName> Artists, List<RewindName> Mappers, List<RewindName> Genres, double Tagged, RewindSong? Again,
    RewindPp Pp, RewindRank Rank, RewindPlay? Best, RewindPlay? Accurate, RewindPlay? Hardest, double Metres, double Kcal, int Notes, int FullCombos, int Perfect, Skills? Skills, RewindReplays Replays, int? Place, int Players);

/// <summary>HighSaber Rewind: a player's month, once it is over. Months are in UTC. It is worked out when somebody looks, so runs that arrive late are in it too.</summary>
public sealed class Rewinds(Store store, TimeProvider time)
{
    const int Listed = 5;
    /// <summary>With fewer players than this a place says nothing.</summary>
    const int FewestPlayers = 5;

    public static string Name(DateTime month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    static DateTime? Read(string month) => DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
    static long Unix(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();
    DateTime Now => time.GetUtcNow().UtcDateTime;
    DateTime ThisMonth => new(Now.Year, Now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <param name="own">The player is asking, and may see their private attempts.</param>
    public RewindMonths Months(long player, bool own)
    {
        var all = store.RewindRuns(player, own).Select(r => (r.At, Runs: 1, r.Seconds)).Concat(own ? store.GoneRunsOf(player).Select(g => (At: g.Day * 86400, g.Runs, g.Seconds)) : [])
            .GroupBy(r => Name(DateTimeOffset.FromUnixTimeSeconds(r.At).UtcDateTime)).Select(g => new RewindMonth(g.Key, g.Sum(r => r.Runs), g.Sum(r => r.Seconds))).ToList();
        string next = Name(ThisMonth);
        return new([.. all.Where(m => string.CompareOrdinal(m.Month, next) < 0).OrderByDescending(m => m.Month, StringComparer.Ordinal)], all.FirstOrDefault(m => m.Month == next) ?? new(next, 0, 0), Unix(ThisMonth.AddMonths(1)));
    }

    /// <summary>Null when that month isn't over yet, or nothing was played in it.</summary>
    /// <param name="zone">The player's time zone, for the hours.</param>
    public Rewind? Of(Player player, string month, bool own, string? zone = null)
    {
        if (Read(month) is not { } start || start >= ThisMonth) return null;
        long from = Unix(start), until = Unix(start.AddMonths(1)), before = Unix(start.AddMonths(-1)), firstDay = from / 86400;
        int length = (int)((until - from) / 86400);
        var all = store.RewindRuns(player.Id, own);
        var gone = own ? store.GoneRunsOf(player.Id) : [];
        var runs = all.Where(r => r.At >= from && r.At < until).ToList();
        var lost = gone.Where(g => g.Day >= firstDay && g.Day < firstDay + length).ToList();
        if (runs.Count + lost.Count == 0) return null;

        // Everything that only needs to know what was played when, deleted attempts included
        var times = runs.Select(r => (r.At, r.Difficulty, r.Hash, Runs: 1, r.Seconds)).Concat(lost.Select(g => (At: g.Day * 86400 + g.Hour * 3600, g.Difficulty, g.Hash, g.Runs, g.Seconds))).ToList();
        var days = new double[length];
        var played = new bool[length];
        foreach (var t in times) { long day = (t.At - from) / 86400; days[day] += t.Seconds; played[day] = true; }
        int streak = 0, row = 0;
        foreach (bool on in played) streak = Math.Max(streak, row = on ? row + 1 : 0);

        var maps = store.RewindMaps(times.Select(t => t.Difficulty).Distinct());
        RewindSong Song(long difficulty, int count, double seconds)
        {
            var map = maps[difficulty];
            return new(map.Hash, map.Mode, map.Difficulty, map.Song.Name, map.Song.Author, map.Song.Mapper, map.Song.Cover, count, seconds);
        }
        // A song's page is that of the difficulty played most
        var songs = times.GroupBy(t => t.Hash).Select(g => Song(g.GroupBy(t => t.Difficulty).OrderByDescending(d => d.Sum(t => t.Runs)).ThenBy(d => d.Key).First().Key, g.Sum(t => t.Runs), g.Sum(t => t.Seconds)))
            .OrderByDescending(s => s.Seconds).ThenByDescending(s => s.Runs).ThenBy(s => s.Hash, StringComparer.Ordinal).ToList();
        List<RewindName> Named(Func<RewindSong, string> name) => [.. songs.Where(s => !string.IsNullOrWhiteSpace(name(s))).GroupBy(s => name(s).Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new RewindName(g.First() is var s ? name(s).Trim() : "", g.Sum(s => s.Runs), g.Sum(s => s.Seconds))).OrderByDescending(n => n.Seconds).ThenBy(n => n.Name, StringComparer.Ordinal).Take(Listed)];
        var again = times.GroupBy(t => t.Difficulty).Select(g => (g.Key, Runs: g.Sum(t => t.Runs), Seconds: g.Sum(t => t.Seconds))).OrderByDescending(g => g.Runs).ThenByDescending(g => g.Seconds).First();
        var known = all.Where(r => r.At < from).Select(r => r.Hash).Concat(gone.Where(g => g.Day < firstDay).Select(g => g.Hash)).ToHashSet();

        double seconds = times.Sum(t => t.Seconds);
        var tags = store.GenresOf(songs.Select(s => s.Hash));
        var genres = new Dictionary<string, (int Runs, double Seconds)>();
        double tagged = 0;
        foreach (var song in songs)
        {
            string[] names = GameSongs.Is(song.Hash) ? [Genres.Game] : [.. tags.GetValueOrDefault(song.Hash, []).Select(Genres.NameOf).OfType<string>().Distinct()];
            if (names.Length > 0) tagged += song.Seconds;
            foreach (string name in names) { var old = genres.GetValueOrDefault(name); genres[name] = (old.Runs + song.Runs, old.Seconds + song.Seconds / names.Length); }
        }

        var finished = runs.Where(r => !r.Failed).ToList();
        RewindPlay? Play(RewindRun? run) => run == null ? null : maps[run.Difficulty] is var map
            ? new(run.Id, map.Hash, map.Mode, map.Difficulty, map.Song.Name, map.Song.Author, map.Song.Cover, run.Stars, run.Accuracy, run.Pp.Total, store.HasReplay(run.Id)) : null;
        var hours = own ? HoursOf(times.Select(t => (t.At, t.Seconds)), zone) : null;
        var ranks = store.RankDays(player.Id);
        int? RankOn(Func<long, bool> day) => ranks.Where(r => day(r.Key)).OrderByDescending(r => r.Key).Select(r => (int?)r.Value).FirstOrDefault();
        var inMonth = ranks.Where(r => r.Key >= firstDay && r.Key < firstDay + length).ToList();
        double metres = runs.Sum(r => r.Metres) + lost.Sum(g => g.Metres);
        var ranked = finished.Where(r => r.Pp.Total > 0).GroupBy(r => r.Difficulty).Select(g => g.MaxBy(r => r.Pp.Total)!.Pp).OrderByDescending(p => p.Total).ToList();
        var everybody = store.FinishedBetween(from, until);
        int mine = everybody.GetValueOrDefault(player.Id);
        var watched = own ? store.WatchedBy(month, player.Id) : null;
        var looks = watched is { Count: > 0 } ? store.Looks() : [];
        long since = store.WatchesSince;
        return new(player.Id, player.Name, player.Look, month, own && (lost.Count > 0 || runs.Any(r => r.Failed)), seconds,
            all.Where(r => r.At >= before && r.At < from).Sum(r => r.Seconds) + gone.Where(g => g.Day >= before / 86400 && g.Day < firstDay).Sum(g => g.Seconds),
            times.Sum(t => t.Runs), finished.Count, [.. days], played.Count(p => p), streak, hours,
            songs.Count, songs.Count(s => !known.Contains(s.Hash)), [.. songs.Take(Listed)], Named(s => s.Author), Named(s => s.Mapper),
            [.. genres.Select(g => new RewindName(g.Key, g.Value.Runs, g.Value.Seconds)).OrderByDescending(g => g.Seconds).ThenBy(g => g.Name, StringComparer.Ordinal)], seconds > 0 ? tagged / seconds : 0,
            again.Runs > 2 ? Song(again.Key, again.Runs, again.Seconds) : null,
            PpOf(all, from, length), new(RankOn(d => d < firstDay), inMonth.Count > 0 ? RankOn(d => d >= firstDay && d < firstDay + length) : null, inMonth.Count > 0 ? inMonth.Min(r => r.Value) : null),
            Play(finished.Where(r => r.Pp.Total > 0).MaxBy(r => r.Pp.Total)), Play(finished.MaxBy(r => r.Accuracy)), Play(finished.Where(r => r.Stars > 0).MaxBy(r => r.Stars)),
            metres, Movement.KcalOf(metres, seconds), runs.Sum(r => r.Notes) + lost.Sum(g => g.Notes), finished.Count(r => r.FullCombo), runs.Max(r => (int?)r.Streak) ?? 0,
            ranked.Count > 0 ? Skills.Of(ranked) : null,
            new(until > since ? store.WatchedIn(month, player.Id) : 0, from >= since, until > since ? watched?.Select(w => new RewindWatched(w.Player, w.Name, looks.GetValueOrDefault(w.Player), w.Times)).ToList() : null),
            mine > 0 && everybody.Count >= FewestPlayers ? everybody.Values.Count(n => n > mine) + 1 : null, everybody.Count);
    }

    static List<double> HoursOf(IEnumerable<(long At, double Seconds)> times, string? zone)
    {
        if (zone == null || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var clock)) clock = TimeZoneInfo.Utc;
        var hours = new double[24];
        foreach (var (at, seconds) in times) hours[TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(at), clock).Hour] += seconds;
        return [.. hours];
    }

    /// <summary>With the pp formula of today, like the graph on the profile.</summary>
    static RewindPp PpOf(List<RewindRun> all, long from, int length)
    {
        var best = new Dictionary<long, double>();
        int at = 0, fresh = 0, improved = 0;
        void Until(long end, bool count)
        {
            for (; at < all.Count && all[at].At < end; at++)
            {
                if (all[at] is not { Failed: false, Pp.Total: > 0 and var pp } run) continue;
                bool again = best.TryGetValue(run.Difficulty, out double old);
                if (again && pp <= old) continue;
                best[run.Difficulty] = pp;
                if (count) { if (again) improved++; else fresh++; }
            }
        }
        Until(from, false);
        double before = PpV1.PlayerTotal(best.Values), total = before;
        var days = new List<double>();
        for (int day = 1; day <= length; day++)
        {
            int changes = fresh + improved;
            Until(from + day * 86400L, true);
            if (fresh + improved != changes) total = PpV1.PlayerTotal(best.Values);
            days.Add(total);
        }
        return new(before, total, days, fresh, improved);
    }
}

/// <summary>The genres mappers can choose on BeatSaver. Its other tags are about how a map plays.</summary>
public static class Genres
{
    /// <summary>What came with the game or was bought in it has no tags.</summary>
    public const string Game = "Beat Saber's own songs";

    static readonly Dictionary<string, string> Known = new()
    {
        ["alternative"] = "Alternative", ["ambient"] = "Ambient", ["anime"] = "Anime", ["classical-orchestral"] = "Classical", ["comedy-meme"] = "Comedy and memes", ["dance"] = "Dance", ["drum-and-bass"] = "Drum and bass",
        ["dubstep"] = "Dubstep", ["electronic"] = "Electronic", ["folk-acoustic"] = "Folk and acoustic", ["funk-disco"] = "Funk and disco", ["hardcore"] = "Hardcore", ["hip-hop-rap"] = "Hip hop", ["holiday"] = "Holiday", ["house"] = "House",
        ["indie"] = "Indie", ["instrumental"] = "Instrumental", ["j-pop"] = "J-pop", ["j-rock"] = "J-rock", ["jazz"] = "Jazz", ["k-pop"] = "K-pop", ["kids-family"] = "Kids and family", ["metal"] = "Metal", ["nightcore"] = "Nightcore",
        ["pop"] = "Pop", ["punk"] = "Punk", ["rb"] = "R&B", ["rock"] = "Rock", ["soul"] = "Soul", ["speedcore"] = "Speedcore", ["swing"] = "Swing", ["techno"] = "Techno", ["trance"] = "Trance", ["tv-movie-soundtrack"] = "TV and film",
        ["video-game-soundtrack"] = "Video games", ["vocaloid"] = "Vocaloid",
    };
    public static string? NameOf(string tag) => Known.GetValueOrDefault(tag);
}

/// <summary>Asks BeatSaver for the genres of the maps that were played, 50 at a time, and again after two months: mappers can change them.</summary>
public sealed class GenreFinder(Store store, IMapSource maps, TimeProvider time, ILogger<GenreFinder> log) : BackgroundService
{
    public const int Together = 50;
    static readonly TimeSpan Pause = TimeSpan.FromSeconds(3), Look = TimeSpan.FromMinutes(20), Old = TimeSpan.FromDays(60);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        // Starting is busy enough
        await Task.Delay(TimeSpan.FromMinutes(1), stopping);
        while (!stopping.IsCancellationRequested)
        {
            bool more = false;
            try { more = await FindAsync(stopping); }
            catch (Exception e) when (!stopping.IsCancellationRequested) { log.LogWarning("The genres of maps come later: {Reason}", e.Message); }
            await Task.Delay(more ? Pause : Look, stopping);
        }
    }

    /// <summary>True when there may be more to ask for.</summary>
    public async Task<bool> FindAsync(CancellationToken cancel)
    {
        long now = time.GetUtcNow().ToUnixTimeSeconds();
        var hashes = store.WithoutGenres(now - (long)Old.TotalSeconds, Together);
        if (hashes.Count == 0 || await maps.GetTagsAsync(hashes, cancel) is not { } tags) return false;
        foreach (string hash in hashes) store.SaveGenres(hash, tags.GetValueOrDefault(hash.ToLowerInvariant(), []).Where(t => Genres.NameOf(t) != null), now);
        return hashes.Count == Together;
    }
}
