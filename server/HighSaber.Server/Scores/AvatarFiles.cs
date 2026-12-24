using System.IO.Compression;

namespace HighSaber.Server.Scores;

/// <summary>
/// The avatars that players are shown with in their replays: one each, a bundle of the Custom Avatars mod (PC or Quest) or a VRM file.
/// The server only stores them. What is inside is read by the viewer, in the browser of who watches.
/// </summary>
public sealed class AvatarFiles(string folder)
{
    public const int MostBytes = 40 * 1024 * 1024;
    readonly Lock writing = new();

    /// <summary>Stamp: changes with every new file, so that browsers can keep one.</summary>
    public sealed record Kept(string Name, long Bytes, string Stamp);

    string? PathOf(long player) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, $"{player}-*.avatar").FirstOrDefault() : null;

    public Kept? Of(long player)
    {
        if (PathOf(player) is not { } path) return null;
        var file = new FileInfo(path);
        // Between looking for it and reading it, it can have been replaced
        return file.Exists ? new(Uri.UnescapeDataString(file.Name[$"{player}-".Length..^".avatar".Length]), file.Length, file.LastWriteTimeUtc.Ticks.ToString("x")) : null;
    }

    public Stream? Open(long player)
    {
        try { return PathOf(player) is { } path ? File.OpenRead(path) : null; }
        catch (IOException) { return null; }
    }

    /// <summary>Returns what is wrong with the file, or null once it is stored in place of the one before.</summary>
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
        lock (writing)
        {
            Directory.CreateDirectory(folder);
            string made = Path.Combine(folder, $"{player}.new");
            File.WriteAllBytes(made, avatar);
            Remove(player);
            // Letters of other alphabets take up to nine characters each, and file names can't be longer than 255 bytes
            string plain = Uri.EscapeDataString(name);
            while (plain.Length > 200) plain = Uri.EscapeDataString(name = name[..^(char.IsLowSurrogate(name[^1]) ? 2 : 1)]);
            File.Move(made, Path.Combine(folder, $"{player}-{plain}.avatar"), true);
        }
        return null;
    }

    public void Remove(long player) { lock (writing) while (PathOf(player) is { } path) File.Delete(path); }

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
