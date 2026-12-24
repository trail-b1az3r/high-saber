using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Viewer;

/// <summary>Many Vivify maps come without their bundle: Vivify gets it from its repository by the checksum in Info.dat. So does this.</summary>
public sealed class BundleSource(HttpClient http, ILogger<BundleSource> log)
{
    const string Repository = "https://repo.totalbs.dev/api/v1/bundles/", Files = "https://cdn.repo.totalbs.dev/";
    const long MaxSize = 512L * 1024 * 1024;

    /// <summary>The best for a browser first. Only those for Android have shaders made for it, the others are translated.</summary>
    static readonly (string Key, string File)[] Kinds = [("_android2021", "bundleAndroid2021.vivify"), ("_windows2021", "bundleWindows2021.vivify"), ("_windows2019", "bundleWindows2019.vivify")];

    readonly ConcurrentDictionary<string, Lazy<Task<bool>>> running = new();

    /// <summary>The bundle that a browser gets, or null when there is none.</summary>
    public static string? BestIn(string folder)
    {
        var bundles = Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".vivify", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
        bool Has(string file, string word) => Path.GetFileName(file).Contains(word, StringComparison.OrdinalIgnoreCase);
        return bundles.OrderBy(f => (Has(f, "android") ? 0 : 2) + (Has(f, "2021") ? 0 : 1)).FirstOrDefault(f => Has(f, "android") || Has(f, "windows"));
    }

    /// <summary>The checksums in a map's Info.dat, the best first.</summary>
    static List<(uint Checksum, string File)> Wanted(string folder)
    {
        string? path = Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileName(f).Equals("info.dat", StringComparison.OrdinalIgnoreCase));
        if (path == null) return [];
        try
        {
            var info = JsonNode.Parse(File.ReadAllText(path), documentOptions: new() { AllowTrailingCommas = true }) as JsonObject;
            if ((info?["_customData"] ?? info?["customData"]) is not JsonObject custom || (custom["_assetBundle"] ?? custom["assetBundle"]) is not JsonObject bundles) return [];
            return [.. Kinds.Select(k => (Sum: (bundles[k.Key] as JsonValue)?.TryGetValue(out uint sum) == true ? sum : 0, k.File)).Where(b => b.Sum != 0)];
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { return []; }
    }

    /// <summary>Puts the map's bundle beside its files when it isn't there.</summary>
    /// <returns>False when the repository couldn't be asked now, so another try later is worth it.</returns>
    public async Task<bool> AddAsync(string folder, CancellationToken cancel)
    {
        if (BestIn(folder) != null || Wanted(folder) is not { Count: > 0 } wanted) return true;
        var one = running.GetOrAdd(folder, f => new(() => FetchAsync(f, wanted)));
        try { return await one.Value.WaitAsync(cancel); }
        finally { if (one.Value.IsCompleted) running.TryRemove(folder, out _); }
    }

    async Task<bool> FetchAsync(string folder, List<(uint Checksum, string File)> wanted)
    {
        // Another request may have got it since this one looked
        if (BestIn(folder) != null) return true;
        foreach (var (checksum, file) in wanted)
        {
            string temporary = Path.Combine(folder, file + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var answer = await http.GetAsync(Repository + checksum))
                {
                    if (answer.StatusCode == HttpStatusCode.NotFound) continue;
                    answer.EnsureSuccessStatusCode();
                    // Those that nobody has looked at yet stay out, as in the game
                    if (JsonNode.Parse(await answer.Content.ReadAsStringAsync())?["status"].Text() != "approved") continue;
                }
                using (var answer = await http.GetAsync(Files + checksum + ".vivify", HttpCompletionOption.ResponseHeadersRead))
                {
                    if (answer.StatusCode == HttpStatusCode.NotFound) continue;
                    answer.EnsureSuccessStatusCode();
                    if (answer.Content.Headers.ContentLength > MaxSize) continue;
                    await using var from = await answer.Content.ReadAsStreamAsync();
                    await using var to = File.Create(temporary);
                    var piece = new byte[81920];
                    for (int got; (got = await from.ReadAsync(piece)) > 0;)
                    {
                        if (to.Position == 0 && !piece.AsSpan(0, got).StartsWith("Unity"u8) || to.Position + got > MaxSize) throw new InvalidDataException("This isn't a bundle.");
                        await to.WriteAsync(piece.AsMemory(0, got));
                    }
                }
                File.Move(temporary, Path.Combine(folder, file), true);
                log.LogInformation("Got {File} of {Map} from the Vivify repository", file, Path.GetFileName(folder));
                return true;
            }
            catch (InvalidDataException e) { log.LogWarning("The bundle {Checksum} was left out: {Why}", checksum, e.Message); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException)
            {
                log.LogWarning("The Vivify repository didn't give {Checksum}: {Why}", checksum, e.Message);
                return false;
            }
            finally { try { File.Delete(temporary); } catch (IOException) { } }
        }
        return true;
    }
}
