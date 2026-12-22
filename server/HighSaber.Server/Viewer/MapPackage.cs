using System.IO.Compression;

namespace HighSaber.Server.Viewer;

/// <summary>What HyperViewer needs of a map, in one zip that the browser keeps.</summary>
public static class MapPackage
{
    static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase) { ".dat", ".json", ".egg", ".ogg", ".wav", ".vivify" };

    /// <summary>Only the bundles for Android have shaders that a browser can run.</summary>
    static bool Wanted(string file) =>
        Kinds.Contains(Path.GetExtension(file)) && (!file.EndsWith(".vivify", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(file).Contains("android", StringComparison.OrdinalIgnoreCase));

    /// <returns>A file that is gone once it is closed.</returns>
    public static Stream Pack(string folder)
    {
        var made = new FileStream(Path.Combine(Path.GetTempPath(), "highsaber-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        try
        {
            using (var zip = new ZipArchive(made, ZipArchiveMode.Create, leaveOpen: true))
                foreach (string file in Directory.EnumerateFiles(folder).Where(Wanted).Order(StringComparer.Ordinal))
                    zip.CreateEntryFromFile(file, Path.GetFileName(file), Path.GetExtension(file).ToLowerInvariant() is ".dat" or ".json" ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
            made.Position = 0;
            return made;
        }
        catch { made.Dispose(); throw; }
    }
}
