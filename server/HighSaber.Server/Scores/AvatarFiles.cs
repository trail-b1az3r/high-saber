using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace HighSaber.Server.Scores;

/// <summary>
/// The avatars that players are shown with in their replays: two each at most, a bundle of the Custom Avatars mod (PC or Quest) or a VRM file.
/// The server only stores them. What is inside is read by the viewer, in the browser of who watches.
/// An avatar is shared unless its player made it private: then the replays of others who wore the very same file show it too, without uploading it.
/// Each player also chooses whether others see their avatar in their own replays.
/// </summary>
public sealed class AvatarFiles(string folder)
{
    public const int MostBytes = 40 * 1024 * 1024;
    readonly Lock writing = new();

    public const int Most = 2;

    /// <summary>Stamp: names the file, and changes with every new one, so that browsers can keep it. Picked: the one that the player's replays show.
    /// Shared: others who wore the same file are shown with it too.</summary>
    public sealed record Kept(string Name, long Bytes, string Stamp, bool Picked, bool Shared = true);

    string PickOf(long player) => Path.Combine(folder, $"{player}.pick");
    /// <summary>The names of the player's avatars that are theirs alone, one a line.</summary>
    string PrivateOf(long player) => Path.Combine(folder, $"{player}.private");
    /// <summary>There when others don't see the player's avatar in the player's replays.</summary>
    string HiddenOf(long player) => Path.Combine(folder, $"{player}.hidden");
    /// <summary>Beside a file that was uploaded in a zip, such as a .qavatar: the SHA-256 of the zip, which is what a recording may name.</summary>
    static string OuterOf(FileInfo file) => Path.ChangeExtension(file.FullName, ".outer");

    HashSet<string> Private(long player)
    {
        try { return File.Exists(PrivateOf(player)) ? [.. File.ReadAllLines(PrivateOf(player)).Where(l => l.Length > 0)] : []; }
        catch (IOException) { return []; }
    }
    static string NameOf(long player, FileInfo file) => Uri.UnescapeDataString(file.Name[$"{player}-".Length..^".avatar".Length]);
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
        var mine = Private(player);
        return [.. files.Select((f, i) => new Kept(NameOf(player, f), f.Length, StampOf(f), i == shown, !mine.Contains(NameOf(player, f))))];
    }

    /// <summary>Whether others see the player's avatar in the player's replays. They do, unless the player said no.</summary>
    public bool Shown(long player) => !File.Exists(HiddenOf(player));

    public void Show(long player, bool on)
    {
        lock (writing)
        {
            Directory.CreateDirectory(folder);
            if (on) File.Delete(HiddenOf(player)); else File.WriteAllText(HiddenOf(player), "");
        }
    }

    /// <summary>Makes one of the player's avatars shared, or theirs alone. False when it isn't there.</summary>
    public bool Share(long player, string stamp, bool on)
    {
        lock (writing)
        {
            if (FilesOf(player).Find(f => StampOf(f) == stamp) is not { } file) return false;
            var mine = Private(player);
            if (on) mine.Remove(NameOf(player, file)); else mine.Add(NameOf(player, file));
            if (mine.Count == 0) File.Delete(PrivateOf(player)); else File.WriteAllLines(PrivateOf(player), mine);
            return true;
        }
    }

    /// <summary>The avatar that somebody wore, as the mod notes it in a recording: the model itself isn't sent.</summary>
    public sealed record Note(string Name, long Bytes, string Sha256)
    {
        /// <summary>From INFO, which comes from a player's headset. Null when nothing is noted, or nothing that can be true.</summary>
        public static Note? Read(byte[]? info)
        {
            if (info == null) return null;
            try
            {
                using var json = JsonDocument.Parse(info);
                if (json.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("avatar", out var avatar) || avatar.ValueKind != JsonValueKind.Object) return null;
                string Text(string name) => avatar.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
                string name = Clean(Text("name")), sha = Text("sha256").ToLowerInvariant();
                return name.Length == 0 || sha.Length != 64 || !sha.All(char.IsAsciiHexDigit) ? null
                    : new(name, avatar.TryGetProperty("bytes", out var bytes) && bytes.ValueKind == JsonValueKind.Number && bytes.TryGetInt64(out long size) ? size : 0, sha);
            }
            // Also text that isn't whole
            catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
        }
    }

    /// <summary>Whose file to show for a replay. Worn: it is the one that the recording names.</summary>
    public sealed record Look(long Player, string Stamp, bool Worn);

    /// <summary>
    /// The avatar worn in a replay: the same file, or one that the player gave the same name, such as the one for PC. When they didn't upload it,
    /// somebody else's shared copy of the very same file does. Otherwise the one the player picked for their replays.
    /// viewer: who watches, when signed in. Others see nothing of a player who doesn't show their avatar.
    /// </summary>
    public Look? For(long player, Note? worn, long? viewer = null)
    {
        if (viewer != player && !Shown(player)) return null;
        var own = Of(player);
        if (worn != null)
        {
            // The file as it is kept, or the zip it came in
            bool Same(FileInfo f) => f.Length == worn.Bytes && ShaOf(f) == worn.Sha256 || OuterSha(f) == worn.Sha256;
            if ((FilesOf(player).Where(Same).Select(StampOf).FirstOrDefault() ?? own.Find(a => a.Name.Equals(worn.Name, StringComparison.OrdinalIgnoreCase))?.Stamp) is { } mine) return new(player, mine, true);
            foreach (var file in Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*-*.avatar") : [])
                if (long.TryParse(file.Name.AsSpan(0, file.Name.IndexOf('-')), out long who) && who != player && Same(file) && !Private(who).Contains(NameOf(who, file))) return new(who, StampOf(file), true);
        }
        return own.Find(a => a.Picked) is { } picked ? new(player, picked.Stamp, false) : null;
    }

    static string? OuterSha(FileInfo file)
    {
        try { return File.Exists(OuterOf(file)) ? File.ReadAllText(OuterOf(file)).Trim() : null; }
        catch (IOException) { return null; }
    }

    readonly ConcurrentDictionary<(string, long, long), string> known = new();
    string ShaOf(FileInfo file)
    {
        try
        {
            return known.GetOrAdd((file.Name, file.Length, file.LastWriteTimeUtc.Ticks), _ => { using var from = file.OpenRead(); return Convert.ToHexStringLower(SHA256.HashData(from)); });
        }
        catch (IOException) { return ""; }
    }

    static string Clean(string name)
    {
        name = new string([.. name.Where(c => !char.IsControl(c)).Take(40)]).Trim();
        return name.Length > 0 && char.IsHighSurrogate(name[^1]) ? name[..^1] : name;
    }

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
        name = Clean(Path.GetFileNameWithoutExtension(name.Replace('\\', '/')));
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
            // What came in a zip can be named by the zip's own SHA-256
            var kept = new FileInfo(at);
            if (avatar != file) File.WriteAllText(OuterOf(kept), Convert.ToHexStringLower(SHA256.HashData(file))); else File.Delete(OuterOf(kept));
            if (old is { Picked: true }) File.WriteAllText(PickOf(player), StampOf(new FileInfo(at)));
        }
        return null;
    }

    public void Remove(long player, string stamp)
    {
        lock (writing)
        {
            if (FilesOf(player).Find(f => StampOf(f) == stamp) is not { } file) return;
            file.Delete();
            File.Delete(OuterOf(file));
        }
    }

    public void RemoveAll(long player)
    {
        lock (writing)
        {
            foreach (var file in FilesOf(player)) { file.Delete(); File.Delete(OuterOf(file)); }
            if (Directory.Exists(folder)) foreach (string one in (string[])[PickOf(player), PrivateOf(player), HiddenOf(player)]) File.Delete(one);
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
