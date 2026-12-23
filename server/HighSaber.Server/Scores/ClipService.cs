using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Scores;

/// <summary>
/// Short videos of replays, so that a shared link plays where it is pasted, such as in Discord. HyperViewer draws each picture in a
/// browser without a screen, as fast as the processor manages and not in real time, and ffmpeg puts them together with the song.
/// One at a time, at the lowest priority, so that whatever else the computer does comes first.
/// </summary>
public sealed class ClipService : BackgroundService
{
    public const int Width = 1280, Height = 720, Fps = 30;
    const double Seconds = 30;
    const int Keep = 300;

    readonly string folder, browser, ffmpeg, local;
    readonly Store store;
    readonly ReplayFiles replays;
    readonly IMapSource maps;
    readonly ILogger<ClipService> log;
    readonly Channel<long> waiting = Channel.CreateBounded<long>(new BoundedChannelOptions(20) { FullMode = BoundedChannelFullMode.DropWrite });
    readonly HashSet<long> queued = [];
    readonly Dictionary<long, DateTime> failed = [];
    long making;

    /// <summary>Whether this computer can make videos: it has the browser and ffmpeg.</summary>
    public bool Enabled { get; }

    public ClipService(IConfiguration settings, string data, int port, Store store, ReplayFiles replays, IMapSource maps, ILogger<ClipService> log)
    {
        folder = Path.Combine(data, "clips");
        Directory.CreateDirectory(folder);
        (this.store, this.replays, this.maps, this.log) = (store, replays, maps, log);
        local = $"http://127.0.0.1:{port}";
        browser = settings["Clips:Browser"] is { Length: > 0 } b ? b : Find("chromium", "chromium-browser", "google-chrome") ?? "";
        ffmpeg = settings["Clips:Ffmpeg"] is { Length: > 0 } f ? f : Find("ffmpeg") ?? "";
        Enabled = settings.GetValue("Clips:Enabled", true) && File.Exists(browser) && File.Exists(ffmpeg) && OperatingSystem.IsLinux();
    }

    static string? Find(params string[] names) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).SelectMany(d => names.Select(n => Path.Combine(d, n))).FirstOrDefault(File.Exists);

    public string VideoOf(long id) => Path.Combine(folder, $"{id}.mp4");
    public string PosterOf(long id) => Path.Combine(folder, $"{id}.jpg");
    public bool Has(long id) => File.Exists(VideoOf(id));

    /// <summary>ready, making, waiting, failed, or off when this computer can't make videos.</summary>
    public string State(long id)
    {
        if (Has(id)) return "ready";
        lock (queued)
        {
            if (Interlocked.Read(ref making) == id) return "making";
            if (queued.Contains(id)) return "waiting";
            if (failed.TryGetValue(id, out var when) && DateTime.UtcNow - when < TimeSpan.FromHours(1)) return "failed";
        }
        return Enabled ? "none" : "off";
    }

    /// <summary>Asks for a video of a replay. The state after asking.</summary>
    public string Ask(long id)
    {
        string state = State(id);
        if (state != "none") return state;
        lock (queued)
        {
            if (!waiting.Writer.TryWrite(id)) return "busy";
            queued.Add(id);
        }
        return "waiting";
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await foreach (long id in waiting.Reader.ReadAllAsync(stop))
        {
            Interlocked.Exchange(ref making, id);
            lock (queued) queued.Remove(id);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromMinutes(20));
                var watch = Stopwatch.StartNew();
                await MakeAsync(id, limit.Token);
                log.LogInformation("Made the video of replay {Id} in {Seconds:0} s", id, watch.Elapsed.TotalSeconds);
                Tidy();
            }
            catch (Exception e) when (e is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                log.LogWarning("The video of replay {Id} couldn't be made: {Why}", id, e.Message);
                lock (queued) failed[id] = DateTime.UtcNow;
            }
            finally { Interlocked.Exchange(ref making, 0); }
        }
    }

    /// <summary>Only the newest are kept: they are made again when asked.</summary>
    void Tidy()
    {
        foreach (var old in new DirectoryInfo(folder).GetFiles("*.mp4").OrderByDescending(f => f.LastWriteTimeUtc).Skip(Keep))
        {
            old.Delete();
            File.Delete(Path.ChangeExtension(old.FullName, ".jpg"));
        }
    }

    async Task MakeAsync(long id, CancellationToken cancel)
    {
        var score = store.GetScore(id) ?? throw new InvalidOperationException("There is no such score.");
        var bsor = replays.Load(id)?[BsrpFile.Bsor] ?? throw new InvalidOperationException("It has no replay.");
        var (replay, _) = ReplayReader.Read(bsor);
        string mapFolder = await maps.GetFolderAsync(score.Hash, cancel) ?? throw new InvalidOperationException("The map isn't available.");
        string song = MapSceneReader.SongFile(mapFolder) ?? throw new InvalidOperationException("The map has no song.");
        // From just before the first note, for half a minute
        float first = replay.notes.Count > 0 ? replay.notes.Min(n => n.eventTime) : 0, last = replay.frames.Count > 0 ? replay.frames[^1].time : first + (float)Seconds;
        double start = Math.Max(0, first - 2), length = Math.Max(1, Math.Min(Seconds, last - start));
        int frames = (int)Math.Round(length * Fps);

        string profile = Directory.CreateTempSubdirectory("highsaber-clip-").FullName, part = VideoOf(id) + ".part";
        using var chrome = Start(browser, [
            "--headless=new", "--use-angle=swiftshader", "--enable-unsafe-swiftshader", "--mute-audio", "--hide-scrollbars", "--no-first-run", "--no-default-browser-check",
            $"--window-size={Width},{Height}", "--remote-debugging-port=0", "--remote-debugging-address=127.0.0.1", $"--user-data-dir={profile}", "about:blank"], false);
        try
        {
            await using var page = await DevTools.OpenAsync(profile, cancel);
            await page.CallAsync("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = Width, ["height"] = Height, ["deviceScaleFactor"] = 1, ["mobile"] = false }, cancel);
            await page.CallAsync("Page.navigate", new JsonObject { ["url"] = $"{local}/hyperviewer/index.html?score={id}&film=1&renderer=webgl&graphics=realistic&t={start.ToString(System.Globalization.CultureInfo.InvariantCulture)}" }, cancel);
            // Ready when the viewer offers to film, or says what went wrong
            for (var until = DateTime.UtcNow.AddMinutes(4); ; await Task.Delay(500, cancel))
            {
                var ready = await page.EvaluateAsync("window.hyperviewer?.film ? 'ready' : (document.getElementById('progress')?.hidden && !document.getElementById('loading')?.hidden ? 'failed: ' + document.getElementById('message')?.textContent : '')", cancel);
                if (ready == "ready") break;
                if (ready?.StartsWith("failed") == true) throw new InvalidOperationException("The viewer said: " + ready[8..]);
                if (DateTime.UtcNow > until) throw new TimeoutException("The viewer took too long to load.");
            }
            using var encoder = Start(ffmpeg, [
                "-hide_banner", "-loglevel", "error", "-y", "-f", "image2pipe", "-framerate", Fps.ToString(), "-c:v", "mjpeg", "-i", "-",
                "-ss", start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", song,
                "-map", "0:v", "-map", "1:a?", "-t", length.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "26", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-f", "mp4", part], true);
            var input = encoder.StandardInput.BaseStream;
            for (int i = 0; i < frames; i++)
            {
                double t = start + (double)i / Fps;
                await page.EvaluateAsync($"window.hyperviewer.film({t.ToString(System.Globalization.CultureInfo.InvariantCulture)}).then(() => 'ok')", cancel);
                var shot = await page.CallAsync("Page.captureScreenshot", new JsonObject { ["format"] = "jpeg", ["quality"] = 82 }, cancel);
                byte[] jpeg = Convert.FromBase64String(shot["data"]!.GetValue<string>());
                await input.WriteAsync(jpeg, cancel);
                // The still shown before it plays: a moment into the play
                if (i == Math.Min(frames - 1, Fps * 3)) await File.WriteAllBytesAsync(PosterOf(id) + ".part", jpeg, cancel);
            }
            input.Close();
            await encoder.WaitForExitAsync(cancel);
            if (encoder.ExitCode != 0) throw new InvalidOperationException("ffmpeg stopped: " + (await encoder.StandardError.ReadToEndAsync(cancel)).Trim());
            File.Move(PosterOf(id) + ".part", PosterOf(id), true);
            File.Move(part, VideoOf(id), true);
        }
        finally
        {
            try { chrome.Kill(true); } catch (InvalidOperationException) { }
            File.Delete(part);
            File.Delete(PosterOf(id) + ".part");
            try { Directory.Delete(profile, true); } catch (IOException) { }
        }
    }

    /// <summary>A program at the lowest priority.</summary>
    static Process Start(string program, IEnumerable<string> arguments, bool input)
    {
        var info = new ProcessStartInfo("nice") { RedirectStandardInput = input, RedirectStandardError = input, UseShellExecute = false };
        foreach (string a in (string[])["-n", "19", program, .. arguments]) info.ArgumentList.Add(a);
        return Process.Start(info) ?? throw new InvalidOperationException("Couldn't start " + Path.GetFileName(program));
    }

    /// <summary>The Chrome DevTools protocol to the browser's page: commands and their answers.</summary>
    sealed class DevTools : IAsyncDisposable
    {
        readonly ClientWebSocket socket = new();
        int next;

        public static async Task<DevTools> OpenAsync(string profile, CancellationToken cancel)
        {
            // The browser writes where it listens once it has started
            string file = Path.Combine(profile, "DevToolsActivePort");
            for (int i = 0; !File.Exists(file); i++) { if (i > 100) throw new TimeoutException("The browser didn't start."); await Task.Delay(200, cancel); }
            string port = (await File.ReadAllLinesAsync(file, cancel))[0];
            using var http = new HttpClient();
            JsonArray? pages = null;
            for (int i = 0; i < 50 && pages?.Any(p => p?["type"]?.ToString() == "page") != true; i++) { pages = JsonNode.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json", cancel))?.AsArray(); await Task.Delay(100, cancel); }
            string address = pages!.First(p => p?["type"]?.ToString() == "page")!["webSocketDebuggerUrl"]!.ToString();
            var made = new DevTools();
            made.socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
            await made.socket.ConnectAsync(new Uri(address), cancel);
            return made;
        }

        public async Task<JsonNode> CallAsync(string method, JsonObject parameters, CancellationToken cancel)
        {
            int id = ++next;
            await socket.SendAsync(Encoding.UTF8.GetBytes(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString()), WebSocketMessageType.Text, true, cancel);
            var buffer = new byte[1 << 16];
            while (true)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult got;
                do { got = await socket.ReceiveAsync(buffer, cancel); message.Write(buffer, 0, got.Count); } while (!got.EndOfMessage);
                if (got.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("The browser closed.");
                var answer = JsonNode.Parse(message.ToArray());
                // Events come in between
                if (answer?["id"]?.GetValue<int>() != id) continue;
                if (answer["error"] is { } error) throw new InvalidOperationException($"{method}: {error["message"]}");
                return answer["result"] ?? new JsonObject();
            }
        }

        public async Task<string?> EvaluateAsync(string expression, CancellationToken cancel)
        {
            var result = await CallAsync("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["awaitPromise"] = true, ["returnByValue"] = true }, cancel);
            if (result["exceptionDetails"] is { } problem) throw new InvalidOperationException("In the viewer: " + (problem["exception"]?["description"] ?? problem["text"]));
            return result["result"]?["value"]?.ToString();
        }

        public async ValueTask DisposeAsync()
        {
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch (Exception e) when (e is WebSocketException or InvalidOperationException) { }
            socket.Dispose();
        }
    }
}
