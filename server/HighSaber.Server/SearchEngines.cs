using System.Net.Http.Json;
using System.Security;
using System.Text.RegularExpressions;

namespace HighSaber.Server;

/// <summary>
/// What search engines read: robots.txt and sitemap.xml for the site's name and for MBS's, and IndexNow, which tells Bing, Yandex and others
/// at once that pages changed. Its key is the setting IndexNow, the same on both servers; without it there is none. A new version tells them
/// by itself, once, from the server that isn't the backup. The page at mods.mbs. tells them when it is deployed (cloudflare/mbs-mods/deploy.sh).
/// </summary>
public sealed partial class SearchEngines(string publicUrl, string? mbsHost, string data, string key, bool backup, IHttpClientFactory clients, ILogger<SearchEngines> log) : BackgroundService
{
    public const string Endpoint = "https://api.indexnow.org/indexnow";
    readonly string? site = Uri.TryCreate(publicUrl, UriKind.Absolute, out var known) && known.Scheme == "https" ? "https://" + known.Host : null;

    /// <summary>Null when no key is set, or it doesn't look like one.</summary>
    public string? Key { get; } = KeyShape().IsMatch(key) ? key : null;
    /// <summary>The address of the key's file, which the engines read to see that it is ours.</summary>
    public string? KeyPath => Key == null ? null : $"/{Key}.txt";

    /// <summary>Every public page with an address of its own. The rest of the site is behind a #, which they treat as the first page.
    /// Plays aren't listed: each visit to one asks for a video of it.</summary>
    public string[] PagesOf(string origin) => origin != "https://" + mbsHost && File.Exists(Path.Combine(data, "trailer.mp4")) ? ["/", "/trailer"] : ["/"];

    public static string Robots(string origin) => $"User-agent: *\nAllow: /\n\nSitemap: {origin}/sitemap.xml\n";

    public string Sitemap(string origin) => "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n"
        + string.Concat(PagesOf(origin).Select(p => $"  <url><loc>{SecurityElement.Escape(origin + p)}</loc></url>\n")) + "</urlset>\n";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (Key == null || site == null || backup) return;
        string version = File.Exists(Path.Combine(AppContext.BaseDirectory, "built.txt")) ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "built.txt")).Trim() : "";
        string sent = Path.Combine(data, "indexnow.txt");
        if (version.Length == 0 || File.Exists(sent) && File.ReadAllText(sent).Trim() == version) return;
        // The tunnel has to lead here first, so that they can read the key
        await Task.Delay(TimeSpan.FromSeconds(30), stop);
        bool all = true;
        string[] origins = mbsHost == null ? [site] : [site, "https://" + mbsHost];
        foreach (string origin in origins) all &= await TellAsync(origin, stop);
        if (all) File.WriteAllText(sent, version);
    }

    async Task<bool> TellAsync(string origin, CancellationToken stop)
    {
        string host = new Uri(origin).Host;
        try
        {
            using var answer = await clients.CreateClient("indexnow").PostAsJsonAsync(Endpoint,
                new { host, key = Key, keyLocation = origin + KeyPath, urlList = PagesOf(origin).Select(p => origin + p).ToArray() }, stop);
            // 200: taken; 202: taken, the key is read later
            log.LogInformation("IndexNow for {Host}: {Status}", host, (int)answer.StatusCode);
            return (int)answer.StatusCode is 200 or 202;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested)
        {
            log.LogWarning("IndexNow for {Host} didn't answer: {Error}", host, e.Message);
            return false;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9-]{8,128}$")] private static partial Regex KeyShape();
}
