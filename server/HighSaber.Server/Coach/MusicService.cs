using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Coach;

public sealed class GrooveOptions
{
    /// <summary>The key that the song program's license asks for once others use the server. Empty: Ayva doesn't listen to songs.</summary>
    public string Key { get; set; } = "";
    /// <summary>Where the song program groove.mjs is (docs/HOSTING.md). Empty: "ayva" in the data folder.</summary>
    public string Folder { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 60;
}

/// <summary>What Groove hears in a song. Sections with the same group sound alike.</summary>
public sealed record Heard(double Tempo, List<HeardSection> Sections);
public sealed record HeardSection(double Start, double End, int Group, double Energy);

public interface IMusicEar
{
    bool On { get; }
    /// <param name="device">A random value for the device that asks. Groove's license counts devices, and wants none that says who someone is.</param>
    Task<Heard?> ListenAsync(string song, double bpm, string device, CancellationToken cancel);
}

/// <summary>Runs the song program, groove.mjs, in Node: a question as JSON in, the song's parts as JSON out (docs/HOSTING.md).</summary>
public sealed class Groove(GrooveOptions options, string data, ILogger<Groove> log) : IMusicEar
{
    readonly string folder = options.Folder.Length > 0 ? options.Folder : Path.Combine(data, "ayva");

    public bool On => options.Key.Length > 0;

    public async Task<Heard?> ListenAsync(string song, double bpm, string device, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        Process? process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo("node", [Path.Combine(folder, "groove.mjs")]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = folder })!;
            var (answer, problem) = (process.StandardOutput.ReadToEndAsync(timeout.Token), process.StandardError.ReadToEndAsync(timeout.Token));
            // Not as arguments: every program on the PC can read those
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new { song = Path.GetFullPath(song), bpm, device, key = options.Key, secret = Secret() }));
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode == 0 && JsonSerializer.Deserialize<Heard>(await answer, ScoreService.Json) is { Sections.Count: > 0 } heard) return heard;
            string said = (await problem).Trim();
            log.LogWarning("Groove couldn't listen to {Song}: {Problem}", song, said.Length > 400 ? said[^400..] : said);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or JsonException or UnauthorizedAccessException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            log.LogWarning("Groove couldn't listen to {Song}: {Problem}", song, e.Message);
        }
        finally
        {
            if (process is { HasExited: false }) process.Kill(true);
            process?.Dispose();
        }
        return null;
    }

    // Made once and kept: it hides the devices from everyone but this server
    string Secret()
    {
        string file = Path.Combine(data, "groove.key");
        if (!File.Exists(file))
        {
            File.WriteAllText(file, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return File.ReadAllText(file).Trim();
    }
}

/// <summary>The song of a map as Ayva hears it. Each song is listened to once.</summary>
public sealed class MusicService(IMapSource maps, IMusicEar ear, string folder, ILogger<MusicService> log)
{
    public bool On => ear.On;

    public async Task<Heard?> HearAsync(Difficulty map, string device, CancellationToken cancel)
    {
        if (!ear.On) return null;
        try
        {
            string file = Path.Combine(folder, map.Hash + ".json");
            if (File.Exists(file)) return JsonSerializer.Deserialize<Heard>(await File.ReadAllTextAsync(file, cancel), ScoreService.Json);
            if (await maps.GetFolderAsync(map.Hash, cancel) is not { } files || MapSceneReader.SongFile(files) is not { } song || !File.Exists(song)) return null;
            if (await ear.ListenAsync(song, map.Song.Bpm, device, cancel) is not { } heard) return null;
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(heard, ScoreService.Json), cancel);
            return heard;
        }
        catch (Exception e) when (e is MapUnavailableException or IOException or JsonException or UnauthorizedAccessException)
        {
            log.LogInformation("Ayva couldn't get the song of {Hash}: {Reason}", map.Hash, e.Message);
            return null;
        }
    }
}
