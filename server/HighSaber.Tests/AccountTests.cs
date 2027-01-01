using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using ReplayDecoder;

namespace HighSaber.Tests;

/// <summary>BeatLeader with one player, whose Steam account is linked.</summary>
sealed class FakePlayers : IPlayerSource
{
    public const string SteamId = "76561198000000001", Id = "555";
    public List<BeatLeaderPlay> Plays { get; } = [];
    public bool Banned, Offline;
    public int Replays;
    public string Avatar = "https://cdn.assets.beatleader.com/a.png", Bio = "<style>b{}</style><h1>Hi, I&#39;m <b>A</b>nn</h1><script>alert(1)</script><img alt=\"a > b\" src=\"data:x\"><p>Tech\u202e &amp; speed</p>";
    public byte[] Image = [0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 200, 0, 0, 0, 200, 8, 6, 0, 0, 0, 1, 2, 3, 4, 5];
    public Task<string?> GetBioAsync(string id, long at, CancellationToken cancel) => Task.FromResult<string?>(Bio);
    public Task<byte[]?> GetPictureAsync(string address, int most, CancellationToken cancel) => Task.FromResult<byte[]?>(Image);

    public static BeatLeaderPlay Play(string id, int score, string modifiers = "", string hash = Fixtures.Hash) => new(id, new(hash, "1a", "Test", "Someone", "Mapper", "", 120, 60),
        "Standard", "Expert", 1_700_000_000, score, 176_755, modifiers, 1, 2, 0, 0, 0, 90, false, "https://cdn.replays.beatleader.com/" + id + ".bsor");

    public Task<BeatLeaderPlayer?> GetPlayerAsync(string id, CancellationToken cancel) => Offline ? throw new HttpRequestException("offline") : Task.FromResult<BeatLeaderPlayer?>(id is SteamId or Id ? new(Id, "Ann", Banned, Avatar, Bio == "" ? 0 : 5, "DE") : id.StartsWith("7656119800000001") ? new(id, "Bob" + id[^1], false, Avatar) : null);
    public Task<List<BeatLeaderPlay>> GetPlaysAsync(string id, int page, int count, CancellationToken cancel) => Task.FromResult(Plays.Skip((page - 1) * count).Take(count).ToList());
    public Task<bool> IsImprovementAsync(string score, CancellationToken cancel) => Task.FromResult(score == "1");
    public Task<string?> GetSteamNameAsync(string id, CancellationToken cancel) => Task.FromResult<string?>("Ann");
    /// <summary>What GetReplayAsync answers instead, by address.</summary>
    public Dictionary<string, byte[]> Runs { get; } = [];
    public Task<List<string>> GetRunsAsync(string board, int most, CancellationToken cancel) => Offline ? throw new HttpRequestException("offline") : Task.FromResult(Runs.Keys.Take(most).ToList());
    public Task<byte[]?> GetReplayAsync(string address, CancellationToken cancel) { Replays++; return Task.FromResult<byte[]?>(Runs.TryGetValue(address, out var run) ? run : address.EndsWith("/gone.bsor") ? null : Fixtures.Bsor(Fixtures.Replay())); }
}

/// <summary>Stands in for Steam's and BeatLeader's servers.</summary>
sealed class FakeProviders : HttpMessageHandler
{
    public bool Valid = true;
    public List<string> Asked { get; } = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Asked.Add(request.RequestUri + " " + (request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancel)));
        return new(HttpStatusCode.OK) { Content = new StringContent(request.RequestUri!.AbsolutePath switch
        {
            "/openid/login" => $"ns:http://specs.openid.net/auth/2.0\nis_valid:{(Valid ? "true" : "false")}\n",
            "/oauth2/token" => """{"access_token":"secret-token"}""",
            "/oauth2/identity" => request.Headers.Authorization?.Parameter == "secret-token" ? """{"id":"555","name":"Ann"}""" : "{}",
            _ => "",
        }) };
    }
}

public sealed class AccountTests : IDisposable
{
    readonly App app = new();
    readonly FakePlayers players = new();
    readonly FakeProviders providers = new();
    public AccountTests()
    {
        app.Extra = services =>
        {
            services.AddSingleton<IPlayerSource>(players);
            services.Configure<HttpClientFactoryOptions>("accounts", o => o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = providers));
        };
        (app.Settings["BeatLeader:ClientId"], app.Settings["BeatLeader:ClientSecret"]) = ("highsaber-test", "client-secret");
    }
    public void Dispose() => app.Dispose();

    HttpClient Browser(string address = "http://localhost") => app.CreateClient(new() { BaseAddress = new(address), AllowAutoRedirect = false });

    static Dictionary<string, string> Query(Uri address) => Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(address.Query).ToDictionary(q => q.Key, q => q.Value.ToString());

    /// <summary>What Steam sends the browser back with.</summary>
    static async Task<string> SteamAnswer(HttpClient browser, string id = FakePlayers.SteamId, Action<Dictionary<string, string>>? change = null)
    {
        var asked = Query((await browser.GetAsync("/auth/steam/start")).Headers.Location!);
        string back = asked["openid.return_to"];
        var answer = new Dictionary<string, string>
        {
            ["openid.ns"] = "http://specs.openid.net/auth/2.0", ["openid.mode"] = "id_res", ["openid.op_endpoint"] = "https://steamcommunity.com/openid/login", ["openid.claimed_id"] = "https://steamcommunity.com/openid/id/" + id,
            ["openid.identity"] = "https://steamcommunity.com/openid/id/" + id, ["openid.return_to"] = back, ["openid.response_nonce"] = "n", ["openid.signed"] = "signed,op_endpoint,claimed_id,identity,return_to,response_nonce,assoc_handle", ["openid.sig"] = "x",
        };
        change?.Invoke(answer);
        return new Uri(back).PathAndQuery + string.Concat(answer.Select(a => $"&{a.Key}={Uri.EscapeDataString(a.Value)}"));
    }

    static async Task<string> Finish(HttpClient browser, string address) => (await browser.GetAsync(address)).Headers.Location!.ToString();

    static async Task<JsonNode> Imported(HttpClient browser)
    {
        for (int i = 0; ; i++)
        {
            var account = await App.Json(await browser.GetAsync("/api/account"));
            if ((string?)account["import"]?["state"] is not ("waiting" or "running") || i > 200) return account;
            await Task.Delay(50);
        }
    }

    static ByteArrayContent Jpeg(int width, int height) => new([0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xC0, 0, 11, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0, 0xFF, 0xD9]);

    [Fact]
    public async Task Players_change_only_their_own_profile()
    {
        (players.Bio, players.Image) = ("", []);
        await app.Headset("Taken");
        var browser = Browser();
        Task<HttpResponseMessage> Put(object change) => browser.PutAsJsonAsync("/api/account/profile", change);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(new { name = "Eve" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PutAsync("/api/account/picture", Jpeg(256, 256))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.DeleteAsync("/api/account/banner")).StatusCode);
        await Finish(browser, await SteamAnswer(browser));

        foreach (var wrong in new object[] { new { name = "" }, new { name = "taken" }, new { name = new string('a', 37) }, new { name = "An\u202en" }, new { bio = new string('b', 501) }, new { color = "red;" }, new { frame = "url(x)" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(wrong)).StatusCode);
        var saved = await App.Json(await Put(new { name = " Neon ", bio = "Plays\n  tech", color = "#8CFFFF", frame = "glow" }));
        long id = (long)saved["id"]!;
        Assert.Equal(("Neon", "Plays tech", "#8cffff", "glow"), ((string?)saved["name"], (string?)saved["look"]!["bio"], (string?)saved["look"]!["color"], (string?)saved["look"]!["frame"]));
        // The same name in other letters is still the player's own, and what isn't sent stays
        saved = await App.Json(await Put(new { name = "NEON" }));
        Assert.Equal(("NEON", "Plays tech"), ((string?)saved["name"], (string?)saved["look"]!["bio"]));
        Assert.Contains((await App.Json(await browser.GetAsync("/api/players"))).AsArray(), p => (string?)p!["name"] == "Taken" && p["look"] == null);

        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/api/players/{id}/picture")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PutAsync("/api/account/picture", new StringContent("<svg onload=alert(1)>"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PutAsync("/api/account/picture", Jpeg(9000, 9000))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await browser.PutAsync("/api/account/picture", new ByteArrayContent(new byte[1024 * 1024 + 1]))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.PutAsync("/api/account/picture", Jpeg(256, 256))).StatusCode);
        var picture = await browser.GetAsync($"/api/players/{id}/picture");
        Assert.Equal((HttpStatusCode.OK, "image/jpeg"), (picture.StatusCode, picture.Content.Headers.ContentType!.MediaType));
        Assert.True((long)(await App.Json(await browser.GetAsync($"/api/players/{id}")))["look"]!["picture"]! > 0);
        await browser.DeleteAsync("/api/account/picture");
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/api/players/{id}/picture")).StatusCode);
    }

    static async Task<JsonNode?> Look(HttpClient browser, Func<JsonNode?, bool> until)
    {
        for (int i = 0; ; i++)
        {
            var look = (await App.Json(await browser.GetAsync("/api/account")))["player"]!["look"];
            if (until(look) || i > 100) return look;
            await Task.Delay(50);
        }
    }

    async Task Settled(int players)
    {
        var store = app.Services.GetRequiredService<HighSaber.Server.Data.Store>();
        for (int i = 0; i < 100 && (store.NotCarried().Count > 0 || store.Players().Count < players); i++) await Task.Delay(50);
    }

    [Fact]
    public async Task Signing_in_brings_the_text_and_picture_from_BeatLeader_once()
    {
        var browser = Browser();
        await Finish(browser, await SteamAnswer(browser));
        var look = await Look(browser, l => (long?)l?["picture"] > 0);
        Assert.Equal("Hi, I'm Ann Tech & speed", (string?)look!["bio"]);
        // Their country as well, which is saved after the picture
        string Country() => app.Services.GetRequiredService<HighSaber.Server.Data.Store>().Players().First(p => p.Look?.Bio == "Hi, I'm Ann Tech & speed").Country;
        for (int i = 0; i < 100 && Country() == ""; i++) await Task.Delay(50);
        Assert.Equal("DE", Country());
        long id = (long)(await App.Json(await browser.GetAsync("/api/account")))["player"]!["id"]!;
        var picture = await browser.GetAsync($"/api/players/{id}/picture");
        Assert.Equal("image/png", picture.Content.Headers.ContentType!.MediaType);
        Assert.Equal(players.Image, await picture.Content.ReadAsByteArrayAsync());

        // What a player removes here doesn't come back
        await browser.DeleteAsync("/api/account/picture");
        await browser.PutAsJsonAsync("/api/account/profile", new { bio = "" });
        await Finish(browser, await SteamAnswer(browser));
        await Task.Delay(300);
        look = await Look(browser, _ => true);
        Assert.Equal(("", 0L), ((string?)look!["bio"], (long)look["picture"]!));
    }

    [Fact]
    public async Task Only_the_first_players_get_their_picture_and_the_owner_does_not_count()
    {
        app.Settings["BeatLeader:FirstPlayers"] = "2";
        var has = new List<bool>();
        for (int i = 0; i < 4; i++)
        {
            var browser = Browser();
            await Finish(browser, await SteamAnswer(browser, "7656119800000001" + i));
            await Settled(i + 1);
            has.Add((long?)(await Look(browser, _ => true))?["picture"] > 0);
        }
        Assert.Equal([true, true, true, false], has);
        var badges = (await App.Json(await Browser().GetAsync("/api/players"))).AsArray().OrderBy(p => (long)p!["id"]!).Select(p => (string?)p!["badge"]?["kind"]);
        Assert.Equal(["owner", "first", "first", null], badges);
        Assert.Equal("owner", (string?)(await App.Json(await Browser().GetAsync("/api/players/1")))["badge"]!["kind"]);
    }

    [Theory]
    [InlineData("https://cdn.assets.beatleader.com/1.png", true)]
    [InlineData("https://avatars.akamai.steamstatic.com/a_full.jpg", true)]
    [InlineData("http://cdn.assets.beatleader.com/1.png", false)]
    [InlineData("https://192.168.1.1/1.png", false)]
    [InlineData("https://cdn.assets.beatleader.com.example.com/1.png", false)]
    [InlineData("https://notsteamstatic.com/1.png", false)]
    public void Pictures_only_come_from_BeatLeader_and_Steam(string address, bool allowed) => Assert.Equal(allowed, BeatLeaderApi.IsPicture(address));

    [Fact]
    public async Task A_player_links_a_headset_with_the_secret_from_their_own_page()
    {
        var headset = app.CreateClient();
        Task<HttpResponseMessage> Use(string? secret) => headset.PostAsJsonAsync("/api/link/secret", new { secret });
        async Task<HttpStatusCode> Me(string token) { using var ask = new HttpRequestMessage(HttpMethod.Get, "/api/me"); ask.Headers.Authorization = new("Bearer", token); return (await headset.SendAsync(ask)).StatusCode; }
        Assert.Equal(HttpStatusCode.Unauthorized, (await headset.GetAsync("/api/account/secret")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await headset.PostAsync("/api/account/secret", null)).StatusCode);

        var browser = Browser();
        await Finish(browser, await SteamAnswer(browser));
        var answer = await browser.GetAsync("/api/account/secret");
        Assert.True(answer.Headers.CacheControl!.NoStore);
        string secret = (string)(await App.Json(answer))["secret"]!;
        Assert.Matches("^[A-HJKMNP-Z2-9]{4}(-[A-HJKMNP-Z2-9]{4}){2}$", secret);
        Assert.Equal(secret, (string?)(await App.Json(await browser.GetAsync("/api/account/secret")))["secret"]);

        foreach (string? wrong in new[] { null, "", "AAAA-AAAA-AAAA", secret[..^1], secret + "A" }) Assert.Equal(HttpStatusCode.Forbidden, (await Use(wrong)).StatusCode);
        // However it is typed
        var linked = await App.Json(await Use(secret.ToLowerInvariant().Replace('-', ' ')));
        string token = (string)linked["token"]!;
        Assert.Equal((true, "Ann"), ((bool)linked["linked"]!, (string?)linked["name"]));
        Assert.Equal(HttpStatusCode.OK, await Me(token));
        // Public pages don't have it
        Assert.DoesNotContain(secret, await headset.GetStringAsync("/api/players"));

        // A new secret ends the old one and the headsets that used it, and no others
        var code = await App.Json(await browser.PostAsync("/api/link/start", null));
        await browser.PostAsJsonAsync("/api/link/approve", new { code = (string?)code["code"] });
        string other = (string)(await App.Json(await headset.GetAsync("/api/link/" + code["poll"])))["token"]!;
        string next = (string)(await App.Json(await browser.PostAsync("/api/account/secret", null)))["secret"]!;
        Assert.NotEqual(secret, next);
        Assert.Equal(HttpStatusCode.Forbidden, (await Use(secret)).StatusCode);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.OK), (await Me(token), await Me(other)));
        Assert.Equal(HttpStatusCode.OK, (await Use(next)).StatusCode);

        for (int i = 0; i < 300; i++) await Use("AAAA-AAAA-AAAA");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Use(next)).StatusCode);
    }

    [Fact]
    public void Texts_are_cut_at_a_word()
    {
        string text = LookCarrier.TextOf(string.Concat(Enumerable.Repeat("<p>word</p>", 300)), 500);
        Assert.True(text.Length <= 500 && text.EndsWith("word…"));
        Assert.Equal("1 < 2 end", LookCarrier.TextOf("1 < 2<br>end<!-- <p>x", 500));
        Assert.Equal("", LookCarrier.TextOf("<style>unfinished", 500));
    }

    [Fact]
    public async Task Steam_brings_the_linked_BeatLeader_plays_with_HighSaber_pp()
    {
        players.Plays.AddRange([FakePlayers.Play("1", 165_000), FakePlayers.Play("gone", 100, hash: Fixtures.Unpublished), FakePlayers.Play("3", 5, hash: "../../etc")]);
        var browser = Browser();
        Assert.Equal("/#/account", await Finish(browser, await SteamAnswer(browser)));
        var account = await Imported(browser);
        Assert.Equal(("Ann", "done", true, true), ((string?)account["player"]!["name"], (string?)account["import"]!["state"], (bool)account["connected"]!["steam"]!, (bool)account["connected"]!["beatLeader"]!));
        Assert.True((double)account["player"]!["pp"]! > 0);
        long id = (long)account["player"]!["id"]!;
        var scores = (await App.Json(await browser.GetAsync($"/api/players/{id}/scores?sort=recent")))["scores"]!.AsArray();
        Assert.Equal(2, scores.Count);
        var top = scores.Single(s => (int)s!["baseScore"]! == 165_000)!;
        Assert.Equal((true, 1, 2, 1_700_000_000L), ((bool)top["imported"]!, (int)top["misses"]!, (int)top["badCuts"]!, (long)top["setAt"]!));

        // The replay comes when somebody opens the run, once
        Assert.Equal(0, players.Replays);
        for (int i = 0; i < 2; i++) Assert.True((bool)(await App.Json(await browser.GetAsync($"/api/scores/{top["id"]}")))["replay"]!);
        Assert.Equal(1, players.Replays);
        long gone = (long)scores.Single(s => (int)s!["baseScore"]! == 100)!["id"]!;
        for (int i = 0; i < 2; i++) Assert.False((bool)(await App.Json(await browser.GetAsync($"/api/scores/{gone}")))["replay"]!);
        Assert.Equal(2, players.Replays);
    }

    [Fact]
    public async Task Both_ways_lead_to_the_same_player_and_signing_out_ends_it()
    {
        var one = Browser();
        await Finish(one, await SteamAnswer(one));
        var two = Browser();
        var asked = Query((await two.GetAsync("/auth/beatleader/start")).Headers.Location!);
        Assert.Equal(("http://localhost/auth/beatleader/callback", "highsaber-test"), (asked["redirect_uri"], asked["client_id"]));
        Assert.Equal("/#/account", await Finish(two, "/auth/beatleader/callback?code=abc&state=" + asked["state"]));
        Assert.Equal((long)(await Imported(one))["player"]!["id"]!, (long)(await Imported(two))["player"]!["id"]!);
        await two.PostAsync("/api/account/signout", null);
        Assert.Null((await App.Json(await two.GetAsync("/api/account")))["player"]);
        Assert.NotNull((await App.Json(await one.GetAsync("/api/account")))["player"]);
    }

    [Fact]
    public async Task The_graph_tells_improved_plays_from_new_ones()
    {
        players.Plays.Add(FakePlayers.Play("1", 165_000));
        var browser = Browser();
        await Finish(browser, await SteamAnswer(browser, FakePlayers.SteamId));
        long id = (long)(await Imported(browser))["player"]!["id"]!;
        var store = app.Services.GetRequiredService<Store>();
        using var finder = new ImprovementFinder(store, players, Microsoft.Extensions.Logging.Abstractions.NullLogger<ImprovementFinder>.Instance);
        await finder.StartAsync(default);
        for (int i = 0; i < 100 && store.UnknownImprovements(1).Count > 0; i++) await Task.Delay(20);
        await finder.StopAsync(default);
        var day = Assert.Single((await App.Json(await browser.GetAsync($"/api/players/{id}/history"))).AsArray())!;
        Assert.Equal((0, 1), ((int)day["ranked"]!, (int)day["rankedImproved"]!));
    }

    [Theory]
    [InlineData("""{"scoreImprovement":{"timeset":"1743310863","score":12581}}""", true)]
    [InlineData("""{"scoreImprovement":{"timeset":"","score":0}}""", false)]
    [InlineData("""{"scoreImprovement":null}""", false)]
    public void Reads_whether_a_score_is_an_improvement(string score, bool improved) => Assert.Equal(improved, BeatLeaderApi.IsImprovement(JsonNode.Parse(score)));

    [Fact]
    public async Task Steam_without_BeatLeader_signs_in_without_plays()
    {
        players.Plays.Add(FakePlayers.Play("1", 165_000));
        var browser = Browser();
        await Finish(browser, await SteamAnswer(browser, "76561198000000009"));
        var account = await Imported(browser);
        Assert.Equal(("none", 0), ((string?)account["import"]!["state"], (int)account["player"]!["plays"]!));
    }

    [Fact]
    public async Task Refuses_answers_that_are_not_for_this_sign_in()
    {
        async Task Refused(Action<Dictionary<string, string>>? change = null, string problem = "refused", Func<string, string>? address = null)
        {
            var browser = Browser();
            string answer = await SteamAnswer(browser, change: change);
            Assert.Equal("/#/signin?problem=" + problem, await Finish(browser, address?.Invoke(answer) ?? answer));
            Assert.Null((await App.Json(await browser.GetAsync("/api/account")))["player"]);
        }
        await Refused(a => a["openid.return_to"] = "http://evil.example/auth/steam/callback");
        await Refused(a => a["openid.claimed_id"] = a["openid.identity"] = "https://steamcommunity.com.evil.example/openid/id/76561198000000001");
        await Refused(a => a["openid.op_endpoint"] = "https://evil.example/");
        await Refused(a => a["openid.signed"] = "mode");
        await Refused(a => a["openid.mode"] = "cancel", "cancelled");
        await Refused(address: a => a + "&openid.identity=x");
        await Refused(address: a => a.Replace("state=", "state=0"));
        providers.Valid = false;
        await Refused();
        providers.Valid = true;
        players.Offline = true;
        await Refused(problem: "unreachable");

        // Another browser can't use the link
        players.Offline = false;
        Assert.Equal("/#/signin?problem=refused", await Finish(Browser(), await SteamAnswer(Browser())));
        // A name anybody could point here isn't trusted unless the owner set it
        Assert.Equal("/#/signin?problem=address", (await Browser("http://evil.example").GetAsync("/auth/steam/start")).Headers.Location!.ToString());
    }

    [Fact]
    public async Task Works_behind_a_public_address_the_owner_set()
    {
        app.Settings["PublicUrl"] = "https://scores.example/";
        var response = await Browser("http://scores.example").GetAsync("/auth/steam/start");
        Assert.Equal("https://scores.example", Query(response.Headers.Location!)["openid.realm"]);
        Assert.Contains("secure", response.Headers.GetValues("Set-Cookie").Single());
    }

    [Fact]
    public async Task Side_sites_show_their_own_files_and_nothing_of_HighSaber()
    {
        app.Settings["PublicUrl"] = "https://scores.example";
        app.Settings["Sites"] = "benchmark, releases";
        var bench = Browser("http://benchmark.scores.example");
        string empty = await bench.GetStringAsync("/");
        Assert.Contains("Nothing is here yet.", empty);
        Assert.DoesNotContain("highsaber", empty, StringComparison.OrdinalIgnoreCase);
        foreach (string hidden in (string[])["/api/news", "/app.js", "/../highsaber.db", "/%2e%2e/%2e%2e/highsaber.db"]) Assert.Equal(HttpStatusCode.NotFound, (await bench.GetAsync(hidden)).StatusCode);
        string folder = Path.Combine(app.Services.GetRequiredService<IConfiguration>()["DataFolder"]!, "sites", "benchmark");
        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), "First table");
        Assert.Equal("First table", await bench.GetStringAsync("/"));
        Assert.DoesNotContain("First table", await Browser("http://releases.scores.example").GetStringAsync("/"));
        Assert.Equal(HttpStatusCode.OK, (await Browser("http://scores.example").GetAsync("/api/news")).StatusCode);
    }

    [Fact]
    public async Task Mods_Before_Sunday_has_a_name_of_its_own_and_nothing_else_of_HighSaber()
    {
        app.Settings["PublicUrl"] = "https://scores.example";
        var mbs = Browser("http://mbs.scores.example");
        var front = await mbs.GetAsync("/");
        Assert.Contains("Mods Before Sunday", await front.Content.ReadAsStringAsync());
        Assert.Contains("https://mods.bsquest.xyz", front.Headers.GetValues("Content-Security-Policy").Single());
        // The program it puts on the headset
        var agent = await mbs.GetAsync("/mbf-agent");
        Assert.Equal("application/octet-stream", agent.Content.Headers.ContentType!.MediaType);
        Assert.Equal((byte[])[0x7f, (byte)'E', (byte)'L', (byte)'F'], (await agent.Content.ReadAsByteArrayAsync())[..4]);
        Assert.Contains("GNU AFFERO GENERAL PUBLIC LICENSE", await mbs.GetStringAsync("/LICENSE.txt"));
        Assert.Contains("\"files\"", await mbs.GetStringAsync("/api/downloads"));
        // Search engines find the page of its mods too
        string map = await mbs.GetStringAsync("/sitemap.xml");
        Assert.Contains("<loc>https://mbs.scores.example/</loc>", map);
        Assert.Contains("<loc>https://mods.mbs.scores.example/</loc>", map);
        foreach (string hidden in (string[])["/api/news", "/api/account", "/app.js", "/api/downloads/x.qmod", "/../app.js", "/hyperviewer/index.html"]) Assert.Equal(HttpStatusCode.NotFound, (await mbs.GetAsync(hidden)).StatusCode);
        var led = await Browser("http://scores.example").GetAsync("/mbs/");
        Assert.Equal("https://mbs.scores.example/", led.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Side_sites_can_have_a_program_of_their_own_and_requests_go_nowhere_else()
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(o => { o.Listen(System.Net.IPAddress.Loopback, 0); o.Limits.MaxRequestBodySize = null; });
        await using var program = builder.Build();
        program.Run(async context =>
        {
            using var memory = new MemoryStream();
            await context.Request.Body.CopyToAsync(memory);
            context.Response.StatusCode = 201;
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'";
            await context.Response.WriteAsync($"{context.Request.Method} {context.Request.Host} {context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()!.RawTarget} {context.Request.Headers["X-Forwarded-Proto"]} {context.Request.Headers.Authorization} {context.Request.ContentType} {memory.Length}");
        });
        await program.StartAsync();
        app.Settings["PublicUrl"] = "https://scores.example";
        app.Settings["Sites"] = "releases";
        app.Settings["SiteServer"] = program.Urls.Single();
        var browser = Browser("http://releases.scores.example");
        async Task<string> Send(HttpMethod method, string path, HttpContent? content = null)
        {
            using var request = new HttpRequestMessage(method, "http://releases.scores.example" + path) { Content = content };
            request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            request.Headers.TryAddWithoutValidation("Authorization", "Key abc");
            using var answer = await browser.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, answer.StatusCode);
            Assert.Equal("default-src 'none'", answer.Headers.GetValues("Content-Security-Policy").Single());
            return await answer.Content.ReadAsStringAsync();
        }
        Assert.Equal("GET releases.scores.example /api/x%20y?a=1%262 https Key abc  0", await Send(HttpMethod.Get, "/api/x%20y?a=1%262"));
        Assert.Equal("GET releases.scores.example //other.example/x https Key abc  0", await Send(HttpMethod.Get, "//other.example/x"));
        Assert.Equal("PUT releases.scores.example /big https Key abc application/pdf 41000000", await Send(HttpMethod.Put, "/big", new ByteArrayContent(new byte[41_000_000]) { Headers = { ContentType = new("application/pdf") } }));
        Assert.Equal(HttpStatusCode.OK, (await Browser("http://scores.example").GetAsync("/api/news")).StatusCode);
        await program.StopAsync();
        Assert.Equal(HttpStatusCode.BadGateway, (await browser.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Pages_at_the_former_address_lead_to_the_new_one_and_headsets_are_still_answered()
    {
        app.Settings["PublicUrl"] = "https://scores.example/";
        app.Settings["MovedFrom"] = "old.example";
        var old = Browser("http://old.example");
        Assert.Equal("https://scores.example/", (await old.GetAsync("/")).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await old.GetAsync("/api/news")).StatusCode);
        var there = Browser("http://scores.example");
        Assert.Equal(HttpStatusCode.OK, (await there.GetAsync("/")).StatusCode);
        there.DefaultRequestHeaders.Add("X-Forwarded-Proto", "http");
        Assert.Equal("https://scores.example/api/news?a=1", (await there.GetAsync("/api/news?a=1")).Headers.Location!.ToString());
    }

    [Fact]
    public async Task A_signed_in_player_links_a_headset_and_the_same_run_counts_once()
    {
        var run = Fixtures.Bsrp(Fixtures.Replay());
        // The score the fixture's run gets
        int score = (int)(await App.Json(await (await app.Headset("Probe")).PostAsync("/api/scores", new ByteArrayContent(run))))["baseScore"]!;
        players.Plays.Add(FakePlayers.Play("1", score) with { MaxScore = score });
        var browser = Browser();
        browser.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");
        await Finish(browser, await SteamAnswer(browser));
        long id = (long)(await Imported(browser))["player"]!["id"]!;
        var code = await App.Json(await browser.PostAsync("/api/link/start", null));

        // Not for a page of someone else
        using (var other = new HttpRequestMessage(HttpMethod.Post, "/api/link/approve") { Content = JsonContent.Create(new { code = (string?)code["code"] }), Headers = { { "Sec-Fetch-Site", "cross-site" } } })
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.SendAsync(other)).StatusCode);
        Assert.Equal("Ann", (string?)(await App.Json(await browser.PostAsJsonAsync("/api/link/approve", new { code = (string?)code["code"] })))["name"]);
        var headset = app.CreateClient();
        headset.DefaultRequestHeaders.Authorization = new("Bearer", (string?)(await App.Json(await headset.GetAsync("/api/link/" + code["poll"])))["token"]);
        var again = Fixtures.Replay(change: r => r.info.timestamp = "2");
        Assert.Equal(id, (long)(await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(again)))))["playerId"]!);
        var scores = (await App.Json(await browser.GetAsync($"/api/players/{id}/scores?sort=recent")))["scores"]!.AsArray();
        Assert.False((bool)Assert.Single(scores)!["imported"]!);
    }

    [Fact]
    public async Task Banned_players_bring_nothing()
    {
        players.Banned = true;
        players.Plays.Add(FakePlayers.Play("1", 165_000));
        var browser = Browser();
        await Finish(browser, await SteamAnswer(browser));
        var account = await Imported(browser);
        Assert.Equal(("banned", 0), ((string?)account["import"]!["state"], (int)account["player"]!["plays"]!));
    }

    [Fact]
    public async Task The_log_has_what_happened_but_no_secrets()
    {
        var browser = Browser();
        await Finish(browser, await SteamAnswer(browser));
        await Imported(browser);
        var code = await App.Json(await browser.PostAsync("/api/link/start", null));
        await browser.GetAsync("/api/link/WRONGPOLL");
        await browser.GetAsync("/api/scores/1%0AERROR%20fake");
        string folder = app.Services.GetServices<Microsoft.Extensions.Logging.ILoggerProvider>().Any(p => p is HighSaber.Server.FileLog) ? Path.Combine(app.Data, "logs") : throw new InvalidOperationException("No log");
        string text = "";
        for (int i = 0; i < 40 && !text.Contains("fake"); i++)
        {
            await Task.Delay(50);
            using var reader = new StreamReader(new FileStream(Directory.GetFiles(folder, "highsaber-*.log").Single(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            text = await reader.ReadToEndAsync();
        }
        Assert.Contains("signed in with steam", text);
        Assert.Contains("POST /api/link/start 200", text);
        Assert.Contains("fake", text);
        Assert.DoesNotContain("\nERROR fake", text);
        foreach (string secret in new[] { (string)code["poll"]!, "WRONGPOLL", "openid", "state=" }) Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public void Reads_BeatLeaders_list()
    {
        var play = Assert.Single(BeatLeaderApi.Read(JsonNode.Parse("""
            {"data":[{"leaderboard":{"song":{"id":"1949e","hash":"7ACE8EEE8E217A00A895AA7D12977CBC9AC0CDC5","name":"Song","subName":"","author":"Laur","mapper":"Timbo","coverImage":"https://eu.cdn.beatsaver.com/x.jpg","bpm":228,"duration":158},
              "difficulty":{"difficultyName":"ExpertPlus","modeName":"Standard","maxScore":1198875}},"id":487568,"baseScore":1138351,"modifiers":"FS,DA","badCuts":1,"missedNotes":2,"bombCuts":3,"wallsHit":4,"pauses":5,"fullCombo":false,"maxCombo":1311,
              "timepost":1658697280,"replay":"https://cdn.replays.beatleader.com/a.bsor"}]}
            """)!));
        Assert.Equal(new BeatLeaderPlay("487568", new("7ace8eee8e217a00a895aa7d12977cbc9ac0cdc5", "1949e", "Song", "Laur", "Timbo", "https://eu.cdn.beatsaver.com/x.jpg", 228, 158), "Standard", "ExpertPlus", 1658697280, 1138351, 1198875,
            "FS,DA", 2, 1, 3, 4, 5, 1311, false, "https://cdn.replays.beatleader.com/a.bsor"), play);
        Assert.False(BeatLeaderApi.IsReplay("https://cdn.replays.beatleader.com.evil.example/a.bsor"));
        Assert.False(BeatLeaderApi.IsReplay("http://127.0.0.1/a.bsor"));
    }
}
