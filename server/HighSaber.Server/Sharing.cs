using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HighSaber.Server.Data;

namespace HighSaber.Server;

/// <summary>
/// Links to a replay that show a card where they are pasted (Discord, Slack, X, messengers read the Open Graph tags), a page other
/// sites can put in a frame, and oEmbed, with which sites such as Notion and WordPress make that frame from the link alone.
/// </summary>
public static partial class Sharing
{
    public const int Width = 960, Height = 540;
    const string Color = "#ff3df2";

    static string E(string text) => WebUtility.HtmlEncode(text);

    public static string Difficulty(string name) => name switch { "ExpertPlus" => "Expert+", _ => name };

    /// <summary>What a score says in one line, for a card.</summary>
    public static string Summary(ScoreRow s)
    {
        var parts = new List<string> { (s.Accuracy * 100).ToString("0.00", CultureInfo.InvariantCulture) + "%" };
        if (s.Pp > 0) parts.Add(s.Pp.ToString("0.0", CultureInfo.InvariantCulture) + "pp");
        parts.Add(s.FullCombo ? "full combo" : s.Misses + s.BadCuts == 1 ? "1 mistake" : $"{s.Misses + s.BadCuts} mistakes");
        if (s.Modifiers != "") parts.Add(s.Modifiers);
        if (s.Failed && s.Ending != Scores.ScoreService.Lower) parts.Add("failed");
        return string.Join(", ", parts);
    }

    public static string Title(ScoreRow s) => $"{s.PlayerName} on {s.Song}, {Difficulty(s.Difficulty)}";

    /// <summary>
    /// The site as a link to a play opens it. What reads pasted links runs no scripts and never sees what follows a #, so the site's own
    /// addresses of plays have none, and the tags are in the page as it is sent. A video plays right there: Discord takes og:video from any
    /// site when og:type is a video and there is a picture.
    /// </summary>
    public static string Page(ScoreRow s, string origin, string site, string? plays = null)
    {
        // Until a replay has a video, its song plays with the cover
        bool video = plays != null, still = plays == "?v=still";
        string embed = $"{origin}/embed/{s.Id}", link = $"{origin}/watch/{s.Id}", title = Title(s), clip = $"{origin}/clips/{s.Id}.mp4{plays}", picture = video && !still ? $"{origin}/clips/{s.Id}.jpg" : still && s.Cover.Length == 0 ? origin + "/icon.png" : s.Cover;
        string description = video && !still ? $"{Summary(s)}. Open it to watch in 3D from any side." : s.Replay ? $"{Summary(s)}. Watch the replay in 3D on HighSaber." : $"{Summary(s)} on HighSaber.";
        var tags = new StringBuilder($"<title>{E(title)} - HighSaber</title>\n");
        void Tag(string name, string value, string kind = "property") => tags.Append($"<meta {kind}=\"{name}\" content=\"{E(value)}\">\n");
        Tag("description", description, "name");
        Tag("og:site_name", "HighSaber"); Tag("og:type", video ? "video.other" : "website"); Tag("og:title", title); Tag("og:description", description); Tag("og:url", link);
        Tag("og:image", picture); Tag("og:image:alt", video && !still ? "The replay in HyperViewer" : $"Cover of {s.Song}");
        if (video)
        {
            if (!still) { Tag("og:image:width", $"{Scores.ClipService.Width}"); Tag("og:image:height", $"{Scores.ClipService.Height}"); }
            Tag("og:video", clip); Tag("og:video:secure_url", clip); Tag("og:video:type", "video/mp4"); Tag("og:video:width", $"{Scores.ClipService.Width}"); Tag("og:video:height", $"{Scores.ClipService.Height}");
            Tag("twitter:player:stream", clip, "name"); Tag("twitter:player:stream:content_type", "video/mp4", "name");
        }
        Tag("twitter:card", video ? "player" : "summary_large_image", "name"); Tag("twitter:title", title, "name"); Tag("twitter:description", description, "name"); Tag("twitter:image", picture, "name");
        if (s.Replay)
        {
            Tag("twitter:player", embed, "name"); Tag("twitter:player:width", $"{Width}", "name"); Tag("twitter:player:height", $"{Height}", "name");
            tags.Append($"<link rel=\"alternate\" type=\"application/json+oembed\" href=\"{E(origin)}/api/oembed?url={Uri.EscapeDataString(link)}\" title=\"{E(title)}\">\n");
        }
        tags.Append($"<link rel=\"canonical\" href=\"{E(link)}\">\n");
        return WithTags(site, tags.ToString());
    }

    static string WithTags(string site, string tags)
    {
        site = OwnTags().Replace(site, "");
        int head = site.IndexOf("</head>", StringComparison.Ordinal);
        return site[..head] + tags + site[head..];
    }

    /// <summary>The site as a link to a Rewind opens it, with what everybody may know about that month.</summary>
    public static string RewindPage(Scores.Rewind r, string origin, string site)
    {
        string month = DateTime.ParseExact(r.Month, "yyyy-MM", CultureInfo.InvariantCulture).ToString("MMMM yyyy", CultureInfo.InvariantCulture), title = $"{r.Name}'s {month} Rewind";
        string about = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(r.Seconds / 60):N0} minutes in songs, {r.Finished:N0} finished maps") + (r.Pp.After - r.Pp.Before >= 1 ? string.Create(CultureInfo.InvariantCulture, $", +{r.Pp.After - r.Pp.Before:N0}pp") : "") + ". See the whole month on HighSaber.";
        string link = $"{origin}/rewind/{r.Player}/{r.Month}", picture = r.Songs.FirstOrDefault()?.Cover is { Length: > 0 } cover ? cover : origin + "/icon.png";
        return WithTags(site, $"<title>{E(title)} - HighSaber</title>\n" + string.Concat(new (string Kind, string Name, string Value)[]
        {
            ("name", "description", about), ("name", "theme-color", Color), ("property", "og:site_name", "HighSaber"), ("property", "og:type", "website"), ("property", "og:title", title), ("property", "og:description", about),
            ("property", "og:url", link), ("property", "og:image", picture), ("name", "twitter:card", "summary"), ("name", "twitter:title", title), ("name", "twitter:description", about), ("name", "twitter:image", picture),
        }.Select(t => $"<meta {t.Kind}=\"{t.Name}\" content=\"{E(t.Value)}\">\n")) + $"<link rel=\"canonical\" href=\"{E(link)}\">\n");
    }

    [GeneratedRegex("""<title>.*?</title>\s*|<meta (name="description"|property="og:)[^>]*>\s*""")]
    private static partial Regex OwnTags();

    /// <summary>A trailer: its page's address, the name of its files in the data folder (with .mp4 and .jpg), its title and what it is about.</summary>
    public record TrailerPage(string Path, string File, string Title, string About);

    /// <summary>The trailers this server can show, each once its video is in the data folder.</summary>
    public static readonly TrailerPage[] Trailers =
    [
        new("/trailer", "trailer", "HighSaber trailer", "Scores, replays and PP for Beat Saber on Quest."),
        new("/trailer/pc", "trailer-pc", "HighSaber PC beta trailer", "HighSaber for Beat Saber 1.45.3 and 1.40.8 on PC. Public beta releases January 1, 2027 at 9:35 AM PST."),
    ];

    /// <summary>The page of a trailer, which plays where its link is pasted, as replays do.</summary>
    public static string Trailer(string origin, TrailerPage trailer)
    {
        string about = trailer.About, title = trailer.Title;
        string clip = origin + trailer.Path + ".mp4", picture = origin + trailer.Path + ".jpg", tags = string.Join("\n", new (string Kind, string Name, string Value)[]
        {
            ("name", "description", about), ("property", "og:site_name", "HighSaber"), ("property", "og:type", "video.other"), ("property", "og:title", title), ("property", "og:description", about), ("property", "og:url", origin + trailer.Path),
            ("property", "og:image", picture), ("property", "og:image:width", "1920"), ("property", "og:image:height", "1080"),
            ("property", "og:video", clip), ("property", "og:video:secure_url", clip), ("property", "og:video:type", "video/mp4"), ("property", "og:video:width", "1920"), ("property", "og:video:height", "1080"),
            ("name", "twitter:card", "player"), ("name", "twitter:title", title), ("name", "twitter:description", about), ("name", "twitter:image", picture),
            ("name", "twitter:player", clip), ("name", "twitter:player:width", "1920"), ("name", "twitter:player:height", "1080"), ("name", "twitter:player:stream", clip), ("name", "twitter:player:stream:content_type", "video/mp4"),
        }.Select(t => $"<meta {t.Kind}=\"{t.Name}\" content=\"{E(t.Value)}\">"));
        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width">
            <title>{{E(title)}}</title>
            {{tags}}
            <link rel="icon" href="/icon-tab.png">
            <style>
            body { margin: 0; min-height: 100dvh; display: grid; place-items: center; background: #0b090d; }
            video { display: block; width: min(100vw, 100dvh * 16 / 9); aspect-ratio: 16 / 9; }
            a { position: fixed; top: 14px; left: 16px; } a img { display: block; width: 44px; }
            </style>
            </head>
            <body>
            <a href="/" aria-label="HighSaber, home"><img src="/logo.webp" alt=""></a>
            <video src="{{trailer.Path}}.mp4" poster="{{trailer.Path}}.jpg" controls playsinline preload="metadata"></video>
            </body>
            </html>
            """;
    }

    /// <summary>oEmbed's answer for a link to a replay.</summary>
    public static string OEmbed(ScoreRow s, string origin, int? maxWidth, int? maxHeight)
    {
        int width = Width, height = Height;
        if (maxWidth is > 0 && maxWidth < width) { width = maxWidth.Value; height = width * 9 / 16; }
        if (maxHeight is > 0 && maxHeight < height) { height = maxHeight.Value; width = height * 16 / 9; }
        string frame = $"<iframe src=\"{E(origin)}/embed/{s.Id}\" width=\"{width}\" height=\"{height}\" title=\"{E(Title(s))}\" allow=\"fullscreen; autoplay\" allowfullscreen style=\"border:0\"></iframe>";
        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["version"] = "1.0", ["type"] = "rich", ["provider_name"] = "HighSaber", ["provider_url"] = origin + "/",
            ["title"] = Title(s), ["author_name"] = s.PlayerName, ["author_url"] = $"{origin}/#/player/{s.PlayerId}",
            ["html"] = frame, ["width"] = width, ["height"] = height,
            ["thumbnail_url"] = s.Cover, ["thumbnail_width"] = 256, ["thumbnail_height"] = 256,
        });
    }

    /// <summary>The score a link to this site is about: /watch/12, /replay/12, /score/12 or /embed/12, also after a #.</summary>
    public static long? ScoreOf(string url, string origin)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var given) || !Uri.TryCreate(origin, UriKind.Absolute, out var ours) || !string.Equals(given.Host, ours.Host, StringComparison.OrdinalIgnoreCase)) return null;
        string path = given.AbsolutePath.TrimEnd('/') + given.Fragment.TrimStart('#');
        foreach (string start in (string[])["/watch/", "/replay/", "/embed/", "/score/"])
        {
            int at = path.LastIndexOf(start, StringComparison.Ordinal);
            if (at >= 0 && long.TryParse(path[(at + start.Length)..].Split('?', '/')[0], out long id)) return id;
        }
        return null;
    }
}
