using System.Net;
using System.Text.Json.Nodes;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HighSaber.Tests;

/// <summary>HighSaber Rewind: a player's month.</summary>
public sealed class RewindTests
{
    sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 3, 5, 12, 0, 0, TimeSpan.Zero); }

    const string Other = "1111111111111111111111111111111111111111";
    static long At(int month, int day, int hour = 12) => new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    static int runs;

    static App Start() => new() { Extra = s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(new Clock())) };

    static async Task<HttpClient> Player(App app, string name, long id)
    {
        using var headset = await app.Headset(name);
        var browser = app.CreateClient(new() { AllowAutoRedirect = false });
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(id));
        return browser;
    }

    static long Map(Store store, string hash, string name, string mapper) => store.AddDifficulty(hash, "Standard", "Expert", new(hash, "1a", name, "Artist", mapper, "", 120, 60)).Id;

    static long Run(Store store, long player, long map, long at, double pp = 0, string ending = "", double seconds = 60, long played = 0)
    {
        long id = store.AddScore(new(player, map, "run" + Interlocked.Increment(ref runs), at, 1000, 1000, .9, pp, new(pp, 0, pp, 0, 0, 0), "", ending != "", 0, 0, 0, 0, 0, 10, false, "Quest 3", "", ending, 0, played))!.Value;
        store.SaveEffort(id, new(100, seconds));
        return id;
    }

    static async Task<JsonNode> Get(HttpClient who, string path) => await App.Json(await who.GetAsync(path));

    [Fact]
    public async Task A_month_counts_what_was_played_in_it_and_keeps_private_attempts_private()
    {
        using var app = Start();
        var me = await Player(app, "One", 1);
        using var stranger = app.CreateClient(new() { AllowAutoRedirect = false });
        var store = app.Services.GetRequiredService<Store>();
        long a = Map(store, Fixtures.Hash, "First", "Ann"), b = Map(store, Other, "Second", "Bob");
        store.SaveGenres(Fixtures.Hash, ["rock", "j-pop"], 1);
        Run(store, 1, a, At(1, 31, 23), 100);
        Run(store, 1, a, At(2, 1), 150, seconds: 120);
        Run(store, 1, b, At(2, 2), 80);
        // Played on the last day of the month, and sent here in the next
        Run(store, 1, b, At(3, 1), 90, played: At(2, 28));
        for (int i = 0; i < 4; i++) Run(store, 1, b, At(2, 3), ending: "failed", seconds: 30);
        Run(store, 1, a, At(3, 1, 0), 200);

        var months = await Get(me, "/api/players/1/rewind");
        Assert.Equal(["2026-02", "2026-01"], months["ready"]!.AsArray().Select(m => (string)m!["month"]!));
        Assert.Equal("2026-03", (string?)months["next"]!["month"]);

        var own = await Get(me, "/api/players/1/rewind/2026-02?zone=Asia/Tokyo");
        Assert.Equal((360, 60, 7, 3), ((double)own["seconds"]!, (double)own["secondsBefore"]!, (int)own["runs"]!, (int)own["finished"]!));
        Assert.Equal((28, 4, 3), (own["days"]!.AsArray().Count, (int)own["activeDays"]!, (int)own["streak"]!));
        Assert.Equal(360, (double)own["hours"]![21]!);
        Assert.True((bool)own["private"]!);
        Assert.Equal(("Second", 6), ((string?)own["again"]!["name"], (int)own["again"]!["runs"]!));
        Assert.Equal((2, 1), ((int)own["songCount"]!, (int)own["newSongs"]!));
        Assert.Equal(["J-pop", "Rock"], own["genres"]!.AsArray().Select(g => (string)g!["name"]!));
        Assert.Equal(60, (double)own["genres"]![0]!["seconds"]!);
        Assert.Equal(1 / 3d, (double)own["tagged"]!, 9);
        Assert.Equal((PpV1.PlayerTotal([100]), PpV1.PlayerTotal([150, 90])), ((double)own["pp"]!["before"]!, (double)own["pp"]!["after"]!));
        Assert.Equal((1, 2), ((int)own["pp"]!["newMaps"]!, (int)own["pp"]!["improved"]!));

        var theirs = await Get(stranger, "/api/players/1/rewind/2026-02");
        Assert.Equal((240, 3), ((double)theirs["seconds"]!, (int)theirs["runs"]!));
        Assert.False((bool)theirs["private"]!);
        Assert.Null(theirs["hours"]);
        Assert.Null(theirs["again"]);
        Assert.Null(theirs["replays"]!["by"]);
    }

    [Theory]
    [InlineData("2026-03"), InlineData("2026-04"), InlineData("2025-01"), InlineData("nonsense"), InlineData("2026-13")]
    public async Task There_is_none_for_a_month_that_goes_on_or_had_no_plays(string month)
    {
        using var app = Start();
        var me = await Player(app, "One", 1);
        var store = app.Services.GetRequiredService<Store>();
        Run(store, 1, Map(store, Other, "Song", "Ann"), At(3, 1));
        Assert.Equal(HttpStatusCode.NotFound, (await me.GetAsync("/api/players/1/rewind/" + month)).StatusCode);
    }

    [Fact]
    public async Task Attempts_that_made_room_keep_their_time()
    {
        using var app = Start();
        var me = await Player(app, "One", 1);
        var store = app.Services.GetRequiredService<Store>();
        long map = Map(store, Other, "Song", "Ann");
        for (int i = 0; i < 5; i++) Run(store, 1, map, At(2, 10), ending: "failed", seconds: 30);
        string before = (await Get(me, "/api/players/1/rewind/2026-02")).ToJsonString();
        foreach (long old in store.OldAttempts(1, map, 1)) { store.KeepTimeOf(old); store.DeleteScore(old); }
        Assert.Equal(before, (await Get(me, "/api/players/1/rewind/2026-02")).ToJsonString());
    }

    [Fact]
    public async Task Watching_replays_is_counted_by_month_and_only_the_viewer_sees_whose()
    {
        using var app = Start();
        var (one, two) = (await Player(app, "One", 1), await Player(app, "Two", 2));
        var store = app.Services.GetRequiredService<Store>();
        long map = Map(store, Other, "Song", "Ann"), mine = Run(store, 1, map, At(2, 5)), theirs = Run(store, 2, map, At(2, 5));
        var then = DateTimeOffset.FromUnixTimeSeconds(At(2, 6));
        store.CountWatch(theirs, 1, then); store.CountWatch(theirs, 1, then); store.CountWatch(mine, null, then); store.CountWatch(theirs, 1, then.AddMonths(1));
        Assert.Equal([(2, "Two", 2)], store.WatchedBy("2026-02", 1));
        Assert.Equal((1, 2), (store.WatchedIn("2026-02", 1), store.WatchedIn("2026-02", 2)));
        // An account that is gone takes its name away, not the count
        store.Leave(1); store.Erase(1);
        Assert.Empty(store.WatchedBy("2026-02", 1));
        Assert.Equal(2, store.WatchedIn("2026-02", 2));
        one.Dispose(); two.Dispose();
    }

    [Fact]
    public async Task A_link_shows_a_card()
    {
        using var app = Start();
        using var me = await Player(app, "One <b>", 1);
        using var reader = app.CreateClient(new() { AllowAutoRedirect = false });
        var store = app.Services.GetRequiredService<Store>();
        Run(store, 1, Map(store, Other, "Song", "Ann"), At(2, 5), 50, seconds: 600);
        string page = await reader.GetStringAsync("/rewind/1/2026-02");
        Assert.Contains("content=\"One &lt;b&gt;&#39;s February 2026 Rewind\"", page);
        Assert.Contains("10 minutes in songs, 1 finished maps, +50pp", page);
        Assert.Equal("/#/rewind/1/2026-03", (await reader.GetAsync("/rewind/1/2026-03")).Headers.Location?.ToString());
    }

    sealed class Answer(string json) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    [Fact]
    public async Task Tags_come_for_many_maps_at_once_or_for_one()
    {
        var many = new Answer($$"""{"{{Fixtures.Hash}}":{"tags":["rock","tech"]},"{{Other}}":null}""");
        var tags = await new BeatSaverSource(new(many), "").GetTagsAsync([Fixtures.Hash.ToUpperInvariant(), Other, "OneSaber"], default);
        Assert.Equal(["rock", "tech"], tags![Fixtures.Hash]);
        Assert.False(tags.ContainsKey(Other));
        Assert.EndsWith($"/maps/hash/{Fixtures.Hash},{Other}", many.Asked.Single());
        Assert.Equal(["pop"], (await new BeatSaverSource(new(new Answer("""{"id":"1a","tags":["pop"]}""")), "").GetTagsAsync([Other], default))![Other]);
    }

    sealed class Tagged : IMapSource
    {
        public List<int> Asked { get; } = [];
        public Task<SongInfo?> GetSongAsync(string hash, CancellationToken cancel) => Task.FromResult<SongInfo?>(null);
        public Task<string?> GetFolderAsync(string hash, CancellationToken cancel) => Task.FromResult<string?>(null);
        public Task<Dictionary<string, string[]>?> GetTagsAsync(IReadOnlyCollection<string> hashes, CancellationToken cancel) { Asked.Add(hashes.Count); return Task.FromResult<Dictionary<string, string[]>?>(new() { [Other] = ["metal", "tech"] }); }
    }

    [Fact]
    public async Task Genres_are_asked_for_once_and_again_after_two_months()
    {
        using var app = Start();
        using var me = await Player(app, "One", 1);
        var store = app.Services.GetRequiredService<Store>();
        Run(store, 1, Map(store, Other, "Song", "Ann"), At(2, 5));
        Run(store, 1, Map(store, "ExpertSong", "Game song", ""), At(2, 5));
        for (int i = 0; i < GenreFinder.Together; i++) Run(store, 1, Map(store, i.ToString("x40"), "Song", "Ann"), At(1, 5));
        var source = new Tagged();
        var finder = new GenreFinder(store, source, new Clock(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GenreFinder>.Instance);
        Assert.True(await finder.FindAsync(default));
        Assert.False(await finder.FindAsync(default));
        Assert.False(await finder.FindAsync(default));
        Assert.Equal([50, 1], source.Asked);
        // How a map plays is no genre
        Assert.Equal(["metal"], store.GenresOf([Other])[Other]);
        Assert.Empty(store.WithoutGenres(new Clock().GetUtcNow().ToUnixTimeSeconds(), 100));
        Assert.Single(store.WithoutGenres(new Clock().GetUtcNow().ToUnixTimeSeconds() + 1, 1));
        Assert.Contains(("Beat Saber's own songs", 60d), (await Get(me, "/api/players/1/rewind/2026-02"))["genres"]!.AsArray().Select(g => ((string)g!["name"]!, (double)g["seconds"]!)));
    }
}
