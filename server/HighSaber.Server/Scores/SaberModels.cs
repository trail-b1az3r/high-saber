using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace HighSaber.Server.Scores;

/// <summary>
/// The models that come with ReeSabers presets, as plain corners and faces. They are files from players: only numbers get through,
/// and only so many. As ReeSabers has them: an .obj stays as it is, while a .glb is mirrored from front to back, which presets are made to fit.
/// </summary>
public static class SaberModels
{
    public const int MaxCorners = 20000, MaxFaces = 40000;

    /// <param name="Points">Three numbers for each corner. Its normal, also three, is in <paramref name="Normals"/>.</param>
    /// <param name="Faces">Three corners each.</param>
    public sealed record Mesh(float[] Points, float[] Normals, int[] Faces);

    /// <summary>Null when it isn't a model, or a bigger one than a browser should get for a note.</summary>
    public static Mesh? Read(byte[] file)
    {
        try
        {
            var shape = file.AsSpan().StartsWith("glTF"u8) ? Gltf(file) : Obj(Encoding.UTF8.GetString(file));
            if (shape.Faces.Count == 0 || shape.Corners.Count > MaxCorners || shape.Faces.Count > MaxFaces * 3 || shape.Faces.Any(f => f < 0 || f >= shape.Corners.Count)) return null;
            shape.Finish();
            if (shape.Corners.Any(c => !Fine(c.Point))) return null;
            return new([.. shape.Corners.SelectMany(c => Flat(c.Point, 4))], [.. shape.Corners.SelectMany(c => Flat(c.Normal, 2))], [.. shape.Faces]);
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or OverflowException or KeyNotFoundException) { return null; }
    }

    static bool Fine(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && v.LengthSquared() < 1e12f;
    static IEnumerable<float> Flat(Vector3 v, int digits) => new[] { v.X, v.Y, v.Z }.Select(n => float.Parse(n.ToString("G" + digits, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));

    sealed class Shape
    {
        public readonly List<(Vector3 Point, Vector3 Normal)> Corners = [];
        public readonly List<int> Faces = [];

        /// <summary>Corners without a normal get one from their faces.</summary>
        public void Finish()
        {
            var sums = new Vector3[Corners.Count];
            for (int i = 0; i + 2 < Faces.Count; i += 3)
            {
                var (a, b, c) = (Corners[Faces[i]].Point, Corners[Faces[i + 1]].Point, Corners[Faces[i + 2]].Point);
                var across = Vector3.Cross(b - a, c - a);
                for (int k = 0; k < 3; k++) sums[Faces[i + k]] += across;
            }
            for (int i = 0; i < Corners.Count; i++)
            {
                var normal = Corners[i].Normal is var n && Fine(n) && n.LengthSquared() > 1e-12f ? n : sums[i];
                Corners[i] = (Corners[i].Point, Fine(normal) && normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitY);
            }
        }
    }

    static Shape Obj(string text)
    {
        List<Vector3> points = [], normals = [];
        var shape = new Shape();
        var known = new Dictionary<(int, int), int>();
        var face = new List<int>();
        foreach (var raw in text.AsSpan().EnumerateLines())
        {
            var line = raw.Trim();
            bool point = line.StartsWith("v "), normal = line.StartsWith("vn ");
            if (point || normal)
            {
                string[] parts = line.ToString().Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
                var to = point ? points : normals;
                if (to.Count >= MaxFaces * 3) throw new FormatException("Too many corners");
                to.Add(new(Number(parts[1]), Number(parts[2]), Number(parts[3])));
            }
            else if (line.StartsWith("f "))
            {
                face.Clear();
                foreach (string corner in line[2..].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] parts = corner.Split('/');
                    var key = (At(parts[0], points.Count), parts.Length > 2 && parts[2] != "" ? At(parts[2], normals.Count) : -1);
                    if (!known.TryGetValue(key, out int index))
                    {
                        known[key] = index = shape.Corners.Count;
                        shape.Corners.Add((points[key.Item1], key.Item2 < 0 ? default : normals[key.Item2]));
                        if (index > MaxCorners) throw new FormatException("Too many corners");
                    }
                    face.Add(index);
                }
                for (int i = 2; i < face.Count; i++) shape.Faces.AddRange([face[0], face[i - 1], face[i]]);
                if (shape.Faces.Count > MaxFaces * 3) throw new FormatException("Too many faces");
            }
        }
        return shape;
    }

    static float Number(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    /// <summary>Counted from 1, or back from the last one.</summary>
    static int At(string text, int count) => int.Parse(text, CultureInfo.InvariantCulture) is var i && i < 0 ? count + i : i - 1;

    static Shape Gltf(byte[] file)
    {
        int length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(12));
        using var json = JsonDocument.Parse(file.AsMemory(20, length));
        var root = json.RootElement;
        // What needs an extension, such as packed corners, can't be read
        if (root.TryGetProperty("extensionsRequired", out var needs) && needs.GetArrayLength() > 0) throw new FormatException("Needs an extension");
        byte[] data = file[(28 + length)..];
        var shape = new Shape();
        var nodes = root.GetProperty("nodes");
        var scene = root.GetProperty("scenes")[root.TryGetProperty("scene", out var which) ? which.GetInt32() : 0];
        int left = 256;
        // glTF looks along -z where the game looks along z. A mirrored face is seen from its other side, so its corners change places too
        foreach (var node in scene.GetProperty("nodes").EnumerateArray()) Add(node.GetInt32(), Matrix4x4.CreateScale(1, 1, -1), 0);
        for (int i = 0; i + 2 < shape.Faces.Count; i += 3) (shape.Faces[i + 1], shape.Faces[i + 2]) = (shape.Faces[i + 2], shape.Faces[i + 1]);
        return shape;

        void Add(int index, Matrix4x4 above, int depth)
        {
            if (depth > 16 || --left < 0) throw new FormatException("Too many parts");
            var node = nodes[index];
            var here = Place(node) * above;
            if (node.TryGetProperty("mesh", out var mesh))
                foreach (var part in root.GetProperty("meshes")[mesh.GetInt32()].GetProperty("primitives").EnumerateArray())
                {
                    if (part.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) continue;
                    var attributes = part.GetProperty("attributes");
                    double[] points = Values(attributes.GetProperty("POSITION").GetInt32(), 3), normals = attributes.TryGetProperty("NORMAL", out var n) ? Values(n.GetInt32(), 3) : [];
                    int first = shape.Corners.Count, count = points.Length / 3;
                    if (first + count > MaxCorners) throw new FormatException("Too many corners");
                    for (int i = 0; i < count; i++)
                        shape.Corners.Add((Vector3.Transform(Three(points, i), here), normals.Length > i * 3 + 2 ? Vector3.TransformNormal(Three(normals, i), here) : default));
                    var faces = part.TryGetProperty("indices", out var indices) ? Values(indices.GetInt32(), 1).Select(v => (int)v) : Enumerable.Range(0, count);
                    shape.Faces.AddRange(faces.Take(count == 0 ? 0 : MaxFaces * 3 + 3).Select(v => v >= 0 && v < count ? v + first : -1));
                    while (shape.Faces.Count % 3 != 0) shape.Faces.RemoveAt(shape.Faces.Count - 1);
                }
            if (node.TryGetProperty("children", out var children)) foreach (var child in children.EnumerateArray()) Add(child.GetInt32(), here, depth + 1);
        }

        double[] Values(int index, int width)
        {
            var accessor = root.GetProperty("accessors")[index];
            var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
            int kind = accessor.GetProperty("componentType").GetInt32(), size = kind switch { 5121 => 1, 5123 => 2, 5125 or 5126 => 4, _ => throw new FormatException("Unknown numbers") };
            int count = accessor.GetProperty("count").GetInt32(), from = Whole(view, "byteOffset") + Whole(accessor, "byteOffset"), step = Whole(view, "byteStride") is > 0 and var given ? given : size * width;
            if (count < 0 || count > MaxFaces * 3 || from < 0 || step < 0) throw new FormatException("Too many numbers");
            var values = new double[count * width];
            for (int i = 0; i < count; i++) for (int k = 0; k < width; k++)
            {
                var at = data.AsSpan(checked(from + i * step + k * size), size);
                values[i * width + k] = kind switch { 5121 => at[0], 5123 => BinaryPrimitives.ReadUInt16LittleEndian(at), 5125 => BinaryPrimitives.ReadUInt32LittleEndian(at), _ => BinaryPrimitives.ReadSingleLittleEndian(at) };
            }
            return values;
        }
    }

    static int Whole(JsonElement of, string name) => of.TryGetProperty(name, out var value) ? value.GetInt32() : 0;
    static Vector3 Three(double[] list, int i) => new((float)list[i * 3], (float)list[i * 3 + 1], (float)list[i * 3 + 2]);

    static Matrix4x4 Place(JsonElement node)
    {
        float[]? Some(string name, int count) => node.TryGetProperty(name, out var list) && list.GetArrayLength() == count ? [.. list.EnumerateArray().Select(v => v.GetSingle())] : null;
        // Column by column there, row by row here with vectors on the left: the same order
        if (Some("matrix", 16) is { } m) return new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        float[] size = Some("scale", 3) ?? [1, 1, 1], turn = Some("rotation", 4) ?? [0, 0, 0, 1], move = Some("translation", 3) ?? [0, 0, 0];
        return Matrix4x4.CreateScale(size[0], size[1], size[2]) * Matrix4x4.CreateFromQuaternion(new(turn[0], turn[1], turn[2], turn[3])) * Matrix4x4.CreateTranslation(move[0], move[1], move[2]);
    }
}
