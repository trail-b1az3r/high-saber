using System.Net;
using System.Net.Http.Json;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;
using HighSaber.Server.Scores;
using Microsoft.Extensions.DependencyInjection;

namespace HighSaber.Tests;

public sealed class DeletionTests
{
    const string Password = "correct horse battery";

    static HttpClient Browser(App app, Store store, long id)
    {
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(id));
        return browser;
    }

    static async Task<HttpStatusCode> Delete(HttpClient who, string typed) => (await who.PostAsJsonAsync("/api/account/delete", new { typed })).StatusCode;

    /// <summary>The owner, and Ann with a password, a headset, a score, a friend and a playlist.</summary>
    static async Task<(App App, Store Store, HttpClient Ann, HttpClient Headset, long Score)> Start()
    {
        var app = new App { Settings = { ["NewAccounts:FreeAbovePp"] = "-1" } };
        await app.Headset("Owner");
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().PostAsJsonAsync("/api/account/signup", new { name = "Ann", password = Password })).StatusCode);
        var store = app.Services.GetRequiredService<Store>();
        string token = store.AddToken(2);
        var headset = app.CreateClient();
        headset.DefaultRequestHeaders.Authorization = new("Bearer", token);
        long score = (long)(await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay())))))["id"]!;
        store.SetFriend(2, 1, true);
        store.SetLook(2, "Hello", "#ff00ff", "glow");
        return (app, store, Browser(app, store, 2), headset, score);
    }

    [Fact]
    public async Task It_takes_the_username_and_the_password()
    {
        var (app, store, ann, headset, _) = await Start();
        using var __ = app;
        Assert.Equal(HttpStatusCode.Unauthorized, await Delete(app.CreateClient(), "Ann\\" + Password));
        foreach (string wrong in new[] { "", "Ann", Password, "Bob\\" + Password }) Assert.Equal(HttpStatusCode.BadRequest, await Delete(ann, wrong));
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(ann, "Ann\\wrong password"));
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(Browser(app, store, 1), "Owner"));
        Assert.False(store.IsLeaving(2));

        Assert.Equal(HttpStatusCode.OK, await Delete(ann, "ann\\" + Password));
        Assert.Null((await App.Json(await ann.GetAsync("/api/account")))["player"]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await headset.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.CreateClient().PostAsJsonAsync("/api/account/signin", new { name = "Ann", password = Password })).StatusCode);
    }

    [Fact]
    public async Task Scores_stay_as_unknown_and_the_rest_goes_with_the_batch()
    {
        var (app, store, ann, _, score) = await Start();
        using var __ = app;
        var files = app.Services.GetRequiredService<ReplayFiles>();
        await Delete(ann, "Ann\\" + Password);
        var board = await App.Json(await app.CreateClient().GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
        Assert.Equal(1, (int)board["total"]!);
        Assert.Contains("\"UNKNOWN\"", board.ToJsonString());
        Assert.DoesNotContain("Ann", board.ToJsonString());
        var player = store.Players().Single(p => p.Id == 2);
        Assert.Equal(("UNKNOWN", null), (player.Name, player.Look));
        Assert.True(files.Has(score));

        // Not before the next batch
        Assert.Empty(store.DueDeletions(DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds()));
        Assert.Equal([2], store.DueDeletions(DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()));
        app.Services.GetRequiredService<DeletionService>().Erase(2);
        Assert.False(files.Has(score));
        Assert.Equal("UNKNOWN", store.GetScore(score)!.PlayerName);
        Assert.Empty(store.FriendsOf(2));
        Assert.False(store.HasPassword(2));
        Assert.False(store.Return(2));
        Assert.Empty(store.DueDeletions(long.MaxValue));
    }

    [Fact]
    public async Task Only_steam_brings_an_account_back()
    {
        var (app, store, ann, _, score) = await Start();
        using var __ = app;
        store.AddAccount(SignIn.Steam, "76561190000000001", 2);
        store.AddAccount(SignIn.BeatLeader, "123", 2);
        await Delete(ann, "Ann\\" + Password);
        var accounts = app.Services.GetRequiredService<AccountService>();
        await Assert.ThrowsAsync<SignInException>(() => accounts.SignInAsync(SignIn.BeatLeader, "123", null, default));
        Assert.Equal("UNKNOWN", store.NameOf(2));
        Assert.Equal(2, await accounts.SignInAsync(SignIn.Steam, "76561190000000001", null, default));
        Assert.Equal("Ann", store.NameOf(2));
        Assert.True(app.Services.GetRequiredService<ReplayFiles>().Has(score));
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().PostAsJsonAsync("/api/account/signin", new { name = "Ann", password = Password })).StatusCode);
    }

    [Fact]
    public async Task Two_can_be_unknown_but_nobody_can_take_that_name_and_a_clan_gets_a_new_leader()
    {
        using var app = new App();
        foreach (string name in new[] { "Owner", "Ann", "Bob" }) await app.Headset(name);
        var store = app.Services.GetRequiredService<Store>();
        long clan = store.AddClan(2, "ANN", "Ann's", "#ff00ff", "")!.Value;
        store.AddMember(clan, 3);
        // Without a password, the name is enough
        Assert.Equal(HttpStatusCode.BadRequest, await Delete(Browser(app, store, 2), "Bob"));
        Assert.Equal(HttpStatusCode.OK, await Delete(Browser(app, store, 2), "Ann"));
        var deletions = app.Services.GetRequiredService<DeletionService>();
        deletions.Erase(2);
        Assert.Equal(clan, store.LedBy(3));
        Assert.Equal(HttpStatusCode.OK, await Delete(Browser(app, store, 3), "Bob"));
        deletions.Erase(3);
        Assert.Empty(store.Clans());
        Assert.Equal(["Owner", "UNKNOWN", "UNKNOWN"], store.Players().OrderBy(p => p.Id).Select(p => p.Name));
        Assert.True(store.IsTaken("unknown"));
        Assert.False(store.Rename(1, "Unknown"));
    }
}
