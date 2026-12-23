using System.Globalization;
using System.Net;
using System.Text.Json;
using HighSaber.Server.Data;

namespace HighSaber.Server;

/// <summary>
/// Links to a replay that show a card where they are pasted (Discord, Slack, X, messengers read the Open Graph tags), a page other
/// sites can put in a frame, and oEmbed, with which sites such as Notion and WordPress make that frame from the link alone.
/// </summary>
public static class Sharing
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
        if (s.Failed) parts.Add("failed");
        return string.Join(", ", parts);
    }

    public static string Title(ScoreRow s) => $"{s.PlayerName} on {s.Song}, {Difficulty(s.Difficulty)}";

    /// <summary>The page a shared link opens: tags for whoever reads it, and the way to the replay for people.</summary>
    public static string Page(ScoreRow s, string origin, bool video = false)
    {
        string watch = $"{origin}/#/watch/{s.Id}", embed = $"{origin}/embed/{s.Id}", link = $"{origin}/watch/{s.Id}", title = Title(s);
        string description = s.Replay ? $"{Summary(s)}. Watch the replay in 3D on HighSaber." : $"{Summary(s)} on HighSaber.";
        string where = s.Replay ? watch : $"{origin}/#/score/{s.Id}";
        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{E(title)}} - HighSaber</title>
            <meta name="description" content="{{E(description)}}">
            <meta name="theme-color" content="{{Color}}">
            <meta property="og:site_name" content="HighSaber">
            <meta property="og:type" content="video.other">
            <meta property="og:title" content="{{E(title)}}">
            <meta property="og:description" content="{{E(description)}}">
            <meta property="og:url" content="{{E(link)}}">
            <meta property="og:image" content="{{E(video ? $"{origin}/clips/{s.Id}.jpg" : s.Cover)}}">
            {{(video ? $"<meta property=\"og:video\" content=\"{E(origin)}/clips/{s.Id}.mp4\">\n<meta property=\"og:video:secure_url\" content=\"{E(origin)}/clips/{s.Id}.mp4\">\n<meta property=\"og:video:type\" content=\"video/mp4\">\n<meta property=\"og:video:width\" content=\"1280\">\n<meta property=\"og:video:height\" content=\"720\">" : "")}}
            <meta property="og:image:alt" content="Cover of {{E(s.Song)}}">
            <meta name="twitter:card" content="summary_large_image">
            <meta name="twitter:title" content="{{E(title)}}">
            <meta name="twitter:description" content="{{E(description)}}">
            <meta name="twitter:image" content="{{E(s.Cover)}}">
            {{(s.Replay ? $"<meta name=\"twitter:player\" content=\"{E(embed)}\">\n<meta name=\"twitter:player:width\" content=\"{Width}\">\n<meta name=\"twitter:player:height\" content=\"{Height}\">\n<link rel=\"alternate\" type=\"application/json+oembed\" href=\"{E(origin)}/api/oembed?url={Uri.EscapeDataString(link)}\" title=\"{E(title)}\">" : "")}}
            <link rel="canonical" href="{{E(link)}}">
            <meta http-equiv="refresh" content="0; url={{E(where)}}">
            <style>body{margin:0;min-height:100vh;display:grid;place-content:center;gap:12px;padding:24px;background:#100d14;color:#f3eff8;font:17px/1.5 system-ui,sans-serif;text-align:center}a{color:{{Color}}}</style>
            </head>
            <body>
            <h1>{{E(title)}}</h1>
            <p>{{E(description)}}</p>
            <p><a href="{{E(where)}}">{{(s.Replay ? "Watch the replay" : "Open the score")}}</a></p>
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

    /// <summary>The score a link to this site is about: /watch/12, /embed/12, /#/watch/12 or /#/score/12.</summary>
    public static long? ScoreOf(string url, string origin)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var given) || !Uri.TryCreate(origin, UriKind.Absolute, out var ours) || !string.Equals(given.Host, ours.Host, StringComparison.OrdinalIgnoreCase)) return null;
        string path = given.AbsolutePath.TrimEnd('/') + given.Fragment.TrimStart('#');
        foreach (string start in (string[])["/watch/", "/embed/", "/score/", "//watch/", "//score/"])
        {
            int at = path.LastIndexOf(start, StringComparison.Ordinal);
            if (at >= 0 && long.TryParse(path[(at + start.Length)..].Split('?', '/')[0], out long id)) return id;
        }
        return null;
    }
}
