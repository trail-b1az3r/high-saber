using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HighSaber.Server.Data;

namespace HighSaber.Server;

/// <summary>What the form on mods.mbs. sends. Website: a field that people don't see, so only programs fill it in. Contact: optional, only admins see it.</summary>
public sealed record ModRequestWish(string? Name, string? Id, string? Version, string? Game, string? Download, string? Source, string? Author, string? About,
    string? Contact = null, string? Website = null);

/// <summary>A mod on Mods Before Sunday's list, as ModsBeforeFriday's lists have them.</summary>
public sealed record ListedMod(
    [property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("download")] string Download, [property: JsonPropertyName("source")] string Source, [property: JsonPropertyName("author")] string Author,
    [property: JsonPropertyName("cover")] string? Cover, [property: JsonPropertyName("modloader")] string Modloader, [property: JsonPropertyName("description")] string Description);

/// <summary>Requests to put a mod on Mods Before Sunday, from the page at mods.mbs. Admins approve them on their account page.</summary>
public static partial class ModRequests
{
    /// <summary>How many one address may send in a day, and how many may wait at once.</summary>
    public const int PerDay = 3, MostOpen = 200;

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]{1,60}$")] private static partial Regex IdPattern();
    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\.\d{1,4}(-[0-9A-Za-z.\-]{1,30})?$")] private static partial Regex VersionPattern();
    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\.\d{1,4}(_\d{1,15})?$")] private static partial Regex GamePattern();

    static bool Plain(string? text, int most, bool needed = true) => text is not null && (text.Length > 0 || !needed) && text.Length <= most && !text.Any(char.IsControl);

    static bool IsHttps(string? link, bool qmod = false) =>
        link is { Length: <= 500 } && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0
        && (!qmod || uri.AbsolutePath.EndsWith(".qmod", StringComparison.OrdinalIgnoreCase));

    /// <summary>The wish with spaces taken off its ends, or what is wrong with it.</summary>
    public static (ModRequestWish? Wish, string? Problem) Check(ModRequestWish wish)
    {
        string? Trim(string? text) => text?.Trim();
        var w = wish with { Name = Trim(wish.Name), Id = Trim(wish.Id), Version = Trim(wish.Version), Game = Trim(wish.Game), Download = Trim(wish.Download),
            Source = Trim(wish.Source), Author = Trim(wish.Author), About = Trim(wish.About), Contact = Trim(wish.Contact) ?? "" };
        string? problem =
            !Plain(w.Name, 60) ? "Give the mod's name, with up to 60 characters."
            : w.Id is null || !IdPattern().IsMatch(w.Id) ? "Give the mod's ID as in its mod.json, such as CustomAvatars: letters, digits, dots, dashes and _."
            : w.Version is null || !VersionPattern().IsMatch(w.Version) ? "Give the version as in its mod.json, such as 1.2.3."
            : w.Game is null || !GamePattern().IsMatch(w.Game) ? "Choose the version of Beat Saber that the mod is for."
            : !IsHttps(w.Download, qmod: true) ? "Give an https link to the .qmod file."
            : !IsHttps(w.Source) ? "Give an https link to the mod's source or page."
            : !Plain(w.Author, 60) ? "Give the author's name, with up to 60 characters."
            : !Plain(w.About, 300) ? "Say what the mod does, in up to 300 characters."
            : !Plain(w.Contact, 100, needed: false) ? "The way to reach you can have up to 100 characters."
            : null;
        return problem == null ? (w, null) : (null, problem);
    }

    /// <summary>Approved mods by game version, then ID, then version: what Mods Before Sunday adds to its list.</summary>
    public static Dictionary<string, Dictionary<string, Dictionary<string, ListedMod>>> Listed(IEnumerable<ModRequest> approved)
    {
        var games = new Dictionary<string, Dictionary<string, Dictionary<string, ListedMod>>>();
        foreach (var r in approved.OrderBy(r => r.Judged))
        {
            if (!games.TryGetValue(r.Game, out var mods)) games[r.Game] = mods = new();
            if (!mods.TryGetValue(r.ModId, out var versions)) mods[r.ModId] = versions = new();
            versions[r.Version] = new(r.Name, r.ModId, r.Version, r.Download, r.Source, r.Author, null, "Scotland2", r.About);
        }
        return games;
    }
}
