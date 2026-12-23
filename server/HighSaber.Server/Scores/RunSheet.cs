using ReplayDecoder;

namespace HighSaber.Server.Scores;

/// <summary>Average points (of 115) and time dependence of one hand's cuts in some lanes.</summary>
public sealed record LaneCuts(int Count, double Average, double TimeDependence);

/// <summary>All good cuts of one hand that got so many of the 15 points for the centre. Timing is in seconds.</summary>
public sealed record PointCuts(int Count, double TimeDependence, double Timing);

/// <summary>Where and how a run was cut, from its replay. Places are rows of four from the bottom left; lanes and points are left hand, then right.</summary>
public sealed record RunSheet(int[] Counts, double[] Averages, LaneCuts[] Middle, LaneCuts[] Outer, LaneCuts[] Crossed, PointCuts[][] Points)
{
    sealed record Cut(int Hand, int Lane, int Row, int Score, int? Centre, double Dependence, double Timing);

    public static RunSheet Of(Replay replay)
    {
        var cuts = new List<Cut>();
        foreach (var note in replay.notes)
        {
            if (note.eventType != NoteEventType.good) continue;
            var at = note.noteParams;
            // Notes of Noodle Extensions can be anywhere, and some parts of chains and arcs have fixed points
            if (at.colorType is not (0 or 1) || !ScoringExtensions.ScoreDefinitions.TryGetValue(at.scoringType, out var rule)) continue;
            var (before, after, centre) = ReplayStatistic.CutScoresForNote(note, at.scoringType);
            bool whole = rule.accApplicable && rule.beforeCutApplicable && rule.afterCutApplicable;
            cuts.Add(new(at.colorType, at.lineIndex, at.noteLineLayer, whole ? before + after + centre : -1, rule.accApplicable ? centre : null, Math.Abs(note.noteCutInfo.cutNormal.z), Math.Abs(note.noteCutInfo.timeDeviation)));
        }
        var full = cuts.Where(c => c.Score >= 0).ToList();
        var places = Enumerable.Range(0, 12).Select(i => full.Where(c => c.Lane == i % 4 && c.Row == i / 4).ToList()).ToList();
        LaneCuts[] Lanes(Func<Cut, bool> which) => [.. new[] { 0, 1 }.Select(hand =>
        {
            var some = full.Where(c => c.Hand == hand && c.Lane is >= 0 and <= 3 && which(c)).ToList();
            return some.Count == 0 ? new LaneCuts(0, 0, 0) : new(some.Count, Math.Round(some.Average(c => c.Score), 2), Math.Round(some.Average(c => c.Dependence), 3));
        })];
        PointCuts[] Points(int hand) => [.. Enumerable.Range(0, 16).Select(p =>
        {
            var some = cuts.Where(c => c.Hand == hand && c.Centre == p).ToList();
            return some.Count == 0 ? new PointCuts(0, 0, 0) : new(some.Count, Math.Round(some.Average(c => c.Dependence), 3), Math.Round(some.Average(c => c.Timing), 4));
        })];
        return new([.. places.Select(p => p.Count)], [.. places.Select(p => p.Count == 0 ? 0 : Math.Round(p.Average(c => c.Score), 2))],
            Lanes(c => c.Lane is 1 or 2), Lanes(c => c.Lane is 0 or 3), Lanes(c => c.Hand == 0 ? c.Lane > 1 : c.Lane < 2), [Points(0), Points(1)]);
    }
}

/// <summary>Recordings name headsets and controllers the way their drivers do.</summary>
public static class Gear
{
    // From the most to the least particular
    static readonly (string Part, string Name)[] Headsets =
    [
        ("quest3s", "Quest 3S"), ("panther", "Quest 3S"), ("quest3", "Quest 3"), ("eureka", "Quest 3"), ("questpro", "Quest Pro"), ("seacliff", "Quest Pro"), ("quest2", "Quest 2"), ("hollywood", "Quest 2"), ("miramar", "Quest 2"),
        ("quest", "Quest"), ("rifts", "Rift S"), ("rift", "Rift"), ("index", "Valve Index"), ("vivepro2", "Vive Pro 2"), ("vivepro", "Vive Pro"), ("viveelite", "Vive XR Elite"), ("vivefocus", "Vive Focus"), ("cosmos", "Vive Cosmos"), ("vive", "Vive"),
        ("beyond", "Bigscreen Beyond"), ("reverb", "HP Reverb"), ("pico4", "Pico 4"), ("piconeo3", "Pico Neo 3"), ("pico", "Pico"), ("playstationvr2", "PlayStation VR2"), ("psvr2", "PlayStation VR2"),
    ];
    static readonly (string Part, string Name)[] Hands =
    [
        ("questpro", "Touch Pro"), ("touchpro", "Touch Pro"), ("touchplus", "Touch Plus"), ("quest3", "Touch Plus"), ("knuckles", "Index controllers"), ("index", "Index controllers"), ("vivetracker", "Vive trackers"), ("vive", "Vive wands"), ("miramar", "Touch"), ("touch", "Touch"),
        ("pico", "Pico controllers"), ("sense", "PlayStation Sense"),
    ];

    static string Find((string Part, string Name)[] names, string raw)
    {
        string plain = string.Concat(raw.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return names.FirstOrDefault(n => plain.Contains(n.Part, StringComparison.Ordinal)).Name ?? raw.Trim();
    }

    public static string Headset(string raw) => Find(Headsets, raw);
    /// <summary>Quest's own recordings only say "Oculus Touch", whichever these are.</summary>
    public static string Controllers(string raw) => Find(Hands, raw);
}
