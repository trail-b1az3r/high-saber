using System.Net;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace HighSaber.Server;

/// <summary>
/// Small sites of their own at names under PublicUrl's, such as releases.highsaber.ing. Each shows the files in its folder, data/sites/{name},
/// and a short note while that has no index.html. Nothing of HighSaber can be reached through these names.
/// </summary>
public sealed class SideSites
{
    readonly Dictionary<string, (string Name, string Folder)> sites = new(StringComparer.OrdinalIgnoreCase);
    readonly FileExtensionContentTypeProvider kinds = new() { Mappings = { [".md"] = "text/plain; charset=utf-8" } };
    readonly string home;

    /// <summary>Names: with commas in between.</summary>
    public SideSites(string names, string publicUrl, string data)
    {
        home = publicUrl;
        if (!Uri.TryCreate(publicUrl, UriKind.Absolute, out var known)) return;
        foreach (string name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) throw new InvalidOperationException("Sites must look like benchmark,releases.");
            string folder = Path.Combine(data, "sites", name.ToLowerInvariant());
            Directory.CreateDirectory(folder);
            sites[$"{name}.{known.Host}"] = (name, folder);
        }
    }

    /// <summary>False when the request is for HighSaber itself.</summary>
    public async Task<bool> SendAsync(HttpContext context)
    {
        if (!sites.TryGetValue(context.Request.Host.Host, out var site)) return false;
        var response = context.Response;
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
        if (HttpMethods.IsGet(context.Request.Method)) await response.WriteAsync($$"""
            <!doctype html>
            <html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{{title}} - HighSaber</title>
            <style>body{margin:0;min-height:100vh;display:grid;place-content:center;justify-items:start;gap:10px;padding:24px;box-sizing:border-box;background:#121014;color:#f3eff8;font:17px/1.5 system-ui,sans-serif}h1{margin:0;font-size:34px;line-height:1.1}p{margin:0;color:#b9b2c6}a{color:#ff5cf4}</style>
            <h1>{{title}}</h1><p>{{(front ? "Nothing is here yet." : "This page doesn't exist.")}}</p><p><a href="{{WebUtility.HtmlEncode(home)}}">Go to HighSaber</a></p></html>
            """, context.RequestAborted);
        return true;
    }
}
