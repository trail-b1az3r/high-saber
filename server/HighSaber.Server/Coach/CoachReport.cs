using HighSaber.Server.Data;
using HighSaber.Server.Ratings;
using ReplayDecoder;

namespace HighSaber.Server.Coach;

/// <summary>Step: notes away from the mistake, same saber (-1 is the one before, 0 the mistake). Angles in degrees.</summary>
public sealed record SaberSample(int Step, float Time, double Pitch, double Yaw, double Roll)
{
    /// <summary>Metres, x to the right, y up, z forward. Only around bad cuts.</summary>
    public double[]? Position { get; init; }
    /// <summary>Between the way the saber moved and the note's arrow. Null for dots and sabers that hardly moved.</summary>
    public double? SwingOff { get; init; }
}

public sealed record Mistake(float Time, string Saber, string Kind, int Lane, int Row, string Direction, string[] Reasons, List<SaberSample> Sabers);

public sealed record Finding(string Title, string Detail, string Advice, float? Time = null);

public sealed record PlaySummary(string Song, string Mode, string Difficulty, double Stars, double Accuracy, double Pp, int Misses, int BadCuts, bool Failed);

public sealed record ControllerSettings(string Hmd, string Controller, bool LeftHanded, double Height, double[] LeftPosition, double[] LeftRotation, double[] RightPosition, double[] RightRotation);

/// <summary>A part of the song. Parts with the same name sound alike. Energy: 0 to 1.</summary>
public sealed record SongPart(string Name, double From, double To, double Energy, int Notes, int Mistakes);

public sealed record Music(double Tempo, List<SongPart> Parts);

public sealed record CoachReport
{
    public const int BestPlays = 15, WorstPlays = 25;
    public const double DetailLimit = 0.29;
    public const int MissBefore = 4, MissAfter = 1, BadCutBefore = 6, BadCutAfter = 2;

    public required PlaySummary Play { get; init; }
    public required string Modifiers { get; init; }
    public required double MapNotes { get; init; }
    public required double Njs { get; init; }
    public required SpeedRating? Rating { get; init; }
    public required int Pauses { get; init; }
    public required int Bombs { get; init; }
    public required int Walls { get; init; }
    /// <summary>Misses and bad cuts over notes. Below 29% the mistakes are looked at one by one.</summary>
    public required double MistakeShare { get; init; }
    public bool Detailed => MistakeShare < DetailLimit;
    public required ControllerSettings Controller { get; init; }
    /// <summary>Accuracy so far, evenly over the song.</summary>
    public required double[] AccuracyGraph { get; init; }
    public required List<Mistake> Mistakes { get; init; }
    public required List<PlaySummary> Best { get; init; }
    public required List<PlaySummary> Worst { get; init; }
    public required List<Finding> Findings { get; init; }
    /// <summary>What Groove heard in the song, or null when it doesn't listen here.</summary>
    public Music? Music { get; init; }
    /// <summary>How the body moved, or null when the replay doesn't say.</summary>
    public BodyMovement? Body { get; init; }
    /// <summary>What the model wrote, or null when no model could be reached.</summary>
    public string? Advice { get; init; }
    public string? Model { get; init; }

    static readonly string[] Directions = ["up", "down", "left", "right", "up-left", "up-right", "down-left", "down-right", "dot"];
    static readonly double[] DirectionAngles = [90, -90, 180, 0, 135, 45, -135, -45];

    public static CoachReport Build(Replay replay, ScoreStatistic statistic, ScoreRow score, Difficulty map, List<ScoreRow> best, List<ScoreRow> worst, Heard? heard = null, bool body = true)
    {
        var notes = replay.notes.Where(n => n.eventType != NoteEventType.bomb).Select(n => (Event: n, Note: new NoteParams(n.noteID, n.eventType)))
            .Where(n => n.Note.colorType is 0 or 1).OrderBy(n => n.Event.eventTime).ToList();
        int wrong = notes.Count(n => n.Event.eventType != NoteEventType.good);
        double share = notes.Count > 0 ? wrong / (double)notes.Count : 0;

        var mistakes = new List<Mistake>();
        if (share < DetailLimit)
        {
            foreach (var saber in notes.GroupBy(n => n.Note.colorType))
            {
                var list = saber.ToList();
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Event.eventType is NoteEventType.good) continue;
                    bool miss = list[i].Event.eventType == NoteEventType.miss;
                    int from = Math.Max(0, i - (miss ? MissBefore : BadCutBefore)), to = Math.Min(list.Count - 1, i + (miss ? MissAfter : BadCutAfter));
                    var samples = Enumerable.Range(from, to - from + 1)
                        .Select(j => Sample(replay.frames, list[j].Event.eventTime, saber.Key, j - i, list[j].Note.cutDirection, position: !miss)).ToList();
                    var at = list[i].Note;
                    mistakes.Add(new(list[i].Event.eventTime, SaberName(saber.Key), miss ? "miss" : "bad cut", at.lineIndex, at.noteLineLayer,
                        Directions[Math.Clamp(at.cutDirection, 0, 8)], miss ? [] : Reasons(list[i].Event.noteCutInfo), samples));
                }
            }
            mistakes = [.. mistakes.OrderBy(m => m.Time)];
        }

        var offsets = replay.saberOffsets;
        var report = new CoachReport
        {
            Play = Summary(score), Modifiers = score.Modifiers, MapNotes = map.Notes > 0 ? map.Notes : notes.Count, Njs = map.Njs,
            Rating = (map.Ratings.GetValueOrDefault(PpV1.SpeedOf(score.Modifiers)) ?? map.Ratings.GetValueOrDefault("none")) is { } rating ? rating with { Curve = [] } : null,
            Pauses = score.Pauses, Bombs = score.Bombs, Walls = score.Walls, MistakeShare = share,
            Controller = new(score.Hmd, score.Controller, replay.info.leftHanded, Round(replay.info.height), Values(offsets.leftSaberLocalPosition),
                Angles(offsets.leftSaberLocalRotation), Values(offsets.rightSaberLocalPosition), Angles(offsets.rightSaberLocalRotation)),
            AccuracyGraph = Thin(statistic.scoreGraphTracker.graph, 60), Mistakes = mistakes,
            Best = [.. best.Take(BestPlays).Select(Summary)], Worst = [.. worst.Take(WorstPlays).Select(Summary)], Findings = [],
            Body = !body ? null : BodyEstimate.Of(replay.frames, [.. notes.Where(n => n.Event.eventType != NoteEventType.good).Select(n => n.Event.eventTime)]),
            Music = heard == null ? null : new(Round(heard.Tempo, 1), [.. heard.Sections.Take(40).Select(s =>
            {
                var inside = notes.Where(n => n.Event.eventTime >= s.Start && n.Event.eventTime < s.End).ToList();
                return new SongPart(PartName(s.Group), Round(s.Start, 1), Round(s.End, 1), Round(s.Energy), inside.Count, inside.Count(n => n.Event.eventType != NoteEventType.good));
            })]),
        };
        return report with { Findings = CoachFindings.Find(report, notes.Select(n => n.Event).ToList(), statistic) };
    }

    static PlaySummary Summary(ScoreRow s) => new(s.Song, s.Mode, s.Difficulty, Round(s.Stars), Round(s.Accuracy, 4), Round(s.Pp), s.Misses, s.BadCuts, s.Failed);

    // A to Z, and Z for everything after it
    static string PartName(int group) => ((char)('A' + Math.Clamp(group, 0, 25))).ToString();

    internal static string SaberName(int type) => type == 0 ? "left" : "right";

    static string[] Reasons(NoteCutInfo cut)
    {
        var reasons = new List<string>();
        if (!cut.saberTypeOK) reasons.Add("wrong saber");
        if (!cut.directionOK) reasons.Add("wrong direction");
        if (!cut.speedOK) reasons.Add("too slow");
        if (cut.wasCutTooSoon) reasons.Add("too early");
        return [.. reasons];
    }

    internal static SaberSample Sample(List<Frame> frames, float time, int saber, int step, int cutDirection, bool position)
    {
        var now = At(frames, time, saber);
        var (tip, old) = (Tip(frames, time, saber), Tip(frames, time - 0.05f, saber));
        double x = tip.X - old.X, y = tip.Y - old.Y;
        double? off = null;
        if (cutDirection is >= 0 and < 8 && Math.Sqrt(x * x + y * y) > 0.05)
        {
            double difference = Math.Abs(Math.Atan2(y, x) * 180 / Math.PI - DirectionAngles[cutDirection]) % 360;
            off = Round(difference > 180 ? 360 - difference : difference, 0);
        }
        var angles = Angles(now.rotation);
        return new(step, time, angles[0], angles[1], angles[2]) { Position = position ? Values(now.position) : null, SwingOff = off };
    }

    /// <summary>Where the saber's tip is, a metre from the hand.</summary>
    internal static (double X, double Y) Tip(List<Frame> frames, float time, int saber)
    {
        var hand = At(frames, time, saber);
        var tip = hand.position + hand.rotation * Vector3.forward;
        return (tip.x, tip.y);
    }

    static Transform At(List<Frame> frames, float time, int saber)
    {
        int low = 0, high = frames.Count - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (frames[middle].time < time) low = middle + 1; else high = middle;
        }
        Transform Hand(int i) => saber == 0 ? frames[i].leftHand : frames[i].rightHand;
        // The nearer frame: they are 8 to 14 ms apart
        return low > 0 && Math.Abs(frames[low - 1].time - time) < Math.Abs(frames[low].time - time) ? Hand(low - 1) : Hand(low);
    }

    // Pitch up, yaw to the right and roll, from Unity's left-handed rotation
    static double[] Angles(Quaternion q)
    {
        const double Degrees = 180 / Math.PI;
        double size = Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        if (size < 1e-6) return [0, 0, 0];
        double x = q.x / size, y = q.y / size, z = q.z / size, w = q.w / size;
        return [Round(-Math.Asin(Math.Clamp(2 * (w * x - y * z), -1, 1)) * Degrees, 1), Round(Math.Atan2(2 * (w * y + z * x), 1 - 2 * (y * y + x * x)) * Degrees, 1),
            Round(Math.Atan2(2 * (w * z + x * y), 1 - 2 * (z * z + x * x)) * Degrees, 1)];
    }

    static double[] Values(Vector3 v) => [Round(v.x), Round(v.y), Round(v.z)];
    static double Round(double value, int digits = 2) => double.IsFinite(value) ? Math.Round(value, digits) : 0;

    static double[] Thin(List<float> graph, int most)
    {
        int count = Math.Min(graph.Count, most);
        return [.. Enumerable.Range(0, count).Select(i => Round(graph[count == 1 ? 0 : (int)((long)i * (graph.Count - 1) / (count - 1))], 4))];
    }
}
