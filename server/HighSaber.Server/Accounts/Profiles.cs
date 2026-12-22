using System.Globalization;
using System.Text.RegularExpressions;
using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>What a player sends to change how they look. A null leaves that part as it is.</summary>
public sealed record ProfileChange(string? Name = null, string? Bio = null, string? Color = null, string? Frame = null);

/// <summary>Lets players change their name, bio, colour, picture and banner. Pictures are files in the data folder.</summary>
public sealed partial class Profiles(Store store, string folder, ILogger<Profiles> log)
{
    public const int MostBytes = 1024 * 1024, LongestName = 36, LongestBio = 200;
    public const string Picture = "picture", Banner = "banner";
    static readonly string[] Frames = ["plain", "glow", "cut"];
    static readonly Dictionary<string, (int Width, int Height)> Largest = new() { [Picture] = (512, 512), [Banner] = (1600, 500) };

    [GeneratedRegex("^#[0-9a-f]{6}$")] private static partial Regex Color();

    string PathOf(long player, string kind) => Path.Combine(folder, $"{player}-{kind}.jpg");

    // Invisible characters could make one name look like another
    static bool IsPlain(string text) => !text.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    /// <summary>What is wrong with it, or null when it was saved.</summary>
    public string? Change(long player, ProfileChange change)
    {
        string? name = change.Name?.Trim(), bio = change.Bio == null ? null : string.Join(' ', change.Bio.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), color = change.Color?.ToLowerInvariant();
        if (name != null && (name.Length is 0 or > LongestName || !IsPlain(name))) return $"Choose a name of 1 to {LongestName} characters.";
        if (bio?.Length > LongestBio || bio != null && !IsPlain(bio.Replace("\u200d", ""))) return $"Keep the text about you to {LongestBio} characters.";
        if (color is { Length: > 0 } && !Color().IsMatch(color)) return "Choose a colour such as #ff1fff.";
        if (change.Frame is { Length: > 0 } && !Frames.Contains(change.Frame)) return "This frame doesn't exist.";
        if (name != null && !store.Rename(player, name)) return "Someone else already has this name.";
        store.SetLook(player, bio, color, change.Frame);
        log.LogInformation("Player {Player} changed their profile", player);
        return null;
    }

    /// <summary>What is wrong with it, or null when it was saved.</summary>
    public string? SetImage(long player, string kind, byte[] jpeg)
    {
        if (SizeOf(jpeg) is not { } size) return "This picture isn't a JPEG.";
        if (size.Width > Largest[kind].Width || size.Height > Largest[kind].Height) return "This picture is too large.";
        Directory.CreateDirectory(folder);
        string file = PathOf(player, kind), temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, jpeg);
        File.Move(temporary, file, true);
        store.SetImage(player, kind, true);
        log.LogInformation("Player {Player} has a new {Kind}", player, kind);
        return null;
    }

    public void RemoveImage(long player, string kind)
    {
        store.SetImage(player, kind, false);
        File.Delete(PathOf(player, kind));
    }

    public string? FileOf(long player, string kind) => File.Exists(PathOf(player, kind)) ? PathOf(player, kind) : null;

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
