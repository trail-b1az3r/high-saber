using System.IO.Compression;
using System.Text.Json;

namespace HighSaber.Server;

/// <summary>The newest mod for one version of Beat Saber.</summary>
public sealed record ModUpdate(string Version, string Game, string File, long Size);

/// <summary>What headsets ask when the game starts. The version stands in each file itself.</summary>
public sealed class ModUpdates(string folder)
{
    readonly Lazy<List<ModUpdate>> all = new(() => Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*.qmod").Select(Read).OfType<ModUpdate>()] : []);

    public ModUpdate? For(string game) => all.Value.FirstOrDefault(u => u.Game == game);

    /// <summary>Whether a file is one the mod brings itself up to date with.</summary>
    public bool Has(string file) => all.Value.Any(u => u.File == file);

    static ModUpdate? Read(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        if (zip.GetEntry("mod.json") is not { } entry) return null;
        using var stream = entry.Open();
        using var json = JsonDocument.Parse(stream);
        string? Text(string name) => json.RootElement.TryGetProperty(name, out var v) ? v.GetString() : null;
        return Text("id") == "highsaber" && Text("version") is { } version && Text("packageVersion") is { } game ? new(version, game.Split('_')[0], Path.GetFileName(file), new FileInfo(file).Length) : null;
    }
}
