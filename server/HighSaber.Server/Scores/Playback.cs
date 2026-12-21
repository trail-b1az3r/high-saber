using ReplayDecoder;

namespace HighSaber.Server.Scores;

/// <summary>A replay as the website's viewer reads it. Frames: time, then position and rotation of head, left and right saber (22 numbers).</summary>
public sealed record Playback(float[] Frames, IEnumerable<object> Notes, IEnumerable<object> Walls, IEnumerable<object> Pauses, bool LeftHanded, double Height, double JumpDistance)
{
    // The headset's 72 to 120 frames a second don't show on a monitor
    const float FrameTime = 1 / 62f;

    public static Playback From(Replay replay)
    {
        var frames = new List<float>();
        float last = float.MinValue;
        foreach (var frame in replay.frames)
        {
            if (frame.time - last < FrameTime) continue;
            last = frame.time;
            frames.Add(MathF.Round(frame.time, 4));
            foreach (var part in new[] { frame.head, frame.leftHand, frame.rightHand }) frames.AddRange(part.ToArray().Select(v => MathF.Round(v, 4)));
        }
        return new([.. frames], replay.notes.Select(n =>
            {
                var note = new NoteParams(n.noteID, n.eventType);
                return (object)new
                {
                    t = n.eventTime, s = n.spawnTime, k = (int)n.eventType, x = note.lineIndex, y = note.noteLineLayer, c = note.colorType, d = note.cutDirection,
                    p = n.eventType is NoteEventType.good ? ReplayStatistic.ScoreForNote(n, note.scoringType) : 0,
                };
            }), replay.walls.Select(w => new { t = w.time }), replay.pauses.Select(p => new { t = p.time, d = p.duration }),
            replay.info.leftHanded, replay.info.height, replay.info.jumpDistance);
    }
}
