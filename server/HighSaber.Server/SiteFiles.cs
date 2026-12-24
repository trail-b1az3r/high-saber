using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HighSaber.Server;

/// <summary>
/// Scripts and styles get an address with their version in it: /v/3f9c0a71d2be/app.js. What is between here and a browser keeps them for hours
/// whatever this server asks for, so after an update a page would run old scripts with new answers. Scripts load each other by relative
/// addresses, so they stay within one version.
/// </summary>
public sealed partial class SiteFiles
{
    public const string Header = "X-Site-Version";
    static readonly string[] Kinds = [".js", ".css", ".wasm", ".json"], Others = ["mbs", "replayer", "webreplays"];
    readonly Dictionary<string, string> pages = [];

    public string Version { get; }
    /// <summary>The first page, which also shows links to plays.</summary>
    public string Main => pages["/"];

    public SiteFiles(string root)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => Kinds.Contains(Path.GetExtension(f)) && !Others.Contains(f.Split('/')[0])).Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file + "\n"));
            hash.AppendData(File.ReadAllBytes(Path.Combine(root, file)));
        }
        Version = Convert.ToHexStringLower(hash.GetHashAndReset())[..12];
        foreach (string folder in (string[])["/", "/hyperviewer/"])
            pages[folder] = pages[folder + "index.html"] = Own().Replace(File.ReadAllText(Path.Combine(root, folder[1..], "index.html")), $"$1=\"/v/{Version}{folder}$2\"");
    }

    public string? PageAt(string? path) => path != null && pages.TryGetValue(path, out string? page) ? page : null;

    /// <summary>Leads an address with a version to the file. Pages of an older version get today's file, which nobody may keep under that address.</summary>
    public void Lead(HttpContext context)
    {
        if (Versioned().Match(context.Request.Path.Value ?? "") is not { Success: true } match) return;
        context.Request.Path = match.Groups[2].Value;
        if (match.Groups[1].Value != Version) context.Response.OnStarting(() => { context.Response.Headers.CacheControl = "no-store"; return Task.CompletedTask; });
    }

    [GeneratedRegex("""\b(src|href)="([\w-]+\.(?:js|css))["]""")] private static partial Regex Own();
    [GeneratedRegex("^/v/([0-9a-f]{12})(/.+)$")] private static partial Regex Versioned();
}
