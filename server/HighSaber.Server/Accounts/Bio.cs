using System.Collections.Concurrent;
using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>A page a player made about themselves.</summary>
public sealed record BioPage(string? Html, string? Css, string? Js)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Html) && string.IsNullOrWhiteSpace(Css) && string.IsNullOrWhiteSpace(Js);
}

/// <summary>
/// Bios in HTML, CSS and a little JavaScript. They come from strangers, so a page is only ever shown in a sandbox with an origin of its own:
/// it can't reach the site, cookies, other addresses, forms or windows. The scripts in it are the ones from here, not those inside its HTML.
/// </summary>
public sealed class Bios(Store store, ILogger<Bios> log)
{
    public const int MostHtml = 20_000, MostCss = 20_000, MostJs = 8_000;
    /// <summary>More pp than this, or being an admin or one of the first players, lets a player have one.</summary>
    public const double Above = 9999;

    // Those that don't tell the player who made the page who looked at it
    const string Pictures = "'self' data: https://i.imgur.com https://i.ibb.co https://media.tenor.com https://media.giphy.com https://i.giphy.com https://cdn.discordapp.com https://media.discordapp.net https://cdn.assets.beatleader.com https://*.beatsaver.com https://*.steamstatic.com";

    readonly ConcurrentDictionary<long, BioPage> drafts = new();

    /// <summary>What is wrong with it, or null.</summary>
    static string? Check(BioPage page) =>
        page.Html?.Length > MostHtml ? $"Keep the HTML to {MostHtml:N0} characters." :
        page.Css?.Length > MostCss ? $"Keep the CSS to {MostCss:N0} characters." :
        page.Js?.Length > MostJs ? $"Keep the JavaScript to {MostJs:N0} characters." : null;

    public (int Status, string? Problem) Save(long player, BioPage page, bool draft)
    {
        if (!store.MayHaveBio(player)) return (403, FormattableString.Invariant($"Bios are for the first players, admins and players with more than {Above:N0}pp."));
        if (Check(page) is { } wrong) return (400, wrong);
        if (draft) { drafts[player] = page; return (200, null); }
        store.SetBio(player, page.IsEmpty ? null : page);
        drafts.TryRemove(player, out _);
        log.LogInformation("Player {Player} changed their bio", player);
        return (200, null);
    }

    public BioPage? Draft(long player) => drafts.GetValueOrDefault(player);

    public static string Policy(string nonce) =>
        $"sandbox allow-scripts; default-src 'none'; script-src 'nonce-{nonce}'; style-src 'unsafe-inline'; img-src {Pictures}; font-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    /// <summary>The whole document. The first script tells the site how tall it is and which links were clicked, as it can't open them itself.</summary>
    public static string Document(BioPage page, string nonce) => $$"""
        <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta name="referrer" content="no-referrer"><title>Bio</title>
        <style>html{color-scheme:dark;background:#1a1020;color:#f4ecfa;font:16px/1.55 system-ui,sans-serif}body{margin:0;padding:16px;overflow-wrap:break-word}img,video,svg{max-width:100%;height:auto}a{color:#ff8ad8}</style>
        <style>{{Inside(page.Css, "style")}}</style>
        <script nonce="{{nonce}}">{
          const site = parent, tell = (what, value) => site.postMessage({ bio: what, value }, '*');
          for (const name of ['RTCPeerConnection', 'webkitRTCPeerConnection', 'RTCDataChannel', 'WebTransport', 'WebSocket', 'EventSource', 'Worker', 'SharedWorker']) try { Object.defineProperty(window, name, { value: undefined }); } catch { }
          addEventListener('click', e => { const link = e.target.closest?.('a[href]'); if (!link || link.getAttribute('href').startsWith('#')) return; e.preventDefault(); if (/^https?:$/.test(link.protocol)) tell('link', link.href); }, true);
          addEventListener('DOMContentLoaded', () => { const size = () => tell('height', Math.ceil(document.body.getBoundingClientRect().bottom + parseFloat(getComputedStyle(document.body).marginBottom))); new ResizeObserver(size).observe(document.body); size(); });
          addEventListener('load', () => setTimeout(tell, 300, 'ready'));
        }</script></head><body>
        {{page.Html}}
        <script nonce="{{nonce}}">{{Inside(page.Js, "script")}}</script></body></html>
        """;

    /// <summary>Text that can't end the element it is in.</summary>
    static string Inside(string? text, string element) => (text ?? "").Replace("</" + element, "<\\/" + element, StringComparison.OrdinalIgnoreCase).Replace("<!--", "<\\!--");
}
