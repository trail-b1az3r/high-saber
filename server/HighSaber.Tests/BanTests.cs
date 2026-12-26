using System.Net;
using System.Net.Http.Json;
using HighSaber.Server.Data;
using Microsoft.Extensions.DependencyInjection;

namespace HighSaber.Tests;

public sealed class BanTests
{
    /// <summary>The owner, an admin and two players: a headset and a browser each.</summary>
    static async Task<(App App, Store Store, HttpClient[] Headsets, HttpClient[] Browsers)> Start()
    {
        var app = new App();
        var headsets = new List<HttpClient>();
        foreach (string name in new[] { "Owner", "Admin", "Ann", "Bob" }) headsets.Add(await app.Headset(name));
        var store = app.Services.GetRequiredService<Store>();
        store.SetRoles(2, new(true, false));
        var browsers = Enumerable.Range(1, 4).Select(id => Browser(app, store, id)).ToArray();
        return (app, store, [.. headsets], browsers);
    }

    static HttpClient Browser(App app, Store store, long id)
    {
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(id));
        return browser;
    }

    static async Task<HttpStatusCode> Ban(HttpClient who, long player, int? hours, string reason = "") => (await who.PutAsJsonAsync($"/api/players/{player}/ban", new { hours, reason })).StatusCode;
    static async Task<bool> IsSignedIn(HttpClient who) => (await App.Json(await who.GetAsync("/api/account")))["player"] != null;
    static async Task<HttpResponseMessage> Play(HttpClient headset, int seed = 0) =>
        await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(change: r => r.info.timestamp = seed.ToString()))));

    [Fact]
    public async Task Only_admins_kick_and_ban_and_nobody_reaches_the_owner()
    {
        var (app, _, _, browsers) = await Start();
        using var __ = app;
        async Task<HttpStatusCode> Kick(int who, long player) => (await browsers[who].PostAsync($"/api/players/{player}/kick", null)).StatusCode;
        Assert.Equal(HttpStatusCode.Unauthorized, await Ban(app.CreateClient(), 4, 1));
        Assert.Equal(HttpStatusCode.Forbidden, await Ban(browsers[2], 4, 1));
        Assert.Equal(HttpStatusCode.Forbidden, await Kick(2, 4));
        Assert.Equal(HttpStatusCode.Forbidden, (await browsers[2].GetAsync("/api/bans")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await Ban(browsers[1], 1, null));
        Assert.Equal(HttpStatusCode.Forbidden, await Kick(1, 1));
        Assert.Equal(HttpStatusCode.Forbidden, await Ban(browsers[1], 2, 1));
        Assert.Equal(HttpStatusCode.Forbidden, await Ban(browsers[0], 1, 1));
        Assert.Equal(HttpStatusCode.NotFound, await Ban(browsers[1], 99, 1));
        Assert.Equal(HttpStatusCode.BadRequest, await Ban(browsers[1], 3, 0));
        Assert.Equal(HttpStatusCode.OK, await Kick(1, 3));
        // Only the owner can do it to an admin
        Assert.Equal(HttpStatusCode.OK, await Ban(browsers[0], 2, 1));
        Assert.False(await IsSignedIn(browsers[1]));
    }

    [Fact]
    public async Task A_kicked_player_is_signed_out_everywhere_and_can_come_back()
    {
        var (app, store, headsets, browsers) = await Start();
        using var _ = app;
        Assert.True(await IsSignedIn(browsers[2]));
        await browsers[1].PostAsync("/api/players/3/kick", null);
        Assert.False(await IsSignedIn(browsers[2]));
        Assert.Equal(HttpStatusCode.Unauthorized, (await headsets[2].GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await headsets[3].GetAsync("/api/me")).StatusCode);
        Assert.True(await IsSignedIn(Browser(app, store, 3)));
        Assert.Equal(HttpStatusCode.OK, (await (await app.Headset("Ann")).GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task A_ban_keeps_a_player_out_until_it_ends_and_one_for_good_hides_them()
    {
        var (app, store, headsets, browsers) = await Start();
        using var _ = app;
        long score = (long)(await App.Json(await Play(headsets[2])))["id"]!;
        async Task<int> Listed() => (await App.Json(await browsers[0].GetAsync("/api/players"))).AsArray().Count(p => (long)p!["id"]! == 3);
        async Task<int> OnBoard() => (int)(await App.Json(await browsers[0].GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))["total"]!;

        Assert.Equal(HttpStatusCode.OK, await Ban(browsers[1], 3, 24, "Rude"));
        Assert.False(await IsSignedIn(browsers[2]));
        Assert.False(await IsSignedIn(Browser(app, store, 3)));
        var me = await headsets[2].GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Forbidden, me.StatusCode);
        Assert.Matches("^You are banned until .* UTC: Rude$", (string?)(await App.Json(me))["error"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await Play(headsets[2], 1)).StatusCode);
        Assert.Equal((1, 1), (await Listed(), await OnBoard()));
        // It ends by itself
        store.SetBan(3, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1, "", 2);
        Assert.Equal(HttpStatusCode.OK, (await headsets[2].GetAsync("/api/me")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await Ban(browsers[1], 3, null));
        Assert.Equal((0, 0), (await Listed(), await OnBoard()));
        Assert.Equal(HttpStatusCode.NotFound, (await browsers[0].GetAsync("/api/players/3")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browsers[0].GetAsync($"/api/scores/{score}")).StatusCode);
        Assert.Equal("Ann", (string?)(await App.Json(await browsers[1].GetAsync("/api/bans")))[0]!["name"]);
        Assert.Equal(HttpStatusCode.OK, (await browsers[1].DeleteAsync("/api/players/3/ban")).StatusCode);
        Assert.Equal((1, 1), (await Listed(), await OnBoard()));
        Assert.Equal(HttpStatusCode.OK, (await headsets[2].GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Blocked_players_cant_open_the_page_plays_or_replays()
    {
        var (app, _, headsets, browsers) = await Start();
        using var __ = app;
        long score = (long)(await App.Json(await Play(headsets[2])))["id"]!;
        string[] pages = ["/api/players/3", "/api/players/3/history", "/api/players/3/scores", $"/api/scores/{score}", $"/api/scores/{score}/replay.bsor"];
        Assert.Equal(HttpStatusCode.BadRequest, (await browsers[2].PutAsync("/api/players/3/block", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PutAsync("/api/players/4/block", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browsers[2].PutAsync("/api/players/4/block", null)).StatusCode);
        foreach (string page in pages)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await browsers[3].GetAsync(page)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await headsets[3].GetAsync(page)).StatusCode);
            foreach (var other in new[] { browsers[0], browsers[1], browsers[2] }) Assert.Equal(HttpStatusCode.OK, (await other.GetAsync(page)).StatusCode);
        }
        // It only goes one way
        Assert.Equal(HttpStatusCode.OK, (await browsers[2].GetAsync("/api/players/4")).StatusCode);
        Assert.Equal("Bob", (string?)(await App.Json(await browsers[2].GetAsync("/api/account")))["blocked"]![0]!["name"]);
        await browsers[2].DeleteAsync("/api/players/4/block");
        Assert.Equal(HttpStatusCode.OK, (await browsers[3].GetAsync("/api/players/3")).StatusCode);
    }

    [Fact]
    public async Task More_than_105_percent_is_worth_nothing_and_takes_nobodys_place()
    {
        var (app, store, headsets, browsers) = await Start();
        using var _ = app;
        var fair = await App.Json(await Play(headsets[2]));
        async Task<HttpResponseMessage> Claim(double times) => await headsets[3].PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(change: r => r.info.timestamp = times.ToString()), info: new { score = (int)((int)fair["replayMaxScore"]! * times) })));
        // A little off is a mistake, and refused as before
        Assert.Equal(HttpStatusCode.BadRequest, (await Claim(.5)).StatusCode);
        Assert.Empty(store.Suspects());
        var forged = await App.Json(await Claim(1.5));
        Assert.Equal((0, 0), ((double)forged["pp"]!, (int)forged["rank"]!));
        Assert.Equal(1.5, (double)forged["accuracy"]!, 2);
        // It can be watched, but Ann stays first and Bob has no pp, and isn't banned
        Assert.Equal(HttpStatusCode.OK, (await browsers[2].GetAsync($"/api/scores/{forged["id"]}")).StatusCode);
        Assert.Equal(3, Assert.Single(store.Leaderboard((long)fair["difficultyId"]!)).PlayerId);
        Assert.Empty(store.TopPlays(4, 10));
        Assert.Empty(store.RecentPlays(4, 10));
        Assert.True(await IsSignedIn(browsers[3]));
        // Only admins learn of it
        Assert.Equal(HttpStatusCode.Forbidden, (await browsers[2].GetAsync("/api/suspects")).StatusCode);
        Assert.Equal((4, "Bob"), ((long)(await App.Json(await browsers[1].GetAsync("/api/suspects")))[0]!["player"]!, store.Suspects()[0].Name));
        // His next fair one counts again
        Assert.Equal(HttpStatusCode.OK, (await Play(headsets[3], 7)).StatusCode);
        Assert.Equal(2, store.Leaderboard((long)fair["difficultyId"]!).Count);
    }

    [Fact]
    public async Task A_little_over_100_percent_counts_as_100_and_marks_nobody()
    {
        var (app, store, headsets, _) = await Start();
        using var __ = app;
        var fair = await App.Json(await Play(headsets[2]));
        var close = await App.Json(await headsets[3].PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(change: r => r.info.timestamp = "1.03"), info: new { score = (int)((int)fair["replayMaxScore"]! * 1.03) }))));
        Assert.Equal(1, (double)close["accuracy"]!, 3);
        Assert.Empty(store.Suspects());
    }

    [Theory]
    [InlineData(1000, 1000, Validity.Counts), InlineData(1001, 1010, Validity.Counts), InlineData(1050, 1000, Validity.Counts), InlineData(1051, 1000, Validity.TooMuch), InlineData(900, 900, Validity.NotWhole)]
    public void A_score_counts_up_to_what_the_map_has(int score, int max, Validity validity)
    {
        var map = new Difficulty(1, "", "", "", "unranked", 1000, 0, 0, 0, [], 0, null!);
        Assert.Equal(validity, HighSaber.Server.Scores.RankingService.Judge(map, score, max, "", false).Validity);
    }
}
