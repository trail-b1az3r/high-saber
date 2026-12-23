using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.StaticFiles;

namespace HighSaber.Server;

/// <summary>BeatLeader's web viewer in wwwroot/replayer (see replayer/build.sh). Its code is only there compressed, because most of it is sent through a home connection.</summary>
public sealed partial class ReplayerFiles(IWebHostEnvironment environment)
{
    public const string Root = "/replayer";
    const string Code = Root + "/_app/immutable/";
    static readonly FileExtensionContentTypeProvider Types = new();

    [GeneratedRegex("<script[^>]*>(.+?)</script>", RegexOptions.Singleline)]
    private static partial Regex Inline();

    /// <summary>What the viewer may do: use its own files, the scripts written into its pages, and the game's models and sounds from BeatLeader.</summary>
    public string Policy { get; } = MakePolicy(environment);

    static string MakePolicy(IWebHostEnvironment environment)
    {
        var hashes = new HashSet<string>();
        foreach (string page in (string[])["index.html", "compositor.html", "editor.html"])
            if (environment.WebRootFileProvider.GetFileInfo($"{Root}/{page}") is { Exists: true } file)
            {
                using var reader = new StreamReader(file.CreateReadStream());
                // Browsers read every line end as \n
                foreach (Match script in Inline().Matches(reader.ReadToEnd().ReplaceLineEndings("\n"))) hashes.Add($"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script.Groups[1].Value)))}'");
            }
        // Svelte writes this one into the pictures of its pages
        hashes.Add($"'unsafe-hashes' 'sha256-{Convert.ToBase64String(SHA256.HashData("this.__e=event"u8))}'");
        return "default-src 'self'; connect-src 'self' blob: data: https://*.beatleader.com https://api.beatsaver.com; img-src 'self' blob: data: https://*.beatleader.com https://*.beatsaver.com; media-src 'self' blob: data:; font-src 'self' data:; "
            + $"style-src 'self' 'unsafe-inline'; worker-src 'self' blob:; script-src 'self' blob: 'wasm-unsafe-eval' {string.Join(' ', hashes)}; frame-ancestors 'self'";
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
