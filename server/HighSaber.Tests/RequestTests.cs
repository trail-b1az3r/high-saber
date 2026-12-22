using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HighSaber.Tests;

public sealed class RequestTests
{
    const string Link = "https://beatsaver.com/maps/1a";

    /// <summary>One map with two difficulties behind every link. The batches go on until they are let through.</summary>
    sealed class Links : IBatchSource
    {
        public TaskCompletionSource Batches { get; } = new();
        public bool Offline { get; set; }
        public async Task<List<BatchMap>> GetAsync(int first, int last, CancellationToken cancel) { await Batches.Task.WaitAsync(cancel); return []; }
        public Task<List<BatchMap>> GetLinkedAsync(string link, CancellationToken cancel) => Offline ? throw new HttpRequestException("offline")
            : Task.FromResult(link.EndsWith("/404") ? [] : new[] { "Expert", "Easy" }.Select(d => new BatchMap(BeatLeaderBatches.Linked, new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), "Standard", d)).ToList());
    }

    readonly Links links = new();

    async Task<(App App, HttpClient Owner, HttpClient Second, HttpClient Third)> Start(bool batches = false)
    {
        var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(links)) };
        if (batches) app.Settings["Batches:Range"] = "all";
        async Task<HttpClient> Player(string name, long id)
        {
            using var headset = await app.Headset(name);
            var browser = app.CreateClient();
            browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(id));
            return browser;
        }
        return (app, await Player("One", 1), await Player("Two", 2), await Player("Three", 3));
    }

    static async Task<HttpStatusCode> Ask(HttpClient who, string link = Link) => (await who.PostAsJsonAsync("/api/requests", new { link })).StatusCode;
    static async Task<HttpStatusCode> Answer(HttpClient who, bool approve, string from = "open") => (await who.PostAsJsonAsync("/api/requests/" + Fixtures.Hash, new { approve, from })).StatusCode;
    static async Task<HttpStatusCode> SetRoles(HttpClient who, long player, bool admin, bool ranker) => (await who.PutAsJsonAsync($"/api/players/{player}/roles", new { admin, ranker })).StatusCode;
    static async Task<int> Count(HttpClient who, string state) => (await App.Json(await who.GetAsync("/api/requests")))[state]!.AsArray().Count;

    [Fact]
    public async Task Only_the_owner_gives_roles_and_they_open_only_their_own_doors()
    {
        var (app, owner, second, third) = await Start();
        using var _ = app;
        Assert.Equal(HttpStatusCode.Unauthorized, await SetRoles(app.CreateClient(), 2, true, true));
        Assert.Equal(HttpStatusCode.Forbidden, await SetRoles(second, 2, true, true));
        Assert.Equal(HttpStatusCode.NotFound, await SetRoles(owner, 99, true, true));
        Assert.Equal(HttpStatusCode.BadRequest, await SetRoles(owner, 1, false, false));

        async Task<HttpStatusCode> Rerank(HttpClient who) => (await who.PostAsJsonAsync("/api/rerank", new { measure = false })).StatusCode;
        Assert.Equal(HttpStatusCode.Forbidden, await Rerank(second));
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync("/api/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/requests")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await SetRoles(owner, 2, true, false));
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync("/api/requests")).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, await Rerank(second));
        // An admin can't make others admin
        Assert.Equal(HttpStatusCode.Forbidden, await SetRoles(second, 3, true, true));

        Assert.Equal(HttpStatusCode.OK, await SetRoles(owner, 3, false, true));
        Assert.Equal(HttpStatusCode.OK, (await third.GetAsync("/api/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await Rerank(third));
        Assert.True((bool)(await App.Json(await third.GetAsync("/api/players/2")))["roles"]!["admin"]!);

        Assert.Equal(HttpStatusCode.OK, await SetRoles(owner, 3, false, false));
        Assert.Equal(HttpStatusCode.NotFound, (await third.GetAsync("/api/requests")).StatusCode);
    }

    [Fact]
    public async Task An_approved_map_is_ranked_once_the_batches_are_done()
    {
        var (app, owner, second, third) = await Start(batches: true);
        using var _ = app;
        await SetRoles(owner, 2, true, true);
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(app.CreateClient()));
        Assert.Equal(HttpStatusCode.OK, await Ask(third));
        Assert.Equal(HttpStatusCode.Conflict, await Ask(second));
        Assert.Equal(1, (int)(await App.Json(await second.GetAsync("/api/account")))["openRequests"]!);
        Assert.Equal(HttpStatusCode.NotFound, await Answer(third, true));
        Assert.Equal(HttpStatusCode.OK, await Answer(second, true));
        Assert.Equal(HttpStatusCode.Conflict, await Answer(owner, false));

        await Task.Delay(2000);
        Assert.Equal((0, 1), (await Count(second, "done"), await Count(second, "approved")));
        Assert.Equal("", await second.GetStringAsync("/api/ranked"));

        links.Batches.SetResult();
        for (int i = 0; i < 300 && (await Count(second, "done") == 0 || await Count(second, "approved") > 0); i++) await Task.Delay(50);
        Assert.Contains(Fixtures.Hash + " Expert ", await second.GetStringAsync("/api/ranked"));
        var mine = (await App.Json(await third.GetAsync("/api/requests/mine")))[0]!;
        Assert.Equal(("done", "Two", 2), ((string?)mine["state"], (string?)mine["judgeName"], mine["difficulties"]!.AsArray().Count));
        // Too late
        Assert.Equal(HttpStatusCode.Conflict, await Answer(second, false, "done"));
    }

    [Fact]
    public async Task Declined_maps_stay_away_until_approved_after_all()
    {
        var (app, owner, second, _) = await Start(batches: true);
        using var __ = app;
        await Ask(second);
        Assert.Equal(HttpStatusCode.OK, await Answer(owner, false));
        Assert.Equal(HttpStatusCode.Conflict, await Ask(second));
        Assert.Equal((0, 1), (await Count(owner, "open"), await Count(owner, "declined")));
        Assert.Equal(HttpStatusCode.OK, await Answer(owner, true, "declined"));
        Assert.Equal((1, 0), (await Count(owner, "approved"), await Count(owner, "declined")));
    }

    [Fact]
    public async Task Says_why_a_map_cant_be_requested()
    {
        var (app, _, second, _) = await Start();
        using var __ = app;
        Assert.Equal(HttpStatusCode.BadRequest, await Ask(second, "http://127.0.0.1/maps/1"));
        Assert.Equal(HttpStatusCode.NotFound, await Ask(second, "https://beatsaver.com/maps/404"));
        links.Offline = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Ask(second));
        links.Offline = false;
        var store = app.Services.GetRequiredService<Store>();
        for (int i = 0; i < RequestService.MostOpen; i++) store.AddRequest(2, [new(0, new(i.ToString("x40"), "", "", "", "", "", 0, 0), "Standard", "Easy")]);
        Assert.Equal(HttpStatusCode.TooManyRequests, await Ask(second));
    }
}
