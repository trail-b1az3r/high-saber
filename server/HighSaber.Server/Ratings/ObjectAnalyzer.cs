using Analyzer.BeatmapScanner.Data;
using Parser.Map.Difficulty.V3.Base;
using Parser.Map.Difficulty.V3.Grid;

namespace HighSaber.Server.Ratings;

/// <summary>Low: a jump when it is short and alone, otherwise a floor to look at. Decor asks nothing of the player.</summary>
public enum WallKind { Decor, Low, Duck, Inside, Obstacle }

/// <summary>What the bombs, walls and arcs of a map are, and what they multiply its ratings by.</summary>
public sealed record ObjectProfile
{
    public static readonly ObjectProfile None = new();
    public int BombDecor { get; init; }
    /// <summary>Times a hand has to be reset, not bombs: a row of them is one reset.</summary>
    public int BottomResets { get; init; }
    public int TopResets { get; init; }
    public int BombObstacles { get; init; }
    public int WallDecor { get; init; }
    public int Jumps { get; init; }
    public int Ducks { get; init; }
    public int Inside { get; init; }
    public int WallObstacles { get; init; }
    /// <summary>Notes on an arc, and what one of them is worth on average (1: a normal note).</summary>
    public int ArcNotes { get; init; }
    public double ArcWorth { get; init; } = 1;
    public double Pass { get; init; } = 1;
    public double Tech { get; init; } = 1;
    public double Acc { get; init; } = 1;
}

/// <summary>
/// Bombs, walls and arcs. The engine itself rates ducks, dodges and the swings of a bomb reset, so those aren't counted again here:
/// it only gets the walls that matter (Walls), and no arcs, because a note on an arc has a worth of its own here.
/// </summary>
public static class ObjectAnalyzer
{
    /// <summary>
    /// What a straight arc gives a note for free, at most: its follow-through or its wind-up. PPv1.2 works it out from each
    /// arc's own shape (ArcValue), so arcs that turn back on themselves are not valued less at all.
    /// </summary>
    const double ArcGive = 0.25;
    /// <summary>The notes that count as around an arc end: up to ArcEachSide before and after, within ArcNear beats.</summary>
    const double ArcNear = 0.5;
    const int ArcEachSide = 2;
    const double BothEnds = -0.025, AgainstFlow = 0.1;
    const double Short = 0.2, Long = 1.5;
    /// <summary>A bomb this close to a cut (seconds), in the next cell, is in its way.</summary>
    const double Close = 0.15;
    const double LongestReset = 2;
    /// <summary>What a map gains when every swing has a bomb beside it.</summary>
    const double BombTech = 0.10, BombAcc = 0.05, BombPass = 0.03;
    /// <summary>A full wall that is over sooner than this is a flash, not something to stand in (seconds).</summary>
    const double Flash = 0.1;

    /// <summary>Longest time above a wall, and the least between two jumps (seconds).</summary>
    const double AirTime = 0.7, Landing = 0.4;
    /// <summary>Swings this close to a jump are harder by so much. The engine: 1.1 for a dodge, 2 for a duck.</summary>
    const double AroundJump = 0.5, JumpBuff = 1.5;

    // Mapping Extensions writes rows as 1000 + rows x 1000
    static double Rows(int value) => value >= 1000 ? (value - 1000) / 1000.0 : value;

    /// <summary>Which part of the player a wall is about: only the middle lanes are where they stand.</summary>
    public static WallKind KindOf(Wall wall)
    {
        // Mapping Extensions lanes: left to the engine
        if (Math.Abs(wall.x) >= 1000 || Math.Abs(wall.Width) >= 1000) return WallKind.Obstacle;
        bool left = wall.x <= 1 && wall.x + wall.Width > 1, right = wall.x <= 2 && wall.x + wall.Width > 2;
        double bottom = Rows(wall.y), top = bottom + Rows(wall.Height);
        if (!left && !right || top <= bottom) return WallKind.Decor;
        if (top <= 2) return bottom <= 0 && left && right ? WallKind.Low : WallKind.Decor;
        if (left && right && bottom >= 2) return WallKind.Duck;
        if (bottom <= 0 && top >= 3 && wall.x <= 0 && wall.x + wall.Width >= 4) return wall.DurationInSeconds < Flash ? WallKind.Decor : WallKind.Inside;
        return WallKind.Obstacle;
    }

    /// <summary>
    /// The jumps, from takeoff to landing. Low walls right after each other are one thing to get over, and when that is longer than
    /// a jump lasts, they are a floor.
    /// </summary>
    static List<(double Start, double End, int Walls)> Jumps(IReadOnlyList<Wall> walls, double timescale)
    {
        var all = new List<(double Start, double End, int Walls)>();
        foreach (var wall in walls.Where(w => KindOf(w) == WallKind.Low).OrderBy(w => w.Seconds).ThenBy(w => w.DurationInSeconds))
        {
            double start = wall.Seconds, end = start + wall.DurationInSeconds;
            if (all.Count > 0 && (start - all[^1].End) / timescale < Landing) all[^1] = (all[^1].Start, Math.Max(all[^1].End, end), all[^1].Walls + 1);
            else all.Add((start, end, 1));
        }
        return [.. all.Where(j => (j.End - j.Start) / timescale <= AirTime)];
    }

    /// <summary>The walls the engine should know of. It takes a low one for a dodge.</summary>
    public static List<Wall> Walls(IEnumerable<Wall> walls) => [.. walls.Where(w => KindOf(w) is not (WallKind.Decor or WallKind.Low))];

    public static ObjectProfile Measure(DifficultyV3 map, IReadOnlyList<Wall> walls, IReadOnlyList<Arc> arcs, IReadOnlyList<SwingData> swings, double timescale = 1)
    {
        if (swings.Count == 0) return ObjectProfile.None;
        var hands = swings.Where(s => s.Cubes[0].Type is 0 or 1).GroupBy(s => s.Cubes[0].Type).OrderBy(g => g.Key).Select(g => g.OrderBy(s => s.Cubes[0].Seconds).ToList()).ToList();
        var made = Bombs(map.Bombs, hands, swings.Count, timescale);
        var (worth, onArc) = Arcs(arcs, hands, timescale);

        var jumps = Jumps(walls, timescale);
        bool Jumping(SwingData s) => jumps.Any(j => s.Cubes[0].Seconds >= j.Start - AroundJump * timescale && s.Cubes[0].Seconds <= j.End + AroundJump * timescale);
        double Worth(SwingData s) => s.Cubes.Average(c => worth.GetValueOrDefault(c, 1));
        // The harder a swing, the more its arc takes away: ratings are made of the swings, not of the notes alone
        double Share(Func<SwingData, double> weight, Func<SwingData, double> worth) => swings.Sum(weight) is > 0 and var all ? swings.Sum(s => weight(s) * worth(s)) / all : 1;
        int Count(WallKind kind) => walls.Count(w => KindOf(w) == kind);
        return made with
        {
            WallDecor = Count(WallKind.Decor) + Count(WallKind.Low) - jumps.Sum(j => j.Walls), Jumps = jumps.Count, Ducks = Count(WallKind.Duck), Inside = Count(WallKind.Inside), WallObstacles = Count(WallKind.Obstacle),
            ArcNotes = onArc, ArcWorth = onArc > 0 ? worth.Values.Average() : 1,
            Pass = made.Pass * Share(s => Math.Max(0, s.SwingDiff), s => Worth(s) * (Jumping(s) ? JumpBuff : 1)), Tech = made.Tech * Share(s => Math.Max(0, s.SwingTech), Worth), Acc = made.Acc * Share(s => s.Cubes.Count, Worth),
        };
    }

    static ObjectProfile Bombs(IReadOnlyList<Bomb> bombs, List<List<SwingData>> hands, int swings, double timescale)
    {
        int decor = 0, obstacles = 0;
        var resets = new HashSet<(int Hand, int Swing)>();
        int bottom = 0, top = 0;
        var crowded = new HashSet<SwingData>();
        foreach (var bomb in bombs.OrderBy(b => b.Seconds).ThenBy(b => b.x).ThenBy(b => b.y))
        {
            bool reset = false, near = false;
            for (int h = 0; h < hands.Count; h++)
            {
                var hand = hands[h];
                // The first swing after the bomb
                int next = FirstAfter(hand, bomb.Seconds);
                if (next > 0 && next < hand.Count)
                {
                    SwingData from = hand[next - 1], to = hand[next];
                    bool same = from.Forehand == to.Forehand && (to.Cubes[0].Seconds - from.Cubes[^1].Seconds) / timescale <= LongestReset;
                    if (same && bomb.Seconds > from.Cubes[^1].Seconds && (Math.Abs(from.Cubes[^1].X - bomb.x) <= 1 || Math.Abs(to.Cubes[0].X - bomb.x) <= 1))
                    {
                        reset = true;
                        if (resets.Add((h, next)))
                        {
                            // In the middle row it depends on where the last cut left the saber
                            bool low = bomb.y == 1 ? Math.Sin(from.Direction * Math.PI / 180) < 0 : bomb.y < 1;
                            if (low) bottom++; else top++;
                        }
                    }
                }
                for (int i = Math.Max(0, next - 1); i <= next && i < hand.Count; i++)
                {
                    if (!hand[i].Cubes.Any(c => Math.Abs(c.Seconds - bomb.Seconds) / timescale <= Close && Math.Max(Math.Abs(c.X - bomb.x), Math.Abs(c.Y - bomb.y)) == 1)) continue;
                    near = true;
                    if (!reset) crowded.Add(hand[i]);
                }
            }
            if (reset) continue;
            if (near) obstacles++; else decor++;
        }
        double share = crowded.Count / (double)swings;
        return new() { BombDecor = decor, BottomResets = bottom, TopResets = top, BombObstacles = obstacles, Pass = 1 + BombPass * share, Tech = 1 + BombTech * share, Acc = 1 + BombAcc * share };
    }

    static int FirstAfter(List<SwingData> hand, float time)
    {
        int low = 0, high = hand.Count;
        while (low < high) { int middle = (low + high) / 2; if (hand[middle].Cubes[0].Seconds < time) low = middle + 1; else high = middle; }
        return low;
    }

    /// <summary>What each note on an arc is worth. An arc that isn't on a note at either end is decoration.</summary>
    static (Dictionary<Cube, double> Worth, int Notes) Arcs(IReadOnlyList<Arc> arcs, List<List<SwingData>> hands, double timescale)
    {
        var worth = new Dictionary<Cube, double>(ReferenceEqualityComparer.Instance);
        var at = new Dictionary<(int, float, int, int), (Cube Cube, SwingData Swing)>();
        foreach (var swing in hands.SelectMany(h => h)) foreach (var cube in swing.Cubes) at.TryAdd((cube.Type, cube.BpmTime, cube.X, cube.Y), (cube, swing));
        // The times of every note of the hands, in order, for counting the notes around an arc
        var starts = hands.SelectMany(h => h).Select(s => (double)s.Cubes[0].Seconds).OrderBy(t => t).ToArray();
        var ends = new Dictionary<Cube, (bool Head, bool Tail)>(ReferenceEqualityComparer.Instance);
        foreach (var arc in arcs)
        {
            bool hasHead = at.TryGetValue((arc.Color, arc.BpmTime, arc.x, arc.y), out var head), hasTail = at.TryGetValue((arc.Color, arc.TailBpmTime, arc.tx, arc.ty), out var tail);
            // One end only: nothing to judge the arc by, so it is valued in the middle
            double value = 1 - ArcGive / 2;
            if (hasHead && hasTail)
            {
                double length = (tail.Cube.Seconds - head.Cube.Seconds) / timescale;
                double nearby = (Nearby(starts, head.Cube.Seconds, timescale) + Nearby(starts, tail.Cube.Seconds, timescale)) / 2;
                value = ArcValue(head.Cube.Direction, tail.Cube.Direction, length, nearby);
                // Both cuts the same way round: the hand has to come back along the arc
                if (head.Swing != tail.Swing && head.Swing.Forehand == tail.Swing.Forehand) value += AgainstFlow;
            }
            void Set(Cube cube, bool isHead)
            {
                var had = ends.GetValueOrDefault(cube);
                ends[cube] = (had.Head || isHead, had.Tail || !isHead);
                // Between two arcs: the harder one decides
                worth[cube] = Math.Max(value, worth.GetValueOrDefault(cube, 0));
            }
            if (hasHead) Set(head.Cube, true);
            if (hasTail) Set(tail.Cube, false);
        }
        foreach (var (cube, end) in ends) if (end.Head && end.Tail) worth[cube] += BothEnds;
        return (worth, ends.Count);
    }

    /// <summary>
    /// What an arc is worth to a note on it, from its shape: 1 for a normal note, less for an arc that is straight, lasts a fair
    /// time, and has notes around it (so its help is used). Its start and end directions decide how straight it is: an arc that
    /// turns back on itself gives nothing for free. Degrees; a direction of -1 is unknown and counts as a right angle.
    /// </summary>
    public static double ArcValue(double headDirection, double tailDirection, double length, double nearby)
    {
        double turn = 90;
        if (headDirection >= 0 && tailDirection >= 0)
        {
            turn = Math.Abs(headDirection - tailDirection) % 360;
            if (turn > 180) turn = 360 - turn;
        }
        double straight = 1 - turn / 180;
        double lengthShare = length < Short ? 0.5 : length > Long ? 0.6 : 1;
        return 1 - ArcGive * straight * lengthShare * (0.5 + 0.5 * nearby);
    }

    /// <summary>The share (0 to 1) of the notes around a time: up to ArcEachSide before and after, within ArcNear beats.</summary>
    static double Nearby(double[] starts, double at, double timescale)
    {
        double near = ArcNear * timescale;
        int before = Math.Min(ArcEachSide, LowerBound(starts, at) - LowerBound(starts, at - near));
        int after = Math.Min(ArcEachSide, UpperBound(starts, at + near) - UpperBound(starts, at));
        return (before + after) / (2.0 * ArcEachSide);
    }

    /// <summary>The first index whose value is at least `value`.</summary>
    static int LowerBound(double[] sorted, double value)
    {
        int low = 0, high = sorted.Length;
        while (low < high) { int middle = (low + high) / 2; if (sorted[middle] < value) low = middle + 1; else high = middle; }
        return low;
    }

    /// <summary>The first index whose value is greater than `value`.</summary>
    static int UpperBound(double[] sorted, double value)
    {
        int low = 0, high = sorted.Length;
        while (low < high) { int middle = (low + high) / 2; if (sorted[middle] <= value) low = middle + 1; else high = middle; }
        return low;
    }
}
