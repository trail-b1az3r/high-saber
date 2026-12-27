using HighSaber.Server.Data;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Community;

public sealed record RankedBest(long Difficulty, long Player, double Pp, double Accuracy, int Score, ScorePp Parts);

/// <summary>From: whose map this is when it was lent to the eye, else null.</summary>
public sealed record EyeDot(long Difficulty, long? From);
public sealed record Eye(long Player, List<EyeDot> Dots);

/// <summary>THE ALL SEEING EYE. Nobody joins or leaves it: rank admins, admins, the owner and holders of a special badge are in it. It holds no maps against other clans.</summary>
public static class Eyes
{
    public const string Tag = "EYES", Name = "THE ALL SEEING EYE", Color = "#9b4dff";
    /// <summary>How many maps it takes to draw an eye.</summary>
    public const int Dots = 12;

    public static bool IsIn(Player p) => p.Badge?.Kind is "owner" or "pcvr" || p.Roles is { Admin: true } or { Ranker: true };

    public static List<Player> Members(Store store) => store.Players().Where(IsIn).ToList();

    /// <summary>A member holds the maps where they are first. Who has too few for an eye is lent some by members who hold more, each map lent once.</summary>
    public static List<Eye> Form(IEnumerable<long> members, IEnumerable<RankedBest> bests)
    {
        var first = bests.GroupBy(b => b.Difficulty).Select(g => g.First()).ToLookup(b => b.Player, b => b.Difficulty);
        var held = members.Select(m => (Player: m, Maps: first[m].ToList())).OrderByDescending(m => m.Maps.Count).ThenBy(m => m.Player).ToList();
        var spare = held.ToDictionary(m => m.Player, m => new Queue<long>(m.Maps));
        return held.Select(m =>
        {
            var dots = m.Maps.Select(d => new EyeDot(d, null)).ToList();
            foreach (var donor in held.Where(o => o.Maps.Count > m.Maps.Count))
                while (dots.Count < Dots && spare[donor.Player].TryDequeue(out long lent)) dots.Add(new(lent, donor.Player));
            return new Eye(m.Player, dots);
        }).Where(e => e.Dots.Count > 0).ToList();
    }

    /// <summary>The skills of a group: its best score on each map, as if one player had set them all.</summary>
    public static Skills SkillsOf(IReadOnlySet<long> members, IEnumerable<RankedBest> bests) =>
        Skills.Of(bests.Where(b => members.Contains(b.Player)).GroupBy(b => b.Difficulty).Select(g => g.First()).OrderByDescending(b => b.Pp).Select(b => b.Parts));
}
