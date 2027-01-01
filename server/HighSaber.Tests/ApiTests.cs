using Microsoft.Extensions.DependencyInjection;
using HighSaber.Server;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using HighSaber.Server.Bsrp;
using ReplayDecoder;

namespace HighSaber.Tests;

public class ApiTests
{
    static Task<HttpResponseMessage> Send(HttpClient client, byte[] file) => client.PostAsync("/api/scores", new ByteArrayContent(file));

    [Fact]
    public async Task Scripts_have_an_address_of_their_version()
    {
        using var app = new App();
        var anyone = app.CreateClient();
        string version = (await anyone.GetAsync("/api/events")).Headers.GetValues(SiteFiles.Header).Single();
        foreach (string page in (string[])["/", "/index.html"])
        {
            string text = await anyone.GetStringAsync(page);
            Assert.Contains($"src=\"/v/{version}/app.js\"", text);
            Assert.Contains($"href=\"/v/{version}/style.css\"", text);
        }
        string viewer = await anyone.GetStringAsync("/hyperviewer/index.html?score=1");
        Assert.Contains($"src=\"/v/{version}/hyperviewer/viewer.js\"", viewer);
        Assert.Contains($"href=\"/v/{version}/hyperviewer/viewer.css\"", viewer);
        foreach (string file in (string[])["app.js", "hyperviewer/viewer.js", "replay.js", "vendor/saira.woff2"])
            Assert.Equal(await anyone.GetByteArrayAsync("/" + file), await anyone.GetByteArrayAsync($"/v/{version}/{file}"));
        Assert.True((await anyone.GetAsync($"/v/{version}/app.js")).Headers.CacheControl!.NoCache);
        // A page that is older gets today's file, but nobody may keep it as the old one
        var old = await anyone.GetAsync("/v/000000000000/app.js");
        Assert.Equal((HttpStatusCode.OK, true), (old.StatusCode, old.Headers.CacheControl!.NoStore));
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/v/{version}/none.js")).StatusCode);
    }

    [Fact]
    public async Task A_run_is_ranked_and_can_be_watched()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var bob = await app.Headset("<b>Bob</b>");
        var first = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay(result: i => i == 50 ? NoteEventType.miss : NoteEventType.good))));
        Assert.Equal(("ranked", 1, 1), ((string?)first["state"], (int)first["misses"]!, (int)first["rank"]!));
        Assert.True((double)first["pp"]! > 0);
        var second = await App.Json(await Send(bob, Fixtures.Bsrp(Fixtures.Replay())));
        Assert.True((bool)second["fullCombo"]!);
        Assert.Equal(1, (int)second["rank"]!);

        var board = await App.Json(await ann.GetAsync($"/api/leaderboard/{Fixtures.Hash.ToUpperInvariant()}/Standard/Expert"));
        Assert.Equal(["<b>Bob</b>", "Ann"], board["scores"]!.AsArray().Select(s => (string?)s!["playerName"]));
        Assert.Equal(2, (int)board["mine"]!["rank"]!);
        Assert.Equal("Test", (string?)board["map"]!["song"]!["name"]);

        long id = (long)first["id"]!;
        var scene = await App.Json(await ann.GetAsync($"/api/scores/{id}/scene"));
        Assert.True((bool)scene["lights"]!["chroma"]!);
        // What a run with each accuracy is worth, in tenths of a percent
        var pp = scene["pp"]!.AsArray();
        int at = (int)Math.Floor((double)first["accuracy"]! * 1000);
        Assert.Equal(1001, pp.Count);
        // The larger networks are for players with much pp: in a replay whoever played, in a preview whoever watches
        async Task<bool> Plus(HttpClient who, string path) => (bool)(await App.Json(await who.GetAsync(path)))["plus"]!;
        Assert.False(await Plus(bob, $"/api/scores/{id}/scene"));
        app.Services.GetRequiredService<HighSaber.Server.Data.Store>().PlusFrom = (double)first["pp"]!;
        Assert.True(await Plus(bob, $"/api/scores/{id}/scene"));
        Assert.False(await Plus(app.CreateClient(), "/api/plus"));
        Assert.InRange((double)first["pp"]!, (double)pp[at]! - .01, (double)pp[Math.Min(1000, at + 1)]! + .01);
        var stored = BsrpFile.Read(await ann.GetByteArrayAsync($"/api/scores/{id}/replay.bsrp"));
        Assert.Equal(["BSOR", "LGHT", "MAPO"], stored.SectionIds);
        Assert.Equal(stored["BSOR"], await ann.GetByteArrayAsync($"/api/scores/{id}/replay.bsor"));
        // The browser gets it as it is on the disk, and undoes the rest
        foreach (string encoding in new[] { "br", "identity" })
        {
            var ask = new HttpRequestMessage(HttpMethod.Get, $"/api/scores/{id}/replay.packed");
            ask.Headers.Add("Accept-Encoding", encoding);
            var packed = await ann.SendAsync(ask);
            Assert.Equal("split", packed.Headers.GetValues("X-Replay-Layout").Single());
            Assert.Equal(encoding == "br" ? ["br"] : [], packed.Content.Headers.ContentEncoding);
            Stream body = await packed.Content.ReadAsStreamAsync();
            using var plain = new MemoryStream();
            await (encoding == "br" ? new System.IO.Compression.BrotliStream(body, System.IO.Compression.CompressionMode.Decompress) : body).CopyToAsync(plain);
            Assert.Equal(stored["BSOR"], BsrpFile.Join(plain.ToArray()));
        }
        var players = await App.Json(await ann.GetAsync("/api/players"));
        Assert.Equal([1, 2], players.AsArray().Select(p => (int)p!["rank"]!));
    }

    [Fact]
    public async Task The_pp_shown_during_a_run_is_the_pp_it_gets()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        string map = $"/api/pp/{Fixtures.Hash}/Standard/Expert";
        var score = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay(result: i => i % 9 == 5 ? NoteEventType.miss : NoteEventType.good))));
        double at = (double)score["accuracy"]! * 1000;
        async Task<double[]> Curve(string modifiers) => [.. (await App.Json(await ann.GetAsync(map + "?modifiers=" + modifiers)))["pp"]!.AsArray().Select(p => (double)p!)];
        var pp = await Curve("");
        Assert.Equal(1001, pp.Length);
        int below = Math.Min((int)at, 999);
        Assert.Equal((double)score["pp"]!, pp[below] + (pp[below + 1] - pp[below]) * (at - below), 0.5);
        var saved = await Curve("NF");
        Assert.All(saved.Zip(pp), p => Assert.Equal(p.Second * 0.1, p.First, 0.001));
        Assert.True((await Curve("SS"))[950] < pp[950]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync(map)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync("/api/pp/nothash/Standard/Expert")).StatusCode);
    }

    [Fact]
    public async Task The_stars_follow_the_modifiers()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        await Send(ann, Fixtures.Bsrp(Fixtures.Replay()));
        var map = (await App.Json(await ann.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))["map"]!;
        async Task<(double Stars, double Pp)> With(string modifiers)
        {
            var found = await App.Json(await ann.GetAsync($"/api/pp/{Fixtures.Hash}/Standard/Expert?modifiers={modifiers}"));
            return ((double)found["rating"]!["stars"]!, (double)found["pp"]![960]!);
        }
        var plain = await With("");
        Assert.Equal((double)map["ratings"]!["none"]!["stars"]!, plain.Stars, 0.001);
        // A speed has ratings of its own
        foreach (string speed in new[] { "SS", "FS", "SF" }) Assert.Equal((double)map["ratings"]![speed]!["stars"]!, (await With(speed)).Stars, 0.001);
        Assert.True((await With("SS")).Stars < plain.Stars && plain.Stars < (await With("FS")).Stars && (await With("FS")).Stars < (await With("SF")).Stars);
        // What hides the notes adds as many stars as pp, also on top of a speed
        foreach (string hard in new[] { "DA", "GN", "PM", "SA" })
        {
            Assert.Equal(1 + (double)map["modifiers"]![hard]!, (await With(hard)).Stars / plain.Stars, 0.001);
            Assert.True((await With("SF," + hard)).Stars > (await With("SF")).Stars);
        }
        var (stars, pp) = await With("DA");
        Assert.Equal(pp / plain.Pp, stars / plain.Stars, 0.001);
        Assert.True((await With("NO")).Stars < plain.Stars);
        // These change nothing about the map
        foreach (string same in new[] { "IF", "BE", "NF" }) Assert.Equal(plain.Stars, (await With(same)).Stars, 0.001);
    }

    [Fact]
    public async Task Only_a_run_with_more_pp_is_worth_sending()
    {
        using var app = new App();
        HttpClient ann = await app.Headset("Ann"), bob = await app.Headset("Bob");
        string map = $"/api/worth/{Fixtures.Hash.ToUpperInvariant()}/Standard/Expert";
        async Task<bool> Worth(HttpClient who, int score, string more = "") => (bool)(await App.Json(await who.GetAsync($"{map}?score={score}{more}")))["send"]!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync(map + "?score=1")).StatusCode);
        // Nobody has played it, so nothing is known about it
        Assert.True(await Worth(ann, 1));
        var best = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay(result: i => i % 9 == 5 ? NoteEventType.miss : NoteEventType.good))));
        int score = (int)best["baseScore"]!;
        Assert.False(await Worth(ann, score));
        Assert.False(await Worth(ann, score - 500));
        Assert.True(await Worth(ann, score + 500));
        // The first run of another player always is
        Assert.True(await Worth(bob, score - 500));
        // pp decides, not the score
        Assert.True(await Worth(ann, score - 500, "&modifiers=GN"));
        Assert.False(await Worth(ann, score + 500, "&modifiers=SS"));
        Assert.False(await Worth(ann, score + 500, "&modifiers=NF"));
        // Long pauses take their part of the score first
        Assert.False(await Worth(ann, score + 500, "&pauses=20"));
        Assert.Equal((double)best["pp"]!, (double)(await App.Json(await ann.GetAsync(map + "?score=1")))["best"]!["pp"]!, 3);
        // A run that wasn't finished is nobody's best
        await bob.PostAsync("/api/attempts?ending=quit", new ByteArrayContent(Fixtures.Bsor(Fixtures.Replay(change: r => r.info.failTime = 5))));
        Assert.True(await Worth(bob, 1));
    }

    [Fact]
    public async Task Strangers_on_the_internet_cannot_put_this_pc_to_work()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var score = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay())));
        // What a tunnel adds
        var stranger = app.CreateClient();
        stranger.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.5");
        ann.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.5");
        string coach = $"/api/scores/{score["id"]}/coach";
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsync(coach, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ann.PostAsync(coach, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().PostAsync(coach, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/maps/{new string('a', 40)}/audio")).StatusCode);
    }

    [Fact]
    public async Task A_known_map_can_be_looked_at_without_a_replay()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        string files = $"/api/maps/{Fixtures.Hash}/files.zip", scene = $"/api/maps/{Fixtures.Hash}/Standard/Expert/scene";
        // Or anyone could fill this PC with maps
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync(files)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync(scene)).StatusCode);
        await Send(ann, Fixtures.Bsrp(Fixtures.Replay()));
        string folder = (await app.Source.GetFolderAsync(Fixtures.Hash, default))!;
        foreach (string name in new[] { "bundleAndroid2021.vivify", "bundleWindows2021.vivify", "notes.txt" }) await File.WriteAllTextAsync(Path.Combine(folder, name), "x");

        var stranger = app.CreateClient();
        var response = await stranger.GetAsync(files);
        Assert.Contains("immutable", response.Headers.CacheControl!.ToString());
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("bundleAndroid2021.vivify", names);
        Assert.Contains(names, n => n.Equals("info.dat", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n is "bundleWindows2021.vivify" or "notes.txt");
        var seen = await App.Json(await stranger.GetAsync(scene));
        Assert.True((bool)seen["lights"]!["chroma"]!);
        Assert.NotEmpty(seen["objects"]!["notes"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(scene.Replace("Expert", "Easy"))).StatusCode);
    }

    [Fact]
    public async Task The_viewer_gets_the_colours_the_run_was_played_with()
    {
        using var app = new App();
        async Task<string> Played(int seed, object look)
        {
            // Only a player's best run keeps its colours
            var ann = await app.Headset("Ann" + seed);
            var replay = Fixtures.Replay(Fixtures.Hash);
            replay.info.timestamp += seed.ToString();
            var score = await App.Json(await Send(ann, Fixtures.Bsrp(replay, look: look)));
            return (await App.Json(await ann.GetAsync($"/api/scores/{score["id"]}/scene")))["played"]!.ToJsonString();
        }
        Assert.Equal("""{"left":[1,0.5,0]}""", await Played(1, new { colors = new { left = new[] { 1, .5, 0 }, script = new[] { 1, 1, 1 } } }));
        // Text never gets through
        Assert.Equal("""{"left":[0,1,1]}""", await Played(2, new { colors = new { left = new object[] { "<b>", 1, 1 } } }));
        Assert.Equal("{}", await Played(3, new { colors = "<b>" }));
    }

    [Fact]
    public async Task Only_the_viewer_may_be_shown_inside_a_page()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        async Task<string> Policy(string path) => (await ann.GetAsync(path)).Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("frame-ancestors 'self'", await Policy("/hyperviewer/index.html"));
        Assert.Contains("frame-ancestors 'none'", await Policy("/index.html"));
        // BeatLeader's viewer is stored compressed. Browsers that can't read that get it plain
        string policy = await Policy("/replayer/index.html"), page = await ann.GetStringAsync("/replayer/index.html"), code = System.Text.RegularExpressions.Regex.Match(page, "_app/immutable/page/bsr_boot_web_bg[^'\"]+").Value;
        Assert.Contains("frame-ancestors 'self'", policy);
        Assert.Contains("'sha256-", policy);
        var plain = await ann.GetAsync("/replayer/" + code);
        Assert.Equal("application/wasm", plain.Content.Headers.ContentType!.MediaType);
        Assert.Equal("\0asm"u8.ToArray(), (await plain.Content.ReadAsByteArrayAsync())[..4]);
        using var packed = new HttpRequestMessage(HttpMethod.Get, "/replayer/" + code) { Headers = { { "Accept-Encoding", "gzip, br" } } };
        Assert.Equal(["br"], (await ann.SendAsync(packed)).Content.Headers.ContentEncoding);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync("/replayer/_app/immutable/../../../appsettings.json")).StatusCode);
        // The one for browsers without WebGPU, and the button in it that has quotes in its script
        policy = await Policy("/webreplays/index.html");
        Assert.Contains("frame-ancestors 'self'", policy);
        Assert.Contains($"'sha256-{Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData("this.style.setProperty('--value',this.value)"u8))}'", policy);
        Assert.DoesNotContain("'unsafe-inline'", policy[policy.IndexOf("script-src")..]);
        page = await ann.GetStringAsync("/webreplays/index.html");
        foreach (string file in (string[])["build/build", "vendor/aframe"])
            Assert.True((await ann.GetAsync("/webreplays/" + System.Text.RegularExpressions.Regex.Match(page, file + "[^\"]+js").Value)).IsSuccessStatusCode);
        Assert.Equal("application/wasm", (await ann.GetAsync("/hyperviewer/naga/naga_bg.wasm")).Content.Headers.ContentType!.MediaType);

        var unknown = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay(Fixtures.Unpublished))));
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync($"/api/scores/{unknown["id"]}/scene")).StatusCode);
    }

    [Fact]
    public async Task A_linked_headset_sees_the_stars_of_a_map_nobody_has_played()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        string url = $"/api/leaderboard/{Fixtures.Hash}/Standard/Expert?count=5";
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync(url)).StatusCode);
        var board = await App.Json(await ann.GetAsync(url));
        for (int i = 0; i < 100 && (string?)board["map"]!["state"] == "pending"; i++)
        {
            await Task.Delay(50);
            board = await App.Json(await ann.GetAsync(url));
        }
        Assert.Equal(("ranked", 0, 5), ((string?)board["map"]!["state"], (int)board["total"]!, (int)board["pageSize"]!));
        Assert.True((double)board["map"]!["stars"]! > 0);
        // Rated maps are listed before anyone has played them
        Assert.Equal(1, (int)(await App.Json(await ann.GetAsync("/api/maps")))["total"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync("/api/leaderboard/nothash/Standard/Expert")).StatusCode);
    }

    [Fact]
    public async Task Sending_a_run_twice_stores_it_once()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var file = Fixtures.Bsrp(Fixtures.Replay());
        var answers = await Task.WhenAll(Send(ann, file), Send(ann, file), Send(ann, file));
        var ids = await Task.WhenAll(answers.Select(async a => (long)(await App.Json(a))["id"]!));
        Assert.Single(ids.Distinct());
        // Someone else can't pass it off as theirs
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(await app.Headset("Bob"), file)).StatusCode);
    }

    [Fact]
    public async Task Refuses_what_is_not_an_honest_run()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        async Task Refused(byte[] file, string why)
        {
            var response = await Send(ann, file);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(why, (string?)(await App.Json(response))["error"]);
        }
        await Refused([], "Not a BSRP");
        await Refused(Encoding.ASCII.GetBytes("hello there, server"), "Not a BSRP");
        await Refused(new BsrpFile { ["INFO"] = "{}"u8.ToArray() }.Write(), "no recording");
        await Refused(new BsrpFile { ["BSOR"] = new byte[100] }.Write(), "empty");
        await Refused(new BsrpFile { ["BSOR"] = Fixtures.Bsor(Fixtures.Replay()), ["INFO"] = "nope"u8.ToArray() }.Write(), "details");
        await Refused(Fixtures.Bsrp(Fixtures.Replay(), new { score = 1 }), "match");
        await Refused(Fixtures.Bsrp(Fixtures.Replay(notes: 150)), "whole map");
        await Refused(Fixtures.Bsrp(Fixtures.Replay(change: r => r.info.speed = 0.8f)), "Practice");
        await Refused(Fixtures.Bsrp(Fixtures.Replay(change: r => r.frames[5].head.position.x = float.NaN)), "damaged");
        await Refused(Fixtures.Bsrp(Fixtures.Replay(change: r => r.info.hash = "../../etc")), "which map");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(app.CreateClient(), Fixtures.Bsrp(Fixtures.Replay()))).StatusCode);
    }

    [Fact]
    public async Task Damaged_recordings_never_break_the_server()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var bsor = Fixtures.Bsor(Fixtures.Replay());
        var random = new Random(1);
        for (int i = 0; i < 150; i++)
        {
            var broken = bsor.AsSpan(0, i % 3 == 0 ? random.Next(bsor.Length) : bsor.Length).ToArray();
            for (int j = 0; j < 4 && broken.Length > 0; j++) broken[random.Next(Math.Min(broken.Length, i % 2 == 0 ? 400 : broken.Length))] = (byte)random.Next(256);
            var response = await Send(ann, new BsrpFile { ["BSOR"] = broken }.Write());
            Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest, $"{i}: {response.StatusCode}");
            if (response.IsSuccessStatusCode) (await ann.GetAsync($"/api/scores/{(await App.Json(response))["id"]}/replay.bsor")).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Keeps_a_run_while_BeatSaver_is_away_and_ranks_it_later()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        app.Source.Offline = true;
        var kept = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay())));
        Assert.Equal(("pending", 0), ((string?)kept["state"], (double)kept["pp"]!));
        app.Source.Offline = false;
        await Send(ann, Fixtures.Bsrp(Fixtures.Replay(result: i => i == 3 ? NoteEventType.miss : NoteEventType.good)));
        var ranked = (await App.Json(await ann.GetAsync($"/api/scores/{kept["id"]}")))["score"]!;
        Assert.Equal("ranked", (string?)ranked["state"]);
        Assert.True((double)ranked["pp"]! > 0);
        (await ann.GetAsync($"/api/scores/{kept["id"]}/scene")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_headset_does_not_wait_long_for_a_slow_BeatSaver()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        app.Services.GetRequiredService<HighSaber.Server.Scores.ScoreService>().Patience = TimeSpan.FromSeconds(.5);
        var answers = new TaskCompletionSource();
        app.Source.Slow = answers.Task;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var kept = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay())));
        Assert.Equal("pending", (string?)kept["state"]);
        Assert.InRange(clock.Elapsed.TotalSeconds, .4, 8);
        // The rating goes on by itself, and the score gets its pp without being sent again
        answers.SetResult();
        JsonNode? score = null;
        for (int i = 0; i < 100 && (string?)score?["state"] != "ranked"; i++)
        {
            await Task.Delay(100);
            score = (await App.Json(await ann.GetAsync($"/api/scores/{kept["id"]}")))["score"];
        }
        Assert.True((double)score!["pp"]! > 0);
        (await ann.GetAsync($"/api/scores/{kept["id"]}/scene")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_map_is_never_ranked_before_its_scores_have_their_pp()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        app.Source.Offline = true;
        var kept = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay())));
        Assert.Equal("pending", (string?)kept["state"]);
        app.Source.Offline = false;
        var store = app.Services.GetRequiredService<HighSaber.Server.Data.Store>();
        var ranking = app.Services.GetRequiredService<HighSaber.Server.Scores.RankingService>();
        var map = store.Unfinished().Single(m => m.Hash == Fixtures.Hash);
        void Sql(string sql)
        {
            using var file = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(app.Data, "highsaber.db"));
            file.Open();
            using var command = file.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        // Stops the server right between the two
        Sql("CREATE TRIGGER stop BEFORE UPDATE OF pp ON scores BEGIN SELECT RAISE(ABORT, 'stopped'); END");
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => ranking.EnsureRatedAsync(map, default));
        Assert.Equal("pending", store.GetDifficulty(map.Id)!.State);
        Sql("DROP TRIGGER stop");
        Assert.Equal("ranked", (await ranking.EnsureRatedAsync(map, default)).State);
        Assert.True((double)(await App.Json(await ann.GetAsync($"/api/scores/{kept["id"]}")))["score"]!["pp"]! > 0);
    }

    [Fact]
    public async Task Maps_that_are_not_published_stay_unranked()
    {
        using var app = new App();
        var score = await App.Json(await Send(await app.Headset("Ann"), Fixtures.Bsrp(Fixtures.Replay(Fixtures.Unpublished))));
        Assert.Equal(("unranked", "Test", 0), ((string?)score["state"], (string?)score["song"], (double)score["pp"]!));
        Assert.Equal(1, (int)score["rank"]!);
    }

    [Fact]
    public async Task Failed_runs_are_kept_off_the_leaderboard()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var failed = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay(notes: 60, change: r => r.info.failTime = 18))));
        Assert.True((bool)failed["failed"]!);
        Assert.Equal(0, (double)failed["pp"]!);
        var board = await App.Json(await ann.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
        Assert.Empty(board["scores"]!.AsArray());
        Assert.Empty((await App.Json(await ann.GetAsync("/api/players/1/scores?sort=recent")))["scores"]!.AsArray());
        Assert.Equal("failed", (string?)Assert.Single((await App.Json(await ann.GetAsync("/api/players/1/attempts")))["scores"]!.AsArray())!["ending"]);
    }

    [Fact]
    public async Task Attempts_are_bsor_files_that_only_their_player_sees()
    {
        using var app = new App();
        app.Settings["Attempts:PerMap"] = "2";
        var ann = await app.Headset("Ann");
        var bob = await app.Headset("Bob");
        Task<HttpResponseMessage> Attempt(HttpClient who, string ending, byte[] file) => who.PostAsync("/api/attempts?ending=" + ending, new ByteArrayContent(file));
        byte[] Part(int notes) => Fixtures.Bsor(Fixtures.Replay(notes: notes, change: r => r.info.failTime = notes / 4f));

        byte[] quit = Part(50);
        var first = await App.Json(await Attempt(ann, "quit", quit));
        long id = (long)first["id"]!;
        Assert.Equal(("quit", true, 0), ((string?)first["ending"], (bool)first["failed"]!, (double)first["pp"]!));
        Assert.InRange((double)first["reached"]!, .1, .4);
        // Sent again after a lost answer
        Assert.Equal(id, (long)(await App.Json(await Attempt(ann, "quit", quit)))["id"]!);
        // Exactly what the headset sent, and no BSRP of it
        Assert.Equal(quit, await ann.GetByteArrayAsync($"/api/scores/{id}/replay.bsor"));
        Assert.Equal(quit, await ann.GetByteArrayAsync($"/api/scores/{id}/replay.packed"));
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync($"/api/scores/{id}/replay.bsrp")).StatusCode);
        Assert.Equal([$"{id}.bsor"], Directory.GetFiles(app.Replays).Select(Path.GetFileName));
        Assert.Equal(HttpStatusCode.OK, (await ann.GetAsync($"/api/scores/{id}/scene")).StatusCode);
        Assert.Equal([$"{id}.bsor"], Directory.GetFiles(app.Replays).Select(Path.GetFileName));

        foreach (string path in new[] { "", "/replay.bsor", "/replay.packed", "/scene", "/coach" })
            foreach (var who in new[] { bob, app.CreateClient() }) Assert.Equal(HttpStatusCode.NotFound, (await who.GetAsync($"/api/scores/{id}{path}")).StatusCode);
        Assert.Empty((await App.Json(await bob.GetAsync("/api/players/1/attempts")))["scores"]!.AsArray());
        string mine = $"/api/attempts/{Fixtures.Hash}/Standard/Expert";
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync(mine)).StatusCode);
        Assert.Empty((await App.Json(await bob.GetAsync(mine)))["scores"]!.AsArray());

        // A clear is a BSRP while it is the best, and any worse one after it a BSOR
        long best = (long)(await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay()))))["id"]!;
        var worse = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay(result: i => i % 9 == 5 ? NoteEventType.miss : NoteEventType.good))));
        Assert.Equal((false, ""), ((bool)worse["failed"]!, (string?)worse["ending"]));
        Assert.True(File.Exists(Path.Combine(app.Replays, best + ".bsrp")));
        Assert.True(File.Exists(Path.Combine(app.Replays, worse["id"] + ".bsor")));
        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync($"/api/scores/{worse["id"]}/replay.bsor")).StatusCode);

        // Only the newest two stay, and clears aren't counted
        await Attempt(ann, "restart", Part(20));
        await Attempt(ann, "failed", Part(30));
        var all = (await App.Json(await ann.GetAsync(mine)))["scores"]!.AsArray();
        Assert.Equal(4, all.Count);
        Assert.Equal(["restart", "failed"], all.Select(s => (string)s!["ending"]!).Where(e => e != "").Order().Reverse());
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync($"/api/scores/{id}")).StatusCode);
        Assert.False(File.Exists(Path.Combine(app.Replays, id + ".bsor")));
        Assert.Equal(2, (int)(await App.Json(await ann.GetAsync("/api/players/1")))["plays"]!);

        Assert.Equal(HttpStatusCode.BadRequest, (await Attempt(ann, "won", Part(40))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Attempt(ann, "quit", Fixtures.Bsor(Fixtures.Replay(notes: 0)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Attempt(app.CreateClient(), "quit", quit)).StatusCode);
    }

    [Fact]
    public async Task Of_a_strong_player_every_run_is_kept_and_attempts_can_be_made_public()
    {
        using var app = new App();
        // As if the best run here was worth thousands
        app.Settings["Attempts:KeepAllPp"] = "1";
        var ann = await app.Headset("Ann");
        var bob = await app.Headset("Bob");
        string worth = $"/api/worth/{Fixtures.Hash}/Standard/Expert?score=1";
        long best = (long)(await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay()))))["id"]!;
        var ask = await App.Json(await ann.GetAsync(worth));
        Assert.Equal((true, true), ((bool)ask["send"]!, (bool)ask["all"]!));
        Assert.False((bool)(await App.Json(await bob.GetAsync(worth)))["all"]!);

        // A clear that beats nothing: an attempt with all of its BSRP and what it would be worth
        var lower = await App.Json(await Send(ann, Fixtures.Bsrp(Fixtures.Replay(result: i => i % 9 == 5 ? NoteEventType.miss : NoteEventType.good))));
        long id = (long)lower["id"]!;
        Assert.Equal(("lower", true, false), ((string?)lower["ending"], (bool)lower["failed"]!, (bool)lower["shared"]!));
        Assert.True((double)lower["pp"]! > 0);
        Assert.Equal(HttpStatusCode.OK, (await ann.GetAsync($"/api/scores/{id}/replay.bsrp")).StatusCode);
        var me = await App.Json(await bob.GetAsync("/api/players/1"));
        Assert.Equal((1, 0), ((int)me["plays"]!, (int)me["sharedAttempts"]!));
        Assert.Equal(best, (long)Assert.Single((await App.Json(await bob.GetAsync("/api/players/1/scores?sort=recent")))["scores"]!.AsArray())!["id"]!);
        Assert.Equal(best, (long)Assert.Single((await App.Json(await bob.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))["scores"]!.AsArray())!["id"]!);

        // A failed one as a BSRP, and what beats the best makes the old one no poorer
        var failed = await App.Json(await ann.PostAsync("/api/attempts?ending=failed", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(notes: 30, change: r => r.info.failTime = 8)))));
        Assert.Equal(("failed", 0), ((string?)failed["ending"], (double)failed["pp"]!));
        Assert.Equal(3, Directory.GetFiles(app.Replays, "*.bsrp").Length);
        // Of others only the recording stays
        var bobs = await App.Json(await bob.PostAsync("/api/attempts?ending=quit", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(notes: 31, change: r => r.info.failTime = 8)))));
        Assert.True(File.Exists(Path.Combine(app.Replays, bobs["id"] + ".bsor")));

        // Private until the player says so, also where links are looked at
        string[] paths = [$"/api/scores/{id}", $"/api/scores/{id}/replay.bsor", $"/api/oembed?url={Uri.EscapeDataString($"http://localhost/watch/{id}")}"];
        foreach (string path in paths) Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(path)).StatusCode);
        Assert.Empty((await App.Json(await bob.GetAsync("/api/players/1/attempts")))["scores"]!.AsArray());
        Assert.Equal(2, (await App.Json(await ann.GetAsync("/api/players/1/attempts")))["scores"]!.AsArray().Count);
        HttpClient Browser(long player)
        {
            var client = app.CreateClient();
            client.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<HighSaber.Server.Data.Store>().AddSession(player));
            return client;
        }
        var (site, others) = (Browser(1), Browser(2));
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().PutAsync($"/api/scores/{id}/shared", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await others.PutAsync($"/api/scores/{id}/shared", null)).StatusCode);
        // A clear that counts is public anyway
        Assert.Equal(HttpStatusCode.NotFound, (await site.PutAsync($"/api/scores/{best}/shared", null)).StatusCode);
        Assert.True((bool)(await App.Json(await site.PutAsync($"/api/scores/{id}/shared", null)))["shared"]!);
        foreach (string path in paths) Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync(path)).StatusCode);
        Assert.Equal(id, (long)Assert.Single((await App.Json(await bob.GetAsync("/api/players/1/attempts")))["scores"]!.AsArray())!["id"]!);
        me = await App.Json(await bob.GetAsync("/api/players/1"));
        // It still counts for nothing
        Assert.Equal((1, 1), ((int)me["plays"]!, (int)me["sharedAttempts"]!));
        Assert.Equal(HttpStatusCode.OK, (await site.DeleteAsync($"/api/scores/{id}/shared")).StatusCode);
        foreach (string path in paths) Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Only_this_pc_or_the_admin_key_links_a_headset()
    {
        using var app = new App { Settings = { ["AdminKey"] = "a-long-enough-key" } };
        var client = app.CreateClient();
        async Task<HttpStatusCode> Approve(object body, string? forwarded = null, string? host = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/link/approve") { Content = JsonContent.Create(body) };
            if (forwarded != null) request.Headers.Add("X-Forwarded-For", forwarded);
            if (host != null) request.Headers.Host = host;
            return (await client.SendAsync(request)).StatusCode;
        }
        async Task<string> Code() => (string)(await App.Json(await client.PostAsync("/api/link/start", null)))["code"]!;
        Assert.Equal(HttpStatusCode.Forbidden, await Approve(new { code = await Code(), name = "Eve" }, forwarded: "203.0.113.5"));
        Assert.Equal(HttpStatusCode.Forbidden, await Approve(new { code = await Code(), name = "Eve" }, host: "evil.example"));
        Assert.Equal(HttpStatusCode.Forbidden, await Approve(new { code = await Code(), name = "Eve", key = "wrong" }, forwarded: "203.0.113.5"));
        Assert.Equal(HttpStatusCode.OK, await Approve(new { code = await Code(), name = "Ann", key = "a-long-enough-key" }, forwarded: "203.0.113.5"));
        Assert.Equal(HttpStatusCode.OK, await Approve(new { code = await Code(), name = "Ann" }));
        Assert.Equal(HttpStatusCode.NotFound, await Approve(new { code = "NOPE22", name = "Ann" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Approve(new { code = await Code(), name = " " }));
    }

    [Fact]
    public async Task Long_pauses_lower_the_score_its_accuracy_and_its_pp()
    {
        using var app = new App();
        async Task<JsonNode> Play(string name, int pauses)
        {
            var headset = await app.Headset(name);
            var run = Fixtures.Replay(change: r => { r.info.timestamp = name; for (int i = 0; i < pauses; i++) r.pauses.Add(new() { duration = 25, time = 10 + i }); });
            return await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(run))));
        }
        JsonNode calm = await Play("Ann", 5), tired = await Play("Bea", 9);
        Assert.Equal((0, 4), ((int)calm["pausePenalty"]!, (int)tired["pausePenalty"]!));
        Assert.Equal((int)((long)(int)calm["baseScore"]! * 96 / 100), (int)tired["baseScore"]!);
        Assert.Equal((double)calm["accuracy"]! * 0.96, (double)tired["accuracy"]!, 5);
        Assert.True((double)tired["pp"]! < (double)calm["pp"]!);
        Assert.Equal(9, (int)tired["pauses"]!);
        using var guest = app.CreateClient();
        var board = await App.Json(await guest.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert"));
        Assert.Contains((string?)board["map"]!["type"], new[] { "tech", "speed", "acc" });
        Assert.Equal([1, 2], board["scores"]!.AsArray().Select(s => (int)s!["rank"]!));
    }
}
