using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Community;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HighSaber.Tests;

/// <summary>The rules for ranked maps, and what events give.</summary>
public sealed class RuleTests : IDisposable
{
    static readonly DateTimeOffset MadeFrom = new(2021, 4, 1, 0, 0, 0, TimeSpan.Zero), New = MadeFrom.AddDays(1);
    readonly string root = Directory.CreateTempSubdirectory("rules").FullName;
    public void Dispose() => Directory.Delete(root, true);

    /// <summary>A minute of notes for both hands at 120 bpm, a song of 65 seconds and a cover, then changed.</summary>
    string Map(Action<JsonObject>? change = null, Action<JsonObject>? info = null, double song = 65)
    {
        string folder = Fixtures.WriteMap(Path.Combine(root, Guid.NewGuid().ToString("N"))), file = Path.Combine(folder, "Expert.dat"), about = Path.Combine(folder, "Info.dat");
        var map = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        map["colorNotes"] = new JsonArray([.. Enumerable.Range(0, 120).Select(i => Note(4 + i, 1 + i % 2, 0, i % 2, i / 2 % 2))]);
        map["basicBeatmapEvents"] = new JsonArray([.. Enumerable.Range(0, 140).Select(i => (JsonNode)new JsonObject { ["b"] = i, ["et"] = 1, ["i"] = 3, ["f"] = 1 })]);
        change?.Invoke(map);
        File.WriteAllText(file, map.ToJsonString());
        var what = JsonNode.Parse(File.ReadAllText(about))!.AsObject();
        info?.Invoke(what);
        File.WriteAllText(about, what.ToJsonString());
        File.WriteAllBytes(Path.Combine(folder, "song.egg"), Song(song));
        File.WriteAllBytes(Path.Combine(folder, "cover.png"), Cover(256));
        return folder;
    }

    static JsonNode Note(double beat, int x, int y, int color, int way) => new JsonObject { ["b"] = beat, ["x"] = x, ["y"] = y, ["c"] = color, ["d"] = way, ["a"] = 0 };

    /// <summary>The first and the last page of an Ogg Vorbis file, as far as its length needs them.</summary>
    static byte[] Song(double seconds)
    {
        var file = new byte[200];
        "OggS"u8.CopyTo(file);
        "\u0001vorbis"u8.CopyTo(file.AsSpan(28));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(40), 48000);
        "OggS"u8.CopyTo(file.AsSpan(100));
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(106), (long)(seconds * 48000));
        return file;
    }

    static byte[] Cover(int size)
    {
        var file = new byte[24];
        ((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']).CopyTo(file);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(16), size);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(20), size);
        return file;
    }

    static RuleReport Check(string folder, DateTimeOffset? made = null) => RankingRules.Check(folder, "Standard", "Expert", made ?? New, MadeFrom)!;
    static void Add(JsonObject map, string list, params JsonNode[] things) { foreach (var thing in things) map[list]!.AsArray().Add(thing); }
    static JsonNode Wall(double beat, double length, int x, int y, int w, int h) => new JsonObject { ["b"] = beat, ["d"] = length, ["x"] = x, ["y"] = y, ["w"] = w, ["h"] = h };
    static JsonNode Chain(double beat, int links, double end) => new JsonObject { ["b"] = beat, ["tb"] = end, ["x"] = 1, ["y"] = 2, ["tx"] = 1, ["ty"] = 0, ["c"] = 0, ["d"] = 1, ["sc"] = links, ["s"] = 1 };

    [Fact]
    public void A_plain_map_follows_the_rules()
    {
        Assert.Empty(Check(Map()).Findings);
        Assert.Null(RankingRules.Check(Map(), "Standard", "Easy", New, MadeFrom));
    }

    [Fact]
    public void Maps_from_before_april_2021_are_too_old()
    {
        Assert.Equal("age", Assert.Single(Check(Map(), MadeFrom.AddSeconds(-1)).Findings).Rule);
        Assert.False(Check(Map(), MadeFrom).Breaks);
        var unknown = RankingRules.Check(Map(), "Standard", "Expert", null, MadeFrom)!;
        Assert.Equal(("age", "look"), (unknown.Findings[0].Rule, unknown.Findings[0].Level));
    }

    [Theory]
    // Lanes and rows of two notes of one color, their way (1 down, 2 left, 5 up right, 8 any), and whether that is a double
    [InlineData(0, 0, 1, 0, 1, 1, true)]
    [InlineData(0, 0, 3, 0, 1, 1, true)]
    [InlineData(0, 0, 2, 1, 1, 1, true)]
    [InlineData(0, 0, 0, 1, 2, 2, true)]
    [InlineData(0, 1, 1, 0, 5, 5, true)]
    [InlineData(0, 0, 0, 1, 1, 1, false)]
    [InlineData(0, 0, 1, 0, 2, 2, false)]
    [InlineData(0, 0, 1, 1, 5, 5, false)]
    [InlineData(0, 0, 1, 2, 1, 1, false)]
    [InlineData(0, 0, 1, 0, 8, 8, false)]
    [InlineData(0, 0, 1, 0, 1, 8, false)]
    public void Two_notes_of_one_color_must_lie_along_the_swing(int x, int y, int x2, int y2, int way, int way2, bool isDouble)
    {
        var report = Check(Map(m => Add(m, "colorNotes", Note(30.5, x, y, 0, way), Note(30.5, x2, y2, 0, way2))));
        Assert.Equal(isDouble, report.Breaks);
        if (isDouble) Assert.Equal(("doubles", 15.25), (report.Findings[0].Rule, report.Findings[0].At[0]));
        // One for each hand is no double
        Assert.False(Check(Map(m => Add(m, "colorNotes", Note(30.5, x, y, 0, way), Note(30.5, x2, y2, 1, way2)))).Breaks);
    }

    [Theory]
    // The last note is at 61.5 seconds
    [InlineData(62.2, "breaks")]
    [InlineData(62.25, "look")]
    [InlineData(62.75, "look")]
    [InlineData(63, null)]
    [InlineData(63.38, null)]
    [InlineData(65, null)]
    public void The_song_goes_on_for_three_quarters_of_a_second_after_the_last_note_and_one_and_a_half_is_better(double song, string? level)
    {
        var padding = Check(Map(song: song)).Findings.Where(f => f.Rule == "padding").ToList();
        Assert.Equal(level, padding.SingleOrDefault()?.Level);
        if (song == 62.75) Assert.Equal("The song ends 1.25 seconds after the last note. 1.5 or more is better.", padding[0].Text);
        Assert.Equal(level == "breaks", Check(Map(song: song)).Breaks);
    }

    [Fact]
    public void Chains_without_links_are_allowed()
    {
        foreach (int links in new[] { 0, 1 })
            Assert.DoesNotContain(Check(Map(m => Add(m, "burstSliders", Chain(50, links, 50.1)))).Findings, f => f.Rule == "chains");
        // The other rules for chains still count
        Assert.Contains(Check(Map(m => Add(m, "burstSliders", Chain(5, 1, 5.1)))).Findings, f => f.Rule == "chains" && f.Level == "breaks");
    }

    /// <summary>The map with no notes between beats 60 and 70 (30 to 35 seconds), and these walls and chains.</summary>
    string Break(JsonNode[] walls, params JsonNode[] chains) => Map(m =>
    {
        m["colorNotes"] = new JsonArray([.. m["colorNotes"]!.AsArray().Where(n => n!["b"]!.GetValue<double>() is <= 60 or >= 70).Select(n => n!.DeepClone())]);
        Add(m, "obstacles", walls);
        Add(m, "burstSliders", chains);
    });

    [Fact]
    public void Walls_where_there_are_no_notes_to_play_are_scenery()
    {
        // Both middle lanes blocked, no width, no length and no height, all in the break
        Assert.DoesNotContain(Check(Break([Wall(62, 4, 1, 0, 2, 5), Wall(64, 0, 0, 0, 1, 5), Wall(64, 2, 0, 0, 0, 5), Wall(65, 2, 3, 0, 1, 0)])).Findings, f => f.Rule == "walls");
        // Two walls that only block both middle lanes together, in the break
        Assert.DoesNotContain(Check(Break([Wall(62, 4, 1, 0, 1, 5), Wall(63, 2, 2, 0, 1, 5)])).Findings, f => f.Rule == "walls");
    }

    [Fact]
    public void Walls_still_break_the_rules_where_notes_or_chains_fall_in_their_time()
    {
        void Breaks(string text, JsonNode[] walls, params JsonNode[] chains)
        {
            var found = Assert.Single(Check(Break(walls, chains)).Findings, f => f.Rule == "walls");
            Assert.Equal(("breaks", text), (found.Level, found.Text));
        }
        const string Middle = "Walls block both middle lanes while there are notes to play.", Size = "Walls have no width, height or length while there are notes to play.";
        // From the break into the note at beat 70
        Breaks(Middle, [Wall(68, 3, 1, 0, 2, 5)]);
        // Only the time that both walls block together counts: here it reaches the note at beat 70
        Breaks(Middle, [Wall(62, 9, 1, 0, 1, 5), Wall(69, 2, 2, 0, 1, 5)]);
        Breaks(Size, [Wall(64, 8, 0, 0, 0, 5)]);
        // A zero-length wall on a note
        Breaks(Size, [Wall(70, 0, 0, 0, 1, 5)]);
        // A chain in the break is something to play too
        Breaks(Middle, [Wall(62, 4, 1, 0, 2, 5)], Chain(63, 4, 63.5));
        Breaks(Size, [Wall(63, 0, 0, 0, 1, 5)], Chain(62.5, 4, 63.5));
        // Two walls that each reach a note, but that block the middle lanes together only in the break
        Assert.DoesNotContain(Check(Break([Wall(58, 8, 1, 0, 1, 5), Wall(64, 8, 2, 0, 1, 5)])).Findings, f => f.Rule == "walls");
    }

    [Fact]
    public void Each_broken_rule_is_named()
    {
        void Breaks(string rule, Action<JsonObject>? change = null, Action<JsonObject>? info = null, double song = 65) =>
            Assert.Contains(Check(Map(change, info, song)).Findings, f => f.Rule == rule && f.Level == "breaks");
        Breaks("length", m => { while (m["colorNotes"]!.AsArray().Count > 80) m["colorNotes"]!.AsArray().RemoveAt(80); });
        Breaks("padding", m => Add(m, "colorNotes", Note(2, 0, 0, 0, 1)));
        Breaks("padding", song: 62.2);
        Breaks("outside", m => Add(m, "bombNotes", new JsonObject { ["b"] = 140, ["x"] = 0, ["y"] = 0 }));
        Breaks("overlap", m => Add(m, "colorNotes", Note(30.02, 1, 0, 1, 1)));
        Breaks("overlap", m => Add(m, "obstacles", Wall(29.5, 2, 1, 0, 1, 5)));
        Breaks("walls", m => Add(m, "obstacles", Wall(30.2, 1, 1, 0, 2, 5)));
        Breaks("walls", m => Add(m, "obstacles", Wall(30, 0, 0, 0, 1, 5)));
        Breaks("walls", m => Add(m, "obstacles", Wall(30, 0.01, 0, 0, 1, 5)));
        Breaks("chains", m => Add(m, "burstSliders", Chain(5, 4, 5.1)));
        Breaks("chains", m => Add(m, "burstSliders", Chain(50, 4, 49.9)));
        Breaks("settings", info: i => i["_songTimeOffset"] = 0.1);
        // A wall to duck under, one at the side with bombs in it, a chain, and a thin wall after another one
        Assert.False(Check(Map(m =>
        {
            Add(m, "obstacles", Wall(30.2, 0.5, 0, 2, 4, 3), Wall(40, 2, 0, 0, 1, 5), Wall(42.1, 0.01, 0, 0, 1, 5));
            Add(m, "bombNotes", new JsonObject { ["b"] = 41, ["x"] = 0, ["y"] = 0 });
            Add(m, "burstSliders", Chain(50, 4, 50.1));
        })).Breaks);
    }

    [Fact]
    public void Fake_and_vanishing_noodle_notes_are_allowed()
    {
        static void Noodle(JsonObject info) => info["_difficultyBeatmapSets"]![0]!["_difficultyBeatmaps"]![0]!["_customData"] = new JsonObject { ["_requirements"] = new JsonArray("Noodle Extensions") };
        static JsonNode Extra(int x, JsonObject custom) { var note = Note(30.5, x, 0, 0, 1); note["customData"] = custom; return note; }
        // Fake notes have a list of their own, and what can't be hit is no double
        Assert.False(Check(Map(m => { Add(m, "colorNotes", Note(30.5, 0, 0, 0, 1), Extra(1, new() { ["uninteractable"] = true })); m["customData"] = new JsonObject { ["fakeColorNotes"] = new JsonArray(Note(30.5, 2, 0, 0, 1)) }; }, Noodle)).Breaks);
        Assert.True(Check(Map(m => Add(m, "colorNotes", Note(30.5, 0, 0, 0, 1), Note(30.5, 1, 0, 0, 1)), Noodle)).Breaks);
    }

    sealed class Links : IBatchSource
    {
        public Task<List<BatchMap>> GetAsync(int first, int last, CancellationToken cancel) => Task.FromResult(new List<BatchMap>());
        public Task<List<BatchMap>> GetLinkedAsync(string link, CancellationToken cancel) => Task.FromResult<List<BatchMap>>([new(BeatLeaderBatches.Linked, new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), "Standard", "Expert")]);
        public Task<List<BatchMap>> GetMapAsync(string hash, CancellationToken cancel) => GetLinkedAsync("", cancel);
    }

    [Theory]
    [InlineData("2000-01-01", true)]
    [InlineData("2999-01-01", false)]
    public async Task From_their_day_on_a_map_that_breaks_the_rules_is_not_ranked(string from, bool inForce)
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new Links())) };
        app.Settings["Ranking:RulesFrom"] = from;
        string file = Path.Combine((await app.Source.GetFolderAsync(Fixtures.Hash, default))!, "Expert.dat");
        var map = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        Add(map, "colorNotes", Note(3, 0, 0, 0, 1), Note(3, 1, 0, 0, 1));
        await File.WriteAllTextAsync(file, map.ToJsonString());
        using var headset = await app.Headset("One");
        var store = app.Services.GetRequiredService<Store>();
        var owner = app.CreateClient();
        owner.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(1));
        (await owner.PostAsJsonAsync("/api/requests", new { link = "https://beatsaver.com/maps/1a" })).EnsureSuccessStatusCode();
        string state = inForce ? "declined" : "open";
        async Task<JsonArray> Rows() => (await App.Json(await owner.GetAsync("/api/requests/all")))[state]!.AsArray();
        for (int i = 0; i < 400 && (await Rows() is not { Count: 1 } rows || rows[0]!["difficulties"]![0]!["check"] == null); i++) await Task.Delay(50);
        Assert.Contains((await Rows())[0]!["difficulties"]![0]!["check"]!["findings"]!.AsArray(), f => (string?)f!["rule"] == "doubles" && (string?)f["level"] == "breaks");
        var answer = await owner.PostAsJsonAsync("/api/requests/" + Fixtures.Hash, new { approve = true, from = state });
        Assert.Equal(inForce ? HttpStatusCode.Conflict : HttpStatusCode.OK, answer.StatusCode);

        // The owner ranks maps by opening them, but not past the rules
        var board = await App.Json(await headset.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
        for (int i = 0; i < 400 && (string?)board["map"]!["state"] == "pending"; i++) { await Task.Delay(50); board = await App.Json(await headset.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")); }
        Assert.Equal((inForce ? "unranked" : "ranked", inForce), ((string?)board["map"]!["state"], board["broken"] != null));
        Assert.Equal(inForce, (bool)(await App.Json(await owner.GetAsync("/api/rules")))["inForce"]!);
    }

    [Fact]
    public async Task The_owner_counts_as_three_rank_admin_overrule_votes()
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new Links())) };
        app.Settings["Ranking:RulesFrom"] = "2000-01-01";
        string file = Path.Combine((await app.Source.GetFolderAsync(Fixtures.Hash, default))!, "Expert.dat");
        var map = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        Add(map, "colorNotes", Note(3, 0, 0, 0, 1), Note(3, 1, 0, 0, 1));
        await File.WriteAllTextAsync(file, map.ToJsonString());
        foreach (string name in new[] { "One", "Two", "Three", "Four" }) using (await app.Headset(name)) { }
        var store = app.Services.GetRequiredService<Store>();
        HttpClient Browser(long id) { var client = app.CreateClient(); client.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(id)); return client; }
        var (owner, second, third, player) = (Browser(1), Browser(2), Browser(3), Browser(4));
        foreach (long id in new long[] { 2, 3 }) (await owner.PutAsJsonAsync($"/api/players/{id}/roles", new { admin = false, ranker = true })).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync("/api/requests", new { link = "https://beatsaver.com/maps/1a" })).EnsureSuccessStatusCode();
        async Task<JsonArray> Rows(string state) => (await App.Json(await owner.GetAsync("/api/requests/all")))[state]!.AsArray();
        for (int i = 0; i < 400 && (await Rows("declined")).Count == 0; i++) await Task.Delay(50);
        Assert.Single(await Rows("declined"));
        Task<HttpResponseMessage> Overrule(HttpClient who) => who.PostAsync($"/api/requests/{Fixtures.Hash}/overrule", null);

        Assert.Equal(HttpStatusCode.NotFound, (await Overrule(player)).StatusCode);
        Assert.Equal(3, (int)(await App.Json(await Overrule(owner)))["votes"]!);
        Assert.Equal((1, 0), ((await Rows("open")).Count, (await Rows("declined")).Count));
        // The owner counts once as three weighted votes.
        Assert.Equal(3, (int)(await App.Json(await Overrule(owner)))["votes"]!);
        Assert.Equal(4, (int)(await App.Json(await Overrule(second)))["votes"]!);
        Assert.Equal(5, (int)(await App.Json(await Overrule(third)))["votes"]!);
        // It waits for an answer again, and the checker leaves it there
        await Task.Delay(1500);
        Assert.Single(await Rows("open"));
        Assert.Equal(3, (await App.Json(await owner.GetAsync("/api/requests/all")))["overrules"]![Fixtures.Hash]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsJsonAsync("/api/requests/" + Fixtures.Hash, new { approve = true, from = "open" })).StatusCode);
        Assert.True(app.Services.GetRequiredService<RuleService>().IsOverruled(Fixtures.Hash));
        Assert.Null(app.Services.GetRequiredService<RuleService>().Broken(store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60))));
    }

    [Theory]
    [InlineData("2000-01-01", true, false, "ranked")]
    [InlineData("2000-01-01", true, true, "unranked")]
    [InlineData("2999-01-01", false, true, "unranked")]
    public async Task What_is_ranked_stays_unless_the_owner_removes_it(string from, bool breaks, bool removed, string state)
    {
        using var app = new App();
        app.Settings["Ranking:RulesFrom"] = from;
        app.Settings["Ranking:Unranked"] = Path.Combine(root, "unranked.json");
        await File.WriteAllTextAsync(app.Settings["Ranking:Unranked"], removed ? JsonSerializer.Serialize(new[] { new { hash = Fixtures.Hash, mode = "Standard", difficulty = "Expert" } }) : "[]");
        string file = Path.Combine((await app.Source.GetFolderAsync(Fixtures.Hash, default))!, "Expert.dat");
        var map = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        // The test map has no song, so its end can't be checked
        if (breaks) Add(map, "colorNotes", Note(3, 0, 0, 0, 1), Note(3, 1, 0, 0, 1));
        await File.WriteAllTextAsync(file, map.ToJsonString());
        // Ranked before the server knew any rules
        Directory.CreateDirectory(app.Data);
        var before = new Store(Path.Combine(app.Data, "highsaber.db"));
        long id = before.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true).Id;
        var rated = new MapRater(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).Rate((await app.Source.GetFolderAsync(Fixtures.Hash, default))!, "Standard", "Expert");
        before.SetRating(id, "ranked", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), rated);
        var store = app.Services.GetRequiredService<Store>();
        for (int i = 0; i < 200 && store.GetDifficulty(id)!.State != state; i++) await Task.Delay(50);
        // Long enough for the ranking to look at everything once
        await Task.Delay(1000);
        Assert.Equal(state, store.GetDifficulty(id)!.State);
        Assert.True(store.GetDifficulty(id)!.Stars > 0);
        // Opening its page doesn't bring it back
        using var headset = await app.Headset("Owner");
        var board = await App.Json(await headset.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
        Assert.Equal((state, state == "unranked"), ((string?)board["map"]!["state"], board["broken"] != null));
    }

    [Theory]
    [InlineData("2000-01-01", 29, false)]
    [InlineData("2000-01-01", 30, true)]
    [InlineData("2000-01-01", null, false)]
    [InlineData("2999-01-01", 0, true)]
    public async Task A_new_map_needs_30_likes_and_can_be_asked_for_again_once_it_has_them(string from, int? likes, bool enough)
    {
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IBatchSource>(new Links())) };
        app.Settings["Ranking:RulesFrom"] = from;
        app.Source.Likes = likes;
        using var headset = await app.Headset("One");
        var store = app.Services.GetRequiredService<Store>();
        var ranking = app.Services.GetRequiredService<HighSaber.Server.Scores.RankingService>();
        var owner = app.CreateClient();
        owner.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(1));
        Task<HttpResponseMessage> Ask() => owner.PostAsJsonAsync("/api/requests", new { link = "https://beatsaver.com/maps/1a" });
        Task<Difficulty> Rate() => ranking.EnsureRatedAsync(store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60)), default);

        var answer = await Ask();
        Assert.Equal(enough ? HttpStatusCode.OK : HttpStatusCode.Conflict, answer.StatusCode);
        if (likes == 29) Assert.Contains("29 likes on BeatSaver. It needs more than 29", await answer.Content.ReadAsStringAsync());
        // Also when it comes in another way
        Assert.Equal(enough ? "ranked" : "unrequested", (await Rate()).State);
        app.Source.Likes = 30;
        if (!enough) Assert.Equal(HttpStatusCode.OK, (await Ask()).StatusCode);
        Assert.Equal("ranked", (await Rate()).State);
        // Losing likes doesn't take it off the ranking
        app.Source.Likes = 3;
        Assert.Equal("ranked", (await ranking.EnsureRatedAsync(store.FindDifficulty(Fixtures.Hash, "Standard", "Expert")!, default, true)).State);
    }

    [Fact]
    public void A_ranked_map_shows_no_verdict_before_it_leaves()
    {
        using var app = new App();
        app.Settings["Ranking:RulesFrom"] = "2000-01-01";
        var rules = app.Services.GetRequiredService<RuleService>();
        app.Services.GetRequiredService<Store>().SaveCheck(Fixtures.Hash, "Standard", "Expert", new(RankingRules.Version, [new("length", "breaks", "", 0, [])]));
        var map = new Difficulty(1, Fixtures.Hash, "Standard", "Expert", "ranked", 0, 0, 0, 0, new(), 0, new(Fixtures.Hash, "", "", "", "", "", 0, 0));
        Assert.Null(rules.Broken(map));
        Assert.NotNull(rules.Broken(map with { State = "unranked" }));
    }

    sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    [Fact]
    public async Task Events_take_scores_for_31_days_then_give_awards_that_stay()
    {
        string file = Path.Combine(root, "events.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new[] { new { id = "test", name = "Test", about = "", starts = DateTime.Now.AddHours(-1), maps = new[] { new { hash = Fixtures.Hash, mode = "Standard", difficulty = "Expert" } } } }));
        var clock = new Clock();
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock)) };
        app.Settings["Events"] = file;
        var store = app.Services.GetRequiredService<Store>();
        store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), true);
        // Six players, each with one more miss than the one before
        for (int i = 0; i < 6; i++)
        {
            using var headset = await app.Headset("Player " + i);
            int misses = i, stamp = i + 1;
            (await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(result: n => n < misses ? ReplayDecoder.NoteEventType.miss : ReplayDecoder.NoteEventType.good, change: r => r.info.timestamp = stamp.ToString()))))).EnsureSuccessStatusCode();
        }
        using var anyone = app.CreateClient();
        async Task<JsonArray> Awards(long player) => (await App.Json(await anyone.GetAsync("/api/players/" + player)))["awards"]!.AsArray();
        async Task<JsonNode> Event() => await App.Json(await anyone.GetAsync("/api/events/test"));
        Assert.Equal(("test", null), ((string?)Assert.Single(await Awards(1))!["event"], (int?)(await Awards(1))[0]!["rank"]));
        clock.Ahead = TimeSpan.FromDays(30.9);
        Assert.Equal("on", (string?)(await Event())["event"]!["state"]);
        clock.Ahead = TimeSpan.FromDays(31);
        var before = await Event();
        Assert.Equal("over", (string?)before["event"]!["state"]);
        Assert.Equal((1, 5, null), ((int?)(await Awards(1))[0]!["rank"], (int?)(await Awards(5))[0]!["rank"], (int?)(await Awards(6))[0]!["rank"]));

        // A later change of pp leaves the places alone, a ban for good doesn't
        foreach (var score in store.ScoresOf(1)) store.Rescore(score.Id, score.BaseScore, new(0, 0, 0, 0), Validity.Counts);
        Assert.Equal(before["ranking"]!.ToJsonString(), (await Event())["ranking"]!.ToJsonString());
        store.SetBan(1, 0, "", 2);
        Assert.Equal((5, 1), ((await Event())["ranking"]!.AsArray().Count, (int?)(await Awards(2))[0]!["rank"]));
    }

    [Fact]
    public void Better_tech_ends_as_January_ends()
    {
        using var app = new App();
        var events = app.Services.GetRequiredService<Events>();
        var (starts, ends) = events.TimeOf(events.Find("better-tech")!);
        Assert.Equal(events.Seconds(new DateTime(2026, 12, 29, 20, 0, 0)), starts);
        Assert.Equal(events.Seconds(new DateTime(2027, 1, 31)), ends);
    }
}
