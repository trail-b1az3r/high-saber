using System.Text.Json;

namespace HighSaber.Server.Maps;

/// <summary>
/// Keeps a map's files usable. A zip can carry file modes, and a few on BeatSaver say nobody may read them, which left the server failing on them
/// forever; a stopped download or a full disk can leave a file empty. Both are mended here, by making files readable and by fetching a broken map again.
/// </summary>
public static class MapFiles
{
    const UnixFileMode File = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
        Folder = File | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>Gives everything in the folder (and the folder) the modes it should have: rw-r--r-- for files, rwxr-xr-x for folders. How many it changed.</summary>
    public static int MakeReadable(string path)
    {
        if (OperatingSystem.IsWindows() || !Directory.Exists(path) && !System.IO.File.Exists(path)) return 0;
        int changed = 0;
        void Fix(FileSystemInfo item, UnixFileMode wanted)
        {
            try { if ((item.UnixFileMode & wanted) != wanted) { item.UnixFileMode |= wanted; changed++; } }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (System.IO.File.Exists(path)) { Fix(new FileInfo(path), File); return changed; }
        // A folder that can't be opened has to be mended before what is in it
        Fix(new DirectoryInfo(path), Folder);
        foreach (string folder in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories)) Fix(new DirectoryInfo(folder), Folder);
        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)) Fix(new FileInfo(file), File);
        return changed;
    }

    /// <summary>Whether a map's folder has an Info.dat that can be read and is whole JSON, and no file of its difficulties or song is empty.</summary>
    public static bool IsWhole(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            string? info = Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileName(f).Equals("info.dat", StringComparison.OrdinalIgnoreCase));
            if (info == null || new FileInfo(info).Length == 0) return false;
            using (var read = System.IO.File.OpenRead(info)) using (JsonDocument.Parse(read)) { }
            return !Directory.EnumerateFiles(folder).Any(f => Path.GetExtension(f).ToLowerInvariant() is ".dat" or ".egg" or ".ogg" && new FileInfo(f).Length == 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }
}
