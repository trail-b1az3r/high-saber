using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.StaticFiles;

namespace HighSaber.Server;

/// <summary>BeatLeader's web viewers. The one in wwwroot/replayer (see replayer/build.sh) needs WebGPU, and its code is only there compressed, because most of it is sent through a home connection.
/// The one in wwwroot/webreplays (see webreplays/build.sh) is for browsers without WebGPU.</summary>
public sealed partial class ReplayerFiles(IWebHostEnvironment environment)
{
    public const string Root = "/replayer", Old = "/webreplays";
    const string Code = Root + "/_app/immutable/";
    static readonly FileExtensionContentTypeProvider Types = new();

    [GeneratedRegex("<script[^>]*>(.+?)</script>", RegexOptions.Singleline)]
    private static partial Regex Inline();
    [GeneratedRegex("\\son[a-z]+=\"([^\"]+)\"")]
    private static partial Regex Handler();

    const string Sites = "https://*.beatleader.com https://*.beatleader.xyz https://*.beatsaver.com";

    /// <summary>What the viewer may do: use its own files, the scripts written into its pages, and the game's models and sounds from BeatLeader.</summary>
    public string Policy { get; } = "default-src 'self'; connect-src 'self' blob: data: https://*.beatleader.com https://api.beatsaver.com; img-src 'self' blob: data: https://*.beatleader.com https://*.beatsaver.com; media-src 'self' blob: data:; font-src 'self' data:; "
        // Svelte writes the last script into the pictures of its pages
        + $"style-src 'self' 'unsafe-inline'; worker-src 'self' blob:; script-src 'self' blob: 'wasm-unsafe-eval' 'unsafe-hashes' {Hashes(environment, [$"{Root}/index.html", $"{Root}/compositor.html", $"{Root}/editor.html"], ["this.__e=event"])}; frame-ancestors 'self'";

    /// <summary>The same for the older viewer, which takes the player's picture and colours from BeatLeader. Its scene is written with small expressions that it compiles while running.</summary>
    public string OldPolicy { get; } = $"default-src 'self'; connect-src 'self' blob: data: {Sites}; img-src 'self' blob: data: {Sites}; media-src 'self' blob: data:; font-src 'self' data:; "
        + $"style-src 'self' 'unsafe-inline'; worker-src 'self' blob:; script-src 'self' blob: 'unsafe-eval' 'unsafe-hashes' {Hashes(environment, [$"{Old}/index.html"], [])}; frame-ancestors 'self'";

    /// <summary>Allows exactly the scripts that are written into the pages.</summary>
    static string Hashes(IWebHostEnvironment environment, string[] pages, string[] more)
    {
        var scripts = new HashSet<string>(more);
        foreach (string page in pages)
            if (environment.WebRootFileProvider.GetFileInfo(page) is { Exists: true } file)
            {
                using var reader = new StreamReader(file.CreateReadStream());
                // Browsers read every line end as \n
                string text = reader.ReadToEnd().ReplaceLineEndings("\n");
                foreach (Match script in Inline().Matches(text)) scripts.Add(script.Groups[1].Value);
                foreach (Match handler in Handler().Matches(text)) scripts.Add(WebUtility.HtmlDecode(handler.Groups[1].Value));
            }
        return string.Join(' ', scripts.Select(s => $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)))}'"));
    }

    /// <summary>Sends a compressed file under its plain name. The names change with the content, so a browser can keep them.</summary>
    public async Task<bool> SendAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) || context.Request.Path.Value is not { } path || !path.StartsWith(Code, StringComparison.Ordinal)
            || environment.WebRootFileProvider.GetFileInfo(path + ".br") is not { Exists: true } file) return false;
        var response = context.Response;
        response.ContentType = Types.TryGetContentType(path, out string? type) ? type : "application/octet-stream";
        response.Headers.CacheControl = "public, max-age=31536000, immutable";
        response.Headers.Vary = "Accept-Encoding";
        await using var packed = file.CreateReadStream();
        if (context.Request.GetTypedHeaders().AcceptEncoding.Any(e => e.Value == "br" && e.Quality != 0))
        {
            response.Headers.ContentEncoding = "br";
            response.ContentLength = file.Length;
            await packed.CopyToAsync(response.Body, context.RequestAborted);
        }
        else await new BrotliStream(packed, CompressionMode.Decompress).CopyToAsync(response.Body, context.RequestAborted);
        return true;
    }
}
