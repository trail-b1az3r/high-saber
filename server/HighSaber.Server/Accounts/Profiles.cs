using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>What a player sends to change how they look. A null leaves that part as it is.</summary>
public sealed record ProfileChange(string? Name = null, string? Bio = null, string? Color = null, string? Frame = null, string? Country = null);

/// <summary>Lets players change their name, bio, colour, picture and banner. Pictures are files in the data folder.</summary>
public sealed partial class Profiles(Store store, string folder, ILogger<Profiles> log)
{
    public const int MostBytes = 1024 * 1024, LongestName = 36, LongestBio = 500;
    public const string Picture = "picture", Banner = "banner", Bio = "bio";
    static readonly string[] Frames = ["plain", "glow", "cut", "none"];
    static readonly Dictionary<string, (int Width, int Height)> Largest = new() { [Picture] = (512, 512), [Banner] = (1600, 500) };

    [GeneratedRegex("^#[0-9a-f]{6}$")] private static partial Regex Color();

    static ReadOnlySpan<byte> PngStart => [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10];

    string PathOf(long player, string kind) => Path.Combine(folder, $"{player}-{kind}.jpg");

    // Invisible characters could make one name look like another
    internal static bool IsPlain(string text) => !text.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    /// <summary>What is wrong with it, or null when it was saved.</summary>
    public string? Change(long player, ProfileChange change)
    {
        string? name = change.Name?.Trim(), bio = change.Bio == null ? null : string.Join(' ', change.Bio.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), color = change.Color?.ToLowerInvariant();
        if (name != null && (name.Length is 0 or > LongestName || !IsPlain(name))) return $"Choose a name of 1 to {LongestName} characters.";
        if (bio?.Length > LongestBio || bio != null && !IsPlain(bio.Replace("\u200d", ""))) return $"Keep the summary to {LongestBio} characters.";
        if (color is { Length: > 0 } && !Color().IsMatch(color)) return "Choose a colour such as #ff1fff.";
        if (change.Frame is { Length: > 0 } && !Frames.Contains(change.Frame)) return "This frame doesn't exist.";
        if (change.Country is { Length: > 0 } && Countries.Clean(change.Country) == "") return "This country doesn't exist.";
        if (name != null && !store.Rename(player, name)) return "Someone else already has this name.";
        store.SetLook(player, bio, color, change.Frame);
        if (change.Country != null) store.SetCountry(player, Countries.Clean(change.Country));
        if (bio != null) store.Settle(player, Bio, Chosen);
        log.LogInformation("Player {Player} changed their profile", player);
        return null;
    }

    /// <summary>What is wrong with it, or null when it was saved.</summary>
    public string? SetImage(long player, string kind, byte[] jpeg)
    {
        if (SizeOf(jpeg) is not { } size) return "This picture isn't a JPEG.";
        if (size.Width > Largest[kind].Width || size.Height > Largest[kind].Height) return "This picture is too large.";
        if (kind == Banner && !store.MayHaveBanner(player)) return $"Banners are for players with {Store.BannerFrom:0}pp or more, and for admins.";
        Save(player, kind, jpeg);
        if (kind == Picture) store.Settle(player, Picture, Chosen);
        log.LogInformation("Player {Player} has a new {Kind}", player, kind);
        return null;
    }

    string ClanPathOf(long clan) => Path.Combine(folder, $"clan-{clan}.jpg");
    public string? ClanFileOf(long clan) => File.Exists(ClanPathOf(clan)) ? ClanPathOf(clan) : null;

    /// <summary>What is wrong with it, or null when it was saved.</summary>
    public string? SetClanPicture(long clan, byte[] jpeg)
    {
        if (SizeOf(jpeg) is not { } size) return "This picture isn't a JPEG.";
        if (size.Width > Largest[Picture].Width || size.Height > Largest[Picture].Height) return "This picture is too large.";
        Write(ClanPathOf(clan), jpeg);
        store.SetClanPicture(clan, true);
        return null;
    }

    public void RemoveClanPicture(long clan)
    {
        store.SetClanPicture(clan, false);
        // Deleting from a folder that isn't there yet would throw
        if (File.Exists(ClanPathOf(clan))) File.Delete(ClanPathOf(clan));
    }

    void Write(string file, byte[] image)
    {
        Directory.CreateDirectory(folder);
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, image);
        File.Move(temporary, file, true);
    }

    void Save(long player, string kind, byte[] image)
    {
        Write(PathOf(player, kind), image);
        store.SetImage(player, kind, true);
    }

    const int Carried = 1, Chosen = 2;

    /// <summary>Whether the player has neither chosen this part here nor got it from BeatLeader yet.</summary>
    public bool IsOpen(long player, string part) => store.IsOpen(player, part);

    public bool CarryBio(long player, string text)
    {
        if (text == "" || !IsOpen(player, Bio)) return false;
        store.SetLook(player, text, null, null);
        store.Settle(player, Bio, Carried);
        return true;
    }

    public bool CarryPicture(long player, byte[] image)
    {
        // BeatLeader has PNG and GIF, Steam has JPEG
        if (!IsOpen(player, Picture) || ImageOf(image) is not { } found || found.Width > Largest[Picture].Width || found.Height > Largest[Picture].Height) return false;
        Save(player, Picture, image);
        store.Settle(player, Picture, Carried);
        return true;
    }

    public void RemoveImage(long player, string kind)
    {
        store.SetImage(player, kind, false);
        if (kind == Picture) store.Settle(player, Picture, Chosen);
        File.Delete(PathOf(player, kind));
    }

    /// <summary>Only the file, for an account that is deleted.</summary>
    public void Erase(long player, string kind) { if (File.Exists(PathOf(player, kind))) File.Delete(PathOf(player, kind)); }

    public string? FileOf(long player, string kind) => File.Exists(PathOf(player, kind)) ? PathOf(player, kind) : null;

    /// <summary>What a saved picture is. Its name always ends in .jpg.</summary>
    public static string TypeOf(string file)
    {
        Span<byte> start = stackalloc byte[4];
        using var stream = File.OpenRead(file);
        stream.ReadAtLeast(start, 4, throwOnEndOfStream: false);
        return start[0] == 0x89 ? "image/png" : start[0] == 'G' ? "image/gif" : "image/jpeg";
    }

    /// <summary>Width and height from the header of a PNG, GIF or JPEG, or null when it is something else.</summary>
    internal static (int Width, int Height)? ImageOf(ReadOnlySpan<byte> file)
    {
        (int Width, int Height)? size =
            file.Length > 33 && file.StartsWith(PngStart) && file[12..16].SequenceEqual("IHDR"u8) ? (BinaryPrimitives.ReadInt32BigEndian(file[16..]), BinaryPrimitives.ReadInt32BigEndian(file[20..])) :
            file.Length > 13 && (file.StartsWith("GIF89a"u8) || file.StartsWith("GIF87a"u8)) ? (BinaryPrimitives.ReadUInt16LittleEndian(file[6..]), BinaryPrimitives.ReadUInt16LittleEndian(file[8..])) : SizeOf(file);
        return size is { Width: > 0, Height: > 0 } ? size : null;
    }

    /// <summary>Width and height from a JPEG's header, or null when it isn't one.</summary>
    internal static (int Width, int Height)? SizeOf(ReadOnlySpan<byte> file)
    {
        if (file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8 || file[^2] != 0xFF || file[^1] != 0xD9) return null;
        for (int at = 2; at + 9 < file.Length;)
        {
            if (file[at] != 0xFF) return null;
            int marker = file[at + 1], length = file[at + 2] << 8 | file[at + 3];
            // The frame header, whichever kind of JPEG it is. C4, C8 and CC are something else
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                return (file[at + 7] << 8 | file[at + 8], file[at + 5] << 8 | file[at + 6]) is { Item1: > 0, Item2: > 0 } size ? size : null;
            if (length < 2 || marker is 0xDA or 0xD9) return null;
            at += 2 + length;
        }
        return null;
    }
}
