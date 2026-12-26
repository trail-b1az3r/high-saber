using System.Net;
using HighSaber.Server;
using ReplayDecoder;
using Microsoft.Extensions.DependencyInjection;

namespace HighSaber.Tests;

public sealed class ShareTests
{
    static async Task<long> Played(App app)
    {
        using var ann = await app.Headset("Ann");
        var score = await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(result: i => i == 3 ? NoteEventType.miss : NoteEventType.good)))));
        return (long)score["id"]!;
    }

    [Fact]
    public async Task A_shared_link_shows_a_card_and_is_the_site()
    {
        using var app = new App();
        long id = await Played(app);
        var browser = app.CreateClient(new() { AllowAutoRedirect = false });
        string page = await browser.GetStringAsync($"/watch/{id}");
        Assert.Contains("<meta property=\"og:title\" content=\"Ann on ", page);
        Assert.Contains("og:image", page);
        Assert.Contains("1 mistake", page);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "<title>"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "property=\"og:title\""));
        Assert.Contains("<base href=\"/\">", page);
        Assert.Matches("src=\"/v/[0-9a-f]{12}/app\\.js\"", page);
        foreach (string kind in (string[])["score", "replay"]) Assert.Equal(page, await browser.GetStringAsync($"/{kind}/{id}"));
        Assert.Contains("application/json+oembed", page);
        // Unknown ones go to the site, which says so
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/watch/99999")).StatusCode);
    }

    [Fact]
    public async Task The_trailer_plays_where_its_link_is_pasted()
    {
        using var app = new App();
        var browser = app.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", (await browser.GetAsync("/trailer")).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/trailer.mp4")).StatusCode);
        File.WriteAllText(Path.Combine(app.Data, "trailer.mp4"), "a video");
        string page = await browser.GetStringAsync("/trailer");
        Assert.Contains("<meta property=\"og:type\" content=\"video.other\">", page);
        Assert.Contains("<meta property=\"og:video\" content=\"http://localhost/trailer.mp4\">", page);
        Assert.Contains("<video src=\"/trailer.mp4\"", page);
        using var part = new HttpRequestMessage(HttpMethod.Get, "/trailer.mp4") { Headers = { Range = new(2, 6) } };
        var answer = await browser.SendAsync(part);
        Assert.Equal((HttpStatusCode.PartialContent, "video"), (answer.StatusCode, await answer.Content.ReadAsStringAsync()));
        // The PC beta's trailer has a page of its own, once it is there, and the main one stays as it was
        Assert.Equal("/", (await browser.GetAsync("/trailer/pc")).Headers.Location!.ToString());
        File.WriteAllText(Path.Combine(app.Data, "trailer-pc.mp4"), "a PC video");
        string pc = await browser.GetStringAsync("/trailer/pc");
        Assert.Contains("<title>HighSaber PC beta trailer</title>", pc);
        Assert.Contains("<meta property=\"og:video\" content=\"http://localhost/trailer/pc.mp4\">", pc);
        Assert.Contains("<video src=\"/trailer/pc.mp4\" poster=\"/trailer/pc.jpg\"", pc);
        Assert.Equal("a PC video", await browser.GetStringAsync("/trailer/pc.mp4"));
        Assert.Contains("<title>HighSaber trailer</title>", await browser.GetStringAsync("/trailer"));
        Assert.Contains("/trailer/pc", await browser.GetStringAsync("/sitemap.xml"));
    }

    [Fact]
    public async Task Other_sites_can_frame_the_viewer_but_not_the_rest()
    {
        using var app = new App();
        long id = await Played(app);
        var browser = app.CreateClient(new() { AllowAutoRedirect = false });
        var embed = await browser.GetAsync($"/embed/{id}");
        Assert.Equal($"/hyperviewer/index.html?score={id}&embed=1", embed.Headers.Location!.ToString());
        Assert.EndsWith("frame-ancestors *", (await browser.GetAsync($"/hyperviewer/index.html?score={id}&embed=1")).Headers.GetValues("Content-Security-Policy").Single());
        Assert.EndsWith("frame-ancestors 'self'", (await browser.GetAsync("/hyperviewer/index.html")).Headers.GetValues("Content-Security-Policy").Single());
        Assert.EndsWith("frame-ancestors 'none'", (await browser.GetAsync("/")).Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task OEmbed_makes_the_frame_from_any_link_to_the_replay()
    {
        using var app = new App();
        long id = await Played(app);
        var browser = app.CreateClient();
        foreach (string link in (string[])[$"http://localhost/watch/{id}", $"http://localhost/#/watch/{id}", $"http://localhost/#/score/{id}"])
        {
            var answer = await App.Json(await browser.GetAsync("/api/oembed?url=" + Uri.EscapeDataString(link) + "&maxwidth=640"));
            Assert.Equal("rich", answer["type"]!.ToString());
            Assert.Equal(640, (int)answer["width"]!);
            Assert.Contains($"/embed/{id}\"", answer["html"]!.ToString());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/oembed?url=" + Uri.EscapeDataString($"https://elsewhere.example/watch/{id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotImplemented, (await browser.GetAsync($"/api/oembed?format=xml&url=http://localhost/watch/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_video_plays_where_the_link_is_pasted_once_it_is_made()
    {
        using var app = new App();
        long id = await Played(app);
        var browser = app.CreateClient(new() { AllowAutoRedirect = false });
        Assert.DoesNotContain("og:video", await browser.GetStringAsync($"/watch/{id}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync($"/api/scores/{id}/clip", null)).StatusCode);
        // This computer can't make them in the tests, and says so
        var owner = app.CreateClient();
        owner.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<HighSaber.Server.Data.Store>().AddSession(1));
        Assert.Equal("off", (await App.Json(await owner.PostAsync($"/api/scores/{id}/clip", null)))["state"]!.ToString());
        // Made: the page points at it, and it can be played from any point
        string folder = Path.Combine(app.Data, "clips");
        await File.WriteAllBytesAsync(Path.Combine(folder, $"{id}.mp4"), new byte[5000]);
        await File.WriteAllBytesAsync(Path.Combine(folder, $"{id}.jpg"), [1, 2, 3]);
        string page = await browser.GetStringAsync($"/watch/{id}");
        Assert.Contains($"<meta property=\"og:video\" content=\"http://localhost/clips/{id}.mp4\">", page);
        Assert.Contains($"<meta property=\"og:image\" content=\"http://localhost/clips/{id}.jpg\">", page);
        Assert.Contains("<meta property=\"og:type\" content=\"video.other\">", page);
        Assert.Contains("<meta name=\"twitter:card\" content=\"player\">", page);
        var part = new HttpRequestMessage(HttpMethod.Get, $"/clips/{id}.mp4") { Headers = { Range = new(100, 199) } };
        var answer = await browser.SendAsync(part);
        Assert.Equal((HttpStatusCode.PartialContent, "video/mp4", 100L), (answer.StatusCode, answer.Content.Headers.ContentType!.MediaType, answer.Content.Headers.ContentLength));
        Assert.Equal("ready", (await App.Json(await browser.GetAsync($"/api/scores/{id}/clip")))["state"]!.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/clips/999.mp4")).StatusCode);
    }

    [Fact]
    public async Task Videos_made_by_the_server_are_one_a_month_for_each_2100_pp_and_any_number_for_the_owner()
    {
        using var app = new App();
        long id = await Played(app);
        var store = app.Services.GetRequiredService<HighSaber.Server.Data.Store>();
        long other = store.AddPlayer("Bea");
        var owner = app.CreateClient();
        owner.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(1));
        var bea = app.CreateClient();
        bea.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(other));
        // The owner has no limit, and a player without pp has none to use
        var mine = (await App.Json(await owner.GetAsync($"/api/scores/{id}/clip")))["renders"]!;
        Assert.Null(mine["month"]); Assert.Null(mine["left"]);
        var hers = (await App.Json(await bea.GetAsync($"/api/scores/{id}/clip")))["renders"]!;
        Assert.Equal((0, 0), ((int)hers["month"]!, (int)hers["left"]!));
        Assert.Null((await App.Json(await app.CreateClient().GetAsync($"/api/scores/{id}/clip")))["renders"]);
        // A computer that can't make them asks nobody to wait, and counts nothing
        Assert.Equal("off", (await App.Json(await bea.PostAsync($"/api/scores/{id}/clip", null)))["state"]!.ToString());
        Assert.Equal(0, store.RendersThisMonth(other));
        // What was made this month counts, and only for the one who asked
        store.AddRender(other, id);
        store.AddRender(other, id);
        Assert.Equal((2, 0), (store.RendersThisMonth(other), store.RendersThisMonth(1)));
    }

    [Theory]
    [InlineData("av2", "av2.ivf", "video/x-ivf"), InlineData("hevc", "hevc.mp4", "video/mp4")]
    public async Task Only_the_owner_can_ask_for_and_fetch_copies(string kind, string ending, string type)
    {
        using var app = new App();
        long id = await Played(app);
        var store = app.Services.GetRequiredService<HighSaber.Server.Data.Store>();
        var owner = app.CreateClient();
        owner.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(1));
        var bea = app.CreateClient();
        bea.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(store.AddPlayer("Bea")));
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.PostAsync($"/api/scores/{id}/clip/{kind}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.GetAsync($"/api/scores/{id}/clip/{kind}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.CreateClient().PostAsync($"/api/scores/{id}/clip/{kind}", null)).StatusCode);
        // This computer can't make videos in the tests
        Assert.Equal("off", (await App.Json(await owner.PostAsync($"/api/scores/{id}/clip/{kind}", null)))["state"]!.ToString());
        // Once there, only the owner can fetch it
        await File.WriteAllBytesAsync(Path.Combine(app.Data, "clips", $"{id}.{ending}"), [1, 2, 3]);
        Assert.Equal("ready", (await App.Json(await owner.GetAsync($"/api/scores/{id}/clip/{kind}")))["state"]!.ToString());
        var mine = await owner.GetAsync($"/clips/{id}.{ending}");
        Assert.Equal((HttpStatusCode.OK, type), (mine.StatusCode, mine.Content.Headers.ContentType!.MediaType));
        Assert.Equal(HttpStatusCode.NotFound, (await bea.GetAsync($"/clips/{id}.{ending}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync($"/clips/{id}.{ending}")).StatusCode);
        // A copy is not the video itself
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync($"/clips/{id}.mp4")).StatusCode);
    }

    [Fact]
    public async Task A_link_pasted_before_there_is_a_video_plays_the_song()
    {
        using var app = new App();
        long id = await Played(app);
        Directory.CreateDirectory(Path.Combine(app.Data, "stills"));
        await File.WriteAllBytesAsync(app.Services.GetRequiredService<HighSaber.Server.Scores.ClipService>().StillOf(id), new byte[300]);
        var discord = app.CreateClient();
        discord.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)");
        string page = await discord.GetStringAsync($"/watch/{id}");
        Assert.Contains($"<meta property=\"og:video\" content=\"http://localhost/clips/{id}.mp4?v=still\">", page);
        Assert.DoesNotContain($"/clips/{id}.jpg", page);
        var answer = await discord.GetAsync($"/clips/{id}.mp4?v=still");
        Assert.Equal((300L, true), (answer.Content.Headers.ContentLength, answer.Headers.CacheControl!.NoStore));
    }

    [Fact]
    public async Task Videos_are_made_ahead_and_go_with_their_replays()
    {
        using var app = new App();
        long id = await Played(app);
        var clips = app.Services.GetRequiredService<HighSaber.Server.Scores.ClipService>();
        Assert.Equal((id, true), clips.Next());
        // The beginning is there, so the whole one is next, and the link says that it can change
        await File.WriteAllBytesAsync(clips.VideoOf(id), [1]);
        string mark = Path.ChangeExtension(clips.VideoOf(id), ".beginning");
        await File.WriteAllTextAsync(mark, "");
        Assert.Equal((id, false), clips.Next());
        Assert.Contains($"/clips/{id}.mp4?v=beginning\"", await app.CreateClient().GetStringAsync($"/watch/{id}"));
        Assert.Contains("no-store", (await app.CreateClient().GetAsync($"/clips/{id}.mp4?v=beginning")).Headers.CacheControl!.ToString());
        File.Delete(mark);
        foreach (string file in (string[])[clips.VideoOf(id), clips.PosterOf(id), clips.VideoOf(999), clips.PosterOf(999)]) await File.WriteAllBytesAsync(file, [1]);
        Assert.Null(clips.Next());
        clips.Tidy();
        Assert.True(clips.Has(id));
        Assert.False(clips.Has(999) || File.Exists(clips.PosterOf(999)));
    }

    [Fact]
    public async Task Videos_go_six_hours_after_they_were_made_and_arent_made_again_unasked()
    {
        using var app = new App();
        long id = await Played(app);
        var clips = app.Services.GetRequiredService<HighSaber.Server.Scores.ClipService>();
        Assert.Equal(6, clips.Keep.TotalHours);
        foreach (string file in (string[])[clips.VideoOf(id), clips.PosterOf(id)]) await File.WriteAllBytesAsync(file, [1]);
        var clip = await App.Json(await app.CreateClient().GetAsync($"/api/scores/{id}/clip"));
        Assert.Equal(6 * 3600, (long)clip["gone"]! - (long)clip["made"]!);
        // Its page, to watch and save it from
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync($"/artifact/{id}")).StatusCode);
        clips.Tidy();
        Assert.True(clips.Has(id));
        File.SetLastWriteTimeUtc(clips.VideoOf(id), DateTime.UtcNow.AddHours(-6.1));
        clips.Tidy();
        Assert.False(clips.Has(id) || File.Exists(clips.PosterOf(id)));
        Assert.Null((await App.Json(await app.CreateClient().GetAsync($"/api/scores/{id}/clip")))["gone"]);
        // Nobody asked for it again, so it isn't made ahead again
        Assert.Null(clips.Next());
    }

    [Theory]
    [InlineData("https://hs.test/watch/12", 12L)]
    [InlineData("https://hs.test/replay/12?t=30", 12L)]
    [InlineData("https://hs.test/#/watch/12?t=30", 12L)]
    [InlineData("https://hs.test/embed/7", 7L)]
    [InlineData("https://other.test/watch/12", null)]
    [InlineData("not a link", null)]
    public void Finds_the_score_in_a_link(string link, long? id) => Assert.Equal(id, Sharing.ScoreOf(link, "https://hs.test"));
}
