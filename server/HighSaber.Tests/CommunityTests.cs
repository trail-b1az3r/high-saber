using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Accounts;
using HighSaber.Server.Community;
using HighSaber.Server.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HighSaber.Tests;

/// <summary>Accounts made here, playlists, events and the day HighSaber opens.</summary>
public sealed class CommunityTests
{
    const string Password = "correct horse battery";

    static HttpClient Browser(App app) => app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
    static Task<HttpResponseMessage> SignUp(HttpClient browser, string name, string password = Password) => browser.PostAsJsonAsync("/api/account/signup", new { name, password });
    static async Task<long> Player(HttpClient browser) => (long)(await App.Json(await browser.GetAsync("/api/account")))["player"]!["id"]!;
    static Task<HttpResponseMessage> Play(HttpClient headset, int seed = 0, string path = "/api/scores") =>
        headset.PostAsync(path, new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(change: r => r.info.timestamp = (1 + seed).ToString()))));

    /// <summary>A headset of a new account, linked as the mod does it.</summary>
    static async Task<HttpClient> Linked(App app, HttpClient browser)
    {
        var headset = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var code = await App.Json(await headset.PostAsync("/api/link/start", null));
        (await browser.PostAsJsonAsync("/api/link/approve", new { code = (string?)code["code"] })).EnsureSuccessStatusCode();
        headset.DefaultRequestHeaders.Authorization = new("Bearer", (string?)(await App.Json(await headset.GetAsync("/api/link/" + (string?)code["poll"])))["token"]);
        return headset;
    }

    static App Ranked()
    {
        var app = new App();
        app.Services.GetRequiredService<Store>().AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
        return app;
    }

    [Fact]
    public async Task An_account_needs_only_a_name_and_a_password()
    {
        using var app = new App();
        var browser = Browser(app);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignUp(browser, "Ann", "short")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignUp(browser, " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignUp(browser, "correct horse battery")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignUp(browser, "Ann")).StatusCode);
        long id = await Player(browser);
        Assert.Equal(HttpStatusCode.Conflict, (await SignUp(Browser(app), "ann")).StatusCode);

        var other = Browser(app);
        async Task<HttpStatusCode> SignIn(string name, string password) => (await other.PostAsJsonAsync("/api/account/signin", new { name, password })).StatusCode;
        Assert.Equal(HttpStatusCode.Forbidden, await SignIn("Ann", "wrong horse battery"));
        Assert.Equal(HttpStatusCode.Forbidden, await SignIn("Nobody", Password));
        Assert.Equal(HttpStatusCode.OK, await SignIn("ann", Password));
        Assert.Equal(id, await Player(other));

        // A new password signs everyone else out
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PutAsJsonAsync("/api/account/password", new { old = "wrong horse battery", password = "another horse battery" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.PutAsJsonAsync("/api/account/password", new { old = Password, password = "another horse battery" })).StatusCode);
        Assert.Equal(id, await Player(browser));
        Assert.Null((await App.Json(await other.GetAsync("/api/account")))["player"]);
        Assert.Equal(HttpStatusCode.Forbidden, await SignIn("Ann", Password));
    }

    [Fact]
    public async Task Making_accounts_and_guessing_passwords_is_limited()
    {
        using var app = new App();
        for (int i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await SignUp(Browser(app), "Player " + i)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignUp(Browser(app), "One more")).StatusCode);
        // Somebody else isn't held up by that
        var elsewhere = Browser(app);
        elsewhere.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7");
        Assert.Equal(HttpStatusCode.OK, (await SignUp(elsewhere, "Elsewhere")).StatusCode);
        var answers = new List<HttpStatusCode>();
        for (int i = 0; i < 9; i++) answers.Add((await Browser(app).PostAsJsonAsync("/api/account/signin", new { name = "Player 0", password = "wrong horse battery" })).StatusCode);
        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.Forbidden, 8), HttpStatusCode.TooManyRequests], answers);
    }

    [Fact]
    public async Task A_password_cannot_take_over_a_player_from_a_headset()
    {
        using var app = new App();
        await app.Headset("Ann");
        Assert.Equal(HttpStatusCode.Conflict, (await SignUp(Browser(app), "Ann")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Browser(app).PostAsJsonAsync("/api/account/signin", new { name = "Ann", password = Password })).StatusCode);
    }

    [Fact]
    public async Task A_new_account_keeps_scores_but_no_replays_until_it_has_the_pp()
    {
        using var app = Ranked();
        var browser = Browser(app);
        await SignUp(browser, "Ann");
        var headset = await Linked(app, browser);
        var first = await App.Json(await Play(headset));
        Assert.True((double)first["pp"]! > 0);
        long id = (long)first["id"]!;
        Assert.False((bool)(await App.Json(await browser.GetAsync("/api/scores/" + id)))["replay"]!);
        Assert.Equal(1700, (double)(await App.Json(await browser.GetAsync("/api/account")))["limitedUntil"]!);

        // Past it, everything is kept
        app.Services.GetRequiredService<NewAccountOptions>().FreeAbovePp = 1;
        Assert.Null((await App.Json(await browser.GetAsync("/api/account")))["limitedUntil"]);
        long next = (long)(await App.Json(await Play(headset, 1)))["id"]!;
        Assert.True((bool)(await App.Json(await browser.GetAsync("/api/scores/" + next)))["replay"]!);
    }

    [Fact]
    public async Task A_new_account_can_send_fewer_scores_than_others()
    {
        using var app = Ranked();
        app.Services.GetRequiredService<NewAccountOptions>().ScoresPerHour = 2;
        var browser = Browser(app);
        await SignUp(browser, "Ann");
        HttpClient limited = await Linked(app, browser), free = await app.Headset("Bob");
        for (int i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.OK, (await Play(limited, i)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Play(limited, 2)).StatusCode);
        for (int i = 3; i < 6; i++) Assert.Equal(HttpStatusCode.OK, (await Play(free, i)).StatusCode);
        // With Steam or BeatLeader connected, it is like any other account
        app.Services.GetRequiredService<Store>().AddAccount(SignIn.Steam, "76561198000000000", await Player(browser));
        Assert.Equal(HttpStatusCode.OK, (await Play(limited, 7)).StatusCode);
    }

    [Fact]
    public async Task Playlists_unlock_with_pp_and_belong_to_their_maker()
    {
        using var app = Ranked();
        var options = app.Services.GetRequiredService<HighSaber.Server.Community.PlaylistOptions>();
        Assert.Equal(2635, options.FromPp);
        var ann = Browser(app);
        await SignUp(ann, "Ann");
        await Play(await Linked(app, ann));
        object list = new { name = "Warm up", about = "Easy ones", maps = new[] { new { hash = Fixtures.Hash, mode = "Standard", difficulty = "Expert" } } };
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser(app).PostAsJsonAsync("/api/playlists", list)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ann.PostAsJsonAsync("/api/playlists", list)).StatusCode);
        options.FromPp = 1;
        long id = (long)(await App.Json(await ann.PostAsJsonAsync("/api/playlists", list)))["id"]!;
        Assert.Equal(HttpStatusCode.BadRequest, (await ann.PutAsJsonAsync("/api/playlists/" + id, new { maps = new[] { new { hash = Fixtures.Unpublished, mode = "Standard", difficulty = "Expert" } } })).StatusCode);

        var bob = Browser(app);
        await SignUp(bob, "Bob");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PutAsJsonAsync("/api/playlists/" + id, new { name = "Mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync("/api/playlists/" + id)).StatusCode);
        var shown = await App.Json(await bob.GetAsync("/api/playlists/" + id));
        Assert.Equal("Warm up", (string?)shown["list"]!["name"]);
        Assert.Single(shown["maps"]!.AsArray());
        Assert.Single((await App.Json(await bob.GetAsync("/api/playlists")))["playlists"]!.AsArray());

        var song = JsonNode.Parse(await bob.GetByteArrayAsync($"/api/playlists/{id}/file"))!["songs"]!.AsArray().Single()!;
        Assert.Equal(Fixtures.Hash.ToUpperInvariant(), (string?)song["hash"]);
        Assert.Equal("expert", (string?)song["difficulties"]![0]!["name"]);

        // Changing one part leaves the rest
        Assert.Equal(HttpStatusCode.OK, (await ann.PutAsJsonAsync("/api/playlists/" + id, new { name = "Cool down" })).StatusCode);
        shown = await App.Json(await ann.GetAsync("/api/playlists/" + id));
        Assert.Equal(("Cool down", "Easy ones", 1), ((string?)shown["list"]!["name"], (string?)shown["list"]!["about"], (int)shown["list"]!["maps"]!));

        // Who blocks somebody hides their playlists from them too
        await ann.PutAsync($"/api/players/{await Player(bob)}/block", null);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/playlists/" + id)).StatusCode);
        Assert.Empty((await App.Json(await bob.GetAsync("/api/playlists")))["playlists"]!.AsArray());
        Assert.Equal(HttpStatusCode.OK, (await ann.DeleteAsync("/api/playlists/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync("/api/playlists/" + id)).StatusCode);
    }

    [Theory]
    [InlineData(-1, 1, "on", 1)]
    [InlineData(1, 2, "soon", 0)]
    [InlineData(-3, -2, "over", 0)]
    public async Task An_event_counts_only_runs_set_while_it_is_on(int from, int until, string state, int counted)
    {
        string file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new[] { new { id = "test", name = "Test", about = "", starts = DateTime.Now.AddHours(from), ends = DateTime.Now.AddHours(until), maps = new[] { new { hash = Fixtures.Hash, mode = "Standard", difficulty = "Expert" } } } }));
            using var app = new App();
            app.Settings["Events"] = file;
            app.Services.GetRequiredService<Store>().AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
            var headset = await app.Headset("Ann");
            var score = await App.Json(await Play(headset));
            await Play(headset, 1);
            var found = await App.Json(await headset.GetAsync("/api/events/test"));
            Assert.Equal(state, (string?)found["event"]!["state"]);
            Assert.Single(found["event"]!["maps"]!.AsArray());
            Assert.Equal(counted, found["ranking"]!.AsArray().Count);
            if (counted > 0) Assert.Equal((double)score["pp"]!, (double)found["ranking"]![0]!["pp"]!, 3);
            Assert.Equal(HttpStatusCode.NotFound, (await headset.GetAsync("/api/events/other")).StatusCode);
            // The leaderboard of its map names it, for as long as it isn't over
            var board = await App.Json(await headset.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
            Assert.Equal(state == "over" ? null : "test", (string?)board["event"]?["id"]);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task A_run_in_an_event_counts_for_pp_only_when_the_event_is_over()
    {
        string file = Path.GetTempFileName();
        try
        {
            object Plan(string id, int from, int until) => new { id, name = "Test", about = "", starts = DateTime.Now.AddHours(from), ends = DateTime.Now.AddHours(until), maps = new[] { new { hash = Fixtures.Hash, mode = "Standard", difficulty = "Expert" } } };
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new[] { Plan("test", -1, 1) }));
            using var app = new App();
            app.Settings["Events"] = file;
            var store = app.Services.GetRequiredService<Store>();
            store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
            HttpClient ann = await app.Headset("Ann"), bob = await app.Headset("Bob");
            async Task<JsonNode> Send(HttpClient from, int minutesAgo, int misses) => await App.Json(await from.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(result: i => i < misses ? ReplayDecoder.NoteEventType.miss : ReplayDecoder.NoteEventType.good, change: r => r.info.timestamp = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo).ToUnixTimeSeconds().ToString())))));
            async Task<JsonNode> Me(HttpClient who) => await App.Json(await who.GetAsync("/api/me"));

            // From before the event: it counts at once, and the headset hears what it did
            await Send(bob, 100, 20);
            Assert.Equal(1, (int)(await Me(bob))["rank"]!);
            await Send(ann, 90, 30);
            var old = await Send(ann, 80, 10);
            double had = (double)(await Me(ann))["pp"]!;
            Assert.Equal((2, 1), ((int)old["change"]!["rankBefore"]!, (int)old["change"]!["rank"]!));
            Assert.Equal(had, (double)old["change"]!["pp"]!, 6);
            Assert.True((double)old["change"]!["ppBefore"]! < had);
            Assert.Null(old["event"]);

            // Worse than her best: only on the event's leaderboard, for good
            var worse = await Send(ann, 20, 15);
            Assert.Null(worse["change"]);
            Assert.Equal((1, false), ((int)worse["event"]!["rank"]!, (bool)worse["event"]!["beats"]!));
            // Better than it: there as well, for now
            var better = await Send(ann, 10, 0);
            Assert.Equal((1, true), ((int)better["event"]!["rank"]!, (bool)better["event"]!["beats"]!));
            Assert.Equal(had, (double)(await Me(ann))["pp"]!, 6);
            string board = $"/api/leaderboard/{Fixtures.Hash}/Standard/Expert";
            Assert.Equal((long)old["id"]!, (long)(await App.Json(await ann.GetAsync(board)))["mine"]!["id"]!);
            Assert.Equal((long)better["id"]!, (long)(await App.Json(await ann.GetAsync(board + "?kind=event")))["mine"]!["id"]!);
            long annId = store.PlayerOfScore((long)better["id"]!)!.Value;
            Assert.Equal(had, store.History(annId)[^1].Pp, 6);
            Assert.DoesNotContain((long)better["id"]!, store.Spare(annId));
            Assert.True((long)(await App.Json(await ann.GetAsync("/api/scores/" + better["id"])))["score"]!["heldUntil"]! > 0);

            // The event ends: the better one takes over by itself, and the worse one never does
            foreach (var run in store.Held()) store.Hold(run.Id, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1);
            Assert.Equal((double)better["pp"]!, (double)(await Me(ann))["pp"]!, 6);
            Assert.Equal((long)better["id"]!, (long)(await App.Json(await ann.GetAsync(board)))["mine"]!["id"]!);
            Assert.Equal((double)better["pp"]!, store.History(annId)[^1].Pp, 6);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void A_run_is_let_go_when_its_event_has_no_such_map_anymore()
    {
        using var app = new App();
        var store = app.Services.GetRequiredService<Store>();
        var map = store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
        EventPlan Plan(string id, int until, string hash) => new(id, id, "", DateTime.Now.AddHours(-1), DateTime.Now.AddHours(until), [new(hash, "Standard", "Expert")]);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), player = store.AddPlayer("Ann");
        // Of two events, the one that ends last
        var two = new Events(store, TimeProvider.System, [Plan("a", 1, Fixtures.Hash), Plan("b", 2, Fixtures.Hash)]);
        long until = two.HeldUntil(map, now, 0);
        Assert.InRange(until, now + 7190, now + 7210);
        Assert.Equal(0, two.HeldUntil(map, now, now - 7200));
        store.AddScore(new(player, map.Id, "x", now, 1000, 2000, .5, 100, new(100, 0, 0, 0, 0, 0), "", false, 0, 0, 0, 0, 0, 0, false, "", "", Held: until));
        two.Release();
        Assert.Equal(0, store.PpOf(player));
        new Events(store, TimeProvider.System, [Plan("a", 1, Fixtures.Hash), Plan("b", 2, "other")]).Release();
        Assert.InRange(Assert.Single(store.Held()).Until, now + 3590, now + 3610);
        new Events(store, TimeProvider.System, []).Release();
        Assert.Empty(store.Held());
        Assert.Equal(100, store.PpOf(player));
    }

    [Fact]
    public void A_play_from_BeatLeader_held_by_an_event_leaves_the_older_one()
    {
        using var app = new App();
        var store = app.Services.GetRequiredService<Store>();
        var map = store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), player = store.AddPlayer("Ann");
        List<long> Add(string id, int score, long held) => store.AddImported(new(player, map.Id, id, now, score, 2000, score / 2000.0, score, new(score, 0, 0, 0, 0, 0), "", false, 0, 0, 0, 0, 0, 0, false, "", "", Held: held), "");
        Assert.Empty(Add("a", 1000, 0));
        Assert.Empty(Add("b", 1100, now + 100));
        Assert.Equal(1000, store.PpOf(player));
        // The next one in the event takes the place of the one in it
        Assert.Single(Add("c", 1200, now + 100));
        Assert.Equal(1000, store.PpOf(player));
        Assert.Equal(2, Add("d", 1300, 0).Count);
        Assert.Equal(1300, store.PpOf(player));
    }

    [Fact]
    public async Task What_a_map_had_before_an_event_stays_out_of_it()
    {
        string file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new[] { new { id = "test", name = "Test", about = "", starts = DateTime.Now.AddHours(-1), ends = DateTime.Now.AddHours(1), maps = new[] { new { hash = Fixtures.Hash, mode = "Standard", difficulty = "Expert" } } } }));
            using var app = new App();
            app.Settings["Events"] = file;
            var store = app.Services.GetRequiredService<Store>();
            store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
            HttpClient ann = await app.Headset("Ann"), bob = await app.Headset("Bob");
            Task<JsonNode> Send(HttpClient from, int minutesAgo, int misses) => Sent(from, DateTimeOffset.UtcNow.AddMinutes(-minutesAgo), misses);
            async Task<JsonNode> Sent(HttpClient from, DateTimeOffset at, int misses) => await App.Json(await from.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(result: i => i < misses ? ReplayDecoder.NoteEventType.miss : ReplayDecoder.NoteEventType.good, change: r => r.info.timestamp = at.ToUnixTimeSeconds().ToString())))));
            // Both played it better before the event. One of these recordings only comes in now
            await Send(ann, 90, 0);
            await Send(bob, 120, 0);
            var board = $"/api/leaderboard/{Fixtures.Hash}/Standard/Expert";
            Assert.Empty((await App.Json(await ann.GetAsync("/api/events/test")))["ranking"]!.AsArray());
            Assert.Equal((2, 0), ((int)(await App.Json(await ann.GetAsync(board)))["total"]!, (int)(await App.Json(await ann.GetAsync(board + "?kind=event")))["total"]!));

            // Worse than the best one, but it would count for the event
            string worth = $"/api/worth/{Fixtures.Hash}/Standard/Expert?score=";
            Assert.True((bool)(await App.Json(await ann.GetAsync(worth + 1000)))["send"]!);
            var during = await Send(ann, 10, 5);
            Assert.False((bool)(await App.Json(await ann.GetAsync(worth + 1000)))["send"]!);
            Assert.True((bool)(await App.Json(await ann.GetAsync(worth + ((int)during["baseScore"]! + 1))))["send"]!);
            var place = Assert.Single((await App.Json(await ann.GetAsync("/api/events/test")))["ranking"]!.AsArray())!;
            Assert.Equal((double)during["accuracy"]!, (double)place["accuracy"]!, 6);
            var shown = await App.Json(await ann.GetAsync(board + "?kind=event"));
            Assert.Equal((long)during["id"]!, (long)Assert.Single(shown["scores"]!.AsArray())!["id"]!);
            Assert.Equal(1, (int)shown["scores"]![0]!["rank"]!);
            // The map's own leaderboard keeps the better ones
            Assert.All((await App.Json(await ann.GetAsync(board)))["scores"]!.AsArray(), s => Assert.Equal(0, (int)s!["misses"]!));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task News_are_the_events_and_the_posts_whose_time_has_come()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, events = Path.Combine(folder, "events.json"), news = Path.Combine(folder, "news.json");
        try
        {
            object Event(string id, int from, int until) => new { id, name = id, about = "About " + id, starts = DateTime.Now.AddHours(from), ends = DateTime.Now.AddHours(until), maps = new[] { new { hash = Fixtures.Hash, mode = "Standard", difficulty = "Expert" } } };
            await File.WriteAllTextAsync(events, JsonSerializer.Serialize(new[] { Event("past", -3, -2), Event("next", 1, 2), Event("now", -1, 1) }));
            await File.WriteAllTextAsync(news, JsonSerializer.Serialize(new object[] { new { title = "Older", text = "a", at = DateTime.Now.AddDays(-2) }, new { title = "Newer", at = DateTime.Now.AddDays(-1) }, new { title = "Tomorrow", at = DateTime.Now.AddDays(1) }, new { text = "no title" } }));
            using var app = new App();
            app.Settings["Events"] = events;
            app.Settings["News"] = news;
            app.Services.GetRequiredService<Store>().AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
            using var anyone = app.CreateClient();
            async Task<JsonArray> News() => (await App.Json(await anyone.GetAsync("/api/news")))["news"]!.AsArray();
            var all = await News();
            Assert.Equal(["now", "next", "Newer", "Older", "past"], all.Select(n => (string?)n!["title"]));
            Assert.Equal(("event", "now", 1), ((string?)all[0]!["kind"], (string?)all[0]!["id"], (int?)all[0]!["maps"]));
            Assert.Equal(7200, (long)all[0]!["ends"]! - (long)all[0]!["starts"]!);
            Assert.Equal(("post", ""), ((string?)all[2]!["kind"], (string?)all[2]!["text"]));
            Assert.Equal([0, 0, 2, 1, 0], all.Select(n => (int)n!["number"]!));
            Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync("/api/events/now/picture")).StatusCode);
            // A slip while writing a post hides the posts, not the events
            await File.WriteAllTextAsync(news, "[{");
            Assert.Equal(["now", "next", "past"], (await News()).Select(n => (string?)n!["title"]));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Better_tech_has_its_own_picture_also_on_its_playlist()
    {
        using var app = new App();
        app.Settings["Events"] = Path.Combine(AppContext.BaseDirectory, "events.json");
        using var anyone = app.CreateClient();
        byte[] picture = await anyone.GetByteArrayAsync("/api/events/better-tech/picture");
        var seen = StbImageSharp.ImageResult.FromMemory(picture);
        Assert.Equal((360, 360), (seen.Width, seen.Height));
        var list = JsonNode.Parse(await anyone.GetByteArrayAsync("/api/events/better-tech/file"))!;
        Assert.Equal(picture, Convert.FromBase64String((string)list["image"]!));
        Assert.Equal("/api/events/better-tech/picture", (string?)(await App.Json(await anyone.GetAsync("/api/events/better-tech")))["event"]!["picture"]);
    }

    [Fact]
    public async Task The_posts_that_come_with_the_server_can_be_read()
    {
        using var app = new App();
        using var anyone = app.CreateClient();
        var posts = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "news.json")))!.AsArray();
        Assert.All(posts, p => Assert.True((string?)p!["title"] is { Length: > 0 } && (string?)p["text"] is { Length: > 0 } && DateTime.TryParse((string?)p["at"], out _)));
        Assert.Contains((await App.Json(await anyone.GetAsync("/api/news")))["news"]!.AsArray(), n => (string?)n!["id"] == "better-tech");
    }

    [Fact]
    public void The_first_event_is_better_tech_with_nine_maps()
    {
        var plan = Assert.Single(HighSaber.Server.Community.Events.Read(Path.Combine(AppContext.BaseDirectory, "events.json")));
        Assert.Equal(("better tech", new DateTime(2026, 12, 29, 20, 0, 0), 9), (plan.Name, plan.Starts, plan.Maps.Distinct().Count()));
    }

    [Theory]
    [InlineData("2000-01-01", true)]
    [InlineData("2999-01-01", false)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void The_launch_can_be_a_day(string setting, bool launched)
    {
        using var app = new App();
        app.Settings["Launched"] = setting;
        Assert.Equal(launched, app.Services.GetRequiredService<BeatLeaderOptions>().Launched);
    }

    [Fact]
    public async Task The_mod_is_only_for_admins_before_its_day()
    {
        using var app = new App();
        app.Settings["Downloads"] = "2999-01-01";
        app.Settings["Updates"] = "";
        var before = await App.Json(await Browser(app).GetAsync("/api/downloads"));
        Assert.False((bool)before["open"]!);
        Assert.NotNull(before["from"]);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser(app).GetAsync("/api/downloads/..%2Fappsettings.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/mod?game=1.40.8")).StatusCode);
    }

    [Fact]
    public async Task The_downloads_page_counts_each_download()
    {
        using var app = new App();
        app.Settings["Downloads"] = "2020-01-01";
        var client = app.CreateClient();
        var file = (string)(await App.Json(await client.GetAsync("/api/downloads")))["files"]![0]!["name"]!;
        long Count(System.Text.Json.Nodes.JsonNode list) => (long)list["files"]!.AsArray().First(f => (string?)f!["name"] == file)!["downloads"]!;
        Assert.Equal(0, Count(await App.Json(await client.GetAsync("/api/downloads"))));
        for (int i = 0; i < 2; i++) await client.GetByteArrayAsync("/api/downloads/" + Uri.EscapeDataString(file));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/downloads/nothing.qmod")).StatusCode);
        Assert.Equal(2, Count(await App.Json(await client.GetAsync("/api/downloads"))));
    }

    [Theory]
    [InlineData("2999-01-01", "2020-01-01", true, true), InlineData("2999-01-01", "2998-01-01", true, false), InlineData("2999-01-01", "", false, true), InlineData("2020-01-01", "2019-01-01", false, true)]
    public async Task The_site_counts_down_to_the_release(string downloads, string countdown, bool counts, bool already)
    {
        using var app = new App();
        (app.Settings["Downloads"], app.Settings["Countdown"]) = (downloads, countdown);
        var release = await App.Json(await app.CreateClient().GetAsync("/api/release"));
        Assert.Equal(counts, release["left"] is not null);
        Assert.Equal(already, (double)release["begins"]! == 0);
    }

    [Theory]
    [InlineData("1.40.8", "2020-01-01", ""), InlineData("1.40.6", "2020-01-01", ""), InlineData("1.45.3", "2020-01-01", ""), InlineData("1.47.0", "2020-01-01", ""), InlineData("1.40.8", "2999-01-01", "2020-01-01")]
    public async Task The_mod_finds_its_newest_version(string game, string downloads, string updates)
    {
        using var app = new App();
        (app.Settings["Downloads"], app.Settings["Updates"]) = (downloads, updates);
        var update = await App.Json(await app.CreateClient().GetAsync("/api/mod?game=" + game));
        Assert.StartsWith("0.", (string?)update["version"]);
        Assert.Equal((long)update["size"]!, (await app.CreateClient().GetByteArrayAsync("/api/downloads/" + update["file"])).Length);
        Assert.EndsWith(game + ".qmod", (string?)update["file"]);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/mod?game=1.29.1")).StatusCode);
    }

    [Fact]
    public async Task Newer_habits_of_the_preview_player_are_handed_out()
    {
        using var app = new App();
        var client = app.CreateClient();
        Assert.Equal("{}", await client.GetStringAsync("/api/habits"));
        File.WriteAllText(Path.Combine(app.Data, "habits.json"), "{\"quick\":0.1}");
        Assert.Equal("{\"quick\":0.1}", await client.GetStringAsync("/api/habits"));
    }

    sealed class Covers : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked++;
            int n = int.Parse(Path.GetFileNameWithoutExtension(request.RequestUri!.AbsolutePath));
            if (n == 2) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("no picture") });
            byte[] pixels = [.. Enumerable.Repeat<byte[]>([(byte)(n * 20), 100, 200, 255], 60 * 40).SelectMany(p => p)];
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(EventPictures.Png(pixels, 60, 40)) });
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 4)]
    [InlineData(6, 5)]
    [InlineData(9, 6)]
    public async Task An_event_has_the_covers_of_its_hardest_maps_in_one_picture(int maps, int shown)
    {
        using var app = new App();
        var store = app.Services.GetRequiredService<Store>();
        var refs = Enumerable.Range(1, maps).Select(i => new MapRef(i.ToString("x40"), "Standard", "Expert")).ToList();
        for (int i = 1; i <= maps; i++) store.AddDifficulty(i.ToString("x40"), "Standard", "Expert", new(i.ToString("x40"), "1", "Map", "", "", $"https://example.com/{i}.png", 120, 60), true);
        var plan = new EventPlan("test", "Test", "", DateTime.Now, null, refs);
        var covers = new Covers();
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var pictures = new EventPictures(new Events(store, TimeProvider.System, [plan]), new HttpClient(covers), folder, folder, NullLogger<EventPictures>.Instance);
            var picture = StbImageSharp.ImageResult.FromMemory((await pictures.OfAsync(plan, default))!, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            Assert.Equal((EventPictures.Size, EventPictures.Size), (picture.Width, picture.Height));
            Assert.Equal(0, picture.Data[3]);
            HashSet<int> seen = [];
            for (int i = 0; i < picture.Data.Length; i += 4) if (picture.Data[i + 1] == 100 && picture.Data[i + 3] == 255) seen.Add(picture.Data[i] / 20);
            // Number 2 is broken
            Assert.Equal(shown, seen.Count);
            Assert.DoesNotContain(2, seen);
            int asked = covers.Asked;
            await pictures.OfAsync(plan, default);
            Assert.Equal(asked, covers.Asked);
        }
        finally { Directory.Delete(folder, true); }
    }
}
