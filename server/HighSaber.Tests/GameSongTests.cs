using System.Net;
using System.Net.Http.Headers;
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
    public void Free_songs_give_pp_except_the_8th_volume()
    {
        var songs = new GameSongs("");
        Assert.Equal(492, songs.All.Count());
        Assert.Equal(["Camellia", "Extras", "OST 1", "OST 2", "OST 3", "OST 4", "OST 5", "OST 6", "OST 7"], songs.All.Where(m => m.State == "ranked").Select(m => m.Song.Pack).Distinct().Order());
        Assert.Equal(["OST 8"], songs.All.Where(m => m.State == "rated").Select(m => m.Song.Pack).Distinct().Order());
        Assert.Equal(6, songs.All.Where(m => m.Song.Pack == "OST 8").Select(m => m.Song.Hash).Distinct().Count());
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
            Assert.Null(songs.AudioFile("crabrave")); // Extras pack audio is not accepted as OST audio.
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
        using var app = Listed();
        var headset = await app.Headset("Ray");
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
