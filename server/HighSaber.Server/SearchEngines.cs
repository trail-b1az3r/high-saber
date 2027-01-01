using System.Net.Http.Json;
using System.Security;
using System.Text.RegularExpressions;
using HighSaber.Server.Community;
using HighSaber.Server.Data;

namespace HighSaber.Server;

/// <summary>
/// What search engines read: robots.txt and sitemap.xml for the site's name and for MBS's, and IndexNow, which tells Bing, Yandex and others
/// at once that pages changed. Its key is the setting IndexNow, the same on both servers; without it there is none. A new version tells them
/// by itself, once, from the server that isn't the backup. The page at mods.mbs. tells them when it is deployed (cloudflare/mbs-mods/deploy.sh).
/// </summary>
public sealed partial class SearchEngines(string publicUrl, string? mbsHost, string data, string key, bool backup, Store store, Events events, IHttpClientFactory clients, ILogger<SearchEngines> log) : BackgroundService
{
    public const string Endpoint = "https://api.indexnow.org/indexnow";
    readonly string? site = Uri.TryCreate(publicUrl, UriKind.Absolute, out var known) && known.Scheme == "https" ? "https://" + known.Host : null;

    /// <summary>Null when no key is set, or it doesn't look like one.</summary>
    public string? Key { get; } = KeyShape().IsMatch(key) ? key : null;
    /// <summary>The address of the key's file, which the engines read to see that it is ours.</summary>
    public string? KeyPath => Key == null ? null : $"/{Key}.txt";

    /// <summary>The site's pages with addresses of their own, which the website opens without a # (Paths in app.js). Nothing behind a sign-in.</summary>
    public static readonly string[] Fixed = ["/", "/discover", "/maps", "/players", "/clans", "/clans/map", "/events", "/playlists", "/requests", "/rules", "/get", "/credits", "/owners"];

    /// <summary>Every public page: the fixed ones, the trailers, and each player, map, clan, event, playlist and play.</summary>
    public List<string> PagesOf(string origin)
    {
        if (origin == "https://" + mbsHost) return ["/"];
        var (players, maps, clans, playlists, plays) = store.Listed();
        return [.. Fixed, .. Sharing.Trailers.Where(t => File.Exists(Path.Combine(data, t.File + ".mp4"))).Select(t => t.Path),
            .. players.Select(id => $"/player/{id}"), .. maps.Select(m => $"/map/{Uri.EscapeDataString(m.Hash)}/{Uri.EscapeDataString(m.Mode)}/{Uri.EscapeDataString(m.Name)}"),
            .. clans.Select(id => $"/clan/{id}"), .. events.All.Select(e => $"/event/{Uri.EscapeDataString(e.Id)}"), .. playlists.Select(id => $"/playlist/{id}"), .. plays.Select(id => $"/score/{id}")];
    }

    /// <summary>Search engines that read every page they find. A play's page asks for a video of it, which isn't for them.</summary>
    public static bool IsCrawler(string agent) => Crawler().IsMatch(agent);

    public static string Robots(string origin) => $"User-agent: *\nAllow: /\n\nSitemap: {origin}/sitemap.xml\n";

    /// <summary>MBS's also has the page of its mods. That is allowed because the robots.txt there names this sitemap too.</summary>
    public string Sitemap(string origin) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n"
        + string.Concat(PagesOf(origin).Select(p => origin + p).Concat(origin == "https://" + mbsHost ? [$"https://mods.{mbsHost}/"] : []).Select(u => $"  <url><loc>{SecurityElement.Escape(u)}</loc></url>\n")) + "</urlset>\n";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (Key == null || site == null || backup) return;
        string version = File.Exists(Path.Combine(AppContext.BaseDirectory, "built.txt")) ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "built.txt")).Trim() : "";
        string sent = Path.Combine(data, "indexnow.txt"), told = Path.Combine(data, "indexnow-pages.txt");
        if (version.Length == 0 || File.Exists(sent) && File.ReadAllText(sent).Trim() == version) return;
        // The tunnel has to lead here first, so that they can read the key
        await Task.Delay(TimeSpan.FromSeconds(30), stop);
        // Each version: the fixed pages, which change with it, and the pages they haven't been told about yet
        var known = File.Exists(told) ? File.ReadAllLines(told).ToHashSet() : new HashSet<string>();
        string[] origins = mbsHost == null ? [site] : [site, "https://" + mbsHost];
        bool all = true;
        foreach (string origin in origins)
        {
            var pages = PagesOf(origin).Select(p => origin + p).Where(u => Fixed.Any(f => u == origin + f) || !known.Contains(u)).ToList();
            foreach (var part in pages.Chunk(10_000))
                if (await TellAsync(origin, part, stop)) File.AppendAllLines(told, part.Where(known.Add));
                else all = false;
        }
        if (all) File.WriteAllText(sent, version);
    }

    async Task<bool> TellAsync(string origin, string[] urls, CancellationToken stop)
    {
        string host = new Uri(origin).Host;
        try
        {
            using var answer = await clients.CreateClient("indexnow").PostAsJsonAsync(Endpoint,
                new { host, key = Key, keyLocation = origin + KeyPath, urlList = urls }, stop);
            // 200: taken; 202: taken, the key is read later
            log.LogInformation("IndexNow for {Host}, {Count} pages: {Status}", host, urls.Length, (int)answer.StatusCode);
            return (int)answer.StatusCode is 200 or 202;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested)
        {
            log.LogWarning("IndexNow for {Host} didn't answer: {Error}", host, e.Message);
            return false;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9-]{8,128}$")] private static partial Regex KeyShape();
    [GeneratedRegex("Googlebot|Google-InspectionTool|GoogleOther|bingbot|BingPreview|YandexBot|DuckDuckBot|Applebot|Baiduspider|SeznamBot|Yeti|PetalBot|Slurp|AhrefsBot|SemrushBot|MJ12bot", RegexOptions.IgnoreCase)] private static partial Regex Crawler();
}
