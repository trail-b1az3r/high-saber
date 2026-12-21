using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using HighSaber.Server.Coach;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using ReplayDecoder;

namespace HighSaber.Tests;

public class CoachTests
{
    static ScoreRow Row(int id = 1, int misses = 0) => new(id, 1, "Ann", 1, Fixtures.Hash, "Standard", "Expert", "Test " + id, "", "", "", 5, "ranked", 0, 1, 1, 0.9, 100, 1, 1, 1, "",
        false, misses, 0, 0, 0, 0, 0, false, "Quest 3", "Touch", 1);

    static CoachReport Report(Func<int, NoteEventType> result, List<ScoreRow>? plays = null)
    {
        var replay = Fixtures.Replay(result: result);
        var (statistic, _) = ReplayStatistic.ProcessReplay(replay);
        var map = new Difficulty(1, Fixtures.Hash, "Standard", "Expert", "ranked", 1, Fixtures.Notes, 14, 5, [], 0, new SongInfo(Fixtures.Hash, "", "Test", "", "", "", 120, 60));
        return CoachReport.Build(replay, statistic!, Row(misses: statistic!.hitTracker.leftMiss + statistic.hitTracker.rightMiss), map, plays ?? [], plays ?? []);
    }

    [Fact]
    public void Looks_4_before_and_1_after_a_miss_and_6_before_and_2_after_a_bad_cut_of_the_same_saber()
    {
        var report = Report(i => i == 100 ? NoteEventType.miss : i == 151 ? NoteEventType.bad : NoteEventType.good);
        Assert.Equal(["miss", "bad cut"], report.Mistakes.Select(m => m.Kind));
        var miss = report.Mistakes[0];
        Assert.Equal(("left", Fixtures.TimeOf(100)), (miss.Saber, miss.Time));
        Assert.Equal([-4, -3, -2, -1, 0, 1], miss.Sabers.Select(s => s.Step));
        // Every other note is this saber's
        Assert.Equal(Fixtures.TimeOf(92), miss.Sabers[0].Time);
        Assert.All(miss.Sabers, s => Assert.Null(s.Position));
        var bad = report.Mistakes[1];
        Assert.Equal("right", bad.Saber);
        Assert.Equal(["wrong direction"], bad.Reasons);
        Assert.Equal([-6, -5, -4, -3, -2, -1, 0, 1, 2], bad.Sabers.Select(s => s.Step));
        Assert.All(bad.Sabers, s => Assert.Equal(0.3, s.Position![0]));
    }

    [Fact]
    public void Windows_stop_at_the_ends_of_the_map()
    {
        var report = Report(i => i is 0 or Fixtures.Notes - 1 ? NoteEventType.bad : NoteEventType.good);
        Assert.Equal([0, 1, 2], report.Mistakes[0].Sabers.Select(s => s.Step));
        Assert.Equal([-6, -5, -4, -3, -2, -1, 0], report.Mistakes[1].Sabers.Select(s => s.Step));
    }

    [Theory]
    [InlineData(57, true)] // 28.5%
    [InlineData(58, false)] // 29%
    public void Details_only_under_29_percent(int mistakes, bool detailed)
    {
        var report = Report(i => i < mistakes ? i % 2 == 0 ? NoteEventType.miss : NoteEventType.bad : NoteEventType.good);
        Assert.Equal(detailed, report.Detailed);
        Assert.Equal(detailed ? mistakes : 0, report.Mistakes.Count);
        Assert.NotEmpty(report.Findings);
    }

    [Fact]
    public void Takes_15_best_and_25_worst_plays()
    {
        var report = Report(_ => NoteEventType.good, [.. Enumerable.Range(1, 40).Select(i => Row(i))]);
        Assert.Equal((15, 25), (report.Best.Count, report.Worst.Count));
    }

    [Fact]
    public void The_swing_is_compared_with_the_arrow()
    {
        var frames = Enumerable.Range(0, 100).Select(i => new Frame
        {
            time = i * 0.01f, leftHand = new() { position = new(0, 2 - i * 0.02f, 0), rotation = Quaternion.identity }, rightHand = new() { rotation = Quaternion.identity },
        }).ToList();
        double? Off(int direction) => CoachReport.Sample(frames, 0.5f, 0, 0, direction, false).SwingOff;
        Assert.Equal((0, 180, 90, 45), (Off(1), Off(0), Off(2), Off(6)));
        Assert.Null(Off(8));
        // A saber that rests has no swing
        Assert.Null(CoachReport.Sample(frames, 0.5f, 1, 0, 1, false).SwingOff);
    }

    [Theory]
    [InlineData("ollama", "/api/chat", """{"message":{"content":"<think>hm</think>\n- Swing wider."}}""")]
    [InlineData("openai", "/v1/chat/completions", """{"choices":[{"message":{"content":"- Swing wider."}}]}""")]
    public async Task Answers_without_a_model_and_uses_it_once_it_runs(string api, string path, string answer)
    {
        using var ollama = new HttpListener();
        int port = 20000 + Random.Shared.Next(20000);
        ollama.Prefixes.Add($"http://127.0.0.1:{port}/");
        ollama.Prefixes.Add($"http://localhost:{port}/");
        using var app = new App { Settings = { ["Coach:Ollama"] = $"http://127.0.0.1:{port}", ["Coach:Api"] = api } };
        var ann = await app.Headset("Ann");
        var score = await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(result: i => i == 9 ? NoteEventType.miss : NoteEventType.good)))));
        string url = $"/api/scores/{score["id"]}/coach";
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync(url)).StatusCode);
        var alone = await App.Json(await ann.PostAsync(url, null));
        Assert.Null(alone["advice"]);
        Assert.NotEmpty(alone["findings"]!.AsArray());

        ollama.Start();
        JsonNode? asked = null;
        string? called = null, host = null;
        var answering = Task.Run(async () =>
        {
            var context = await ollama.GetContextAsync();
            (called, host) = (context.Request.Url!.AbsolutePath, context.Request.UserHostName);
            asked = await JsonNode.ParseAsync(context.Request.InputStream);
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));
            context.Response.Close();
        });
        var helped = await App.Json(await ann.PostAsync(url, null));
        await answering;
        Assert.Equal("- Swing wider.", (string?)helped["advice"]);
        Assert.Equal(path, called);
        // Ollama on a PC reached over Tailscale only answers to its own name
        if (api == "ollama") Assert.Equal(($"localhost:{port}", false), (host, (bool)asked!["think"]!));
        string sent = (string)asked!["messages"]![1]!["content"]!;
        foreach (string part in new[] { "accuracyGraph", "mistakesWithSabers", "controller", "best", "worst", "pauses", "rating" }) Assert.Contains($"\"{part}\"", sent);
        ollama.Stop();
        // Kept: it isn't asked again
        Assert.Equal("- Swing wider.", (string?)(await App.Json(await ann.PostAsync(url, null)))["advice"]);
        Assert.Equal("- Swing wider.", (string?)(await App.Json(await ann.GetAsync(url)))["advice"]);
    }
}
