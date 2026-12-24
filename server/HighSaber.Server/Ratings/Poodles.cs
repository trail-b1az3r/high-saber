using Parser.Map.Difficulty.V3.Grid;

namespace HighSaber.Server.Ratings;

/// <summary>
/// Poodles: notes of one hand so close behind each other that it can't swing at each of them. It only sweeps through, so however many
/// there are, the ratings get a few of them. The score and the number of notes on the page still count all.
/// </summary>
public static class Poodles
{
    /// <summary>What a whole poodle counts as.</summary>
    public const int Most = 5;
    /// <summary>
    /// Seconds from note to note at normal speed. Nobody swings one hand 22 times a second: a stream at 360 bpm has 83 ms here.
    /// </summary>
    const double Close = 0.045, Together = 0.002;
    /// <summary>Between two that count: a short poodle is a single swing, and a long one an easy to and fro.</summary>
    const double Apart = 0.25;

    /// <summary>The notes that count, in the order they came. The same list when there are no poodles.</summary>
    public static List<Note> Thin(List<Note> notes)
    {
        // What becomes of a note of a poodle: null when it doesn't count
        Dictionary<Note, Note?>? changed = null;
        foreach (var hand in notes.Where(n => n.Color is 0 or 1).GroupBy(n => n.Color))
        {
            var all = hand.OrderBy(n => n.Seconds).ToList();
            for (int from = 0, to; from < all.Count; from = to)
            {
                int moments = 1;
                for (to = from + 1; to < all.Count && all[to].Seconds - all[to - 1].Seconds <= Close; to++) if (all[to].Seconds - all[to - 1].Seconds > Together) moments++;
                // Fewer moments are a slider, a stack or an inline, however many notes are side by side in it
                if (moments <= Most) continue;
                changed ??= new(ReferenceEqualityComparer.Instance);
                double start = all[from].Seconds, step = Math.Max(Apart, (all[to - 1].Seconds - start) / (Most - 1));
                int kept = 0;
                for (int i = from; i < to; i++)
                {
                    bool counts = kept < Most && all[i].Seconds - start >= kept * step - Together;
                    // The arrows inside are more than anyone can follow, so it is chance which ones are left
                    changed[all[i]] = !counts ? null : kept++ == 0 ? all[i] : Dot(all[i]);
                }
            }
        }
        return changed == null ? notes : [.. notes.Select(n => changed.TryGetValue(n, out var now) ? now : n).OfType<Note>()];
    }

    static Note Dot(Note n) => new()
    {
        Beats = n.Beats, Seconds = n.Seconds, BpmTime = n.BpmTime, BpmChangeStartTime = n.BpmChangeStartTime, x = n.x, y = n.y, njs = n.njs, Color = n.Color, customData = n.customData, CutDirection = (int)Note.Direction.Any,
    };
}
