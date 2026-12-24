using System.IO.Compression;

namespace HighSaber.Server.Scores;

/// <summary>
/// The avatars that players are shown with in their replays: two each at most, a bundle of the Custom Avatars mod (PC or Quest) or a VRM file.
/// The server only stores them. What is inside is read by the viewer, in the browser of who watches.
/// </summary>
public sealed class AvatarFiles(string folder)
{
    public const int MostBytes = 40 * 1024 * 1024;
    readonly Lock writing = new();

    public const int Most = 2;

    /// <summary>Stamp: names the file, and changes with every new one, so that browsers can keep it. Picked: the one that the player's replays show.</summary>
    public sealed record Kept(string Name, long Bytes, string Stamp, bool Picked);

    string PickOf(long player) => Path.Combine(folder, $"{player}.pick");
    static string StampOf(FileInfo file) => file.LastWriteTimeUtc.Ticks.ToString("x");

    List<FileInfo> FilesOf(long player) => Directory.Exists(folder)
        // Between looking for one and reading it, it can have been removed
        ? [.. new DirectoryInfo(folder).EnumerateFiles($"{player}-*.avatar").Where(f => f.Exists).OrderBy(f => f.LastWriteTimeUtc)] : [];

    /// <summary>The oldest first, which is also the one shown until the player picks another.</summary>
    public List<Kept> Of(long player)
    {
        var files = FilesOf(player);
        string? pick = null;
        try { if (File.Exists(PickOf(player))) pick = File.ReadAllText(PickOf(player)); }
        catch (IOException) { }
        int shown = Math.Max(0, files.FindIndex(f => StampOf(f) == pick));
        return [.. files.Select((f, i) => new Kept(Uri.UnescapeDataString(f.Name[$"{player}-".Length..^".avatar".Length]), f.Length, StampOf(f), i == shown))];
    }

    public string? Shown(long player) => Of(player).Find(a => a.Picked)?.Stamp;

    public Stream? Open(long player, string? stamp)
    {
        try { return FilesOf(player).Find(f => StampOf(f) == stamp)?.OpenRead(); }
        catch (IOException) { return null; }
    }

    public bool Pick(long player, string stamp)
    {
        lock (writing)
        {
            if (!FilesOf(player).Exists(f => StampOf(f) == stamp)) return false;
            File.WriteAllText(PickOf(player), stamp);
            return true;
        }
    }

    /// <summary>Returns what is wrong with the file, or null once it is stored. One with the same name takes the old one's place.</summary>
    public string? Save(long player, string name, byte[] file)
    {
        byte[]? avatar;
        try { avatar = Inside(file); }
        catch (InvalidDataException) { avatar = null; }
        if (avatar == null) return "There is no avatar in this file. It has to be an .avatar, .qavatar or .vrm file.";
        if (avatar.Length > MostBytes) return "This avatar is over 40 MB.";
        name = new string([.. Path.GetFileNameWithoutExtension(name.Replace('\\', '/')).Where(c => !char.IsControl(c)).Take(40)]).Trim();
        if (name.Length > 0 && char.IsHighSurrogate(name[^1])) name = name[..^1];
        if (name.Length == 0) name = "Avatar";
        // Letters of other alphabets take up to nine characters each, and file names can't be longer than 255 bytes
        string plain = Uri.EscapeDataString(name);
        while (plain.Length > 200) plain = Uri.EscapeDataString(name = name[..^(char.IsLowSurrogate(name[^1]) ? 2 : 1)]);
        lock (writing)
        {
            var had = Of(player);
            var old = had.Find(a => a.Name == name);
            if (old == null && had.Count >= Most) return $"You have {Most} avatars already. Remove one first.";
            Directory.CreateDirectory(folder);
            string made = Path.Combine(folder, $"{player}.new"), at = Path.Combine(folder, $"{player}-{plain}.avatar");
            File.WriteAllBytes(made, avatar);
            File.Move(made, at, true);
            if (old is { Picked: true }) File.WriteAllText(PickOf(player), StampOf(new FileInfo(at)));
        }
        return null;
    }

    public void Remove(long player, string stamp) { lock (writing) FilesOf(player).Find(f => StampOf(f) == stamp)?.Delete(); }

    public void RemoveAll(long player)
    {
        lock (writing)
        {
            foreach (var file in FilesOf(player)) file.Delete();
            if (Directory.Exists(folder)) File.Delete(PickOf(player));
        }
    }

    /// <summary>A bundle or VRM as it is, or the first one in a zip.</summary>
    static byte[]? Inside(byte[] file)
    {
        if (IsAvatar(file)) return file;
        if (!file.AsSpan().StartsWith("PK"u8)) return null;
        using var zip = new ZipArchive(new MemoryStream(file));
        foreach (var entry in zip.Entries.Take(100))
        {
            using var from = entry.Open();
            var start = new byte[7];
            int got = from.ReadAtLeast(start, start.Length, false);
            if (!IsAvatar(start.AsSpan(0, got))) continue;
            // Whatever the zip says about its size, no more than this is unpacked
            using var to = new MemoryStream();
            to.Write(start, 0, got);
            var part = new byte[81920];
            for (int read; to.Length <= MostBytes && (read = from.Read(part)) > 0;) to.Write(part, 0, read);
            return to.ToArray();
        }
        return null;
    }

    static bool IsAvatar(ReadOnlySpan<byte> file) => file.StartsWith("UnityFS"u8) || file.StartsWith("glTF"u8);
}
