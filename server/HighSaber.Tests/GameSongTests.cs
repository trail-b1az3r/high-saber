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
    public void Volumes_give_pp_and_the_rest_does_not()
    {
        var songs = new GameSongs("");
        Assert.Equal(527, songs.All.Count());
        Assert.Equal(["OST 1", "OST 2", "OST 3", "OST 4", "OST 5", "OST 6", "OST 7", "OST 9"], songs.All.Where(m => m.State == "ranked").Select(m => m.Song.Pack).Distinct().Order());
        Assert.Equal(["Camellia", "Extras", "OST 8"], songs.All.Where(m => m.State == "rated").Select(m => m.Song.Pack).Distinct().Order());
        Assert.Equal(6, songs.All.Where(m => m.Song.Pack == "OST 8").Select(m => m.Song.Hash).Distinct().Count());
        // What BeatLeader says of a song it rated with the formula of today
        Assert.Equal(11.04, songs.Find("flameblade", "Standard", "ExpertPlus")!.Map.Ratings["none"].Stars, .05);
        Assert.All(songs.All, m => Assert.True(m.Map is { Njs: > 0, MaxScore: > 0, Notes: > 0 } && m.Map.Ratings["none"].Stars is > 2 and < 14 && m.Map.Ratings["SF"].Stars > m.Map.Ratings["none"].Stars, m.Song.Name + m.Difficulty));
    }

    [Fact]
    public async Task Listed_songs_are_there_from_the_start_and_only_ranked_ones_give_pp()
    {
        using var app = Listed();
        var headset = await app.Headset("Ray");
        var store = app.Services.GetRequiredService<Store>();
        for (int i = 0; i < 200 && store.FindDifficulty("starlight", "Standard", "Easy")?.State != "rated"; i++) await Task.Delay(100);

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
    public async Task Nothing_is_made_up_for_a_song_nobody_has_played()
    {
        using var app = new App();
        var headset = await app.Headset("Ray");
        Assert.Equal(HttpStatusCode.NotFound, (await headset.GetAsync("/api/leaderboard/Believer/Standard/Expert")).StatusCode);
        Assert.False(app.Services.GetRequiredService<Store>().HasMap("believer"));
        Assert.True((bool)(await App.Json(await headset.GetAsync("/api/worth/Believer/Standard/Expert?score=1000")))["send"]!);
    }
}
