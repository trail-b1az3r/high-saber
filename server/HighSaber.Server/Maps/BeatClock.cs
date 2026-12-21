using System.Text.Json.Nodes;

namespace HighSaber.Server.Maps;

/// <summary>Beat to song seconds, with the map's BPM changes.</summary>
public sealed class BeatClock
{
    // Beat, second at that beat, seconds per beat from there
    readonly List<(double Beat, double Seconds, double PerBeat)> steps = [];

    BeatClock() { }

    public static BeatClock FromBpm(double bpm, IEnumerable<(double Beat, double Bpm)> changes)
    {
        var clock = new BeatClock();
        clock.steps.Add((0, 0, 60 / (bpm > 0 ? bpm : 120)));
        foreach (var (beat, value) in changes.Where(c => c.Bpm > 0).OrderBy(c => c.Beat))
        {
            clock.steps.Add((beat, clock.ToSeconds(beat), 60 / value));
        }
        return clock;
    }

    /// <summary>v4 AudioData: regions from a sample range to a beat range.</summary>
    public static BeatClock FromAudioData(JsonNode audio, double bpm)
    {
        double frequency = audio["songFrequency"].Num(44100);
        var clock = new BeatClock();
        foreach (var region in audio["bpmData"].Items())
        {
            double startBeat = region["sb"].Num(), beats = region["eb"].Num() - startBeat;
            double start = region["si"].Num() / frequency, length = region["ei"].Num() / frequency - start;
            if (beats > 0 && length > 0) clock.steps.Add((startBeat, start, length / beats));
        }
        return clock.steps.Count > 0 ? clock : FromBpm(bpm, []);
    }

    public double ToSeconds(double beat)
    {
        var step = steps[0];
        foreach (var next in steps)
        {
            if (next.Beat > beat) break;
            step = next;
        }
        return step.Seconds + (beat - step.Beat) * step.PerBeat;
    }
}

static class JsonExtensions
{
    public static double Num(this JsonNode? node, double fallback = 0)
    {
        if (node is not JsonValue value) return fallback;
        if (value.TryGetValue(out double number)) return number;
        if (value.TryGetValue(out bool flag)) return flag ? 1 : 0;
        return value.TryGetValue(out string? text) && double.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out number) ? number : fallback;
    }

    public static int Int(this JsonNode? node, int fallback = 0) => (int)Math.Clamp(node.Num(fallback), int.MinValue, int.MaxValue);

    public static string? Text(this JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>The objects of an array; empty when it's missing.</summary>
    public static IEnumerable<JsonObject> Items(this JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>() ?? [];

    public static JsonNode? At(this JsonNode? node, int index) => node is JsonArray array && index >= 0 && index < array.Count ? array[index] : null;

    /// <summary>First of the names that is there (v3 name, then v2 name).</summary>
    public static JsonNode? Any(this JsonNode? node, params string[] names) =>
        node is JsonObject obj ? names.Select(n => obj[n]).FirstOrDefault(v => v != null) : null;

    public static float[]? Floats(this JsonNode? node, int least) =>
        node is JsonArray array && array.Count >= least && array.All(v => v is JsonValue) ? array.Select(v => (float)v.Num()).ToArray() : null;
}
