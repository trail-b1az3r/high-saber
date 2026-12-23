using System.Net;
using System.Text;
using System.Threading.Channels;
using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>
/// Brings the text about a player, their country and their picture over from BeatLeader after they sign in. What somebody chose or removed here stays that way.
/// Pictures are only for the first players, so that they don't fill the disk.
/// </summary>
public sealed class LookCarrier(Store store, IPlayerSource source, Profiles profiles, BeatLeaderOptions options, ILogger<LookCarrier> log) : BackgroundService
{
    readonly Channel<long> queue = Channel.CreateUnbounded<long>();

    public void Start(long player) => queue.Writer.TryWrite(player);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        // Those who signed in before this existed, or whom a restart interrupted
        foreach (long player in store.NotCarried()) Start(player);
        await foreach (long player in queue.Reader.ReadAllAsync(stopping))
        {
            try { await CarryAsync(player, stopping); }
            catch (Exception e) when (!stopping.IsCancellationRequested) { log.LogWarning("The profile of player {Player} could not be brought over: {Reason}", player, e.Message); }
        }
    }

    async Task CarryAsync(long player, CancellationToken cancel)
    {
        if ((store.AccountOf(player, SignIn.BeatLeader) ?? store.AccountOf(player, SignIn.Steam)) is not { } id) return;
        var found = await source.GetPlayerAsync(id, cancel);
        bool bio = false, picture = false;
        if (found is { Banned: false })
        {
            if (profiles.IsOpen(player, Profiles.Bio) && found.BioAt > 0 && await source.GetBioAsync(found.Id, found.BioAt, cancel) is { } page)
                bio = profiles.CarryBio(player, TextOf(page, Profiles.LongestBio));
            if (profiles.IsOpen(player, Profiles.Picture) && options.IsFirst(player) && await source.GetPictureAsync(found.Avatar, Profiles.MostBytes, cancel) is { } file)
                picture = profiles.CarryPicture(player, file);
        }
        store.Settle(player, Profiles.Bio, 0);
        store.CarryCountry(player, found is { Banned: false } ? found.Country : "");
        log.LogInformation("Profile of player {Player} from BeatLeader: text {Bio}, picture {Picture}", player, bio ? "brought over" : "left", picture ? "brought over" : "left");
    }

    static readonly HashSet<string> Hidden = new(["style", "script", "title", "svg", "noscript", "template", "textarea", "iframe"], StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Inline = new(["a", "b", "i", "u", "s", "em", "strong", "span", "font", "small", "mark", "sub", "sup"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The words of a web page, cut to a length. BeatLeader's texts are whole pages with styles and pictures in them.</summary>
    internal static string TextOf(string html, int longest)
    {
        var text = new StringBuilder();
        for (int at = 0; at < html.Length && text.Length < longest * 20;)
        {
            if (html[at] != '<' || at + 1 == html.Length || !(char.IsAsciiLetter(html[at + 1]) || html[at + 1] is '/' or '!' or '?')) { text.Append(html[at++]); continue; }
            if (html.AsSpan(at).StartsWith("<!--")) { at = After(html, "-->", at + 4); continue; }
            int name = html[at + 1] == '/' ? at + 2 : at + 1, end = name;
            while (end < html.Length && char.IsAsciiLetterOrDigit(html[end])) end++;
            string tag = html[name..end];
            bool hides = name == at + 1 && Hidden.Contains(tag);
            // A > inside of quotes doesn't end a tag
            char quote = '\0';
            for (at = end; at < html.Length && (quote != '\0' || html[at] != '>'); at++)
                if (quote != '\0' ? html[at] == quote : html[at] is '"' or '\'') quote = quote == '\0' ? html[at] : '\0';
            at++;
            if (hides) at = After(html, ">", After(html, "</" + tag, at));
            if (!Inline.Contains(tag)) text.Append(' ');
        }
        string plain = string.Concat(WebUtility.HtmlDecode(text.ToString()).Select(c => char.IsControl(c) ? " " : c == '\u200d' || Profiles.IsPlain(c.ToString()) ? c.ToString() : ""));
        plain = string.Join(' ', plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (plain.Length <= longest) return plain;
        int cut = plain.LastIndexOf(' ', longest - 1);
        if (cut < longest / 2) cut = char.IsHighSurrogate(plain[longest - 2]) ? longest - 2 : longest - 1;
        return plain[..cut] + "…";
    }

    static int After(string html, string what, int from) => from >= html.Length ? html.Length : html.IndexOf(what, from, StringComparison.OrdinalIgnoreCase) is >= 0 and var at ? at + what.Length : html.Length;
}
