using HighSaber.Server.Ratings;

namespace HighSaber.Server.Scores;

/// <summary>Pp of this kind in the player's total, and how strong the player is in it: the five shares add up to 1.</summary>
public sealed record Skill(double Pp, double Share);

public sealed record Skills(Skill Pass, Skill Acc, Skill Tech, Skill Stamina, Skill Reading)
{
    /// <summary>
    /// How a 95% score splits on the median of 48 ranked maps (the Calibrate tool prints it). Accuracy gives most pp on every map, so each kind is measured against
    /// this: a player with 20% everywhere has exactly the typical mix.
    /// </summary>
    static readonly double[] Typical = [0.068, 0.776, 0.063, 0.053, 0.037];

    /// <param name="best">The player's best score on each map, highest pp first.</param>
    public static Skills Of(IEnumerable<ScorePp> best)
    {
        var sums = new double[5];
        double weight = 1;
        foreach (var score in best)
        {
            double[] parts = [score.Pass, score.Acc, score.Tech, score.Stamina, score.Reading];
            for (int i = 0; i < 5; i++) sums[i] += parts[i] * weight;
            weight *= PpV1.Weight;
        }
        var strength = sums.Select((s, i) => s / Typical[i]).ToArray();
        double all = strength.Sum();
        Skill Make(int i) => new(sums[i], all > 0 ? strength[i] / all : 0);
        return new(Make(0), Make(1), Make(2), Make(3), Make(4));
    }
}

/// <summary>Into and Needed: experience in this level, and what the level takes.</summary>
public sealed record PlayerLevel(int Prestige, int Level, long Into, long Needed, long Xp);

/// <summary>Playing gives experience, good or bad, ranked or not. After level 50 a new prestige starts at level 1, ten times.</summary>
public static class Levels
{
    public const int PerPrestige = 50, MostPrestige = 10;

    /// <summary>About 120 for a finished map of 800 notes.</summary>
    public static long Xp(int baseScore, bool failed) => baseScore / 10000 + (failed ? 0 : 50);

    static long Cost(int level) => 90 + 10L * level;

    public static PlayerLevel Of(long xp)
    {
        long left = xp;
        int prestige = 0, level = 1;
        while (left >= Cost(level))
        {
            left -= Cost(level++);
            if (level > PerPrestige && prestige < MostPrestige) { level = 1; prestige++; }
        }
        return new(prestige, level, left, Cost(level), xp);
    }
}

/// <summary>Improved: it beat an older run that isn't here, because BeatLeader only has the best one.</summary>
public sealed record HistoryPlay(long SetAt, long Difficulty, double Pp, double Accuracy, bool Ranked, bool Improved = false, bool BeatLeader = false);

/// <summary>Day: days since 1970 in UTC. Pp: the player's total when it ended. The others count new best scores: the first on a map, or a better one. Those that BeatLeader ranks count as such, whether HighSaber ranks them or not. Rank: 0 when it wasn't written down.</summary>
public sealed record HistoryDay(long Day, double Pp, int Ranked, int RankedImproved, int Unranked, int UnrankedImproved, int BlRanked = 0, int BlRankedImproved = 0, int Rank = 0);

public static class PlayerHistory
{
    /// <param name="plays">Finished runs, oldest first.</param>
    public static List<HistoryDay> Of(IEnumerable<HistoryPlay> plays)
    {
        var best = new Dictionary<long, HistoryPlay>();
        var days = new List<HistoryDay>();
        foreach (var day in plays.GroupBy(p => p.SetAt / 86400))
        {
            int[] counts = new int[6];
            foreach (var play in day)
            {
                bool again = best.TryGetValue(play.Difficulty, out var old);
                if (again && (play.Pp, play.Accuracy).CompareTo((old!.Pp, old.Accuracy)) <= 0) continue;
                best[play.Difficulty] = play;
                counts[(play.BeatLeader ? 4 : play.Ranked ? 0 : 2) + (again || play.Improved ? 1 : 0)]++;
            }
            days.Add(new(day.Key, PpV1.PlayerTotal(best.Values.Select(b => b.Pp)), counts[0], counts[1], counts[2], counts[3], counts[4], counts[5]));
        }
        return days;
    }

    /// <summary>Puts the rank on each day. Days without plays have one too.</summary>
    public static List<HistoryDay> WithRanks(List<HistoryDay> days, IReadOnlyDictionary<long, int> ranks)
    {
        var played = days.ToDictionary(d => d.Day);
        var all = new List<HistoryDay>();
        double pp = 0;
        foreach (long day in played.Keys.Union(ranks.Keys).Order())
        {
            var made = played.GetValueOrDefault(day) ?? new(day, pp, 0, 0, 0, 0);
            pp = made.Pp;
            all.Add(made with { Rank = ranks.GetValueOrDefault(day) });
        }
        return all;
    }
}

/// <summary>One counted run. Xp: what it gives to the level. Failed runs only count for that.</summary>
public sealed record SkillPlay(long SetAt, long Difficulty, ScorePp Pp, long Xp, bool Failed, bool Improved = false);

/// <summary>How a player stood when a month ended, in UTC. Month: such as 2026-12. Fresh and Improved: new best scores of the month, on maps new to them and on others.</summary>
public sealed record SkillMonth(string Month, double Pp, Skills Skills, PlayerLevel Level, int Fresh, int Improved);

public static class SkillHistory
{
    /// <summary>Every month from the first run to now, also those without a run. All of it with the pp formula of today.</summary>
    /// <param name="plays">Oldest first.</param>
    public static List<SkillMonth> Of(IReadOnlyList<SkillPlay> plays, DateTimeOffset now)
    {
        var months = new List<SkillMonth>();
        if (plays.Count == 0) return months;
        var best = new Dictionary<long, ScorePp>();
        var first = DateTimeOffset.FromUnixTimeSeconds(plays[0].SetAt).UtcDateTime;
        long xp = 0;
        int at = 0;
        for (var month = new DateTime(first.Year, first.Month, 1, 0, 0, 0, DateTimeKind.Utc); month <= now.UtcDateTime; month = month.AddMonths(1))
        {
            long end = new DateTimeOffset(month.AddMonths(1)).ToUnixTimeSeconds();
            int fresh = 0, improved = 0;
            for (; at < plays.Count && plays[at].SetAt < end; at++)
            {
                var play = plays[at];
                xp += play.Xp;
                if (play.Failed) continue;
                bool again = best.TryGetValue(play.Difficulty, out var old);
                if (again && play.Pp.Total <= old!.Total) continue;
                best[play.Difficulty] = play.Pp;
                if (again || play.Improved) improved++;
                else fresh++;
            }
            var ordered = best.Values.Where(p => p.Total > 0).OrderByDescending(p => p.Total).ToList();
            months.Add(new($"{month:yyyy-MM}", PpV1.PlayerTotal(ordered.Select(p => p.Total)), Skills.Of(ordered), Levels.Of(xp), fresh, improved));
        }
        return months;
    }
}
