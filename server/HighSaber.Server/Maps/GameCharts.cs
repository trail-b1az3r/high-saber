using System.Collections.Concurrent;
using System.Text.Json;
using HighSaber.Server.Accounts;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Data;
using HighSaber.Server.Scores;
using ReplayDecoder;

namespace HighSaber.Server.Maps;

/// <summary>
/// Previews and sheets of the game's own songs in the list. Their files are only on headsets, so both are made from a whole run, which has every note:
/// one from here, or else a public one from BeatLeader. The run itself isn't kept. What it can't say, such as walls nobody hit, stays out.
/// </summary>
public sealed class GameCharts(Store store, ReplayFiles files, IPlayerSource source, GameSongs songs, MapRater rater, TimeProvider clock, string folder, ILogger<GameCharts> log)
{
    /// <summary>Replays to open for one map before giving up, and how long until the next look.</summary>
    const int Most = 4;
    static readonly TimeSpan Again = TimeSpan.FromHours(6);

    readonly SemaphoreSlim gate = new(2);
    readonly ConcurrentDictionary<long, Lazy<Task>> making = new();
    readonly ConcurrentDictionary<long, DateTimeOffset> without = new();

    // Only maps of the list get here, so the names are safe for a file
    string PathOf(GameMap map) => Path.Combine(folder, $"{map.Song.Hash}-{map.Mode}-{map.Difficulty}.json");

    /// <summary>The notes and lights as JSON, like those of other maps. Null when the song isn't in the list, or no whole run is known.</summary>
    /// <exception cref="MapUnavailableException">BeatLeader can't be reached.</exception>
    public async Task<byte[]?> SceneAsync(Difficulty map, CancellationToken cancel)
    {
        if (songs.Find(map.Hash, map.Mode, map.Name) is not { } known) return null;
        string path = PathOf(known);
        if (!File.Exists(path)) await MakeOnceAsync(map, known, cancel);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancel) : null;
    }

    /// <summary>Without a run, only what the list says. Null when the song isn't in it.</summary>
    public async Task<MapSheet?> SheetAsync(Difficulty map, CancellationToken cancel)
    {
        if (songs.Find(map.Hash, map.Mode, map.Name) is not { } known) return null;
        if (store.SheetOf(map.Id)?.Sheet is { } ready) return ready;
        try { await MakeOnceAsync(map, known, cancel); }
        catch (MapUnavailableException) { }
        return store.SheetOf(map.Id)?.Sheet ?? Told(known, new(0, known.Song.Duration > 0 ? Math.Round(known.Map.Notes / known.Song.Duration, 2) : 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, "", [], [], null));
    }

    /// <summary>Bombs and walls are the list's: a run only has those that were hit. The way they fly is the player's own setting.</summary>
    static MapSheet Told(GameMap known, MapSheet sheet) => sheet with { Bombs = known.Bombs, Walls = known.Walls, Dodge = 0, Crouch = 0, JumpDistance = 0, Format = "" };

    async Task MakeOnceAsync(Difficulty map, GameMap known, CancellationToken cancel)
    {
        if (without.TryGetValue(map.Id, out var until) && until > clock.GetUtcNow()) return;
        // Goes on when the one who asked leaves: the next one gets it at once
        var made = making.GetOrAdd(map.Id, _ => new(() => Task.Run(() => MakeAsync(map, known))));
        try { await made.Value.WaitAsync(cancel); }
        finally { if (made.Value.IsCompleted) making.TryRemove(map.Id, out _); }
    }

    async Task MakeAsync(Difficulty map, GameMap known)
    {
        await gate.WaitAsync();
        try
        {
            if (await WholeRunAsync(map, known) is not { } run)
            {
                without[map.Id] = clock.GetUtcNow() + Again;
                log.LogInformation("No whole run of {Song} {Mode} {Difficulty} is known", known.Song.Name, map.Mode, map.Name);
                return;
            }
            using var chart = new ReplayChart(run, null, map.Mode, map.Name, known.Map.Njs, known.Song.Bpm);
            if (MapSceneReader.Read(chart.Folder, map.Mode, map.Name) is not { } scene) { without[map.Id] = clock.GetUtcNow() + Again; return; }
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { lights = scene.Lights, objects = scene.Objects, played = new { }, song = known.Song.Name }, JsonSerializerOptions.Web);
            Directory.CreateDirectory(folder);
            string path = PathOf(known);
            await File.WriteAllBytesAsync(path + ".tmp", json);
            File.Move(path + ".tmp", path, true);
            if (rater.Off) return;
            try { if (rater.Rate(chart.Folder, map.Mode, map.Name)?.Sheet is { } sheet) store.SaveSheet(map.Id, Told(known, sheet)); }
            catch (Exception e) when (e is not MapUnavailableException) { log.LogWarning(e, "{Hash} {Mode} {Difficulty} has no sheet", map.Hash, map.Mode, map.Name); }
        }
        finally { gate.Release(); }
    }

    async Task<Replay?> WholeRunAsync(Difficulty map, GameMap known)
    {
        foreach (var score in store.Leaderboard(map.Id).Where(s => files.Has(s.Id)).Take(Most))
            if (files.Load(score.Id)?[BsrpFile.Bsor] is { } own && Whole(own, known) is { } run) return run;
        try
        {
            foreach (string address in await source.GetRunsAsync(known.Board, Most, CancellationToken.None))
                if (await source.GetReplayAsync(address, CancellationToken.None) is { } bsor && Whole(bsor, known) is { } run) return run;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { throw new MapUnavailableException("BeatLeader can't be reached.", e); }
        return null;
    }

    /// <summary>Null unless it has as many notes as the map, the way the map has them: left-handed players see it mirrored, and No Arrows hides the directions.</summary>
    static Replay? Whole(byte[] bsor, GameMap known)
    {
        try
        {
            var replay = ReplayReader.Read(bsor).Replay;
            if (replay.info.leftHanded || replay.info.modifiers.Contains("NA")) return null;
            return replay.notes.Select(n => new NoteParams(n.noteID, n.eventType)).Count(n => n.colorType is 0 or 1 && n.scoringType is not (ScoringType.ChainLink or ScoringType.ChainLinkArcHead)) == known.Map.Notes ? replay : null;
        }
        catch (RejectedException) { return null; }
    }
}
