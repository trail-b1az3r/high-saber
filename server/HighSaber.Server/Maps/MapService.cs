using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using beatleader_analyzer;
using beatleader_parser;
using HighSaber.Server.Ratings;
using Parser.Map;
using Parser.Map.Difficulty.V3.Grid;
using Parser.Utils;
using RatingAPI.Controllers;
using RatingAPI.Pp;

namespace HighSaber.Server.Maps;

public sealed record SongInfo(string Hash, string Key, string Name, string Author, string Mapper, string Cover, double Bpm, double Duration, string Pack = "");

public sealed record RatedMap(int MaxScore, int Notes, double Njs, Dictionary<string, SpeedRating> Ratings, MapSheet? Sheet = null);

/// <summary>The map could not be fetched now (offline, rate limited). Worth another try later.</summary>
public sealed class MapUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public interface IMapSource
{
    /// <summary>Song details, or null when BeatSaver doesn't have the map.</summary>
    Task<SongInfo?> GetSongAsync(string hash, CancellationToken cancel);
    /// <summary>Folder with the map's files, or null when BeatSaver doesn't have it.</summary>
    Task<string?> GetFolderAsync(string hash, CancellationToken cancel);
    /// <summary>When the map was first published. Null when nobody knows, such as for a map that left BeatSaver.</summary>
    Task<DateTimeOffset?> GetMadeAsync(string hash, CancellationToken cancel) => Task.FromResult<DateTimeOffset?>(null);
    /// <summary>How many like the map on BeatSaver. Null when it isn't there.</summary>
    Task<int?> GetLikesAsync(string hash, CancellationToken cancel) => Task.FromResult<int?>(null);
    /// <summary>What mappers tagged up to 50 maps with on BeatSaver, by hash in small letters. Maps it doesn't have are left out. Null when nobody knows.</summary>
    Task<Dictionary<string, string[]>?> GetTagsAsync(IReadOnlyCollection<string> hashes, CancellationToken cancel) => Task.FromResult<Dictionary<string, string[]>?>(null);
    /// <summary>Whether the map's files are here already.</summary>
    bool HasFolder(string hash) => true;
    /// <summary>Marks the map data as recently used by a replay viewer.</summary>
    void MarkWatched(string hash, DateTimeOffset at) { }
    /// <summary>Removes map-cache entries whose replay-view marker is older than the cutoff.</summary>
    Task<int> PruneWatchedBeforeAsync(DateTimeOffset before, CancellationToken cancel) => Task.FromResult(0);
    /// <summary>Deletes the map's files. They are downloaded again when needed.</summary>
    void Forget(string hash) { }
}

public sealed class BeatSaverSource(HttpClient http, string mapsFolder) : IMapSource
{
    const long MaxZip = 512L * 1024 * 1024, MaxUnpacked = 1024L * 1024 * 1024;
    readonly ConcurrentDictionary<string, Lazy<Task<string?>>> downloads = new();
    readonly ConcurrentDictionary<string, SemaphoreSlim> folderLocks = new();
    // Folders looked over since the server started: each once, the first time it is used
    readonly ConcurrentDictionary<string, byte> checkedFolders = new();

    string WatchedFolder => Path.Combine(mapsFolder, ".watched");
    string WatchedMarker(string hash) => Path.Combine(WatchedFolder, hash);

    public static bool IsHash(string hash) => hash.Length == 40 && hash.All(char.IsAsciiHexDigit);

    Task<JsonNode?> FetchAsync(string hash, CancellationToken cancel) => IsHash(hash) ? AskAsync(hash, cancel) : Task.FromResult<JsonNode?>(null);

    public async Task<Dictionary<string, string[]>?> GetTagsAsync(IReadOnlyCollection<string> hashes, CancellationToken cancel)
    {
        var asked = hashes.Where(IsHash).Select(h => h.ToLowerInvariant()).Distinct().ToList();
        if (asked.Count == 0) return [];
        static string[] Tags(JsonNode? map) => [.. (map?["tags"] as JsonArray ?? []).Select(t => t.Text()).OfType<string>()];
        var answer = await AskAsync(string.Join(',', asked), cancel);
        // For one hash it answers with the map itself
        if (asked.Count == 1) return answer == null ? [] : new() { [asked[0]] = Tags(answer) };
        return (answer as JsonObject ?? []).Where(m => m.Value != null).ToDictionary(m => m.Key.ToLowerInvariant(), m => Tags(m.Value));
    }

    /// <param name="hash">Or up to 50, with commas between them.</param>
    async Task<JsonNode?> AskAsync(string hash, CancellationToken cancel)
    {
        try
        {
            using var response = await http.GetAsync($"https://api.beatsaver.com/maps/hash/{hash}", cancel);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel));
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is TaskCanceledException && !cancel.IsCancellationRequested)
        {
            throw new MapUnavailableException("BeatSaver could not be reached.", e);
        }
    }

    static JsonNode? VersionOf(JsonNode map, string hash) =>
        map["versions"].Items().FirstOrDefault(v => string.Equals(v["hash"].Text(), hash, StringComparison.OrdinalIgnoreCase))
        // BeatSaver's hash endpoint can still resolve a map after its old version has been replaced.
        // In that case use its current published version rather than declaring the map missing.
        ?? map["versions"].Items().FirstOrDefault(v => v["state"].Text() == "Published");

    public async Task<SongInfo?> GetSongAsync(string hash, CancellationToken cancel)
    {
        var map = await FetchAsync(hash, cancel);
        if (map == null) return await GetFolderAsync(hash, cancel) is { } folder ? RemovedMap.Song(folder, hash) : null;
        var meta = map["metadata"];
        string name = string.Join(' ', new[] { meta?["songName"].Text(), meta?["songSubName"].Text() }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new(hash.ToLowerInvariant(), map["id"].Text() ?? "", name, meta?["songAuthorName"].Text() ?? "", meta?["levelAuthorName"].Text() ?? "",
            VersionOf(map, hash)?["coverURL"].Text() ?? "", (meta?["bpm"]).Num(), (meta?["duration"]).Num());
    }

    public async Task<DateTimeOffset?> GetMadeAsync(string hash, CancellationToken cancel) =>
        DateTimeOffset.TryParse((await FetchAsync(hash, cancel))?["uploaded"].Text(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    public async Task<int?> GetLikesAsync(string hash, CancellationToken cancel) => await FetchAsync(hash, cancel) is { } map ? (int)(map["stats"]?["upvotes"]).Num() : null;

    public async Task<string?> GetFolderAsync(string hash, CancellationToken cancel)
    {
        if (!IsHash(hash)) return null;
        hash = hash.ToLowerInvariant();
        var gate = folderLocks.GetOrAdd(hash, _ => new(1));
        await gate.WaitAsync(cancel);
        try
        {
            string folder = Path.Combine(mapsFolder, hash);
            Lazy<Task<string?>> download;
            if (Directory.Exists(folder))
            {
                if (!checkedFolders.TryAdd(hash, 0)) return folder;
                MapHealth.MakeReadable(folder);
                if (MapHealth.IsWhole(folder)) return folder;
                // Broken: fetched again, and kept as it is if that can't be done
                download = downloads.GetOrAdd(hash, h => new(() => RepairAsync(h, folder)));
            }
            // One download per map, shared by everyone who waits for it
            else download = downloads.GetOrAdd(hash, h => new(() => DownloadAsync(h, folder)));
            try { return await download.Value.WaitAsync(cancel); }
            finally { if (download.Value.IsCompleted) downloads.TryRemove(hash, out _); }
        }
        finally { gate.Release(); }
    }

    /// <summary>A map whose files are damaged, downloaded anew. The old files stay aside meanwhile, and come back when the new ones can't be had or aren't whole either.</summary>
    async Task<string?> RepairAsync(string hash, string folder)
    {
        string aside = folder + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { Directory.Move(folder, aside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return folder; }
        try
        {
            if (await DownloadAsync(hash, folder) is { } fresh && MapHealth.IsWhole(fresh)) { TryDelete(aside); return fresh; }
        }
        catch (MapUnavailableException) { }
        if (MapHealth.IsWhole(folder)) { TryDelete(aside); return folder; }
        TryDelete(folder);
        try { Directory.Move(aside, folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Directory.Exists(folder) ? folder : null;
    }

    static void TryDelete(string folder) { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    public bool HasFolder(string hash) => IsHash(hash) && Directory.Exists(Path.Combine(mapsFolder, hash.ToLowerInvariant()));

    public void MarkWatched(string hash, DateTimeOffset at)
    {
        if (!IsHash(hash)) return;
        hash = hash.ToLowerInvariant();
        var gate = folderLocks.GetOrAdd(hash, _ => new(1));
        gate.Wait();
        try
        {
            try
            {
                Directory.CreateDirectory(WatchedFolder);
                string marker = WatchedMarker(hash);
                using (File.Create(marker)) { }
                File.SetLastWriteTimeUtc(marker, at.UtcDateTime);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Replay viewing must still work if cache bookkeeping cannot be written.
            }
        }
        finally { gate.Release(); }
    }

    public async Task<int> PruneWatchedBeforeAsync(DateTimeOffset before, CancellationToken cancel)
    {
        if (!Directory.Exists(WatchedFolder)) return 0;
        int removed = 0;
        foreach (string marker in Directory.EnumerateFiles(WatchedFolder))
        {
            cancel.ThrowIfCancellationRequested();
            string hash = Path.GetFileName(marker);
            if (!IsHash(hash)) continue;
            var gate = folderLocks.GetOrAdd(hash, _ => new(1));
            await gate.WaitAsync(cancel);
            try
            {
                if (!File.Exists(marker) || new DateTimeOffset(File.GetLastWriteTimeUtc(marker), TimeSpan.Zero) >= before) continue;
                string folder = Path.Combine(mapsFolder, hash);
                bool existed = Directory.Exists(folder);
                try
                {
                    if (existed) Directory.Delete(folder, true);
                    File.Delete(marker);
                    checkedFolders.TryRemove(hash, out _);
                    if (existed) removed++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Keep the marker so a later pass can retry the cleanup.
                }
            }
            finally { gate.Release(); }
        }
        return removed;
    }

    public void Forget(string hash)
    {
        if (!IsHash(hash)) return;
        hash = hash.ToLowerInvariant();
        var gate = folderLocks.GetOrAdd(hash, _ => new(1));
        gate.Wait();
        try
        {
            // Moved first, so nobody finds half a map
            string old = Path.Combine(mapsFolder, hash), gone = old + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { if (Directory.Exists(old)) { Directory.Move(old, gone); Directory.Delete(gone, true); } }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            try { File.Delete(WatchedMarker(hash)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        finally { gate.Release(); }
    }

    async Task<string?> DownloadAsync(string hash, string folder)
    {
        var map = await FetchAsync(hash, CancellationToken.None);
        // Removed maps are often still on the download server
        bool removed = map == null;
        if ((removed ? $"https://cdn.beatsaver.com/{hash}.zip" : VersionOf(map!, hash)?["downloadURL"].Text()) is not { } url) return null;
        string temporary = folder + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(temporary);
        try
        {
            string zip = Path.Combine(temporary, "map.zip");
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                if (removed && response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > MaxZip) throw new InvalidDataException("The map is too large.");
                await using var file = File.Create(zip);
                await response.Content.CopyToAsync(file);
            }
            string files = Path.Combine(temporary, "files");
            using (var archive = ZipFile.OpenRead(zip))
            {
                if (archive.Entries.Sum(e => e.Length) > MaxUnpacked) throw new InvalidDataException("The map is too large.");
                archive.ExtractToDirectory(files);
            }
            // The modes a zip carries can lock the server out of its own files
            MapHealth.MakeReadable(files);
            // Nobody vouches for these but the hash
            if (removed && RemovedMap.HashOf(files) != hash) return null;
            Directory.Move(files, folder);
            return folder;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException)
        {
            if (Directory.Exists(folder)) return folder;
            throw new MapUnavailableException("The map could not be downloaded.", e);
        }
        finally { try { Directory.Delete(temporary, true); } catch (IOException) { } }
    }
}

/// <summary>Rates a difficulty: BeatLeader's v4.1 engine, then HighSaber's pattern layer.</summary>
public sealed class MapRater(ILoggerFactory logs)
{
    /// <summary>On a server that must not run models: the engine asks small neural networks for its accuracy and tech ratings.</summary>
    public bool Off { get; init; }

    // The engine reads the map's folder name as the hash
    static readonly string[] Speeds = ["none", "SS", "FS", "SFS"];

    static readonly Dictionary<string, int> Ranks = new() { ["Easy"] = 1, ["Normal"] = 3, ["Hard"] = 5, ["Expert"] = 7, ["ExpertPlus"] = 9 };

    public static bool IsDifficulty(string name) => Ranks.ContainsKey(name);

    /// <summary>What the engine's Get does with a map it reads itself. It doesn't rate fewer than 20 notes, but a map that has them can be mostly poodles.</summary>
    static Dictionary<string, RatingResult> RateSet(RatingsController engine, DifficultySet set, string mode, string difficulty, double bpm)
    {
        var results = Speeds.ToDictionary(s => s, s => engine.GetBLRatings(set, mode, difficulty, bpm, PpV1.TimescaleOf(s == "SFS" ? "SF" : s)));
        RatingsController.UseNomodHighPass(results);
        RatingsController.BlendLowNoteSpeeds(results);
        RatingsController.BlendLowStarSpeeds(results);
        return results;
    }

    /// <summary>The swings that Rate measures stamina from, without the rating engine. Null when the folder has no such difficulty.</summary>
    public static List<Analyzer.BeatmapScanner.Data.SwingData>? Swings(string folder, string mode, string difficulty)
    {
        var noodle = NoodleNotes.Load(folder, mode, difficulty);
        var map = noodle?.Map ?? new Parse().TryLoadPath(folder, mode, difficulty);
        var set = noodle?.Cut ?? map?.Difficulties.FirstOrDefault(d => d.Characteristic == mode && d.Difficulty == difficulty);
        if (map == null || set == null) return null;
        set.Data.Walls = ObjectAnalyzer.Walls(set.Data.Walls);
        set.Data.Arcs = [];
        set.Data.Notes = DotCircles.Thin(Poodles.Thin(set.Data.Notes));
        return new Analyze().GetRating(set.Data, mode, difficulty, map.Info._beatsPerMinute)?.SwingData ?? [];
    }

    /// <summary>Null when the folder has no such difficulty or it can't be rated (fewer than 20 notes).</summary>
    public RatedMap? Rate(string folder, string mode, string difficulty)
    {
        if (Off) throw new MapUnavailableException("Maps are only rated on the main server.");
        var noodle = NoodleNotes.Load(folder, mode, difficulty);
        var map = noodle?.Map ?? new Parse().TryLoadPath(folder, mode, difficulty);
        var set = noodle?.Cut ?? map?.Difficulties.FirstOrDefault(d => d.Characteristic == mode && d.Difficulty == difficulty);
        if (map == null || set == null) return null;

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["MapsPath"] = Path.GetDirectoryName(Path.GetFullPath(folder)) }).Build();
        using var engine = new RatingsController(configuration, logs.CreateLogger<RatingsController>());
        var scored = noodle?.Scored ?? set;
        var whole = (Walls: scored.Data.Walls, Arcs: scored.Data.Arcs);
        int maxScore = scored.MaxScore();
        // The engine gets the walls that matter, and no arcs: ObjectAnalyzer says what a note on one is worth
        List<Wall> walls = set.Data.Walls;
        List<Arc> arcs = set.Data.Arcs;
        set.Data.Walls = ObjectAnalyzer.Walls(walls);
        set.Data.Arcs = [];
        // A poodle is a few notes for the ratings, however many it has
        var notes = set.Data.Notes;
        set.Data.Notes = DotCircles.Thin(Poodles.Thin(notes));
        var results = notes.Count < 20 ? [] : RateSet(engine, set, mode, difficulty, map.Info._beatsPerMinute);

        var ratings = new Dictionary<string, SpeedRating>();
        if (results.TryGetValue("none", out var nomod) && nomod.LackMapCalculation.PassRating > 0)
        {
            var swings = new Analyze().GetRating(set.Data, mode, difficulty, map.Info._beatsPerMinute)?.SwingData ?? [];
            foreach (var (name, result) in results)
            {
                var lack = result.LackMapCalculation;
                var v41 = new MapRatings((float)result.AccRating, (float)lack.PassRating, (float)lack.TechRating,
                    PpCalculator.ToCurve(result.PointList), (float)result.PredictedAcc);
                string speed = name == "SFS" ? "SF" : name;
                double timescale = PpV1.TimescaleOf(speed);
                var patterns = PatternAnalyzer.Measure(swings, timescale);
                ratings[speed] = PpV1.Adjust(v41, patterns, StaminaAnalyzer.Measure(swings, timescale), ObjectAnalyzer.Measure(set.Data, walls, arcs, swings, timescale),
                    ReadingAnalyzer.Measure(swings, patterns, scored.BeatMap._noteJumpMovementSpeed, timescale));
            }
        }
        // The page of the map counts everything in it
        set.Data.Notes = notes;
        scored.Data.Walls = whole.Walls;
        scored.Data.Arcs = whole.Arcs;
        return new(maxScore, scored.Data.Notes.Count, scored.BeatMap._noteJumpMovementSpeed, ratings,
            MapSheet.Make(scored, results.GetValueOrDefault("none"), map.Info._beatsPerMinute, NoodleNotes.EntryOf(folder, mode, difficulty)));
    }
}
