using System.Net;
using System.Net.Http.Headers;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Scores;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ReplayDecoder;

namespace HighSaber.Tests;

/// <summary>Songs that come with the game or were bought in it.</summary>
public sealed class GameSongTests
{
    static App Listed() { var app = new App(); app.Settings["Ranking:GameSongs"] = ""; return app; }

    static Task<HttpResponseMessage> Send(HttpClient headset, Replay replay, object? info = null)
    {
        var body = new ByteArrayContent(Fixtures.Bsrp(replay, info));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return headset.PostAsync("/api/scores", body);
    }

    static Replay Run(string song, int notes = Fixtures.Notes, NoteEventType missed = NoteEventType.good) =>
        Fixtures.Replay(notes: notes, hash: song, result: i => i == 3 ? missed : NoteEventType.good);

    [Fact]
    public void Free_songs_give_pp()
    {
        var songs = new GameSongs("");
        Assert.Equal(527, songs.All.Count());
        Assert.Equal(["Camellia", "Extras", "OST 1", "OST 2", "OST 3", "OST 4", "OST 5", "OST 6", "OST 7", "OST 8", "OST 9"], songs.All.Select(m => m.Song.Pack).Distinct().Order());
        Assert.All(songs.All, m => Assert.Equal("ranked", m.State));
        Assert.Equal(6, songs.All.Where(m => m.Song.Pack == "OST 8").Select(m => m.Song.Hash).Distinct().Count());
        Assert.Equal(7, songs.All.Where(m => m.Song.Pack == "OST 9").Select(m => m.Song.Hash).Distinct().Count());
        Assert.Equal(9.25, songs.Find("worldwideweb", "Standard", "ExpertPlus")!.Map.Ratings["none"].Stars, .05);
        Assert.All(songs.All, m => Assert.True(m.Map is { Njs: > 0, MaxScore: > 0, Notes: > 0 } && m.Map.Ratings["none"].Stars is > 2 and < 14 && m.Map.Ratings["SF"].Stars > m.Map.Ratings["none"].Stars, m.Song.Name + m.Difficulty));
    }

    [Fact]
    public void Local_OST_audio_is_only_exposed_for_songs_in_the_free_catalog()
    {
        string folder = Path.Combine(Path.GetTempPath(), "highsaber-ost-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string audio = Path.Combine(folder, "Beat Saber.ogg");
            File.WriteAllBytes(audio, [0x4f, 0x67, 0x67, 0x53]);
            var songs = new GameSongs("", folder);
            Assert.Equal(audio, songs.AudioFile("BeatSaber"));
            Assert.Null(songs.AudioFile("crabrave")); // No file yet
            string extra = Path.Combine(folder, "Crab Rave.ogg");
            File.WriteAllBytes(extra, [0x4f, 0x67, 0x67, 0x53]);
            Assert.Equal(extra, songs.AudioFile("crabrave")); // The free Extras singles play too
            File.WriteAllBytes(Path.Combine(folder, "Ghost.ogg"), [0x4f, 0x67, 0x67, 0x53]);
            Assert.Equal(Path.Combine(folder, "Ghost.ogg"), songs.AudioFile("ghost")); // And the Camellia pack
            string ost8 = Path.Combine(folder, "STARLIGHT.ogg");
            File.WriteAllBytes(ost8, [0x4f, 0x67, 0x67, 0x53]);
            Assert.Equal(ost8, songs.AudioFile("starlight"));
            Assert.Null(songs.AudioFile("paid-dlc-song"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Listed_songs_are_there_from_the_start_and_only_ranked_ones_give_pp()
    {
        using var app = new App();
        // The list with one song that gives no pp
        var list = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "gamesongs.json")))!.AsArray();
        list.Single(s => (string?)s!["id"] == "Starlight")!["pp"] = false;
        string file = Path.GetTempFileName();
        File.WriteAllText(file, list.ToJsonString());
        app.Settings["Ranking:GameSongs"] = file;
        var headset = await app.Headset("Ray");
        File.Delete(file);
        var store = app.Services.GetRequiredService<Store>();
        // All of them: they are saved one after another
        var waiting = app.Services.GetRequiredService<GameSongs>().All.ToList();
        for (int i = 0; i < 300 && waiting.RemoveAll(m => store.FindDifficulty(m.Song.Hash, m.Mode, m.Difficulty)?.State == m.State) >= 0 && waiting.Count > 0; i++) await Task.Delay(100);
        Assert.Empty(waiting);

        var ranked = (await App.Json(await headset.GetAsync("/api/leaderboard/BeatSaber/Standard/Expert")))["map"]!;
        Assert.Equal(("ranked", "Beat Saber", "OST 1"), ((string?)ranked["state"], (string?)ranked["song"]!["name"], (string?)ranked["song"]!["pack"]));
        var rated = (await App.Json(await headset.GetAsync("/api/leaderboard/Starlight/Standard/Expert")))["map"]!;
        Assert.Equal(("rated", "OST 8"), ((string?)rated["state"], (string?)rated["song"]!["pack"]));
        Assert.True((double)rated["stars"]! > 1);

        var map = store.FindDifficulty("starlight", "Standard", "Expert")!;
        Assert.Equal(0, RankingService.Judge(map, map.MaxScore, map.MaxScore, "", false).Pp.Total);
        foreach (string song in new[] { "badly", "flameblade" })
        {
            map = store.FindDifficulty(song, "Standard", "ExpertPlus")!;
            Assert.True(RankingService.Judge(map, (int)(map.MaxScore * .96), map.MaxScore, "", false).Pp.Total > 100, song);
        }
        map = store.FindDifficulty("beatsaber", "Standard", "Expert")!;
        Assert.True(RankingService.Judge(map, (int)(map.MaxScore * .96), map.MaxScore, "FS", false).Pp.Total > RankingService.Judge(map, (int)(map.MaxScore * .96), map.MaxScore, "", false).Pp.Total);

        Assert.Empty((await App.Json(await headset.GetAsync("/api/pp/Starlight/Standard/Expert")))["pp"]!.AsArray());
        Assert.True((double)(await App.Json(await headset.GetAsync("/api/pp/Starlight/Standard/Expert?modifiers=SF")))["rating"]!["stars"]! > (double)rated["stars"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await headset.GetAsync("/api/leaderboard/Starlight/Standard/Expert/curve")).StatusCode);
        // A song whose place in the list changes takes its scores along
        var crab = app.Services.GetRequiredService<GameSongs>().Find("crabrave", "Standard", "Expert")!;
        map = store.AddDifficulty("crabrave", "Standard", "Expert", crab.Song);
        store.SetRating(map.Id, "rated", crab.Song, crab.Map);
        Assert.Equal("rated", store.GetDifficulty(map.Id)!.State);
        Assert.Equal("ranked", (await app.Services.GetRequiredService<RankingService>().EnsureRatedAsync(store.GetDifficulty(map.Id)!, default)).State);
        // Notes of another map
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(headset, Run("BeatSaber"))).StatusCode);
    }

    [Fact]
    public async Task A_bought_song_is_rated_from_the_first_clear_and_gives_no_pp()
    {
        using var app = new App();
        var first = await app.Headset("Ray");
        var store = app.Services.GetRequiredService<Store>();
        var info = new { njs = 14, bpm = 120, duration = 75 };
        var answer = await Send(first, Run("Believer", missed: NoteEventType.miss), info);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var score = await App.Json(answer);
        Assert.Equal(("rated", 0.0), ((string?)score["state"], (double)score["pp"]!));

        var map = store.FindDifficulty("believer", "Standard", "Expert")!;
        Assert.Equal(("rated", 14.0, 75.0, "Mapper"), (map.State, map.Njs, map.Song.Duration, map.Song.Author));
        // As if the server had the map itself
        var real = new MapRater(NullLoggerFactory.Instance).Rate((await app.Source.GetFolderAsync(Fixtures.Hash, default))!, "Standard", "Expert")!;
        Assert.Equal(real.MaxScore, map.MaxScore);
        Assert.Equal(real.Ratings["none"].Stars, map.Stars, .3);

        // The replay can be watched without the map's files
        var scene = await App.Json(await first.GetAsync($"/api/scores/{score["id"]}/scene"));
        Assert.Equal(Fixtures.Notes, scene["objects"]!["notes"]!.AsArray().Count);
        Assert.Empty(scene["pp"]!.AsArray());
        Assert.Empty(store.Unfinished());

        // One player alone can't settle which notes the map has. Two can
        var second = await app.Headset("Someone");
        Assert.Equal(HttpStatusCode.OK, (await Send(second, Run("Believer"), info)).StatusCode);
        var third = await app.Headset("Third");
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(third, Run("Believer", Fixtures.Notes / 2), info)).StatusCode);
    }

    /// <summary>A song of the list with as many notes as the runs of the tests.</summary>
    static async Task<Difficulty> Short(App app)
    {
        var songs = app.Services.GetRequiredService<GameSongs>();
        var known = songs.All.First(m => m.Mode == "Standard" && m.Difficulty == "Expert");
        songs.Put(known with { Map = known.Map with { Notes = Fixtures.Notes } });
        var store = app.Services.GetRequiredService<Store>();
        for (int i = 0; i < 300 && store.FindDifficulty(known.Song.Hash, "Standard", "Expert") == null; i++) await Task.Delay(50);
        return store.FindDifficulty(known.Song.Hash, "Standard", "Expert")!;
    }

    [Fact]
    public void Listed_songs_have_a_cover_and_a_leaderboard_to_find_runs_on()
    {
        var all = new GameSongs("").All.ToList();
        Assert.All(all, m => Assert.StartsWith("https://cdn.assets.beatleader.com/songcover-", m.Song.Cover));
        Assert.Equal(all.Count, all.Select(m => m.Board).Distinct().Count());
        Assert.All(all, m => Assert.StartsWith(m.Song.Hash, m.Board, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_listed_song_gets_its_preview_and_sheet_from_a_whole_run()
    {
        using var app = Listed();
        var players = new FakePlayers { Offline = true };
        app.Extra = services => services.AddSingleton<IPlayerSource>(players);
        var visitor = await app.Headset("Ray");
        var map = await Short(app);
        string scene = $"/api/maps/{map.Hash}/Standard/Expert/scene", sheet = $"/api/leaderboard/{map.Hash}/Standard/Expert/sheet";

        // Until BeatLeader answers there is what the list says
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await visitor.GetAsync(scene)).StatusCode);
        var told = (await App.Json(await visitor.GetAsync(sheet)))["sheet"]!;
        Assert.True((double)told["notesPerSecond"]! > 0 && (int)told["walls"]! > 0);
        Assert.Null(told["graph"]);

        // A run that ended early, one without arrows and one of a left-handed player don't show the map
        players.Offline = false;
        players.Runs["https://cdn.replays.beatleader.com/1.bsor"] = Fixtures.Bsor(Fixtures.Replay(notes: Fixtures.Notes / 2));
        players.Runs["https://cdn.replays.beatleader.com/2.bsor"] = Fixtures.Bsor(Fixtures.Replay(change: r => r.info.modifiers = "NA"));
        players.Runs["https://cdn.replays.beatleader.com/3.bsor"] = Fixtures.Bsor(Fixtures.Replay(change: r => r.info.leftHanded = true));
        players.Runs["https://cdn.replays.beatleader.com/4.bsor"] = Fixtures.Bsor(Fixtures.Replay());
        var seen = await App.Json(await visitor.GetAsync(scene));
        Assert.Equal((Fixtures.Notes, map.Song.Name), (seen["objects"]!["notes"]!.AsArray().Count, (string?)seen["song"]));
        Assert.Equal(4, players.Replays);
        var made = (await App.Json(await visitor.GetAsync(sheet)))["sheet"]!;
        Assert.NotNull(made["graph"]);
        Assert.Equal(((int)told["walls"]!, (int)told["bombs"]!), ((int)made["walls"]!, (int)made["bombs"]!));
        // It is kept
        await visitor.GetAsync(scene);
        Assert.Equal(4, players.Replays);
    }

    [Fact]
    public async Task Without_a_whole_run_there_is_no_preview_and_nobody_asks_all_the_time()
    {
        using var app = Listed();
        var players = new FakePlayers();
        app.Extra = services => services.AddSingleton<IPlayerSource>(players);
        var visitor = await app.Headset("Ray");
        var map = await Short(app);
        players.Runs["https://cdn.replays.beatleader.com/1.bsor"] = Fixtures.Bsor(Fixtures.Replay(notes: Fixtures.Notes / 2));
        for (int i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/api/maps/{map.Hash}/Standard/Expert/scene")).StatusCode);
        Assert.Equal(1, players.Replays);
        // Only the songs of the list
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/maps/believer/Standard/Expert/scene")).StatusCode);
    }

    [Fact]
    public async Task Replays_of_the_games_songs_can_be_watched_but_not_downloaded_or_made_into_videos()
    {
        using var app = new App();
        var headset = await app.Headset("Ray");
        var score = await App.Json(await Send(headset, Run("Believer"), new { njs = 14, bpm = 120, duration = 75 }));
        long id = (long)score["id"]!;
        Assert.Equal(HttpStatusCode.OK, (await headset.GetAsync($"/api/scores/{id}/replay.packed")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await headset.GetAsync($"/api/scores/{id}/scene")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await headset.GetAsync($"/api/scores/{id}/replay.bsrp")).StatusCode);
        Assert.False((bool)(await App.Json(await headset.GetAsync($"/api/scores/{id}")))["bsrp"]!);
        var clips = app.Services.GetRequiredService<ClipService>();
        Assert.Equal(("off", "off", "off"), (clips.State(id), clips.Ask(id), clips.AskCopy(id, CopyKind.Hevc)));
        // Not even one from before
        await File.WriteAllBytesAsync(clips.VideoOf(id), [1]);
        Assert.Null(clips.Playable(id));
        Assert.Equal(HttpStatusCode.NotFound, (await headset.GetAsync($"/clips/{id}.mp4")).StatusCode);

        var other = await App.Json(await Send(headset, Fixtures.Replay()));
        Assert.Equal(HttpStatusCode.OK, (await headset.GetAsync($"/api/scores/{other["id"]}/replay.bsrp")).StatusCode);
        Assert.False(clips.Barred((long)other["id"]!));
    }

    [Fact]
    public async Task Songs_that_left_the_list_go_and_played_ones_give_no_pp()
    {
        using var app = new App();
        var headset = await app.Headset("Ray");
        var store = app.Services.GetRequiredService<Store>();
        await Send(headset, Run("Believer"), new { njs = 14, bpm = 120, duration = 75 });
        var crab = new GameSongs("").Find("crabrave", "Standard", "Expert")!;
        var played = store.FindDifficulty("believer", "Standard", "Expert")!;
        store.SetRating(played.Id, "ranked", played.Song with { Pack = "OST 9" }, crab.Map);
        var other = store.AddDifficulty("crabrave", "Standard", "Expert", crab.Song);
        store.SetRating(other.Id, "ranked", crab.Song, crab.Map);

        Assert.Equal([played.Id, other.Id], store.ListedSongs().Select(m => m.Id).Order());
        Assert.False(store.Forget(played.Id));
        Assert.True(store.Forget(other.Id));
        Assert.Null(store.GetDifficulty(other.Id));
        var after = await app.Services.GetRequiredService<RankingService>().EnsureRatedAsync(store.GetDifficulty(played.Id)!, default);
        Assert.Equal(("unrated", ""), (after.State, after.Song.Pack));
        Assert.All(store.ScoresOf(played.Id), s => Assert.Equal(0, s.Pp));
        Assert.Empty(store.ListedSongs());
    }

    [Fact]
    public async Task Nothing_is_made_up_for_a_song_nobody_has_played()
    {
        using var app = new App();
        var headset = await app.Headset("Ray");
        Assert.Equal(HttpStatusCode.NotFound, (await headset.GetAsync("/api/leaderboard/Believer/Standard/Expert")).StatusCode);
        Assert.False(app.Services.GetRequiredService<Store>().HasMap("believer"));
        Assert.True((bool)(await App.Json(await headset.GetAsync("/api/worth/Believer/Standard/Expert?score=1000")))["send"]!);
    }
}
