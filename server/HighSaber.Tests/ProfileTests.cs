using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;
using HighSaber.Server.Scores;
using Microsoft.Extensions.DependencyInjection;

namespace HighSaber.Tests;

/// <summary>Bios, countries, and how far hands moved.</summary>
public sealed class ProfileTests
{
    static async Task<HttpClient> Player(App app, string name, long id)
    {
        using var headset = await app.Headset(name);
        var browser = app.CreateClient(new() { AllowAutoRedirect = false });
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(id));
        return browser;
    }

    static async Task<HttpStatusCode> Save(HttpClient who, string html, string css = "", string js = "", string path = "/api/account/bio") => (await who.PutAsJsonAsync(path, new { html, css, js })).StatusCode;

    [Fact]
    public async Task A_bio_is_shown_in_a_sandbox_and_only_with_scripts_from_the_script_part()
    {
        using var app = new App();
        var one = await Player(app, "One", 1);
        using var stranger = app.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, await Save(stranger, "x"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync("/api/players/1/bio")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Save(one, "<b>Hi</b><script>bad()</script>", "b{}</style><script>bad()</script>", "good('</script><script>bad()')"));
        Assert.True((long)(await App.Json(await stranger.GetAsync("/api/players/1")))["bio"]! > 0);

        var shown = await stranger.GetAsync("/api/players/1/bio");
        string policy = shown.Headers.GetValues("Content-Security-Policy").Single(), page = await shown.Content.ReadAsStringAsync();
        Assert.StartsWith("sandbox allow-scripts; default-src 'none'; script-src 'nonce-", policy);
        Assert.DoesNotContain("allow-same-origin", policy);
        string nonce = policy.Split("'nonce-")[1].Split('\'')[0];
        Assert.Equal(2, page.Split($"<script nonce=\"{nonce}\">").Length - 1);
        Assert.Contains(@"b{}<\/style>", page);
        Assert.Contains(@"good('<\/script>", page);
        Assert.DoesNotContain(nonce, await stranger.GetStringAsync("/api/players/1/bio"));

        // A link straight to it leads to the profile
        using var direct = new HttpRequestMessage(HttpMethod.Get, "/api/players/1/bio") { Headers = { { "Sec-Fetch-Dest", "document" } } };
        var sent = await stranger.SendAsync(direct);
        Assert.Equal((HttpStatusCode.Redirect, "/#/player/1"), (sent.StatusCode, sent.Headers.Location!.ToString()));

        Assert.Equal(HttpStatusCode.BadRequest, await Save(one, new string('x', Bios.MostHtml + 1)));
        Assert.Equal(HttpStatusCode.BadRequest, await Save(one, "", "", new string('x', Bios.MostJs + 1)));
        // Trying something out changes nothing for others
        Assert.Equal(HttpStatusCode.OK, await Save(one, "Draft", path: "/api/account/bio/draft"));
        Assert.Contains("Draft", await one.GetStringAsync("/api/account/bio/draft"));
        Assert.DoesNotContain("Draft", await stranger.GetStringAsync("/api/players/1/bio"));
        Assert.Equal(HttpStatusCode.OK, await Save(one, " "));
        Assert.Null((await App.Json(await stranger.GetAsync("/api/players/1")))["bio"]);
    }

    [Fact]
    public async Task Bios_are_for_the_first_players_and_admins_and_admins_can_remove_them()
    {
        using var app = new App();
        app.Settings["BeatLeader:FirstPlayers"] = "1";
        var (owner, first, later) = (await Player(app, "Owner", 1), await Player(app, "First", 2), await Player(app, "Later", 3));
        Assert.Equal(HttpStatusCode.OK, await Save(first, "First"));
        Assert.Equal(HttpStatusCode.Forbidden, await Save(later, "Later"));
        Assert.False((bool)(await App.Json(await later.GetAsync("/api/account")))["mayHaveBio"]!);
        var store = app.Services.GetRequiredService<Store>();
        store.SetRoles(3, new(false, true));
        Assert.Equal(HttpStatusCode.OK, await Save(later, "Later"));
        // Gone with the role, back with it
        store.SetRoles(3, new(false, false));
        Assert.Equal(HttpStatusCode.NotFound, (await first.GetAsync("/api/players/3/bio")).StatusCode);
        Assert.Null((await App.Json(await first.GetAsync("/api/players/3")))["bio"]);

        Assert.Equal(HttpStatusCode.Forbidden, (await later.DeleteAsync("/api/players/2/bio")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.DeleteAsync("/api/players/2/bio")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await first.GetAsync("/api/players/2/bio")).StatusCode);
    }

    [Fact]
    public async Task Players_are_ranked_in_their_country()
    {
        using var app = new App();
        var (one, two, three) = (await Player(app, "One", 1), await Player(app, "Two", 2), await Player(app, "Three", 3));
        async Task<HttpStatusCode> From(HttpClient who, string country) => (await who.PutAsJsonAsync("/api/account/profile", new { country })).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await From(one, "XX"));
        foreach (var (who, country) in new[] { (one, "US"), (two, "DE"), (three, "us") }) Assert.Equal(HttpStatusCode.OK, await From(who, country));
        var all = (await App.Json(await one.GetAsync("/api/players"))).AsArray();
        Assert.Equal(["US 1", "DE 1", "US 2"], all.Select(p => $"{p!["country"]} {p["countryRank"]}"));
        // What somebody chose stays, also when it is nothing
        var store = app.Services.GetRequiredService<Store>();
        await From(two, "");
        store.CarryCountry(2, "FR");
        Assert.Equal(("", 0), store.Players().Where(p => p.Id == 2).Select(p => (p.Country, p.CountryRank)).Single());
    }

    internal static string Site()
    {
        for (string at = AppContext.BaseDirectory; ; at = Path.GetDirectoryName(at)!)
            if (Path.Combine(at, "HighSaber.Server") is var site && File.Exists(Path.Combine(site, "HighSaber.Server.csproj"))) return site;
    }

    [Fact]
    public void Every_country_has_a_flag()
    {
        string site = Path.Combine(Site(), "wwwroot");
        Assert.Equal(Countries.Codes.Order(), Directory.EnumerateFiles(Path.Combine(site, "flags"), "*.svg").Select(f => Path.GetFileNameWithoutExtension(f).ToUpperInvariant()).Order());
        Assert.Contains("'" + string.Join(' ', Countries.Codes.Order(StringComparer.Ordinal)) + "'", File.ReadAllText(Path.Combine(site, "places.js")));
        Assert.Equal(("US", "", ""), (Countries.Clean("us "), Countries.Clean("not set"), Countries.Clean(null)));
    }

    [Fact]
    public async Task Movement_is_measured_from_replays_and_estimated_without()
    {
        static ReplayDecoder.Replay Moves(string modifiers) => Fixtures.Replay(change: r =>
        {
            r.info.modifiers = modifiers;
            r.frames = [.. Enumerable.Range(0, 101).Select(i => new ReplayDecoder.Frame { time = i * .1f, head = Still(0), leftHand = Still(i * .1f), rightHand = Still(-i * .2f) })];
        });
        static ReplayDecoder.Transform Still(float x) => new() { position = new() { x = x }, rotation = new() { w = 1 } };
        var plain = Movement.Of(Moves(""));
        Assert.Equal((30, 10), (Math.Round(plain.Metres, 2), Math.Round(plain.Seconds, 2)));
        // The same way in less time
        var fast = Movement.Of(Moves("SF"));
        Assert.Equal((30, 6.67), (Math.Round(fast.Metres, 2), Math.Round(fast.Seconds, 2)));
        Assert.Equal(Movement.KcalOf(30, 10), plain.Kcal, 3);
        // Easy maps about 6 kcal a minute, hard ones about 9
        Assert.InRange(Movement.Expected(120, 60)!.Kcal, 5.5, 6.7);
        Assert.InRange(Movement.Expected(500, 60)!.Kcal, 8, 9.5);
        Assert.Null(Movement.Expected(100, 0));

        using var app = new App();
        using var headset = await app.Headset("One");
        var sent = await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Moves(""))));
        Assert.True(sent.IsSuccessStatusCode, await sent.Content.ReadAsStringAsync());
        var moved = (await App.Json(await headset.GetAsync("/api/players/1")))["moved"]!;
        Assert.Equal((1, 1), ((int)moved["runs"]!, (int)moved["measured"]!));
        // The decoder leaves out the frame at 0
        Assert.Equal(29.7, (double)moved["metres"]!, 2);
    }
}
