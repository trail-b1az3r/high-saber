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
    public void Steps_are_worked_out_from_the_head()
    {
        // Stands for ten seconds, goes half a metre to the right, ducks at 20 s, and stays there
        static List<Frame> Frames(Func<float, (float X, float Y)> at) => [.. Enumerable.Range(0, 30 * 72).Select(i => i / 72f).Select(t => new Frame { time = t, head = new() { position = new(at(t).X, at(t).Y, 0), rotation = Quaternion.identity } })];
        var still = BodyEstimate.Of(Frames(_ => (0, 1.7f)), [5])!;
        Assert.Equal((0, 0, 0, 0d), (still.Steps, still.MistakesStepping, still.Ducks, still.Drift));
        var moved = BodyEstimate.Of(Frames(t => (Math.Clamp((t - 10) / 2, 0, 0.5f), Math.Abs(t - 20) < 0.5 ? 1.2f : 1.7f)), [5, 10.6f, 25])!;
        Assert.InRange(moved.Steps, 2, 10);
        Assert.Equal((1, 1, 0.5, 0.5, 0d), (moved.MistakesStepping, moved.Ducks, moved.Low, moved.Right, moved.Left));
        Assert.InRange(moved.DriftFrom!.Value, 9, 16);
        Assert.Null(BodyEstimate.Of(Frames(t => (t > 5 ? float.NaN : 0, 1.7f)), []));
        // Ayva gets it as a line, and is told that it is an estimate
        string asked = CoachService.Prompt(Report(_ => NoteEventType.good) with { Body = moved });
        Assert.Contains("the feet are only estimated", asked);
        Assert.True(new CoachOptions().BodyFrom >= new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Contains("Ducks: 1. The lowest the head went was 50 cm", asked);
        Assert.DoesNotContain("How the body moved", CoachService.Prompt(Report(_ => NoteEventType.good) with { Body = null }));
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

    static (int Width, int Height, byte[] Pixels) Open(byte[] png)
    {
        int Number(int at) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
        int at = 33, size = Number(at);
        Assert.Equal("IDAT", Encoding.ASCII.GetString(png, at + 4, 4));
        using var unpacked = new MemoryStream();
        using (var zip = new System.IO.Compression.ZLibStream(new MemoryStream(png, at + 8, size), System.IO.Compression.CompressionMode.Decompress)) zip.CopyTo(unpacked);
        return (Number(16), Number(20), unpacked.ToArray());
    }

    [Fact]
    public void Ayva_sees_the_run_and_the_swings_around_its_worst_moments()
    {
        var replay = Fixtures.Replay(result: i => i is 40 or 41 or 42 or 120 ? NoteEventType.miss : NoteEventType.good);
        var (statistic, _) = ReplayStatistic.ProcessReplay(replay);
        var map = new Difficulty(1, Fixtures.Hash, "Standard", "Expert", "ranked", 1, Fixtures.Notes, 14, 5, [], 0, new SongInfo(Fixtures.Hash, "", "Test", "", "", "", 120, 60));
        var report = CoachReport.Build(replay, statistic!, Row(misses: 4), map, [], [], new(120, [new(0, 10, 0, 0.5), new(10, 20, 1, 0.9), new(20, 60, 0, 0.4)]));
        var pictures = ReplayPictures.Draw(replay, report);
        Assert.Equal(2, pictures.Count);
        foreach (var (width, height, pixels) in pictures.Select(p => Open(p.Png))) Assert.Equal(height * (width * 3 + 1), pixels.Length);
        // Two rows: the three misses in a second are one moment
        Assert.Equal(2 * 224, Open(pictures[1].Png).Height);
        // The song's parts, with what went wrong in them
        Assert.Equal(["A", "B", "A"], report.Music!.Parts.Select(p => p.Name));
        Assert.Equal((4, Fixtures.Notes), (report.Music.Parts.Sum(p => p.Mistakes), report.Music.Parts.Sum(p => p.Notes)));
    }

    [Fact]
    public void Broken_replays_are_drawn_too()
    {
        var replay = Fixtures.Replay(result: i => i == 9 ? NoteEventType.miss : NoteEventType.good, change: r =>
        {
            foreach (var frame in r.frames) frame.leftHand = new() { position = new(float.NaN, 1e30f, float.NegativeInfinity), rotation = new() };
            r.notes[^1].eventTime = 1e30f;
        });
        var report = Report(i => i == 9 ? NoteEventType.miss : NoteEventType.good);
        Assert.Equal(2, ReplayPictures.Draw(replay, report).Count);
        Assert.Single(ReplayPictures.Draw(new Replay { info = replay.info }, report with { Mistakes = [], AccuracyGraph = [] }));
    }

    [Fact]
    public void Says_which_part_of_the_song_goes_wrong_each_time()
    {
        // Mistakes only in the second and fourth quarter, which are the same music
        var replay = Fixtures.Replay(result: i => i / 50 % 2 == 1 && i % 10 == 0 ? NoteEventType.miss : NoteEventType.good);
        var (statistic, _) = ReplayStatistic.ProcessReplay(replay);
        var map = new Difficulty(1, Fixtures.Hash, "Standard", "Expert", "ranked", 1, Fixtures.Notes, 14, 5, [], 0, new SongInfo(Fixtures.Hash, "", "Test", "", "", "", 120, 60));
        float At(int i) => i == 0 ? 0 : i == 200 ? 99 : Fixtures.TimeOf(i) - 0.1f;
        var parts = Enumerable.Range(0, 4).Select(i => new HeardSection(At(i * 50), At(i * 50 + 50), i % 2, 0.5)).ToList();
        Assert.Contains(CoachReport.Build(replay, statistic!, Row(misses: 10), map, [], [], new(120, parts)).Findings, f => f.Title == "One part of the song costs you each time" && f.Detail.StartsWith("10 of 10"));
        Assert.DoesNotContain(CoachReport.Build(replay, statistic!, Row(misses: 10), map, [], []).Findings, f => f.Title.Contains("part of the song"));
    }

    sealed class Ear : IMusicEar
    {
        public List<string> Devices { get; } = [];
        public bool On => true;
        public Task<Heard?> ListenAsync(string song, double bpm, string device, CancellationToken cancel)
        {
            Devices.Add(device);
            return Task.FromResult<Heard?>(new(bpm, [new(0, 60, 0, 1)]));
        }
    }

    [Fact]
    public async Task Each_song_is_heard_once_for_a_device_without_a_name()
    {
        var ear = new Ear();
        using var app = new App { Extra = s => Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IMusicEar>(s, ear) };
        await File.WriteAllTextAsync(Path.Combine((await app.Source.GetFolderAsync(Fixtures.Hash, default))!, "song.egg"), "");
        var ann = await app.Headset("Ann");
        for (int i = 1; i <= 2; i++)
        {
            int misses = i;
            var score = await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(result: n => n < misses ? NoteEventType.miss : NoteEventType.good, change: r => r.info.timestamp = misses.ToString())))));
            var report = await App.Json(await ann.PostAsync($"/api/scores/{score["id"]}/coach", null));
            Assert.Equal(120, (double?)report["music"]!["tempo"]);
        }
        string device = Assert.Single(ear.Devices);
        Assert.DoesNotContain(ann.DefaultRequestHeaders.Authorization!.Parameter!, device);
        Assert.Equal(64, device.Length);
    }

    [Fact]
    public void Tips_about_mistakes_that_were_not_there_are_left_out()
    {
        var missed = Report(i => i == 9 ? NoteEventType.miss : NoteEventType.good);
        Assert.Equal("- Look ahead.", CoachService.Checked("- Look ahead.\n\n- You used the wrong saber at 0:09.\n- Look ahead.\n- You swing too early.", missed));
        Assert.Null(CoachService.Checked("- Wrong direction at 0:09.", missed));
        // The test's bad cuts go against the arrow
        Assert.Equal("- Wrong direction at 0:09.", CoachService.Checked("- Wrong direction at 0:09.", Report(i => i == 9 ? NoteEventType.bad : NoteEventType.good)));
    }

    [Fact]
    public async Task A_model_that_cannot_see_is_asked_again_without_pictures()
    {
        using var server = new HttpListener();
        int port = 20000 + Random.Shared.Next(20000);
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        using var app = new App { Settings = { ["Coach:Ollama"] = $"http://127.0.0.1:{port}" } };
        var ann = await app.Headset("Ann");
        var score = await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()))));
        var asked = new List<JsonNode>();
        var answering = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                var context = await server.GetContextAsync();
                asked.Add((await JsonNode.ParseAsync(context.Request.InputStream))!["messages"]![1]!["content"]!);
                context.Response.StatusCode = i == 0 ? 500 : 200;
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(i == 0 ? """{"error":{"message":"image input is not supported"}}""" : """{"choices":[{"message":{"content":"- Swing wider."}}]}"""));
                context.Response.Close();
            }
        });
        Assert.Equal("- Swing wider.", (string?)(await App.Json(await ann.PostAsync($"/api/scores/{score["id"]}/coach", null)))["advice"]);
        await answering.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(["text", "image_url", "image_url"], asked[0].AsArray().Select(p => (string?)p!["type"]));
        Assert.StartsWith("data:image/png;base64,iVBOR", (string?)asked[0][1]!["image_url"]!["url"]);
        Assert.IsType<string>(asked[1].GetValue<string>());
    }

    [Theory]
    [InlineData("ollama", "/api/chat", """{"message":{"content":"<think>hm</think>\n- Swing wider."}}""")]
    [InlineData("openai", "/v1/chat/completions", """{"choices":[{"message":{"content":"- Swing wider."}}]}""")]
    public async Task Answers_without_a_model_and_uses_it_once_it_runs(string api, string path, string answer)
    {
        using var ollama = new HttpListener();
        int port = 20000 + Random.Shared.Next(20000);
        // Any name: asked as localhost, it must answer at 127.0.0.1 also where localhost means ::1
        ollama.Prefixes.Add($"http://*:{port}/");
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
        await answering.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("- Swing wider.", (string?)helped["advice"]);
        Assert.Equal(path, called);
        // Ollama on a PC reached over Tailscale only answers to its own name
        if (api == "ollama") Assert.Equal(($"localhost:{port}", false), (host, (bool)asked!["think"]!));
        var content = asked!["messages"]![1]!["content"]!;
        string sent = api == "openai" ? (string)content[0]!["text"]! : (string)content!;
        if (api == "ollama") Assert.Equal(2, asked["messages"]![1]!["images"]!.AsArray().Count);
        foreach (string part in new[] { "The run:", "Accuracy so far", "Controller settings", "Every mistake", "best plays:", "worst plays:", "pauses" }) Assert.Contains(part, sent);
        ollama.Stop();
        // Kept: it isn't asked again
        Assert.Equal("- Swing wider.", (string?)(await App.Json(await ann.PostAsync(url, null)))["advice"]);
        Assert.Equal("- Swing wider.", (string?)(await App.Json(await ann.GetAsync(url)))["advice"]);
    }
}
