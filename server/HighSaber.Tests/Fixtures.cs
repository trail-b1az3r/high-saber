using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Maps;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ReplayDecoder;

namespace HighSaber.Tests;

/// <summary>A made-up song of alternating swings, and replays of it.</summary>
static class Fixtures
{
    public const string Hash = "0123456789abcdef0123456789abcdef01234567", Unpublished = "ffffffffffffffffffffffffffffffffffffffff";
    public const int Notes = 200;
    const double Bpm = 120;

    // Left hand on even beats, right on odd; both down, up, down...
    static (double Beat, int X, int Y, int Color, int Direction) Note(int i) => (4 + i * 0.5, i % 2 == 0 ? 1 : 2, i / 2 % 2 == 0 ? 0 : 1, i % 2, i / 2 % 2 == 0 ? 1 : 0);
    public static float TimeOf(int i) => (float)(Note(i).Beat * 60 / Bpm);

    public static string WriteMap(string root, string hash = Hash)
    {
        string folder = Path.Combine(root, hash);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Info.dat"), JsonSerializer.Serialize(new
        {
            _version = "2.0.0", _songName = "Test", _songSubName = "", _songAuthorName = "Someone", _levelAuthorName = "Mapper", _beatsPerMinute = Bpm,
            _shuffle = 0, _shufflePeriod = 0.5, _previewStartTime = 0, _previewDuration = 10, _songFilename = "song.egg", _coverImageFilename = "cover.png",
            _environmentName = "DefaultEnvironment", _songTimeOffset = 0,
            _difficultyBeatmapSets = new[]
            {
                new
                {
                    _beatmapCharacteristicName = "Standard",
                    _difficultyBeatmaps = new[] { new { _difficulty = "Expert", _difficultyRank = 7, _beatmapFilename = "Expert.dat", _noteJumpMovementSpeed = 14, _noteJumpStartBeatOffset = 0 } },
                },
            },
        }));
        File.WriteAllText(Path.Combine(folder, "Expert.dat"), JsonSerializer.Serialize(new
        {
            version = "3.2.0", bpmEvents = Array.Empty<object>(), rotationEvents = Array.Empty<object>(),
            colorNotes = Enumerable.Range(0, Notes).Select(Note).Select(n => new { b = n.Beat, x = n.X, y = n.Y, c = n.Color, d = n.Direction, a = 0 }),
            bombNotes = Array.Empty<object>(), obstacles = Array.Empty<object>(), sliders = Array.Empty<object>(), burstSliders = Array.Empty<object>(),
            basicBeatmapEvents = new object[] { new { b = 4, et = 1, i = 3, f = 1, customData = new { color = new[] { 1, 0.5, 0 }, lightID = new[] { 1, 2 } } } },
            colorBoostBeatmapEvents = Array.Empty<object>(), lightColorEventBoxGroups = Array.Empty<object>(),
            lightRotationEventBoxGroups = Array.Empty<object>(), lightTranslationEventBoxGroups = Array.Empty<object>(), waypoints = Array.Empty<object>(),
        }));
        return folder;
    }

    public static Replay Replay(string hash = Hash, int notes = Notes, Func<int, NoteEventType>? result = null, Action<Replay>? change = null)
    {
        var replay = new Replay
        {
            info = new()
            {
                version = "0.1.0", gameVersion = "1.40.8", timestamp = "1", playerID = "1", playerName = "Someone else", platform = "oculus", trackingSystem = "Oculus",
                hmd = "Quest 3", controller = "Touch Plus", hash = hash.ToUpperInvariant(), songName = "Test", mapper = "Mapper", difficulty = "Expert", mode = "Standard",
                environment = "Default", modifiers = "", jumpDistance = 18, height = 1.75f,
            },
            saberOffsets = new() { leftSaberLocalRotation = Quaternion.identity, rightSaberLocalRotation = Quaternion.identity },
        };
        for (int i = 0; i < notes; i++)
        {
            var (_, x, y, color, direction) = Note(i);
            var type = result?.Invoke(i) ?? NoteEventType.good;
            float time = TimeOf(i);
            replay.notes.Add(new()
            {
                // Scoring type normal (3), as the recorder writes it
                noteID = 3 * 10000 + x * 1000 + y * 100 + color * 10 + direction, eventTime = time, spawnTime = time - 1, eventType = type,
                noteCutInfo = type is NoteEventType.miss or NoteEventType.bomb ? null! : new()
                {
                    speedOK = true, directionOK = type == NoteEventType.good, saberTypeOK = true, saberSpeed = 20, saberType = color, cutNormal = new(1, 0, 0),
                    beforeCutRating = 1, afterCutRating = 1, cutDistanceToCenter = 0.02f,
                },
            });
        }
        for (float t = 0; t < TimeOf(notes - 1) + 2; t += 0.02f)
        {
            // Hands point forward and move down for a quarter of a second, then up
            float phase = t % 1, height = 1 + (phase < 0.5f ? 0.5f - phase : phase - 0.5f) * 2;
            replay.frames.Add(new()
            {
                time = t, fps = 50, head = new() { position = new(0, 1.7f, 0), rotation = Quaternion.identity },
                leftHand = new() { position = new(-0.3f, height, 0.2f), rotation = Quaternion.identity },
                rightHand = new() { position = new(0.3f, height, 0.2f), rotation = Quaternion.identity },
            });
        }
        change?.Invoke(replay);
        return replay;
    }

    public static byte[] Bsor(Replay replay)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        ReplayEncoder.Encode(replay, writer);
        return stream.ToArray();
    }

    public static byte[] Bsrp(Replay replay, object? info = null, object? look = null, string? sabers = null)
    {
        var file = new BsrpFile { [BsrpFile.Bsor] = Bsor(replay) };
        if (info != null) file[BsrpFile.Info] = JsonSerializer.SerializeToUtf8Bytes(info);
        if (look != null) file[BsrpFile.Environment] = JsonSerializer.SerializeToUtf8Bytes(look);
        if (sabers != null) file[BsrpFile.Sabers] = Encoding.UTF8.GetBytes(sabers);
        return file.Write();
    }
}

/// <summary>BeatSaver with one map, or out of reach.</summary>
sealed class FakeSource(string folder) : IMapSource
{
    public bool Offline { get; set; }
    public int? Likes { get; set; } = 40;
    /// <summary>Answers only once this is done, like a site over a bad connection.</summary>
    public Task Slow { get; set; } = Task.CompletedTask;

    void Check() { if (Offline) throw new MapUnavailableException("offline"); }

    public async Task<SongInfo?> GetSongAsync(string hash, CancellationToken cancel)
    {
        Check();
        await Slow.WaitAsync(cancel);
        return (hash == Fixtures.Hash ? new(hash, "1a", "Test", "Someone", "Mapper", "", 120, 60) : null);
    }

    public Task<int?> GetLikesAsync(string hash, CancellationToken cancel) { Check(); return Task.FromResult(Likes); }

    public async Task<string?> GetFolderAsync(string hash, CancellationToken cancel)
    {
        Check();
        await Slow.WaitAsync(cancel);
        return hash == Fixtures.Hash ? folder : null;
    }
}

public sealed class App : WebApplicationFactory<Program>
{
    readonly string root = Directory.CreateTempSubdirectory("highsaber").FullName;
    public string Replays => Path.Combine(root, "data", "replays");
    internal FakeSource Source { get; }
    public Dictionary<string, string> Settings { get; } = new() { ["Coach:Ollama"] = "", ["Launched"] = "false", ["Ranking:RulesFrom"] = "2999-01-01", ["Ranking:GameSongs"] = "none", ["Clips:Enabled"] = "false", ["Ranks:Gate"] = "false" };

    public string Data => Path.Combine(root, "data");
    /// <summary>Replaces more services.</summary>
    public Action<IServiceCollection>? Extra { get; set; }

    public App() => Source = new(Fixtures.WriteMap(Path.Combine(root, "source")));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DataFolder", Path.Combine(root, "data")).UseSetting("Discovery", "false");
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
        builder.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<IMapSource>(Source)));
        builder.ConfigureServices(s => Extra?.Invoke(s));
    }

    /// <summary>A client of a linked headset.</summary>
    public async Task<HttpClient> Headset(string name)
    {
        var client = CreateClient();
        var code = await Json(await client.PostAsync("/api/link/start", null));
        (await client.PostAsJsonAsync("/api/link/approve", new { code = (string?)code["code"], name })).EnsureSuccessStatusCode();
        var linked = await Json(await client.GetAsync("/api/link/" + (string?)code["poll"]));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string?)linked["token"]);
        return client;
    }

    public static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        // Something may still be writing its last file
        for (int left = 5; disposing && Directory.Exists(root); left--)
            try { Directory.Delete(root, true); }
            catch (IOException) when (left > 0) { Thread.Sleep(100); }
    }
}
