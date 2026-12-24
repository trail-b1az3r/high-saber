using ReplayDecoder;

namespace HighSaber.Server.Coach;

/// <summary>
/// How the body moved in a run. Low: the deepest duck in metres. Left, Right, Back and Forward: how far the head was from where it began, in metres.
/// Steps and everything about them are an estimate: replays only know where the head and the hands were.
/// </summary>
public sealed record BodyMovement(int Steps, double StepsPerMinute, double StepShare, int MistakesStepping, int Ducks, double Low, double Left, double Right, double Back, double Forward, double Drift, float? DriftFrom);

/// <summary>Works out steps from the head: a foot stays where it is until the player has moved away from it. Avatars in the viewer (wwwroot/hyperviewer/body.js) step more often, as they also shift from foot to foot.</summary>
public static class BodyEstimate
{
    const int Rate = 30;
    const double Step = 0.3, Away = 0.17, Turned = 0.5, Rest = 1.2, Wide = 0.13;
    // A duck: the head this far below where it is when the player stands
    const double Duck = 0.25;

    sealed class Foot(int side, double x, double z, double yaw)
    {
        public readonly int Side = side;
        public (double X, double Z, double Yaw) Now = (x, z, yaw);
        public (double X, double Z, double Yaw)? To;
        public int Since, Lasts = 1;
        public double Calm;
        public double Done(int i) => To == null ? 1 : (i - Since) / (double)Lasts;
    }

    /// <summary>Null when the replay is too short or damaged.</summary>
    public static BodyMovement? Of(List<Frame> frames, IReadOnlyCollection<float> mistakes)
    {
        if (frames.Count < 60) return null;
        float end = frames[^1].time;
        if (!(end is > 5 and < 3600)) return null;
        int count = (int)(end * Rate) + 1;
        double[] xs = new double[count], zs = new double[count], ys = new double[count], yaws = new double[count];
        for (int i = 0, frame = 0; i < count; i++)
        {
            while (frame + 1 < frames.Count && frames[frame + 1].time <= i / (float)Rate) frame++;
            var head = frames[frame].head;
            var (f, u) = (head.rotation * new Vector3(0, 0, 1), head.rotation * new Vector3(0, 1, 0));
            var neck = head.position + head.rotation * new Vector3(0, -0.1f, -0.1f);
            double yaw = Math.Atan2(f.x - u.x * f.y, f.z - u.z * f.y);
            if (!double.IsFinite(neck.x + neck.z + head.position.y + yaw) || Math.Abs(neck.x) + Math.Abs(neck.z) + Math.Abs(head.position.y) > 50) return null;
            (xs[i], zs[i], ys[i]) = (neck.x, neck.z, head.position.y);
            yaws[i] = i == 0 ? yaw : yaws[i - 1] + Near(yaw - yaws[i - 1]);
        }
        double tall = ys.Order().ElementAt((int)(count * 0.75));
        double[] x = Soft(xs, 0.2), z = Soft(zs, 0.2), turn = Soft(yaws, 0.4);

        (double X, double Z, double Yaw) Spot(int i, int side)
        {
            i = Math.Min(count - 1, i);
            return (x[i] + Math.Cos(turn[i]) * side * Wide, z[i] - Math.Sin(turn[i]) * side * Wide, turn[i] + side * 0.14);
        }
        Foot Make(int side) { var (a, b, c) = Spot(0, side); return new(side, a, b, c); }
        Foot[] feet = [Make(-1), Make(1)];
        var moving = new bool[count];
        int steps = 0;
        for (int i = 0; i < count; i++)
        {
            foreach (var foot in feet) if (foot.To is { } there && foot.Done(i) >= 1) (foot.Now, foot.To) = (there, null);
            var wants = feet.Select(foot =>
            {
                if (foot.To != null) return 0;
                var spot = Spot(i, foot.Side);
                double far = Math.Sqrt((spot.X - foot.Now.X) * (spot.X - foot.Now.X) + (spot.Z - foot.Now.Z) * (spot.Z - foot.Now.Z)), turned = Math.Abs(spot.Yaw - foot.Now.Yaw);
                foot.Calm = far > 0.06 || turned > 0.25 ? foot.Calm + 1.0 / Rate : 0;
                return Math.Max(Math.Max(far / Away, turned / Turned), foot.Calm > Rest ? 1.01 : 0);
            }).ToArray();
            int next = wants[0] >= wants[1] ? 0 : 1;
            var other = feet[1 - next];
            if (wants[next] > 1 && (other.To == null || other.Done(i) > (wants[next] > 2 ? 0.5 : 0.85)))
            {
                var foot = feet[next];
                (foot.Since, foot.Lasts, foot.Calm) = (i, Math.Max(4, (int)Math.Round(Rate * (wants[next] > 2 ? Step * 0.7 : Step))), 0);
                foot.To = Spot(i + foot.Lasts, foot.Side);
                steps++;
            }
            moving[i] = feet.Any(foot => foot.To != null);
        }

        int ducks = 0;
        bool down = false;
        foreach (double y in ys)
        {
            if (!down && y < tall - Duck) { down = true; ducks++; }
            else if (down && y > tall - Duck / 2) down = false;
        }
        // Where the player ends up over ten seconds, not where a lean takes them
        double[] slowX = Soft(xs, 4), slowZ = Soft(zs, 4);
        double Off(int i) => Math.Sqrt((slowX[i] - slowX[0]) * (slowX[i] - slowX[0]) + (slowZ[i] - slowZ[0]) * (slowZ[i] - slowZ[0]));
        double drift = Enumerable.Range(0, count).Max(Off);
        int? from = drift > 0.3 ? Enumerable.Range(0, count).First(i => Off(i) > 0.3) : null;
        int stepping = mistakes.Count(time => time >= 0 && (int)(time * Rate) is var i && i < count && moving[i]);
        static double Round(double v) => Math.Round(v, 2);
        return new(steps, Math.Round(steps / (end / 60), 1), Round(moving.Count(m => m) / (double)count), stepping, ducks, Round(tall - ys.Min()),
            Round(x[0] - x.Min()), Round(x.Max() - x[0]), Round(z[0] - z.Min()), Round(z.Max() - z[0]), Round(drift), from is { } at ? at / (float)Rate : null);
    }

    static double Near(double angle) => angle - 2 * Math.PI * Math.Round(angle / (2 * Math.PI));

    /// <summary>Without the small movements. Seconds: how wide it looks around each moment.</summary>
    static double[] Soft(double[] list, double seconds)
    {
        double wide = seconds * Rate;
        int reach = (int)Math.Ceiling(wide * 2.5);
        var weights = Enumerable.Range(-reach, reach * 2 + 1).Select(k => Math.Exp(-(k / wide) * (k / wide) / 2)).ToArray();
        double all = weights.Sum();
        var made = new double[list.Length];
        for (int i = 0; i < list.Length; i++)
        {
            double sum = 0;
            for (int k = -reach; k <= reach; k++) sum += list[Math.Clamp(i + k, 0, list.Length - 1)] * weights[k + reach];
            made[i] = sum / all;
        }
        return made;
    }
}
