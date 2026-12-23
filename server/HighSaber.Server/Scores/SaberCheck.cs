using System.Numerics;

namespace HighSaber.Server.Scores;

/// <summary>
/// Tries a player's saber on ten seconds of "Introduction" (BeatSaver 29715, Expert+), as the player of previews plays them.
/// Some presets lie the wrong way round, mostly those turned into ReeSabers from another mod's. Then this finds the turn that lets them cut the notes.
/// </summary>
public static class SaberCheck
{
    /// <param name="Cut">How many of the notes it cuts as it is shown, turned if it had to be.</param>
    /// <param name="Turn">Degrees around x, y and z for its blades and models. Null when they are right.</param>
    /// <param name="Trail">The same for its trails.</param>
    public sealed record Result(string State, int Cut, int Notes, float[]? Turn = null, float[]? Trail = null)
    {
        /// <summary>Cuts the notes; had to be turned; can't cut them any way round; has nothing that could.</summary>
        public const string Fine = "fine", Turned = "turned", Short = "short", Empty = "empty";
    }

    /// <summary>Where each note is when it is cut, from the hand: right, up, ahead, in metres.</summary>
    static readonly float[][] Notes =
    [
        [
            0.002f, 0.024f, 0.641f, 0.029f, 0.026f, 0.789f, 0.011f, 0.01f, 0.681f, -0.017f, -0.027f, 0.865f, -0.023f, -0.037f, 0.624f, 0.003f, -0.008f, 0.714f,
            -0.006f, 0.044f, 0.638f, -0.001f, -0.007f, 0.86f, -0.003f, -0.006f, 0.641f, 0.003f, -0.042f, 0.735f, -0.001f, 0.031f, 0.669f, 0.005f, 0.011f, 0.803f,
            0.027f, 0.041f, 0.68f, 0.013f, 0.007f, 0.788f, 0.022f, 0.006f, 0.625f, 0.014f, -0.021f, 0.694f, -0.019f, -0.028f, 0.717f, -0.007f, 0.007f, 0.879f,
            -0.014f, -0.027f, 0.706f, 0, 0.015f, 0.755f, 0.005f, 0.016f, 0.667f, 0.009f, 0.033f, 0.793f, 0.005f, -0.037f, 0.675f, 0.002f, -0.02f, 0.849f,
            0.018f, 0.004f, 0.707f, -0.016f, -0.033f, 0.785f, 0.026f, 0.032f, 0.623f, 0.019f, 0.022f, 0.851f, 0.031f, 0.041f, 0.72f, -0.01f, -0.003f, 0.737f,
            0.004f, 0.016f, 0.752f, -0.019f, -0.005f, 0.885f, -0.026f, -0.01f, 0.734f, 0.101f, -0.197f, 0.577f, -0.125f, 0.193f, 0.793f
        ],
        [
            -0.333f, -0.196f, 0.524f, 0.315f, 0.224f, 0.78f, 0.012f, 0.005f, 0.864f, 0.032f, -0.022f, 0.721f, 0.005f, -0.02f, 0.732f, -0.018f, 0.011f, 0.776f,
            0.004f, -0.025f, 0.786f, -0.019f, 0.004f, 0.632f, 0.004f, -0.027f, 0.792f, -0.011f, 0.014f, 0.911f, 0.015f, -0.026f, 0.789f, 0.009f, -0.017f, 0.72f,
            0.049f, -0.025f, 0.853f, 0.009f, -0.006f, 0.743f, 0.018f, -0.002f, 0.752f, 0.017f, -0.033f, 0.632f, -0.003f, 0.026f, 0.801f, -0.006f, -0.031f, 0.661f,
            -0.007f, -0.004f, 0.618f, -0.004f, -0.001f, 0.922f, -0.004f, -0.006f, 0.788f, 0.004f, 0.022f, 0.72f, 0.03f, -0.02f, 0.696f, 0.01f, 0.006f, 0.727f,
            0.006f, 0.005f, 0.857f, 0.014f, -0.007f, 0.747f, 0.004f, -0.012f, 0.74f, 0.009f, -0.042f, 0.635f, -0.006f, 0.003f, 0.791f, -0.01f, 0.014f, 0.68f,
            -0.012f, 0.04f, 0.851f, -0.013f, 0.006f, 0.634f, 0.001f, -0.036f, 0.782f, -0.004f, -0.01f, 0.717f, -0.001f, 0.028f, 0.78f
        ],
    ];

    static readonly float[][] Turns = [[180, 0, 0], [90, 0, 0], [-90, 0, 0], [0, 90, 0], [0, -90, 0]];

    /// <summary>How far from the middle of a note still cuts it: half a note and a little.</summary>
    const float Near = .3f;
    const int MostPoints = 6000;

    public static Result Of(SaberLook.Part[] parts, SaberModels.Mesh[]? meshes)
    {
        var blade = parts.Where(p => p.Kind is "blade" or "model").SelectMany(p => PointsOf(p, meshes)).ToList();
        var trail = parts.Where(p => p.Kind == "trail").SelectMany(p => PointsOf(p, meshes)).ToList();
        int notes = Notes.Sum(n => n.Length / 3);
        if (blade.Count == 0 && trail.Count == 0) return new(Result.Empty, 0, notes);
        var (turn, cut) = Best(blade, notes);
        var (tail, reached) = Best(trail, notes);
        int shown = blade.Count > 0 ? cut : reached;
        return new(turn != null || tail != null ? Result.Turned : shown * 2 >= notes ? Result.Fine : Result.Short, shown, notes, turn, tail);
    }

    /// <summary>The parts turned as the test found.</summary>
    public static SaberLook.Part[] Apply(SaberLook.Part[] parts, Result? found) => found is null or { Turn: null, Trail: null } ? parts
        : [.. parts.Select(p => (p.Kind == "trail" ? found.Trail : found.Turn) is { Length: 3 } turn && p.Kind != "game" ? p with { Way = [[0, 0, 0, .. turn, 1, 1, 1, 0, 0, 0], .. p.Way] } : p)];

    /// <summary>Only turned when it misses most notes as it is, and cuts most of them after.</summary>
    static (float[]? Turn, int Cut) Best(List<Vector3> points, int notes)
    {
        int now = Cuts(points, Quaternion.Identity);
        if (points.Count == 0 || now * 2 >= notes) return (null, now);
        var (turn, cut) = Turns.Select(t => (Turn: t, Cut: Cuts(points, Rotation(t[0], t[1], t[2])))).MaxBy(t => t.Cut);
        return cut * 2 >= notes ? (turn, cut) : (null, now);
    }

    static int Cuts(List<Vector3> points, Quaternion turn)
    {
        var turned = points.ConvertAll(p => Vector3.Transform(p, turn));
        int cut = 0;
        foreach (float[] side in Notes)
            for (int i = 0; i < side.Length; i += 3)
            {
                var note = new Vector3(side[i], side[i + 1], side[i + 2]);
                if (turned.Exists(p => Vector3.DistanceSquared(p, note) < Near * Near)) cut++;
            }
        return cut;
    }

    /// <summary>Points on a part, close enough to each other that no note fits between them.</summary>
    static IEnumerable<Vector3> PointsOf(SaberLook.Part part, SaberModels.Mesh[]? meshes)
    {
        var way = Matrix4x4.Identity;
        // The first is the outermost
        foreach (float[] w in part.Way) way = Matrix4x4.CreateScale(w[6], w[7], w[8]) * Matrix4x4.CreateFromQuaternion(Rotation(w[3], w[4], w[5])) * Matrix4x4.CreateTranslation(w[0], w[1], w[2]) * way;
        var points = part switch
        {
            { Kind: "blade" } => Line(new(0, 0, part.Size[0]), new(0, 0, part.Size[1])),
            { Kind: "trail" } => Line(default, new(0, 0, part.Size[2])),
            { Model: { } model } when meshes != null && model.Mesh < meshes.Length => Edges(meshes[model.Mesh], way),
            _ => [],
        };
        return points.Select(p => Vector3.Transform(p, way)).Where(p => float.IsFinite(p.LengthSquared()));
    }

    static IEnumerable<Vector3> Line(Vector3 from, Vector3 to, int pieces = 20) => Enumerable.Range(0, pieces + 1).Select(i => Vector3.Lerp(from, to, i / (float)pieces));

    static IEnumerable<Vector3> Edges(SaberModels.Mesh mesh, Matrix4x4 way)
    {
        // Of a fine model not every face is needed
        int faces = mesh.Faces.Length / 3, step = Math.Max(1, faces / (MostPoints / 3));
        Vector3 At(int i) => new(mesh.Points[i * 3], mesh.Points[i * 3 + 1], mesh.Points[i * 3 + 2]);
        for (int f = 0; f < faces; f += step)
            for (int k = 0; k < 3; k++)
            {
                Vector3 a = At(mesh.Faces[f * 3 + k]), b = At(mesh.Faces[f * 3 + (k + 1) % 3]);
                float far = Vector3.TransformNormal(b - a, way).Length();
                foreach (var p in Line(a, b, float.IsFinite(far) ? Math.Clamp((int)(far / .1f), 1, 20) : 1)) yield return p;
            }
    }

    /// <summary>As the game turns things: around z, then x, then y.</summary>
    static Quaternion Rotation(float x, float y, float z) => Quaternion.CreateFromYawPitchRoll(float.DegreesToRadians(y), float.DegreesToRadians(x), float.DegreesToRadians(z));
}
