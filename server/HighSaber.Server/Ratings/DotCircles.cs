using Parser.Map.Difficulty.V3.Grid;

namespace HighSaber.Server.Ratings;

/// <summary>
/// Dot circles: quick dots that go round. They are easy to hit well and take little skill, so the ratings get only two for each full
/// turn. The score and the number of notes on the page still count all.
/// </summary>
public static class DotCircles
{
    const double Close = 0.25, Together = 0.002;
    const int Fewest = 6, CountAs = 2;

    /// <summary>The notes that count, in the order they came. The same list when there are no dot circles.</summary>
    public static List<Note> Thin(List<Note> notes)
    {
        HashSet<Note>? gone = null;
        var all = notes.Where(n => n.Color is 0 or 1).OrderBy(n => n.Seconds).ToList();
        for (int from = 0, to; from < all.Count; from = to)
        {
            bool dot = all[from].CutDirection == (int)Note.Direction.Any;
            for (to = from + 1; dot && to < all.Count && all[to].CutDirection == (int)Note.Direction.Any && all[to].Seconds - all[to - 1].Seconds <= Close; to++) { }
            if (!dot || to - from < Fewest) continue;
            var run = all.GetRange(from, to - from);
            int turns = Turns(run);
            if (turns == 0) continue;
            gone ??= new(ReferenceEqualityComparer.Instance);
            int keep = Math.Min(run.Count, turns * CountAs);
            var kept = Enumerable.Range(0, keep).Select(i => i * run.Count / keep).ToHashSet();
            for (int i = 0; i < run.Count; i++) if (!kept.Contains(i)) gone.Add(run[i]);
        }
        return gone == null ? notes : [.. notes.Where(n => !gone.Contains(n))];
    }

    /// <summary>How often the run goes round its middle, counting three quarters of a turn as one. 0 when it doesn't.</summary>
    static int Turns(List<Note> run)
    {
        var cells = run.Select(n => (X: (double)n.x, Y: (double)n.y)).Distinct().ToList();
        if (cells.Count < 4) return 0;
        double x = cells.Average(c => c.X), y = cells.Average(c => c.Y);
        // All at once: a ring of them
        if (run[^1].Seconds - run[0].Seconds <= Together) return cells.Count >= Fewest ? 1 : 0;
        double gone = 0, last = double.NaN;
        foreach (var n in run)
        {
            double angle = Math.Atan2(n.y - y, n.x - x);
            if (!double.IsNaN(last)) gone += Math.IEEERemainder(angle - last, 2 * Math.PI);
            last = angle;
        }
        // To and fro cancels out, so a stream of dots isn't a circle
        double full = Math.Abs(gone) / (2 * Math.PI);
        return full >= 0.74 ? Math.Max(1, (int)Math.Round(full)) : 0;
    }
}
