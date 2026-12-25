using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace HighSaber.Server;

/// <summary>
/// Mods Before Sunday, a tool of its own that puts mods on a headset: /mbs in the repository, built into wwwroot/mbs. It is shown at mbs. under
/// PublicUrl's name, so that the key it keeps for headsets isn't shared with HighSaber's pages. Without an https address it is at /mbs/.
/// </summary>
public sealed class ModsBeforeSunday
{
    public const string Root = "/mbs";
    /// <summary>It reads the list of mods from bsquest.xyz and releases from GitHub, and shows covers from wherever mods have them.</summary>
    public const string Policy = "default-src 'self'; connect-src 'self' https://mods.bsquest.xyz https://api.github.com; img-src 'self' https: data:; style-src 'self' 'unsafe-inline'; script-src 'self'; font-src 'self' data:; frame-ancestors 'none'; upgrade-insecure-requests";

    readonly string? host;

    public ModsBeforeSunday(IWebHostEnvironment environment, string publicUrl)
    {
        if (Uri.TryCreate(publicUrl, UriKind.Absolute, out var known) && known.Scheme == "https") host = "mbs." + known.Host;
        string folder = Path.Combine(environment.WebRootPath, "mbs");
        Files = new StaticFileOptions
        {
            RequestPath = Root,
            FileProvider = Directory.Exists(folder) ? new PhysicalFileProvider(folder) : new NullFileProvider(),
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
            // The program for the headset has no ending
            ServeUnknownFileTypes = true, DefaultContentType = "application/octet-stream",
        };
    }

    public StaticFileOptions Files { get; }

    /// <summary>Its own name, such as mbs.example.com. Null without an https address.</summary>
    public string? Host => host;

    /// <summary>Addresses that HighSaber answers for this name too: what search engines read.</summary>
    public HashSet<string> Own { get; } = ["/robots.txt", "/sitemap.xml"];

    /// <summary>The page with the list of mods and the form to ask for one, on Cloudflare at mods. under MBS's name (cloudflare/mbs-mods). Null without an https address.</summary>
    public string? ModsOrigin => host == null ? null : "https://mods." + host;

    /// <summary>Leads requests for its name to its files. True when the request is answered with that.</summary>
    public bool Lead(HttpContext context)
    {
        if (host == null) return false;
        var path = context.Request.Path;
        if (!context.Request.Host.Host.Equals(host, StringComparison.OrdinalIgnoreCase))
        {
            if (!path.StartsWithSegments(Root)) return false;
            context.Response.Redirect($"https://{host}/", permanent: false);
            return true;
        }
        // It asks which mods can be downloaded, and which were approved on request. Nothing else of HighSaber is there,
        // and what search engines read (SearchEngines), which HighSaber writes for each name
        if (path == "/api/downloads" || path == "/api/mbs/mods" || Own.Contains(path.Value ?? "")) return false;
        // Which of HighSaber's answers fits the address was found before this, so that has to go too
        context.SetEndpoint(null);
        context.Request.Path = Root + (path == "/" ? "/index.html" : path.Value);
        return false;
    }
}
