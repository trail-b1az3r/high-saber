using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;
using StbImageSharp;

namespace HighSaber.Server.Community;

/// <summary>An event or post somebody made on the website. At: when the event starts or the post was made, in unix seconds.</summary>
public sealed record Made(long Id, string Kind, string Slug, string Title, string Text, long At, List<MapRef> Maps, long Picture, long Player, string PlayerName)
{
    public const string Event = "event", Post = "post";
}

/// <summary>What the page sends. Starts: null for now.</summary>
public sealed record MadeWish(string? Kind, string? Title, string? Text, long? Starts, List<MapRef>? Maps);

/// <summary>A map with every difficulty it has, to pick from.</summary>
public sealed record Choice(SongInfo Song, List<ChoiceDifficulty> Difficulties);
public sealed record ChoiceDifficulty(string Mode, string Difficulty, string? State, double Stars);

/// <summary>What event managers do: they make, change and delete events and news posts.</summary>
public sealed partial class EventDesk(Store store, IBatchSource source, StorageService storage, TimeProvider time, string folder, ILogger<EventDesk> log)
{
    public const int MostMaps = 34, LongestTitle = 60, LongestAbout = 500, LongestPost = 1500, MostBytes = 4 * 1024 * 1024, Side = 360, LowSide = 240;
    const int LargestSide = 2048;
    /// <summary>Every difficulty of a map that was looked up, so that saving doesn't ask BeatSaver again.</summary>
    readonly ConcurrentDictionary<string, List<BatchMap>> known = new();

    [GeneratedRegex("^[0-9a-fA-F]{1,6}$")] private static partial Regex Key();
    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex Gaps();

    long Now => time.GetUtcNow().ToUnixTimeSeconds();

    async Task<List<BatchMap>> MapAsync(string hash, CancellationToken cancel)
    {
        if (known.TryGetValue(hash, out var before)) return before;
        List<BatchMap> found = [];
        try { found = await source.GetMapAsync(hash, cancel); }
        catch (Exception e) when (IsOffline(e, cancel)) { log.LogInformation("{Hash} could not be looked up: {Reason}", hash, e.Message); }
        // A map that left BeatSaver, or while that is out of reach: what this server has of it
        if (found.Count == 0) return [.. store.DifficultiesOf(hash).Select(d => new BatchMap(0, d.Song, d.Mode, d.Name))];
        return Keep(found);
    }

    List<BatchMap> Keep(List<BatchMap> found)
    {
        if (known.Count > 1000) known.Clear();
        return known[found[0].Song.Hash] = found;
    }

    static bool IsOffline(Exception e, CancellationToken cancel) => e is HttpRequestException or System.Text.Json.JsonException || e is TaskCanceledException && !cancel.IsCancellationRequested;

    /// <summary>The map with this hash, or behind a link or BeatSaver code, ranked or not.</summary>
    public async Task<(Choice? Map, int Status, string? Problem)> FindAsync(string wish, CancellationToken cancel)
    {
        wish = wish.Trim();
        List<BatchMap> found;
        if (BeatSaverSource.IsHash(wish)) found = await MapAsync(wish.ToLowerInvariant(), cancel);
        else
        {
            string link = Key().IsMatch(wish) ? "https://beatsaver.com/maps/" + wish : wish;
            if (BeatLeaderBatches.AddressOf(link) == null) return (null, 400, "Pick a map from the list, or paste its BeatSaver link or code.");
            try { found = await source.GetLinkedAsync(link, cancel); }
            catch (Exception e) when (IsOffline(e, cancel)) { return (null, 503, "The map couldn't be looked up. Try again in a few minutes."); }
            // A link to one leaderboard gives only its difficulty
            if (found.Count > 0 && await MapAsync(found[0].Song.Hash, cancel) is { Count: > 0 } whole) found = whole;
        }
        if (found.Count == 0) return (null, 404, "There is no map behind this link.");
        return (new(found[0].Song, [.. found.Where(m => MapRater.IsDifficulty(m.Difficulty)).Select(m => store.FindDifficulty(m.Song.Hash, m.Mode, m.Difficulty) is { } d ? new ChoiceDifficulty(m.Mode, m.Difficulty, d.State, d.Stars) : new(m.Mode, m.Difficulty, null, 0))]), 200, null);
    }

    /// <summary>Makes something new, or changes it when Id is given. Gives its number, or what is wrong.</summary>
    public async Task<(long Id, int Status, string? Problem)> SaveAsync(long player, long? id, MadeWish wish, CancellationToken cancel)
    {
        Made? old = null;
        if (id is { } number && (old = store.FindMade(number)) == null) return (0, 404, "It has been deleted.");
        string kind = old?.Kind ?? wish.Kind ?? "", title = wish.Title?.Trim() ?? "", text = (wish.Text ?? "").Replace("\r\n", "\n").Trim();
        if (kind is not (Made.Event or Made.Post)) return (0, 400, "Choose news or an event.");
        if (title.Length is 0 or > LongestTitle || !Profiles.IsPlain(title)) return (0, 400, $"Choose a title of 1 to {LongestTitle} characters.");
        int longest = kind == Made.Event ? LongestAbout : LongestPost;
        if (text.Length > longest || !Profiles.IsPlain(text.Replace("\n", "").Replace("\u200d", ""))) return (0, 400, $"Keep the description to {longest} characters.");
        long at = old?.At ?? Now;
        List<MapRef> maps = old?.Maps ?? [];
        // The places and awards of an event that is over stay as they are
        if (kind == Made.Event && !(old != null && Now >= Events.EndOf(old.At, time)))
        {
            var (chosen, status, problem) = await ChooseAsync(wish.Maps ?? [], cancel);
            if (problem != null) return (0, status, problem);
            maps = chosen;
            // One that has begun can't begin again, and none begins in the past, or runs from before it was made would count
            if (old == null || old.At > Now) at = Math.Max(wish.Starts ?? Now, Now);
            if (at > Now + 366L * 24 * 60 * 60) return (0, 400, "Choose a start within a year.");
        }
        if (old == null) id = store.AddMade(kind, Slug(title), title, text, at, maps, player); else store.ChangeMade(old.Id, title, text, at, maps);
        log.LogInformation("Player {Player} {Did} the {Kind} {Id}", player, old == null ? "made" : "changed", kind, id);
        return (id!.Value, 200, null);
    }

    static string Slug(string title) => Gaps().Replace(title.ToLowerInvariant(), "-").Trim('-') is { Length: > 0 } slug ? slug : "event";

    /// <summary>Checks the maps and makes sure this server knows them. They aren't ranked by this.</summary>
    async Task<(List<MapRef> Maps, int Status, string? Problem)> ChooseAsync(List<MapRef> wish, CancellationToken cancel)
    {
        var maps = wish.Select(m => m with { Hash = (m.Hash ?? "").ToLowerInvariant() }).Distinct().ToList();
        var songs = maps.Select(m => m.Hash).Distinct().ToList();
        if (songs.Count == 0) return ([], 400, "Add at least one map.");
        if (songs.Count > MostMaps) return ([], 400, $"An event has room for {MostMaps} maps.");
        foreach (var group in maps.GroupBy(m => m.Hash))
        {
            if (group.All(m => store.FindDifficulty(m.Hash, m.Mode ?? "", m.Difficulty ?? "") is { Song.Name.Length: > 0 })) continue;
            var found = BeatSaverSource.IsHash(group.Key) ? await MapAsync(group.Key, cancel) : [];
            foreach (var map in group)
            {
                if (found.FirstOrDefault(f => f.Mode == map.Mode && f.Difficulty == map.Difficulty && MapRater.IsDifficulty(f.Difficulty)) is not { } one) return ([], 400, "One of the maps can't be found. Remove it and add it again.");
                store.AddDifficulty(map.Hash, map.Mode, map.Difficulty, one.Song, false);
                store.NameSong(map.Hash, map.Mode, map.Difficulty, one.Song);
            }
        }
        return (maps, 200, null);
    }

    public bool Delete(long player, long id)
    {
        if (store.FindMade(id) == null) return false;
        store.DeleteMade(id);
        if (Directory.Exists(folder)) File.Delete(PathOf(id));
        log.LogInformation("Player {Player} deleted the event or post {Id}", player, id);
        return true;
    }

    // ---- pictures ----

    string PathOf(long id) => Path.Combine(folder, $"made-{id}.png");
    public string? PictureOf(Made made) => made.Picture > 0 && File.Exists(PathOf(made.Id)) ? PathOf(made.Id) : null;

    /// <summary>What a picture's side is now: less when a tenth or less of the room for replays is left.</summary>
    public int SideNow => storage.Overview(0) is { } room && room.Left * 10 <= room.Total ? LowSide : Side;

    /// <summary>Keeps the middle of a PNG, made small. Browsers turn a WebP into one first. Gives what is wrong, or null.</summary>
    public string? SetPicture(long id, byte[] file)
    {
        if (store.FindMade(id) is not { } made) return "It has been deleted.";
        ImageResult picture;
        try
        {
            if (!file.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']) || Profiles.ImageOf(file) is not { } size) return "Choose a PNG or WebP picture.";
            if (size.Width > LargestSide || size.Height > LargestSide) return "This picture is too large.";
            picture = ImageResult.FromMemory(file, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception) { return "This picture is damaged."; }
        // Never larger than it came
        int side = Math.Min(SideNow, Math.Min(picture.Width, picture.Height));
        Directory.CreateDirectory(folder);
        string to = PathOf(id), draft = $"{to}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(draft, EventPictures.Png(EventPictures.Square(picture, side), side, side));
        File.Move(draft, to, true);
        store.SetMadePicture(id, Math.Max(Now, made.Picture + 1));
        return null;
    }

    public void RemovePicture(long id)
    {
        store.SetMadePicture(id, 0);
        if (Directory.Exists(folder)) File.Delete(PathOf(id));
    }
}

/// <summary>Measures the maps of events that aren't ranked, so that they are worth something there. That doesn't rank them.</summary>
public sealed class EventMaps(Store store, Events events, IMapSource source, MapRater rater, ILogger<EventMaps> log) : BackgroundService
{
    static readonly TimeSpan Look = TimeSpan.FromSeconds(10), Again = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            var wait = Look;
            try { if (!await MeasureAsync(stopping)) wait = Again; }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The maps of events could not be measured"); wait = Again; }
            await Task.Delay(wait, stopping);
        }
    }

    /// <summary>False when BeatSaver doesn't answer.</summary>
    public async Task<bool> MeasureAsync(CancellationToken cancel)
    {
        foreach (var map in events.All.Where(e => events.StateOf(e) != "over").SelectMany(events.MapsOf).Where(m => m.State is not ("ranked" or "pending")).DistinctBy(m => m.Id).Where(m => store.EventRatingOf(m.Id) == null).ToList())
        {
            if (GameSongs.Is(map.Hash))
            {
                // Measured already, or once somebody has cleared it
                if (map.State == "rated") store.SetEventRating(map.Id, map.MaxScore, map.Ratings);
                continue;
            }
            bool had = source.HasFolder(map.Hash);
            RatedMap? rated = null;
            try { if (await source.GetFolderAsync(map.Hash, cancel) is { } folder) rated = await Task.Run(() => rater.Rate(folder, map.Mode, map.Name), cancel); }
            catch (MapUnavailableException e) { log.LogInformation("{Hash} will be measured later: {Reason}", map.Hash, e.Message); return false; }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "{Hash} {Mode} {Difficulty} can't be measured", map.Hash, map.Mode, map.Name); }
            store.SetEventRating(map.Id, rated?.MaxScore ?? 0, rated?.Ratings ?? []);
            if (!had) source.Forget(map.Hash);
        }
        return true;
    }
}
