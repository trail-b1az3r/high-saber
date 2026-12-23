using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Community;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HighSaber.Tests;

public sealed class MadeTests
{
    /// <summary>The map with two difficulties behind every link. Every other hash is a map with one.</summary>
    sealed class Maps : IBatchSource
    {
        public Task<List<BatchMap>> GetAsync(int first, int last, CancellationToken cancel) => Task.FromResult(new List<BatchMap>());
        public Task<List<BatchMap>> GetLinkedAsync(string link, CancellationToken cancel) => GetMapAsync(link.EndsWith("/404") ? "" : Fixtures.Hash, cancel);
        public Task<List<BatchMap>> GetMapAsync(string hash, CancellationToken cancel) => Task.FromResult(hash == "" ? []
            : (hash == Fixtures.Hash ? new[] { "Expert", "Easy" } : ["Expert"]).Select(d => new BatchMap(0, new(hash, "1a", "Test " + hash[..4], "Someone", "Mapper", "", 120, 60), "Standard", d)).ToList());
    }

    static App Start() => new() { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new Maps())) };
    static HttpClient Browser(App app, long player)
    {
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(player));
        return browser;
    }
    static object Map(string hash, string difficulty = "Expert") => new { hash, mode = "Standard", difficulty };
    static Task<HttpResponseMessage> Picture(HttpClient who, long id, byte[] file) => who.PutAsync($"/api/made/{id}/picture", new ByteArrayContent(file));
    static byte[] Png(int width, int height) => EventPictures.Png([.. Enumerable.Repeat<byte[]>([200, 100, 50, 255], width * height).SelectMany(p => p)], width, height);

    [Fact]
    public async Task Only_event_managers_make_things_and_the_owner_is_one()
    {
        using var app = Start();
        using var one = await app.Headset("One"); using var two = await app.Headset("Two");
        var owner = Browser(app, 1); var other = Browser(app, 2);
        var post = new { kind = "post", title = "Hello", text = "First line\nSecond line" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PostAsJsonAsync("/api/made", post)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync("/api/made", post)).StatusCode);
        foreach (string path in (string[])["/api/made", "/api/made/map?of=1a"]) Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(path)).StatusCode);
        long id = (long)(await App.Json(await owner.PostAsJsonAsync("/api/made", post)))["id"]!;
        Assert.Equal(HttpStatusCode.Forbidden, (await other.DeleteAsync("/api/made/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Picture(other, id, Png(10, 10))).StatusCode);
        // With the role, also what somebody else made
        Assert.True((await owner.PutAsJsonAsync("/api/players/2/roles", new { admin = false, ranker = false, manager = true })).IsSuccessStatusCode);
        Assert.True((bool)(await App.Json(await other.GetAsync("/api/account")))["roles"]!["manager"]!);
        Assert.True((await other.PutAsJsonAsync("/api/made/" + id, new { title = "Hello all", text = "" })).IsSuccessStatusCode);
        // And no other door
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/requests/all")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/bans")).StatusCode);
        Assert.True((await other.DeleteAsync("/api/made/" + id)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync("/api/made/" + id)).StatusCode);
    }

    [Fact]
    public async Task A_post_is_in_the_news_with_its_picture()
    {
        using var app = Start();
        using var one = await app.Headset("One");
        var owner = Browser(app, 1);
        foreach (object bad in (object[])[new { kind = "post", title = " " }, new { kind = "post", title = new string('a', 61) }, new { kind = "post", title = "a", text = new string('a', 1501) }, new { kind = "other", title = "a" }, new { kind = "post", title = "a\u202eb" }])
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/made", bad)).StatusCode);
        long id = (long)(await App.Json(await owner.PostAsJsonAsync("/api/made", new { kind = "post", title = "Hello", text = "a\nb" })))["id"]!;
        async Task<JsonNode> Post() => (await App.Json(await app.CreateClient().GetAsync("/api/news")))["news"]!.AsArray().Single(n => (string?)n!["title"] == "Hello")!;
        var before = await Post();
        Assert.Equal(("", "", "a\nb"), ((string?)before["id"], (string?)before["picture"], (string?)before["text"]));
        Assert.True((int)before["number"]! > 1);
        // Only PNG, and what is left is small and square
        Assert.Equal(HttpStatusCode.BadRequest, (await Picture(owner, id, "RIFF0000WEBPVP8 "u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Picture(owner, id, Png(500, 400)[..200])).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Picture(owner, id, new byte[EventDesk.MostBytes + 1])).StatusCode);
        Assert.Equal("", (string?)(await Post())["picture"]);
        Assert.True((await Picture(owner, id, Png(500, 400))).IsSuccessStatusCode);
        string first = (string)(await Post())["picture"]!;
        int side = app.Services.GetRequiredService<EventDesk>().SideNow;
        Assert.Contains(side, new[] { 360, 240 });
        var kept = StbImageSharp.ImageResult.FromMemory(await app.CreateClient().GetByteArrayAsync(first));
        Assert.Equal((side, side, 200), (kept.Width, kept.Height, (int)kept.Data[0]));
        // A new one has a new address
        Assert.True((await Picture(owner, id, Png(100, 100))).IsSuccessStatusCode);
        Assert.NotEqual(first, (string)(await Post())["picture"]!);
        Assert.True((await owner.DeleteAsync($"/api/made/{id}/picture")).IsSuccessStatusCode);
        Assert.Equal("", (string?)(await Post())["picture"]);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync(first)).StatusCode);
    }

    [Theory]
    [InlineData("0.000001", 240)]
    [InlineData("0.01", 360)]
    public void Pictures_are_smaller_when_room_runs_out(string totalGB, int side)
    {
        using var app = Start();
        app.Settings["Storage:TotalGB"] = totalGB;
        app.Settings["Storage:KeepFreeGB"] = side == 240 ? "1000000" : "0";
        Assert.Equal(side, app.Services.GetRequiredService<EventDesk>().SideNow);
    }

    [Fact]
    public async Task An_event_can_have_maps_that_are_not_ranked_and_they_count()
    {
        using var app = Start();
        app.Settings["Launched"] = "true";
        using var ann = await app.Headset("Ann");
        var owner = Browser(app, 1);
        var found = await App.Json(await owner.GetAsync("/api/made/map?of=1a"));
        Assert.Equal(["Expert", "Easy"], found["difficulties"]!.AsArray().Select(d => (string?)d!["difficulty"]));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/made/map?of=404")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync("/api/made/map?of=https://example.com")).StatusCode);

        async Task<HttpResponseMessage> Make(long? starts, params object[] maps) => await owner.PostAsJsonAsync("/api/made", new { kind = "event", title = "Spring & cup!", text = "About", starts, maps });
        Assert.Equal(HttpStatusCode.BadRequest, (await Make(null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Make(null, Map(Fixtures.Hash, "Hard"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Make(null, Map("nothing"))).StatusCode);
        var many = Enumerable.Range(1, 35).Select(i => Map(i.ToString("x40"))).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await Make(null, many)).StatusCode);
        Assert.True((await Make(null, many[..34])).IsSuccessStatusCode);

        // A run from before it began doesn't count, also when a start in the past is asked for
        long hourAgo = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds();
        var made = await App.Json(await Make(hourAgo, Map(Fixtures.Hash), Map(Fixtures.Hash, "Easy")));
        string slug = (string)made["slug"]!;
        Assert.Equal($"spring-cup-{made["id"]}", slug);
        await app.Services.GetRequiredService<EventMaps>().MeasureAsync(default);
        var score = await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()))));
        Assert.Equal(0, (double)score["pp"]!);
        var there = await App.Json(await app.CreateClient().GetAsync("/api/events/" + slug));
        Assert.Equal("on", (string?)there["event"]!["state"]);
        Assert.Equal(["unrequested", "unrequested"], there["event"]!["maps"]!.AsArray().Select(m => (string?)m!["state"]));
        Assert.True((long)there["event"]!["starts"]! > hourAgo + 3000);
        var place = Assert.Single(there["ranking"]!.AsArray())!;
        Assert.True((double)place["pp"]! > 0 && (int)place["cleared"]! == 1);
        // It is in the news, and its leaderboard says so
        Assert.Contains((await App.Json(await ann.GetAsync("/api/news")))["news"]!.AsArray(), n => (string?)n!["id"] == slug);
        Assert.Equal(slug, (string?)(await App.Json(await ann.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))["event"]?["id"]);
        // Its own picture instead of the covers
        Assert.True((await Picture(owner, (long)made["id"]!, Png(20, 30))).IsSuccessStatusCode);
        Assert.Equal(20, StbImageSharp.ImageResult.FromMemory(await ann.GetByteArrayAsync($"/api/events/{slug}/picture")).Width);
        // Changed while it is on: the address and the start stay
        Assert.True((await owner.PutAsJsonAsync("/api/made/" + made["id"], new { title = "Other", text = "", starts = hourAgo + 999999, maps = new[] { Map(Fixtures.Hash, "Easy") } })).IsSuccessStatusCode);
        var after = await App.Json(await ann.GetAsync("/api/events/" + slug));
        Assert.Equal(("Other", (long)there["event"]!["starts"]!, 1), ((string?)after["event"]!["name"], (long)after["event"]!["starts"]!, after["event"]!["maps"]!.AsArray().Count));
        Assert.True((await owner.DeleteAsync("/api/made/" + made["id"])).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync("/api/events/" + slug)).StatusCode);
    }

    [Fact]
    public async Task Suggestions_begin_with_the_words_and_show_each_song_once()
    {
        using var app = Start();
        using var ann = await app.Headset("Ann Moon"); using var bob = await app.Headset("Bob");
        var store = app.Services.GetRequiredService<Store>();
        void Add(int n, string name, string author, string state, params string[] difficulties)
        {
            foreach (string d in difficulties)
            {
                var song = new SongInfo(n.ToString("x40"), "1", name, author, "Mapper", "", 120, 60);
                store.SetRating(store.AddDifficulty(n.ToString("x40"), "Standard", d, song).Id, state, song, null);
            }
        }
        Add(1, "The Moon", "", "ranked", "Expert", "Hard"); Add(2, "Moonlight", "", "ranked", "Expert"); Add(3, "Sun", "Full Moon", "ranked", "Expert"); Add(4, "Moon base", "", "unranked", "Expert"); Add(5, "100% _x", "", "ranked", "Expert");
        async Task<(string[] Maps, string[] Players)> Ask(string text)
        {
            var found = await App.Json(await bob.GetAsync("/api/suggest?text=" + Uri.EscapeDataString(text)));
            return ([.. found["maps"]!.AsArray().Select(m => (string)m!["song"]!["name"]!)], [.. found["players"]!.AsArray().Select(p => (string)p!["name"]!)]);
        }
        var moon = await Ask("moon");
        Assert.Equal(["Moonlight", "The Moon", "Sun"], moon.Maps);
        Assert.Equal(["Ann Moon"], moon.Players);
        Assert.Equal(["100% _x"], (await Ask("0% _")).Maps);
        Assert.Empty((await Ask("")).Maps);
        Assert.Empty((await Ask("'; DROP TABLE players")).Maps);
    }
}
