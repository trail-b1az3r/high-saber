using System.Text.Json;
using System.Text.Json.Nodes;

namespace HighSaber.Server.Bsrp;

/// <summary>
/// Section TRIK (docs/BSRP.md): where a saber was while a trick mod had thrown or spun it. It comes from a headset, so
/// it is read strictly and only what the viewer needs goes on.
/// </summary>
public static class Tricks
{
    public sealed record Stretch(float[] T, float[] P);
    public sealed record Hands(List<Stretch> Left, List<Stretch> Right);

    const int MostStretches = 4000, MostSamples = 120_000, MostInAll = 400_000;

    /// <summary>Null when there are none, or the section isn't what it should be.</summary>
    public static Hands? Read(byte[]? section)
    {
        if (section == null) return null;
        try
        {
            if (JsonNode.Parse(section) is not JsonObject all) return null;
            int total = 0;
            List<Stretch>? Hand(string name)
            {
                if (all[name] == null) return [];
                if (all[name] is not JsonArray list || list.Count > MostStretches) return null;
                var made = new List<Stretch>();
                foreach (var item in list)
                {
                    if (item?["t"] is not JsonArray times || item["p"] is not JsonArray poses || times.Count < 2 || times.Count > MostSamples || poses.Count != times.Count * 7) return null;
                    if ((total += times.Count) > MostInAll) return null;
                    var t = times.Select(v => v!.GetValue<float>()).ToArray();
                    var p = poses.Select(v => v!.GetValue<float>()).ToArray();
                    for (int i = 0; i < t.Length; i++) if (!float.IsFinite(t[i]) || t[i] < -10 || t[i] > 36_000 || i > 0 && t[i] < t[i - 1]) return null;
                    for (int i = 0; i < p.Length; i++) if (!float.IsFinite(p[i]) || Math.Abs(p[i]) > (i % 7 < 3 ? 100 : 1.01f)) return null;
                    made.Add(new(t, p));
                }
                return made;
            }
            if (Hand("left") is not { } left || Hand("right") is not { } right) return null;
            return left.Count + right.Count == 0 ? null : new(left, right);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NullReferenceException) { return null; }
    }
}
