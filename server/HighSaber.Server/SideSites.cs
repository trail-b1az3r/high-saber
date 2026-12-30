using System.Net;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace HighSaber.Server;

/// <summary>
/// Small sites of their own at names under PublicUrl's, such as releases.example.com. Each shows the files in its folder, data/sites/{name},
/// and a short note while that has no index.html. With a program of their own to answer for them (SiteServer), everything for these
/// names goes there instead. Nothing of HighSaber can be reached through them.
/// </summary>
public sealed class SideSites
{
    readonly Dictionary<string, (string Name, string Folder)> sites = new(StringComparer.OrdinalIgnoreCase);
    readonly FileExtensionContentTypeProvider kinds = new() { Mappings = { [".md"] = "text/plain; charset=utf-8" } };
    readonly Uri? forward;
    readonly HttpClient? client;
    readonly string scheme = "https", port = "";

    /// <summary>Names: with commas in between.</summary>
    public SideSites(string names, string publicUrl, string data, string forwardTo = "")
    {
        if (Uri.TryCreate(forwardTo, UriKind.Absolute, out var to) && to.Scheme is "http" or "https")
        {
            forward = to;
            client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(5) };
        }
        if (!Uri.TryCreate(publicUrl, UriKind.Absolute, out var known)) return;
        (scheme, port) = (known.Scheme, known.IsDefaultPort ? "" : ":" + known.Port);
        foreach (string name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) throw new InvalidOperationException("Sites must look like benchmark,releases.");
            string folder = Path.Combine(data, "sites", name.ToLowerInvariant());
            Directory.CreateDirectory(folder);
            sites[$"{name}.{known.Host}"] = (name, folder);
        }
    }

    /// <summary>Where the owner goes in with their HighSaber account. Null for a site that only shows files, or that isn't here.</summary>
    public (string Name, string Address)? EntranceOf(string name)
    {
        var known = sites.FirstOrDefault(s => s.Value.Name != null && s.Value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return client == null || known.Key == null ? null : (name.ToLowerInvariant(), $"{scheme}://{known.Key}{port}/enter");
    }

    /// <summary>False when the request is for HighSaber itself.</summary>
    public async Task<bool> SendAsync(HttpContext context)
    {
        if (!sites.TryGetValue(context.Request.Host.Host, out var site)) return false;
        var response = context.Response;
        if (client != null) { await ForwardAsync(context); return true; }
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)) { response.StatusCode = 405; return true; }
        using var files = new PhysicalFileProvider(site.Folder);
        string path = context.Request.Path.Value ?? "/";
        var file = files.GetFileInfo(path.EndsWith('/') ? path + "index.html" : path);
        if (file.Exists && !file.IsDirectory)
        {
            response.ContentType = kinds.TryGetContentType(file.Name, out var kind) ? kind : "application/octet-stream";
            response.ContentLength = file.Length;
            if (HttpMethods.IsGet(context.Request.Method)) await response.SendFileAsync(file, context.RequestAborted);
            return true;
        }
        bool front = path == "/";
        response.StatusCode = front ? 200 : 404;
        response.ContentType = "text/html; charset=utf-8";
        string title = WebUtility.HtmlEncode(char.ToUpperInvariant(site.Name[0]) + site.Name[1..]);
        string back = front ? "" : "<p><a href=\"/\">Go to the start page</a></p>";
        if (HttpMethods.IsGet(context.Request.Method)) await response.WriteAsync($$"""
            <!doctype html>
            <html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta name="color-scheme" content="light dark"><title>{{title}}</title>
            <style>:root{color-scheme:light dark;--page:#fff;--ink:#141414;--grey:#6b6b6b;--link:#c8192e}@media(prefers-color-scheme:dark){:root{--page:#141417;--ink:#f2f2f0;--grey:#a0a0aa;--link:#f0808c} }body{margin:0;min-height:100vh;display:grid;place-content:center;justify-items:start;gap:10px;padding:24px;box-sizing:border-box;background:var(--page);color:var(--ink);font:17px/1.5 Inter,system-ui,sans-serif}h1{margin:14px 0 0;font-size:34px;line-height:1.1;letter-spacing:-.02em}p{margin:0;color:var(--grey)}a{color:var(--link)}</style>
            <h1>{{title}}</h1><p>{{(front ? "Nothing is here yet." : "This page doesn't exist.")}}</p>{{back}}</html>
            """, context.RequestAborted);
        return true;
    }

    /// <summary>The most a visitor may send to these sites. Their program sets its own limits below that.</summary>
    const long MostBytes = 64 * 1024 * 1024;
    static readonly HashSet<string> Hops = new(StringComparer.OrdinalIgnoreCase) { "Connection", "Keep-Alive", "Transfer-Encoding", "Upgrade", "Proxy-Connection", "TE", "Trailer" };

    /// <summary>The request as it came, to the program that answers for these sites, and its answer back.</summary>
    async Task ForwardAsync(HttpContext context)
    {
        var request = context.Request;
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = MostBytes;
        // Put together as text: as a relative address, a path such as //other.example would lead to another server
        using var message = new HttpRequestMessage(new HttpMethod(request.Method), new Uri(forward!.GetLeftPart(UriPartial.Authority) + request.Path.ToUriComponent() + request.QueryString.ToUriComponent()));
        if (request.ContentLength > 0 || request.Headers.TransferEncoding.Count > 0) message.Content = new StreamContent(request.Body);
        foreach (var (name, values) in request.Headers)
        {
            if (Hops.Contains(name) || name.Equals("X-Forwarded-Proto", StringComparison.OrdinalIgnoreCase)) continue;
            if (!message.Headers.TryAddWithoutValidation(name, values.ToArray())) message.Content?.Headers.TryAddWithoutValidation(name, values.ToArray());
        }
        message.Headers.Host = request.Host.Value;
        message.Headers.TryAddWithoutValidation("X-Forwarded-Proto", context.Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? request.Scheme);
        HttpResponseMessage answer;
        try { answer = await client!.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted); }
        catch (HttpRequestException) { context.Response.StatusCode = 502; await context.Response.WriteAsync("This site isn't running right now.", context.RequestAborted); return; }
        using (answer)
        {
            var response = context.Response;
            response.StatusCode = (int)answer.StatusCode;
            // This server's own headers are for HighSaber's pages: the site says its own
            response.Headers.Remove("Content-Security-Policy");
            foreach (var (name, values) in answer.Headers.Concat(answer.Content.Headers)) if (!Hops.Contains(name)) response.Headers[name] = values.ToArray();
            await answer.Content.CopyToAsync(response.Body, context.RequestAborted);
        }
    }
}
