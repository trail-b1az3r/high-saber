using ReplayDecoder;

namespace HighSaber.Server.Coach;

/// <summary>Ayva's skill to see a replay: the whole run in one picture, and the swings around the moments that cost the most in another.</summary>
public static class ReplayPictures
{
    public sealed record Picture(string Caption, byte[] Png);

    const int Background = 0x120B1A, Panel = 0x241833, Lines = 0x4A3860, Words = 0xFFFFFF, Quiet = 0xB9A6CC, Left = 0xFF4D5E, Right = 0x4DA6FF, Good = 0x6BE38A, Wrong = 0xFFD24D;
    const int Moments = 3, Before = 3, After = 1;
    static readonly (int X, int Y)[] Arrows = [(0, 1), (0, -1), (-1, 0), (1, 0), (-1, 1), (1, 1), (-1, -1), (1, -1)];

    public static List<Picture> Draw(Replay replay, CoachReport report)
    {
        var pictures = new List<Picture> { new("The whole run. The line is the accuracy so far. Ticks below are mistakes: red for the left saber, blue for the right."
            + (report.Music == null ? "" : " Letters on top are parts of the song. The same letter is the same music again."), Run(replay, report)) };
        if (Swings(replay, report) is { } swings)
        {
            pictures.Add(new("One row for each moment, seen from the player's eyes. Each panel is one note of that saber, in order. The block shows where the note was, its white arrow the direction to cut. "
                + "The thick line is the path of the saber's tip through that note, from dark to bright. It should cross the block along the white arrow.", swings));
        }
        return pictures;
    }

    static int Color(string saber) => saber == "left" ? Left : Right;

    static byte[] Run(Replay replay, CoachReport report)
    {
        const int Width = 896, Height = 384, X = 64, Y = 44, W = Width - X - 16, H = 236;
        var picture = new Drawing(Width, Height, Background);
        var graph = report.AccuracyGraph;
        double end = Math.Max(1, replay.notes.Select(n => (double)n.eventTime).Where(double.IsFinite).DefaultIfEmpty(1).Max());
        double At(double time) => X + Math.Clamp(time / end, 0, 1) * W;
        picture.Box(X, Y, W, H, Panel);
        foreach (var part in report.Music?.Parts ?? [])
        {
            double from = At(part.From), to = At(part.To);
            if (part.Name[0] % 2 == 0) picture.Box(from, Y, to - from, H, 0x33234A);
            if (to - from > 14) picture.Text((from + to) / 2 - 5, Y - 24, part.Name, 2, Quiet);
        }
        // The first notes swing the average wildly
        double low = Math.Floor(Math.Clamp(graph.Skip(graph.Length / 10).Where(v => v > 0).DefaultIfEmpty(0.9).Min() - 0.01, 0, 0.98) * 50) / 50;
        foreach (double share in new[] { 0, 0.5, 1 })
        {
            double y = Y + H * (1 - share);
            picture.Line(X, y, X + W, y, 1, Lines);
            picture.Text(4, y - 7, $"{(low + (1 - low) * share) * 100:0}%", 2, Quiet);
        }
        double Level(double accuracy) => Y + H * (1 - Math.Clamp((accuracy - low) / (1 - low), 0, 1));
        for (int i = 1 + graph.Length / 20; i < graph.Length; i++)
        {
            if (graph[i - 1] > 0 && graph[i] > 0) picture.Line(X + W * (i - 1.0) / (graph.Length - 1), Level(graph[i - 1]), X + W * (double)i / (graph.Length - 1), Level(graph[i]), 3, Words);
        }
        foreach (var (saber, y) in new[] { ("left", Y + H + 12), ("right", Y + H + 42) })
        {
            picture.Text(4, y + 5, saber == "left" ? "LEFT" : "RIGHT", 2, Color(saber));
            picture.Box(X, y, W, 24, Panel);
            foreach (var m in report.Mistakes.Where(m => m.Saber == saber)) picture.Box(At(m.Time) - 1.5, y, 3, 24, Color(saber));
        }
        foreach (double share in new[] { 0, 0.25, 0.5, 0.75, 1 })
        {
            string clock = CoachFindings.Clock((float)(end * share));
            picture.Text(Math.Clamp(X + W * share - Drawing.TextWidth(clock, 2) / 2.0, X, Width - 4 - Drawing.TextWidth(clock, 2)), Height - 20, clock, 2, Quiet);
        }
        return picture.Png();
    }

    static byte[]? Swings(Replay replay, CoachReport report)
    {
        if (!report.Detailed || replay.frames.Count < 2) return null;
        var notes = replay.notes.Where(n => n.eventType != NoteEventType.bomb && float.IsFinite(n.eventTime)).Select(n => (Event: n, Note: new NoteParams(n.noteID, n.eventType)))
            .Where(n => n.Note.colorType is 0 or 1).OrderBy(n => n.Event.eventTime).ToList();
        var chosen = Choose(notes, report.Mistakes);
        if (chosen.Count == 0) return null;

        const int Size = 176, Gap = 4, Row = Size + 48;
        var picture = new Drawing((Before + 1 + After) * (Size + Gap) - Gap, chosen.Count * Row, Background);
        for (int row = 0; row < chosen.Count; row++)
        {
            var (time, color) = chosen[row];
            var hand = notes.Where(n => n.Note.colorType == color).ToList();
            int at = hand.FindIndex(n => n.Event.eventTime == time), top = row * Row;
            string saber = CoachReport.SaberName(color);
            picture.Text(4, top + 8, $"{CoachFindings.Clock(time)} {saber} SABER", 2, Color(saber));
            for (int step = -Before; step <= After; step++)
            {
                double x = (step + Before) * (Size + Gap), y = top + 28;
                picture.Box(x, y, Size, Size, step == 0 ? 0x3A2A1E : Panel);
                if (at + step < 0 || at + step >= hand.Count) continue;
                var (note, block) = hand[at + step];
                Cut(picture, replay.frames, note, block, x + Size / 2.0, y, color);
                (string result, int shade) = note.eventType switch
                {
                    NoteEventType.good => ($"{ReplayStatistic.ScoreForNote(note, block.scoringType)}", Good), NoteEventType.miss => ("MISS", Wrong), _ => ("BAD CUT", Wrong),
                };
                picture.Box(x + 2, y + Size - 24, Drawing.TextWidth(result, 2) + 8, 22, Background);
                picture.Text(x + 6, y + Size - 20, result, 2, shade);
            }
        }
        return picture.Png();
    }

    /// <summary>The mistakes with the most others close by, or the weakest cuts of a run without any.</summary>
    internal static List<(float Time, int Color)> Choose(List<(NoteEvent Event, NoteParams Note)> notes, List<Mistake> mistakes)
    {
        var ranked = mistakes.Count > 0
            ? mistakes.OrderByDescending(m => mistakes.Count(o => Math.Abs(o.Time - m.Time) < 3)).ThenBy(m => m.Time).Select(m => (m.Time, m.Saber == "left" ? 0 : 1))
            : notes.Where(n => n.Event.eventType == NoteEventType.good && n.Event.noteCutInfo != null && n.Note.scoringType is ScoringType.Default or ScoringType.NoScore or ScoringType.Normal)
                .OrderBy(n => ReplayStatistic.ScoreForNote(n.Event, n.Note.scoringType)).ThenBy(n => n.Event.eventTime).Select(n => (n.Event.eventTime, n.Note.colorType));
        var chosen = new List<(float Time, int Color)>();
        foreach (var moment in ranked)
        {
            if (chosen.Count == Moments) break;
            if (chosen.All(c => Math.Abs(c.Time - moment.Item1) >= 3)) chosen.Add(moment);
        }
        return [.. chosen.OrderBy(c => c.Time)];
    }

    static void Cut(Drawing picture, List<Frame> frames, NoteEvent note, NoteParams block, double middle, double top, int color)
    {
        // Metres, from knee height to above the head
        const double Scale = 72, Floor = 0.2;
        const int Size = 176, Steps = 12;
        double X(double metres) => middle + metres * Scale;
        double Y(double metres) => top + Size - (metres - Floor) * Scale;
        for (int lane = -2; lane <= 2; lane++) picture.Line(X(lane * 0.6), Y(2.3), X(lane * 0.6), Y(0.6), 1, Lines);
        // Noodle notes can stand anywhere: they have no place on the grid
        if (block.lineIndex is >= 0 and <= 3 && block.noteLineLayer is >= 0 and <= 2)
        {
            double x = X((block.lineIndex - 1.5) * 0.6), y = Y(block.noteLineLayer switch { 0 => 0.85, 1 => 1.4, _ => 1.95 });
            picture.Box(x - 17, y - 17, 34, 34, color == 0 ? 0x8E2230 : 0x1F5C9C);
            if (block.cutDirection is >= 0 and < 8)
            {
                var (dx, dy) = Arrows[block.cutDirection];
                double length = 12 / Math.Sqrt(dx * dx + dy * dy);
                picture.Arrow(x - dx * length, y + dy * length, x + dx * length, y - dy * length, 3, 9, Words);
            }
            else picture.Dot(x, y, 6, Words);
        }
        // The game calls a note missed once it has flown past the player, so the swing at it was earlier
        float before = note.eventType == NoteEventType.miss ? 0.24f : 0.09f;
        (double X, double Y)? last = null;
        for (int i = 0; i <= Steps; i++)
        {
            var (x, y) = CoachReport.Tip(frames, note.eventTime - before + 0.15f * i / Steps, color);
            var tip = (X: Math.Clamp(X(x), middle - Size / 2.0 + 3, middle + Size / 2.0 - 3), Y: Math.Clamp(Y(y), top + 3, top + Size - 3));
            if (last is { } old)
            {
                // From dark to bright, so the start can't be taken for the end
                int shade = 0, full = color == 0 ? 0xFF8A96 : 0x8CC8FF;
                foreach (int part in new[] { 16, 8, 0 }) shade |= (int)((full >> part & 255) * (0.35 + 0.65 * i / Steps)) << part;
                if (i == Steps) picture.Arrow(old.X, old.Y, tip.X, tip.Y, 4, 11, shade); else picture.Line(old.X, old.Y, tip.X, tip.Y, 4, shade);
            }
            last = tip;
        }
    }
}
