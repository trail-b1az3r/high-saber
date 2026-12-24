using System.Net;
using HighSaber.Server.Accounts;

namespace HighSaber.Tests;

public class LimitTests
{
    sealed class Clock : TimeProvider { public DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddYears(50); public override DateTimeOffset GetUtcNow() => Now; }

    static Task<HttpResponseMessage> From(HttpClient client, string address, string path = "/api/players")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", "9.9.9.9, " + address);
        return client.SendAsync(request);
    }

    static App Limited(string from = "2020-01-01", string calls = "1") { var app = new App(); (app.Settings["Limits:From"], app.Settings["Limits:Calls"]) = (from, calls); return app; }

    [Fact]
    public async Task Visitors_get_ten_requests_a_minute_and_players_thirty_five()
    {
        using var app = Limited();
        var visitor = app.CreateClient();
        var headset = await app.Headset("Ann");
        for (int i = 0; i < 10; i++) Assert.Equal(HttpStatusCode.OK, (await From(visitor, "1.2.3.4")).StatusCode);
        var refused = await From(visitor, "1.2.3.4");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        Assert.Contains("sign in to do more", (string?)(await App.Json(refused))["error"]);
        // Somebody else, and what isn't counted, goes on
        Assert.Equal(HttpStatusCode.OK, (await From(visitor, "1.2.3.5")).StatusCode);
        foreach (string free in (string[])["/api/release", "/api/ping", "/", "/ui.js"]) Assert.Equal(HttpStatusCode.OK, (await From(visitor, "1.2.3.4", free)).StatusCode);
        // An account counts wherever it is, also behind an address that is used up
        for (int i = 0; i < 35; i++) Assert.Equal(HttpStatusCode.OK, (await From(headset, i % 2 == 0 ? "1.2.3.4" : "5.6.7.8")).StatusCode);
        refused = await From(headset, "5.6.7.9");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.DoesNotContain("sign in", (string?)(await App.Json(refused))["error"]);
    }

    [Fact]
    public async Task A_token_nobody_has_is_a_visitor()
    {
        using var app = Limited();
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", "made up");
        for (int i = 0; i < 10; i++) await From(client, "1.2.3.4");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await From(client, "1.2.3.4")).StatusCode);
    }

    [Fact]
    public async Task Limits_only_count_until_they_begin_and_never_hold_up_this_pc()
    {
        using (var app = Limited("2999-01-01"))
        {
            var client = app.CreateClient();
            for (int i = 0; i < 12; i++) Assert.Equal(HttpStatusCode.OK, (await From(client, "1.2.3.4")).StatusCode);
            Assert.Equal("0", (await From(client, "1.2.3.4")).Headers.GetValues("X-RateLimit-Remaining").Single());
        }
        using var now = Limited();
        var local = now.CreateClient();
        for (int i = 0; i < 40; i++) Assert.Equal(HttpStatusCode.OK, (await local.GetAsync("/api/players")).StatusCode);
    }

    [Fact]
    public void Opening_a_page_is_one_request_and_a_minute_later_all_are_back()
    {
        var clock = new Clock();
        var limits = new RequestLimits(clock, new());
        for (int page = 0; page < 10; page++)
        {
            for (int call = 0; call < 12; call++) Assert.Equal((10, 9 - page, null), limits.Take("a", false));
            // The thirteenth call at once begins another request, so only pages after a while are tried here
            clock.Now += TimeSpan.FromSeconds(5);
        }
        Assert.Equal(TimeSpan.FromSeconds(10), limits.Take("a", false).Wait);
        clock.Now += TimeSpan.FromSeconds(10);
        Assert.Equal((10, 0, null), limits.Take("a", false));
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal((10, 9, null), limits.Take("a", false));
        for (int i = 1; i < 120; i++) Assert.Null(limits.Take("a", false).Wait);
        Assert.NotNull(limits.Take("a", false).Wait);
    }

    [Theory]
    [InlineData("1.2.3.4", "1.2.3.5", false), InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true), InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    public void One_home_is_one_visitor(string one, string other, bool same) => Assert.Equal(same, RequestLimits.Home(one) == RequestLimits.Home(other));

    [Theory]
    [InlineData("/api/players", true), InlineData("/api/scores/5", true), InlineData("/api/players/5/picture", false), InlineData("/api/account/steam/callback", false), InlineData("/api/link/start", false), InlineData("/api/link/approve", true), InlineData("/clips/5.mp4", false), InlineData("/watch/5", false)]
    public void Only_what_asks_the_server_counts(string path, bool counts) => Assert.Equal(counts, RequestLimits.Counts(path));
}
