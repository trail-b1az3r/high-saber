using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Data;
using Parser.Map;
using RatingAPI.Controllers;

namespace HighSaber.Server.Maps;

/// <summary>
/// The difficulty second by second of the song, from Start. Pass, Tech and Acc are shares of the map's average (1), so they stay right when
/// the ratings move. Predicted is the accuracy a very good player is expected to have there.
/// </summary>
public sealed record SheetGraph(double Start, double[] Pass, double[] Tech, double[] Acc, double[] Predicted);

/// <summary>What a map's page shows besides its ratings. Shares are 0 to 1, JumpDistance is in metres and Seconds from the first to the last note.</summary>
public sealed record MapSheet(double Seconds, double NotesPerSecond, double PeakEbpm, double JumpDistance, int Bombs, int Walls, int Dodge, int Crouch, int Arcs, int Chains,
    double Linear, double Multi, string Format, List<string> Needs, List<string> Uses, SheetGraph? Graph)
{
    /// <summary>Goes up when the content changes: sheets are then made again when somebody opens the map.</summary>
    public const int Version = 1;
    const int Smooth = 8;

    /// <summary>Half the way a note flies towards the player takes at least a quarter of a beat, and by default at most 18 metres.</summary>
    internal static double JumpDistanceOf(double njs, double bpm, double offset)
    {
        if (njs <= 0 || bpm <= 0) return 0;
        double beat = 60 / bpm, half = 4;
        while (njs * beat * half > 17.999) half /= 2;
        return njs * beat * Math.Max(.25, half + offset) * 2;
    }

    internal static MapSheet Make(DifficultySet set, RatingResult? rating, double bpm, JsonNode? entry)
    {
        var data = set.Data;
        var times = data.Notes.Select(n => (double)n.Seconds).ToList();
        double seconds = times.Count > 1 ? times.Max() - times.Min() : 0;
        var custom = entry.Any("_customData", "customData");
        List<string> Mods(params string[] names) => [.. (custom.Any(names) as JsonArray ?? []).Select(n => n.Text()).OfType<string>().Distinct().Take(12)];
        var needs = Mods("_requirements", "requirements");
        var lack = rating?.LackMapCalculation;
        static double Share(double? v) => v is { } n && double.IsFinite(n) ? Math.Round(Math.Clamp(n, 0, 1), 4) : 0;
        return new(Math.Round(seconds, 1), seconds > 0 ? Math.Round(data.Notes.Count / seconds, 2) : 0, Math.Round(lack?.PeakEbpm ?? 0), Math.Round(JumpDistanceOf(set.BeatMap._noteJumpMovementSpeed, bpm, set.BeatMap._noteJumpStartBeatOffset), 2),
            data.Bombs.Count, data.Walls.Count, lack?.Statistics?.DodgeWalls ?? 0, lack?.Statistics?.CrouchWalls ?? 0, data.Arcs.Count, data.Chains.Count, Share(lack?.LinearPercentage), Share(lack?.MultiPercentage),
            data.SourceVersion ?? data.Version, needs, [.. Mods("_suggestions", "suggestions").Except(needs)], rating?.Breakdown is { } b ? GraphOf(b) : null);
    }

    static SheetGraph? GraphOf(RatingBreakdown b)
    {
        if (b.Speed.Length < 2) return null;
        static double[] Relative(double[] raw)
        {
            var some = raw.Where(v => double.IsFinite(v) && v > 0).ToList();
            double mean = some.Count > 0 ? some.Average() : 0;
            return [.. raw.Select(v => mean > 0 && double.IsFinite(v) ? Math.Round(Math.Clamp(v / mean, 0, 99), 3) : 0)];
        }
        // What is lost of the 15 points for the centre. The other 100 points of a cut hardly ever go
        double At(int i)
        {
            int from = Math.Max(0, i - Smooth), to = Math.Min(b.Acc.Length - 1, i + Smooth);
            var near = Enumerable.Range(from, to - from + 1).Select(j => b.Acc[j]).Where(v => double.IsFinite(v) && v > 0).ToList();
            return near.Count > 0 ? Math.Round(1 - Math.Clamp(near.Average(), 0, 1) * 15 / 115, 4) : 0;
        }
        return new(b.Start, Relative(b.Speed), Relative(b.Tech), Relative(b.Acc), [.. Enumerable.Range(0, b.Acc.Length).Select(At)]);
    }
}

/// <summary>Sheets are kept from rating a map. Those of maps rated before, or not at all, are made when somebody opens them.</summary>
public sealed class MapSheets(Store store, IMapSource source, MapRater rater, ILogger<MapSheets> log)
{
    readonly SemaphoreSlim gate = new(1);
    readonly ConcurrentDictionary<long, Lazy<Task<MapSheet?>>> making = new();

    /// <summary>Null when the map can't be read or isn't on BeatSaver.</summary>
    public async Task<MapSheet?> GetAsync(Difficulty map, CancellationToken cancel)
    {
        if (store.SheetOf(map.Id) is { } known) return known.Sheet;
        // Goes on when the one who asked leaves: the next one gets it at once
        var made = making.GetOrAdd(map.Id, _ => new(() => Task.Run(() => MakeAsync(map))));
        try { return await made.Value.WaitAsync(cancel); }
        finally { if (made.Value.IsCompleted) making.TryRemove(map.Id, out _); }
    }

    async Task<MapSheet?> MakeAsync(Difficulty map)
    {
        await gate.WaitAsync();
        bool had = source.HasFolder(map.Hash);
        try
        {
            MapSheet? sheet = null;
            if (await source.GetFolderAsync(map.Hash, CancellationToken.None) is { } folder)
            {
                try { sheet = rater.Rate(folder, map.Mode, map.Name)?.Sheet; }
                catch (Exception e) when (e is not MapUnavailableException) { log.LogWarning(e, "{Hash} {Mode} {Difficulty} has no sheet", map.Hash, map.Mode, map.Name); }
            }
            store.SaveSheet(map.Id, sheet);
            return sheet;
        }
        finally
        {
            if (!had) source.Forget(map.Hash);
            gate.Release();
        }
    }
}
