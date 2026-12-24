using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Scores;

/// <summary>
/// Videos of replays, so that a link plays where it is pasted, such as in Discord. Those look at a link once and remember what they saw, so
/// the videos are made ahead: first what somebody asked for, then the newest replays. HyperViewer draws each picture in a browser without a
/// screen, on the graphics card where there is one, and ffmpeg puts them together with the song. One at a time, at the lowest priority.
/// </summary>
public sealed class ClipService : BackgroundService
{
    public const int Width = 1280, Height = 720, Fps = 30;
    // Whole replays on a graphics card. The processor alone is many times slower, and makes only the beginning
    const double Longest = 600, Short = 30;
    // Where a video is pasted, a large one starts slowly or not at all
    const double MostBits = 48e6 * 8, MostRate = 4e6, Sound = 128e3;

    readonly string folder, browser, ffmpeg, local;
    readonly Store store;
    readonly ReplayFiles replays;
    readonly IMapSource maps;
    readonly ILogger<ClipService> log;
    readonly List<long> asked = [];
    readonly SemaphoreSlim wake = new(0);
    readonly bool ahead, card;
    readonly long room;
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
        ahead = settings.GetValue("Clips:Ahead", true);
        room = (long)(settings.GetValue("Clips:Gigabytes", 20.0) * 1e9);
        card = settings.GetValue("Clips:GraphicsCard", Directory.Exists("/dev/dri"));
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
        lock (asked)
        {
            if (Interlocked.Read(ref making) == id) return "making";
            if (asked.Contains(id)) return "waiting";
            if (failed.TryGetValue(id, out var when) && DateTime.UtcNow - when < TimeSpan.FromHours(1)) return "failed";
        }
        return Enabled ? "none" : "off";
    }

    /// <summary>Asks for a video of a replay. The state after asking.</summary>
    public string Ask(long id)
    {
        string state = State(id);
        if (state != "none") return state;
        lock (asked)
        {
            if (asked.Count >= 20) return "busy";
            asked.Add(id);
        }
        wake.Release();
        return "waiting";
    }

    /// <summary>The replay to make a video of now: one that was asked for, or the newest without one while there is room.</summary>
    internal long? Next()
    {
        lock (asked) if (asked.Count > 0) { long first = asked[0]; asked.RemoveAt(0); return first; }
        if (!ahead || Used() >= room) return null;
        lock (asked) return replays.Sizes().Keys.OrderDescending().Where(id => !Has(id) && !store.IsAttempt(id) && !(failed.TryGetValue(id, out var when) && DateTime.UtcNow - when < TimeSpan.FromDays(1))).Select(id => (long?)id).FirstOrDefault();
    }

    long Used() => new DirectoryInfo(folder).EnumerateFiles().Sum(f => f.Length);

    /// <summary>Whether the computer has other work. What nobody asked for can wait then.</summary>
    static bool Busy() => File.Exists("/proc/loadavg") && double.TryParse(File.ReadAllText("/proc/loadavg").Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture, out double load) && load > Environment.ProcessorCount * .6;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!Enabled) return;
        // What a stopped server left behind
        foreach (string left in Directory.EnumerateFiles(folder, "*.tmp")) File.Delete(left);
        while (!stop.IsCancellationRequested)
        {
            bool quiet; lock (asked) quiet = asked.Count == 0;
            if (quiet && Busy() || Next() is not { } id) { await wake.WaitAsync(TimeSpan.FromSeconds(30), stop); continue; }
            Interlocked.Exchange(ref making, id);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromMinutes(45));
                var watch = Stopwatch.StartNew();
                try { await MakeAsync(id, card, limit.Token); }
                catch (Exception e) when (card && e is not OperationCanceledException)
                {
                    log.LogWarning("The graphics card couldn't make the video of replay {Id}: {Why}", id, e.Message);
                    await MakeAsync(id, false, limit.Token);
                }
                log.LogInformation("Made the video of replay {Id} in {Seconds:0} s", id, watch.Elapsed.TotalSeconds);
                Tidy();
            }
            catch (Exception e) when (e is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                log.LogWarning("The video of replay {Id} couldn't be made: {Why}", id, e.Message);
                lock (asked) failed[id] = DateTime.UtcNow;
            }
            finally { Interlocked.Exchange(ref making, 0); }
        }
    }

    /// <summary>Videos of replays that are gone go too, and the oldest when there are too many. Those are made again when asked for.</summary>
    internal void Tidy()
    {
        long used = Used();
        foreach (var old in new DirectoryInfo(folder).GetFiles("*.mp4").OrderBy(f => f.LastWriteTimeUtc))
        {
            bool gone = long.TryParse(Path.GetFileNameWithoutExtension(old.Name), out long id) && !replays.Has(id);
            if (!gone && used <= room) continue;
            used -= old.Length;
            old.Delete();
            File.Delete(Path.ChangeExtension(old.FullName, ".jpg"));
        }
    }

    async Task MakeAsync(long id, bool drawn, CancellationToken cancel)
    {
        var score = store.GetScore(id) ?? throw new InvalidOperationException("There is no such score.");
        var bsor = replays.Load(id)?[BsrpFile.Bsor] ?? throw new InvalidOperationException("It has no replay.");
        var (replay, _) = ReplayReader.Read(bsor);
        // The game's own songs have no files here, so their videos are silent
        bool silent = GameSongs.Is(score.Hash);
        string mapFolder = silent ? "" : await maps.GetFolderAsync(score.Hash, cancel) ?? throw new InvalidOperationException("The map isn't available.");
        string song = silent ? "" : MapSceneReader.SongFile(mapFolder) ?? throw new InvalidOperationException("The map has no song.");
        // From just before the first note to the end of the run
        float first = replay.notes.Count > 0 ? replay.notes.Min(n => n.eventTime) : 0, last = replay.frames.Count > 0 ? replay.frames[^1].time : first + (float)Short;
        double start = Math.Max(0, first - 2), length = Math.Max(1, Math.Min(drawn ? Longest : Short, last - start));
        int frames = (int)Math.Round(length * Fps);

        string profile = Directory.CreateTempSubdirectory("highsaber-clip-").FullName, part = VideoOf(id) + ".tmp";
        using var chrome = Start(browser, [
            "--headless=new", .. drawn ? (string[])["--use-angle=gl-egl", "--ignore-gpu-blocklist"] : ["--use-angle=swiftshader", "--enable-unsafe-swiftshader"], "--mute-audio", "--hide-scrollbars", "--no-first-run", "--no-default-browser-check",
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
            int rate = (int)Math.Min(MostRate, MostBits / length - Sound);
            using var encoder = Start(ffmpeg, [
                "-hide_banner", "-loglevel", "error", "-y", "-f", "image2pipe", "-framerate", Fps.ToString(), "-c:v", "mjpeg", "-i", "-",
                .. silent ? (string[])[] : ["-ss", start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", song],
                "-map", "0:v", .. silent ? (string[])[] : ["-map", "1:a?"], "-t", length.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                "-c:v", "libx264", "-preset", "fast", "-crf", "24", "-maxrate", rate.ToString(), "-bufsize", (rate * 2).ToString(), "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-f", "mp4", part], true);
            var input = encoder.StandardInput.BaseStream;
            for (int i = 0; i < frames; i++)
            {
                double t = start + (double)i / Fps;
                await page.EvaluateAsync($"window.hyperviewer.film({t.ToString(System.Globalization.CultureInfo.InvariantCulture)}).then(() => 'ok')", cancel);
                var shot = await page.CallAsync("Page.captureScreenshot", new JsonObject { ["format"] = "jpeg", ["quality"] = 82 }, cancel);
                byte[] jpeg = Convert.FromBase64String(shot["data"]!.GetValue<string>());
                await input.WriteAsync(jpeg, cancel);
                // The still shown before it plays: a moment into the play
                if (i == Math.Min(frames - 1, Fps * 3)) await File.WriteAllBytesAsync(PosterOf(id) + ".tmp", jpeg, cancel);
            }
            input.Close();
            await encoder.WaitForExitAsync(cancel);
            if (encoder.ExitCode != 0) throw new InvalidOperationException("ffmpeg stopped: " + (await encoder.StandardError.ReadToEndAsync(cancel)).Trim());
            File.Move(PosterOf(id) + ".tmp", PosterOf(id), true);
            File.Move(part, VideoOf(id), true);
        }
        finally
        {
            try { chrome.Kill(true); } catch (InvalidOperationException) { }
            File.Delete(part);
            File.Delete(PosterOf(id) + ".tmp");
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
