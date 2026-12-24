using ReplayDecoder;

namespace HighSaber.Server.Coach;

/// <summary>Measured facts about a run. They stand alone without a model, and keep the model on what really happened.</summary>
public static class CoachFindings
{
    const int Most = 6;

    public static List<Finding> Find(CoachReport report, List<NoteEvent> notes, ScoreStatistic statistic)
    {
        // Weight: about how many notes or accuracy points it cost
        var found = new List<(double Weight, Finding Finding)>();
        void Add(double weight, string title, string detail, string advice, float? time = null) => found.Add((weight, new(title, detail, advice, time)));

        int misses = report.Play.Misses, badCuts = report.Play.BadCuts, wrong = notes.Count(n => n.eventType != NoteEventType.good);
        if (!report.Detailed)
        {
            Add(1000, "Too many mistakes to pick apart", $"{report.MistakeShare:P0} of the notes were missed or cut wrong.",
                "This map is well above your level right now. Play one about 1 to 2 stars lower, or use slower song until most notes land.");
        }

        var cuts = report.Mistakes.Where(m => m.Kind == "bad cut").ToList();
        void Reason(string reason, string title, string advice)
        {
            var with = cuts.Where(c => c.Reasons.Contains(reason)).ToList();
            if (with.Count >= 2 && with.Count * 3 >= cuts.Count) Add(with.Count * 1.5, title, $"{with.Count} of {cuts.Count} bad cuts.", advice, with[0].Time);
        }
        Reason("wrong direction", "Swings against the arrow", "Read one note further ahead, and finish each swing so the next one starts from the right side.");
        Reason("wrong saber", "Sabers crossing over", "Keep each hand on its own side between notes. Most wrong-colour hits come from hands drifting to the middle.");
        Reason("too slow", "Swings that are too soft", "Swing from the elbow through the note instead of touching it.");
        Reason("too early", "Cutting too early", "Wait for the beat. If it keeps happening, a slightly longer jump distance gives more time to read.");

        // Mistakes that come in a run of notes
        if (wrong >= 5)
        {
            var times = notes.Where(n => n.eventType != NoteEventType.good).Select(n => n.eventTime).ToList();
            var worst = times.Select(t => (Start: t, Count: times.Count(u => u >= t && u < t + 5))).MaxBy(w => w.Count);
            if (worst.Count >= 4 && worst.Count * 4 >= times.Count)
            {
                Add(worst.Count * 1.4, "One section costs the most", $"{worst.Count} of {wrong} mistakes are within 5 seconds, from {Clock(worst.Start)}.",
                    "Practise that section alone at 80% speed, then the whole map again.", worst.Start);
            }
        }

        // Music that returns, and goes wrong more often than the rest
        if (report.Music is { } music && wrong >= 4)
        {
            var part = music.Parts.GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => (Times: g.ToList(), Mistakes: g.Sum(p => p.Mistakes), Notes: g.Sum(p => p.Notes)))
                .OrderByDescending(p => p.Mistakes).FirstOrDefault();
            if (part.Mistakes >= 4 && part.Mistakes * notes.Count > 1.5 * wrong * part.Notes)
            {
                Add(part.Mistakes * 1.3, "One part of the song costs you each time", $"{part.Mistakes} of {wrong} mistakes are in music that plays {part.Times.Count} times, from {string.Join(", ", part.Times.Take(4).Select(p => Clock((float)p.From)))}.",
                    "Practise it once at 80% speed. It pays off every time that part returns.", (float)part.Times.MaxBy(p => p.Mistakes)!.From);
            }
        }

        // Swings already off before the note was lost
        var leading = report.Mistakes.SelectMany(m => m.Sabers.Where(s => s.Step is < 0 and >= -2 && s.SwingOff != null)).ToList();
        if (leading.Count >= 4 && leading.Average(s => s.SwingOff!.Value) is > 35 and var off)
        {
            Add(leading.Count(s => s.SwingOff > 35), "Swings drift before a mistake", $"The two swings before a mistake are on average {off:0}° off the arrow.",
                "The mistake starts earlier than the note you lose. Exaggerate the follow-through on the notes before it.");
        }

        var hits = statistic.hitTracker;
        int left = hits.leftMiss + hits.leftBadCuts, right = hits.rightMiss + hits.rightBadCuts;
        if (left + right >= 5 && Math.Max(left, right) >= 2 * Math.Max(1, Math.Min(left, right)))
        {
            string weak = left > right ? "left" : "right";
            Add(Math.Abs(left - right), $"Your {weak} hand makes most mistakes", $"Left {left}, right {right}.", $"Warm up with maps that give the {weak} hand its own patterns.");
        }

        var accuracy = statistic.accuracyTracker;
        foreach (var (name, average, pre, post) in new[]
                 {
                     ("left", accuracy.accLeft, accuracy.leftPreswing, accuracy.leftPostswing), ("right", accuracy.accRight, accuracy.rightPreswing, accuracy.rightPostswing),
                 })
        {
            if (average <= 0) continue;
            if (pre is > 0 and < 0.95f) Add((1 - pre) * 60, $"Short wind-up on the {name} hand", $"{pre:P0} of the angle needed before the cut.", "Start each swing further back: 100° before the note gives all 70 points.");
            if (post is > 0 and < 0.95f) Add((1 - post) * 40, $"Short follow-through on the {name} hand", $"{post:P0} of the angle needed after the cut.", "Let the saber travel 60° past the note before turning it.");
        }
        if (accuracy.accLeft > 0 && accuracy.accRight > 0 && Math.Abs(accuracy.accLeft - accuracy.accRight) > 2)
        {
            Add(Math.Abs(accuracy.accLeft - accuracy.accRight), "Uneven accuracy between hands", $"Average cut: left {accuracy.accLeft:0.0}, right {accuracy.accRight:0.0} of 115.",
                $"Aim for the middle of the block with your {(accuracy.accLeft < accuracy.accRight ? "left" : "right")} hand. A small controller tilt change can help if it is always off to the same side.");
        }

        // Accuracy of each third by itself: the graph holds the accuracy so far
        var good = notes.Where(n => n.eventType == NoteEventType.good).ToList();
        if (good.Count >= 90)
        {
            double Average(IEnumerable<NoteEvent> part) => part.Average(n => ReplayStatistic.ScoreForNote(n, new NoteParams(n.noteID, n.eventType).scoringType));
            double first = Average(good.Take(good.Count / 3)), last = Average(good.TakeLast(good.Count / 3));
            if (first - last > 2) Add((first - last) * 2, "Accuracy falls towards the end", $"Average cut {first:0.0} in the first third, {last:0.0} in the last.", "That is stamina. Use smaller, looser swings early on, and play one longer map per session.");
        }

        if (report.Body is { } body)
        {
            // Far more often in a step than chance would have it
            if (body.MistakesStepping >= 4 && body.MistakesStepping > 1.8 * body.StepShare * wrong)
            {
                Add(body.MistakesStepping * 1.2, "Mistakes while your feet move", $"About {body.MistakesStepping} of {wrong} mistakes came during a step, though you were stepping for only about {body.StepShare:P0} of the song. Steps are estimated from your head.",
                    "Step in the calm parts, and stand still with slightly bent knees before a hard one.");
            }
            if (body.DriftFrom is { } start) Add(body.Drift * 8, "You drift away from the middle", $"You ended up to {body.Drift * 100:0} cm away from where you began.", "Put a small mat under your feet, so that you feel where the middle is without looking.", start);
        }

        if (report.Pauses > 0) Add(1 + report.Pauses, "Paused during the run", $"{report.Pauses} {(report.Pauses == 1 ? "pause" : "pauses")}.", "The first notes after a pause are easy to lose. Pause only in a break of the song.");
        if (report.Bombs >= 3) Add(report.Bombs, "Bombs hit", $"{report.Bombs} bombs.", "Move the sabers out and up when bombs come, instead of holding them still.");
        if (report.Walls >= 2) Add(report.Walls, "Walls touched", $"{report.Walls} walls.", "Lean earlier: a wall also breaks your combo.");

        if (report.Best.Count >= 5 && report.Play.Stars > 0)
        {
            double usual = report.Best.Average(b => b.Stars);
            if (report.Play.Stars > usual + 1.5) Add(4, "Harder than your best plays", $"This map is {report.Play.Stars:0.0} stars. Your top plays average {usual:0.0}.", "Good for practice, but expect more PP from cleaner runs near your usual level.");
            else if (report.Play.Stars < usual - 1.5 && misses + badCuts <= 3) Add(4, "You have room above this", $"This map is {report.Play.Stars:0.0} stars. Your top plays average {usual:0.0}.", "Try something harder for more PP.");
        }
        if (report.Rating is { } rating && report.Play.Accuracy > 0 && rating.PredictedAcc - report.Play.Accuracy > 0.03 && !report.Play.Failed)
        {
            Add(3, "Accuracy below what this map allows", $"{report.Play.Accuracy:P1}, where a strong run gets about {rating.PredictedAcc:P1}.", "Play it once only for clean cuts, ignoring the score.");
        }
        if (found.Count == 0) Add(0, "A clean run", $"{report.Play.Accuracy:P2} with {misses + badCuts} mistakes.", "Nothing stands out as a weakness. Try a harder map, or this one with faster song.");
        return [.. found.OrderByDescending(f => f.Weight).Take(Most).Select(f => f.Finding)];
    }

    internal static string Clock(float seconds) => $"{(int)Math.Max(0, seconds) / 60}:{(int)Math.Max(0, seconds) % 60:00}";
}
