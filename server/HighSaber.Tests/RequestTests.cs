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
        public string Mode { get; set; } = "Standard";
        public async Task<List<BatchMap>> GetAsync(int first, int last, CancellationToken cancel) { await Batches.Task.WaitAsync(cancel); return []; }
        public Task<List<BatchMap>> GetLinkedAsync(string link, CancellationToken cancel) => Offline ? throw new HttpRequestException("offline")
            : Task.FromResult(link.EndsWith("/404") ? [] : new[] { "Expert", "Easy" }.Select(d => new BatchMap(BeatLeaderBatches.Linked, new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), Mode, d)).ToList());
        public Task<List<BatchMap>> GetMapAsync(string hash, CancellationToken cancel) => GetLinkedAsync(hash == Fixtures.Hash ? "" : "/404", cancel);
    }

    /// <summary>Can jump ahead.</summary>
    sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    readonly Links links = new();
    readonly Clock clock = new();

    async Task<(App App, HttpClient Owner, HttpClient Second, HttpClient Third)> Start(bool batches = false)
    {
        var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(links)).Replace(ServiceDescriptor.Singleton<TimeProvider>(clock)) };
        if (batches) app.Settings["Batches:Range"] = "all";
        async Task<HttpClient> Player(string name, long id)
        {
            using var headset = await app.Headset(name);
            var browser = app.CreateClient();
            browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(id));
            return browser;
        }
        var players = (app, await Player("One", 1), await Player("Two", 2), await Player("Three", 3));
        foreach (long id in new[] { 2, 3 }) Pass(app, id);
        return players;
    }

    /// <summary>A run of the map, so that the player may ask for it.</summary>
    static void Pass(App app, long player, string modifiers = "", bool failed = false)
    {
        var store = app.Services.GetRequiredService<Store>();
        long map = store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), false).Id;
        store.AddScore(new(player, map, Guid.NewGuid().ToString(), 1, 1, 2, .5, 0, new(0, 0, 0, 0, 0, 0), modifiers, failed, 0, 0, 0, 0, 0, 0, false, "", "", failed ? "failed" : ""));
    }

    static async Task<HttpStatusCode> Ask(HttpClient who, string link = Link) => (await who.PostAsJsonAsync("/api/requests", new { link })).StatusCode;
    static async Task<HttpStatusCode> Answer(HttpClient who, bool approve, string from = "open") => (await who.PostAsJsonAsync("/api/requests/" + Fixtures.Hash, new { approve, from })).StatusCode;
    static async Task<HttpStatusCode> SetRoles(HttpClient who, long player, bool admin, bool ranker) => (await who.PutAsJsonAsync($"/api/players/{player}/roles", new { admin, ranker })).StatusCode;
    static async Task<int> Count(HttpClient who, string state) => (await App.Json(await who.GetAsync("/api/requests/all")))[state]!.AsArray().Count;

    [Fact]
    public async Task Light_shows_cant_be_asked_for()
    {
        var (app, _, second, _) = await Start();
        using var _app = app;
        links.Mode = "Lightshow";
        var answer = await second.PostAsJsonAsync("/api/requests", new { link = Link });
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Contains("Light shows", await answer.Content.ReadAsStringAsync());
        links.Mode = "Standard";
        Assert.Equal(HttpStatusCode.OK, await Ask(second));
    }

    [Fact]
    public async Task Private_links_are_for_the_owner_and_those_they_put_in_but_not_for_admins()
    {
        using var app = new App();
        foreach (string name in new[] { "Ann", "Bo", "Cy" }) await app.Headset(name);
        HttpClient Browser(long id) { var client = app.CreateClient(); client.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(id)); return client; }
        var (owner, admin, player) = (Browser(1), Browser(2), Browser(3));
        Assert.Equal(HttpStatusCode.OK, await SetRoles(owner, 2, true, true));
        Task<HttpResponseMessage> Put(HttpClient who, string address, params long[] players) => who.PutAsJsonAsync("/api/links", new[] { new { text = "Secret page", address, players } });
        async Task<string> Seen(HttpClient who) => (await App.Json(await who.GetAsync("/api/account")))["links"]!.ToJsonString();
        const string page = "https://example.com/manage", shown = """[{"text":"Secret page","address":"https://example.com/manage"}]""";

        Assert.Equal(HttpStatusCode.Forbidden, (await Put(admin, page, 2)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner, page)).StatusCode);
        Assert.Equal([shown, "[]", "[]"], [await Seen(owner), await Seen(admin), await Seen(player)]);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/links")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/links")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Put(owner, page, 3)).StatusCode);
        Assert.Equal([shown, "[]", shown], [await Seen(owner), await Seen(admin), await Seen(player)]);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(owner, page, 99)).StatusCode);
        foreach (string wrong in new[] { "javascript:alert(1)", "http://example.com", "" }) Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner, wrong)).StatusCode);
        Assert.Equal(shown, await Seen(player));
    }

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
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync("/api/requests/all")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/requests/all")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/requests/all")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await SetRoles(owner, 2, true, false));
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync("/api/requests/all")).StatusCode);
        // Re-ranking is for rank admins
        Assert.Equal(HttpStatusCode.Forbidden, await Rerank(second));
        // An admin can't make others admin
        Assert.Equal(HttpStatusCode.Forbidden, await SetRoles(second, 3, true, true));

        Assert.Equal(HttpStatusCode.OK, await SetRoles(owner, 3, false, true));
        Assert.Equal(HttpStatusCode.OK, (await third.GetAsync("/api/requests/all")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Rerank(third));
        Assert.True((bool)(await App.Json(await third.GetAsync("/api/players/2")))["roles"]!["admin"]!);

        Assert.Equal(HttpStatusCode.OK, await SetRoles(owner, 3, false, false));
        Assert.Equal(HttpStatusCode.NotFound, (await third.GetAsync("/api/requests/all")).StatusCode);
    }

    [Fact]
    public async Task Approved_maps_are_ranked_next_month_once_the_batches_are_done()
    {
        var (app, owner, second, third) = await Start(batches: true);
        using var _ = app;
        await SetRoles(owner, 2, true, true);
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(app.CreateClient()));
        Assert.Equal(HttpStatusCode.OK, await Ask(third));
        Assert.Equal(HttpStatusCode.Conflict, await Ask(third));
        Assert.Equal(1, (int)(await App.Json(await second.GetAsync("/api/account")))["openRequests"]!);
        Assert.Equal(HttpStatusCode.NotFound, await Answer(third, true));
        Assert.Equal(HttpStatusCode.OK, await Answer(second, true));
        Assert.Equal(HttpStatusCode.Conflict, await Answer(owner, false));

        async Task<bool> Running() => (bool)(await App.Json(await second.GetAsync("/api/requests/all")))["running"]!;
        Assert.False(await Running());
        clock.Ahead = TimeSpan.FromDays(32);
        Assert.True(await Running());
        await Task.Delay(2000);
        // The batches still run
        Assert.Equal((0, 1), (await Count(second, "done"), await Count(second, "approved")));
        Assert.Equal("", await second.GetStringAsync("/api/ranked"));

        links.Batches.SetResult();
        for (int i = 0; i < 300 && (await Count(second, "done") == 0 || await Count(second, "approved") > 0); i++) await Task.Delay(50);
        Assert.Contains(Fixtures.Hash + " Expert ", await second.GetStringAsync("/api/ranked"));
        var mine = (await App.Json(await third.GetAsync("/api/requests")))["answered"]![0]!;
        Assert.Equal(("done", 2), ((string?)mine["state"], mine["difficulties"]!.AsArray().Count));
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
    public async Task What_a_person_declined_can_be_asked_for_again_after_six_months()
    {
        var (app, owner, second, _) = await Start(batches: true);
        using var __ = app;
        await Ask(second);
        await Answer(owner, false);
        var store = app.Services.GetRequiredService<Store>();
        async Task<JsonNode> Board() => (await App.Json(await second.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))!;
        var request = (await Board())["request"]!;
        var until = DateTimeOffset.FromUnixTimeSeconds((long)request["until"]!);
        Assert.Equal("declined", (string?)request["state"]);
        Assert.InRange(until, DateTimeOffset.UtcNow.AddDays(180), DateTimeOffset.UtcNow.AddDays(185));
        clock.Ahead = TimeSpan.FromDays(178);
        Assert.Equal(HttpStatusCode.Conflict, await Ask(second));
        clock.Ahead = TimeSpan.FromDays(186);
        Assert.Null((await Board())["request"]);
        Assert.Equal(HttpStatusCode.OK, await Ask(second));
        Assert.Equal((1, 0), (await Count(owner, "open"), await Count(owner, "declined")));
        Assert.Equal((1, true), ((int)(await Board())["request"]!["count"]!, (bool)(await Board())["request"]!["mine"]!));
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

    [Fact]
    public async Task Approved_maps_wait_for_the_first_of_the_month()
    {
        var (app, owner, second, _) = await Start();
        using var __ = app;
        await Ask(second);
        await Answer(owner, true);
        await Task.Delay(2500);
        Assert.Equal(1, await Count(owner, "approved"));
        var next = DateTimeOffset.FromUnixTimeSeconds((long)(await App.Json(await second.GetAsync("/api/requests")))["next"]!).ToLocalTime();
        Assert.Equal((1, 0, true), (next.Day, next.Hour, next > DateTimeOffset.Now));
    }

    [Fact]
    public async Task Only_rank_admins_get_a_map_ranked_by_opening_or_playing_it()
    {
        using var app = new App();
        await app.Headset("Owner");
        var ann = await app.Headset("Ann");
        string url = $"/api/leaderboard/{Fixtures.Hash}/Standard/Expert";
        async Task<JsonNode> Board() => await App.Json(await ann.GetAsync(url));
        Assert.Equal("unrequested", (string?)(await Board())["map"]!["state"]);
        var content = new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()));
        var score = await App.Json(await ann.PostAsync("/api/scores", content));
        Assert.Equal(("unrequested", 0, "Test"), ((string?)score["state"], (double)score["pp"]!, (string?)score["song"]));
        var store = app.Services.GetRequiredService<Store>();
        Assert.Empty(store.Unfinished());
        store.WantRerank(true);
        Assert.Empty(store.Unfinished());

        store.SetRoles(2, new(true, false));
        Assert.Equal("unrequested", (string?)(await Board())["map"]!["state"]);
        store.SetRoles(2, new(false, true));
        var board = await Board();
        // The scores from before get their pp right after the map's rating is stored
        for (int i = 0; i < 200 && !((double?)board["mine"]?["pp"] > 0); i++, await Task.Delay(50)) board = await Board();
        Assert.Equal("ranked", (string?)board["map"]!["state"]);
        Assert.True((double)board["mine"]!["pp"]! > 0);
    }

    [Fact]
    public async Task After_the_launch_the_owner_and_rank_admins_need_a_request_too()
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(links)).Replace(ServiceDescriptor.Singleton<TimeProvider>(clock)) };
        app.Settings["Launched"] = "true";
        var owner = await app.Headset("One");
        var ranker = await app.Headset("Two");
        app.Services.GetRequiredService<Store>().SetRoles(2, new(false, true));
        foreach (var who in new[] { owner, ranker })
        {
            var board = await App.Json(await who.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
            Assert.Equal("unrequested", (string?)board["map"]!["state"]);
        }
        var request = new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()));
        var score = await App.Json(await owner.PostAsync("/api/scores", request));
        Assert.Equal(("unrequested", 0), ((string?)score["state"], (double)score["pp"]!));
        // The usual way still works
        Assert.Equal(HttpStatusCode.OK, await Ask(owner));
        var store = app.Services.GetRequiredService<Store>();
        Assert.True(store.JudgeRequest(Fixtures.Hash, "open", true, 2));
        clock.Ahead = TimeSpan.FromDays(32);
        for (int i = 0; i < 250 && store.FindDifficulty(Fixtures.Hash, "Standard", "Expert")!.State != "ranked"; i++) await Task.Delay(100);
        Assert.Equal("ranked", store.FindDifficulty(Fixtures.Hash, "Standard", "Expert")!.State);
    }

    [Fact]
    public async Task Everyone_sees_the_list_and_the_most_wanted_map_comes_first()
    {
        var (app, owner, second, third) = await Start(batches: true);
        using var _ = app;
        var store = app.Services.GetRequiredService<Store>();
        await Ask(second);
        await Task.Delay(1100);
        // Newer, but only one player wants it
        store.AddRequest(3, [new(0, new("f".PadLeft(40, '0'), "", "Other", "", "", "", 0, 0), "Standard", "Easy")]);
        // From a headset, by hash, and only once
        using var headset = await app.Headset("Four");
        async Task<bool> Passed() => (bool)(await App.Json(await headset.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))["passed"]!;
        Pass(app, 4, failed: true);
        Pass(app, 4, "FS,NF");
        Assert.False(await Passed());
        Assert.Equal(HttpStatusCode.Forbidden, (await headset.PostAsJsonAsync("/api/requests", new { hash = Fixtures.Hash })).StatusCode);
        Pass(app, 4, "FS");
        Assert.True(await Passed());
        async Task<HttpResponseMessage> Send(string hash) => await headset.PostAsJsonAsync("/api/requests", new { hash });
        var answer = await Send(Fixtures.Hash.ToUpperInvariant());
        Assert.Equal((HttpStatusCode.OK, 2), (answer.StatusCode, (int)(await App.Json(answer))["count"]!));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(Fixtures.Hash)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Fixtures.Unpublished)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("../x")).StatusCode);

        var text = await app.CreateClient().GetStringAsync("/api/requests");
        Assert.Equal([("Test", 2), ("Other", 1)], JsonNode.Parse(text)!["open"]!.AsArray().Select(r => ((string?)r!["song"]!["name"], (int)r["count"]!)));
        Assert.DoesNotContain("playerName", text);
        var request = (await App.Json(await headset.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))["request"]!;
        Assert.Equal(("open", 2, true), ((string?)request["state"], (int)request["count"]!, (bool)request["mine"]!));
        Assert.Equal([2, 1], (await App.Json(await owner.GetAsync("/api/requests/all")))["open"]!.AsArray().Select(r => (int)r!["count"]!));
        Assert.True((bool)(await App.Json(await third.GetAsync("/api/requests")))["open"]![1]!["mine"]!);

        // Ranked in another way: no answer is needed any more
        var song = new SongInfo(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60);
        store.SetRating(store.AddDifficulty(Fixtures.Hash, "Standard", "Easy", song).Id, "ranked", song, null);
        store.CloseRanked();
        Assert.Single(store.Requests(null, "done").Single().Difficulties);
    }
}
