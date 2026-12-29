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
/// every replay needs one before its link is pasted. A whole replay takes minutes, so each first gets a video of its beginning, and whole ones
/// take their places afterwards. A link that is pasted even sooner gets the song with its cover, which takes a second (StillAsync). HyperViewer draws each picture in a browser without a
/// screen, on the graphics card where there is one, and ffmpeg puts them together with the song. One at a time, at the lowest priority.
/// </summary>
public sealed class ClipService : BackgroundService
{
    public const int Width = 1280, Height = 720, Fps = 30;
    // Whole replays on a graphics card. The processor alone is many times slower, and makes only the beginning
    const double Longest = 600, Short = 30, Beginning = 15;
    // Where a video is pasted, a large one starts slowly or not at all
    const double MostBits = 48e6 * 8, MostRate = 4e6, Sound = 128e3;

    readonly string folder, stills, browser, ffmpeg, av2, local;
    readonly Store store;
    readonly ReplayFiles replays;
    readonly IMapSource maps;
    readonly ILogger<ClipService> log;
    readonly List<long> asked = [];
    readonly List<(long Id, CopyKind Kind)> copiesAsked = [];
    readonly Dictionary<(long, CopyKind), DateTime> copiesFailed = [];
    (long Id, CopyKind Kind)? makingCopy;
    readonly SemaphoreSlim wake = new(0), drawing = new(2);
    readonly bool ahead, card;
    readonly long room;
    readonly Dictionary<long, DateTime> failed = [];
    long making;
    DateTime tidied;

    /// <summary>How long a video, and its copies, are kept after the newest of them was made (Clips:KeepHours, 6). It is made again when someone asks.</summary>
    public TimeSpan Keep { get; }

    /// <summary>Whether this computer can make videos: it has the browser and ffmpeg.</summary>
    public bool Enabled { get; }
    /// <summary>Whether it can make copies of this kind. AV2 needs SVT-AV2's svtav2 (Clips:SvtAv2, or on the PATH); HEVC needs only ffmpeg.</summary>
    public bool CopiesEnabled(CopyKind kind) => Enabled && (kind != CopyKind.Av2 || File.Exists(av2));

    public ClipService(IConfiguration settings, string data, int port, Store store, ReplayFiles replays, IMapSource maps, ILogger<ClipService> log)
    {
        folder = Path.Combine(data, "clips");
        Directory.CreateDirectory(folder);
        // Beside the others, as they needn't be copied to a second server
        stills = Path.Combine(data, "stills");
        (this.store, this.replays, this.maps, this.log) = (store, replays, maps, log);
        local = $"http://127.0.0.1:{port}";
        browser = settings["Clips:Browser"] is { Length: > 0 } b ? b : Find("chromium", "chromium-browser", "google-chrome") ?? "";
        ffmpeg = !settings.GetValue("Clips:Enabled", true) ? "" : settings["Clips:Ffmpeg"] is { Length: > 0 } f ? f : Find("ffmpeg") ?? "";
        av2 = settings["Clips:SvtAv2"] is { Length: > 0 } a ? a : Find("svtav2") ?? "";
        ahead = settings.GetValue("Clips:Ahead", true);
        room = (long)(settings.GetValue("Clips:Gigabytes", 20.0) * 1e9);
        card = settings.GetValue("Clips:GraphicsCard", Directory.Exists("/dev/dri"));
        Keep = TimeSpan.FromHours(Math.Max(.1, settings.GetValue("Clips:KeepHours", 6.0)));
        Enabled = File.Exists(browser) && File.Exists(ffmpeg) && OperatingSystem.IsLinux();
    }

    static string? Find(params string[] names) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).SelectMany(d => names.Select(n => Path.Combine(d, n))).FirstOrDefault(File.Exists);

    public string VideoOf(long id) => Path.Combine(folder, $"{id}.mp4");
    public string PosterOf(long id) => Path.Combine(folder, $"{id}.jpg");
    public bool Has(long id) => File.Exists(VideoOf(id));
    /// <summary>Runs on the game's own songs get no video.</summary>
    public bool Barred(long id) => store.GetScore(id) is { } score && GameSongs.Is(score.Hash);
    /// <summary>Beside a video that is only the beginning, until the whole one is made.</summary>
    string MarkOf(long id) => Path.Combine(folder, $"{id}.beginning");
    public bool Whole(long id) => Has(id) && !File.Exists(MarkOf(id));
    public string StillOf(long id) => Path.Combine(stills, $"{id}.mp4");
    /// <summary>Beside a replay whose video was deleted after its hours, so that it isn't made again unless somebody asks for it.</summary>
    string ExpiredOf(long id) => Path.Combine(folder, $"{id}.expired");

    /// <summary>When the newest of the video and its copies was made. Null: there is no video.</summary>
    public DateTime? MadeAt(long id) => !Has(id) ? null
        : Enum.GetValues<CopyKind>().Select(k => CopyOf(id, k)).Where(File.Exists).Select(File.GetLastWriteTimeUtc).Append(File.GetLastWriteTimeUtc(VideoOf(id))).Max();
    /// <summary>When the video is deleted. Null: there is none.</summary>
    public DateTime? GoneAt(long id) => MadeAt(id) + Keep;
    /// <summary>
    /// A copy of the whole video in another format, made only when the owner asks. AV2: without sound, as IVF, as SVT-AV2 writes only that and no
    /// player or browser plays AV2 yet. HEVC: an MP4 with the same sound, smaller than the H264 one.
    /// </summary>
    public string CopyOf(long id, CopyKind kind) => Path.Combine(folder, kind == CopyKind.Av2 ? $"{id}.av2.ivf" : $"{id}.hevc.mp4");

    /// <summary>ready, making, waiting (also while the whole video it is made from is on its way), failed, or off.</summary>
    public string CopyState(long id, CopyKind kind)
    {
        if (Barred(id)) return "off";
        if (File.Exists(CopyOf(id, kind))) return "ready";
        lock (asked)
        {
            if (makingCopy == (id, kind)) return "making";
            if (copiesAsked.Contains((id, kind))) return "waiting";
            if (copiesFailed.TryGetValue((id, kind), out var when) && DateTime.UtcNow - when < TimeSpan.FromHours(1)) return "failed";
        }
        return CopiesEnabled(kind) ? "none" : "off";
    }

    /// <summary>Asks for a copy, made from the whole video, which is asked for too when it isn't there.</summary>
    public string AskCopy(long id, CopyKind kind)
    {
        if (!CopiesEnabled(kind) || Barred(id) || File.Exists(CopyOf(id, kind))) return CopyState(id, kind);
        if (!Whole(id)) Ask(id);
        lock (asked)
        {
            copiesFailed.Remove((id, kind));
            if (!copiesAsked.Contains((id, kind)) && makingCopy != (id, kind)) { copiesAsked.Add((id, kind)); wake.Release(); }
        }
        return CopyState(id, kind);
    }

    /// <summary>The next copy whose whole video is there, in the order they were asked for.</summary>
    (long Id, CopyKind Kind)? NextCopy()
    {
        lock (asked)
        {
            copiesAsked.RemoveAll(c => File.Exists(CopyOf(c.Id, c.Kind)) || !replays.Has(c.Id));
            return copiesAsked.Find(c => Whole(c.Id)) is { Id: > 0 } next ? next : null;
        }
    }

    /// <summary>What a link can play now, as the end of the video's address, which differs so that nobody keeps the shorter one. Null: nothing.</summary>
    public string? Playable(long id) => Barred(id) ? null : Whole(id) ? "" : Has(id) ? "?v=beginning" : File.Exists(StillOf(id)) ? "?v=still" : null;

    /// <summary>ready, making, waiting, failed, or off when this computer can't make videos.</summary>
    public string State(long id)
    {
        if (Barred(id)) return "off";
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
        if (!Enabled || Barred(id) || Whole(id)) return State(id);
        lock (asked)
        {
            bool known = asked.Contains(id) || Interlocked.Read(ref making) == id || failed.TryGetValue(id, out var when) && DateTime.UtcNow - when < TimeSpan.FromHours(1);
            if (!known && asked.Count >= 20) return Has(id) ? "ready" : "busy";
            if (!known) { asked.Add(id); wake.Release(); }
        }
        return State(id);
    }

    /// <summary>
    /// The replay to make a video of now. Those without any come first, as their links play nothing of the run: what was asked for, then the newest.
    /// Then whole videos, in the same order, while there is room. Attempts only get their beginning, and none while only their player can see them, unless asked for.
    /// </summary>
    internal (long Id, bool Beginning)? Next()
    {
        lock (asked)
        {
            asked.RemoveAll(Whole);
            if (asked.Find(id => !Has(id)) is > 0 and var first) return (first, true);
            var able = !ahead || Used() >= room ? [] : replays.Sizes().Keys.OrderDescending().Where(id => !Whole(id) && !File.Exists(ExpiredOf(id)) && !store.IsPrivate(id) && !Barred(id) && !(failed.TryGetValue(id, out var when) && DateTime.UtcNow - when < TimeSpan.FromDays(1))).ToList();
            if (able.Where(id => !Has(id)).OrderBy(id => store.IsAttempt(id)).FirstOrDefault() is > 0 and var missing) return (missing, true);
            if (asked.Count > 0) return (asked[0], false);
            return able.Find(id => !store.IsAttempt(id)) is > 0 and var next ? (next, false) : null;
        }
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
            if (DateTime.UtcNow - tidied > TimeSpan.FromMinutes(1)) { try { Tidy(); } catch (IOException e) { log.LogWarning("The videos couldn't be tidied: {Why}", e.Message); } }
            bool quiet; lock (asked) quiet = asked.Count == 0;
            // Copies are only made when asked for, and only of whole videos, once the videos asked for are made
            if (quiet && NextCopy() is { } copy) { await MakeCopySafely(copy.Id, copy.Kind, stop); continue; }
            if (quiet && Busy() || Next() is not var (id, beginning)) { await wake.WaitAsync(TimeSpan.FromSeconds(30), stop); continue; }
            Interlocked.Exchange(ref making, id);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromMinutes(45));
                var watch = Stopwatch.StartNew();
                try { await MakeAsync(id, card, beginning, limit.Token); }
                catch (Exception e) when (card && e is not OperationCanceledException)
                {
                    log.LogWarning("The graphics card couldn't make the video of replay {Id}: {Why}", id, e.Message);
                    await MakeAsync(id, false, beginning, limit.Token);
                }
                log.LogInformation("Made the {What} video of replay {Id} in {Seconds:0} s", Whole(id) ? "whole" : "first", id, watch.Elapsed.TotalSeconds);
                Tidy();
            }
            catch (Exception e) when (e is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                log.LogWarning("The video of replay {Id} couldn't be made: {Why}", id, e.Message);
                lock (asked) { failed[id] = DateTime.UtcNow; asked.Remove(id); }
            }
            finally { Interlocked.Exchange(ref making, 0); }
        }
    }

    async Task MakeCopySafely(long id, CopyKind kind, CancellationToken stop)
    {
        lock (asked) makingCopy = (id, kind);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            // SVT-AV2 is slow: its fastest preset uses fewer than three threads, and made 11 pictures a second of 128 x 128 on the owner's
            // computer, so a whole 720p video can take most of a day
            limit.CancelAfter(kind == CopyKind.Av2 ? TimeSpan.FromHours(24) : TimeSpan.FromHours(2));
            var watch = Stopwatch.StartNew();
            await MakeCopyAsync(id, kind, limit.Token);
            log.LogInformation("Made the {Kind} copy of replay {Id} in {Seconds:0} s", kind, id, watch.Elapsed.TotalSeconds);
        }
        catch (Exception e) when (e is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            log.LogWarning("The {Kind} copy of replay {Id} couldn't be made: {Why}", kind, id, e.Message);
            lock (asked) copiesFailed[(id, kind)] = DateTime.UtcNow;
        }
        finally
        {
            lock (asked) { copiesAsked.Remove((id, kind)); makingCopy = null; }
        }
    }

    /// <summary>
    /// AV2: ffmpeg turns the whole video back into pictures, and SVT-AV2 encodes them at its fastest preset. HEVC: ffmpeg's x265 encodes it on
    /// the processor, with two threads, and copies the sound. Both at the lowest priority.
    /// </summary>
    async Task MakeCopyAsync(long id, CopyKind kind, CancellationToken cancel)
    {
        string part = CopyOf(id, kind) + ".tmp";
        try
        {
            if (kind == CopyKind.Hevc)
            {
                using var x265 = Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", VideoOf(id), "-map", "0:v:0", "-map", "0:a?",
                    "-c:v", "libx265", "-preset", "medium", "-crf", "26", "-x265-params", "pools=2:log-level=error", "-pix_fmt", "yuv420p", "-tag:v", "hvc1",
                    "-c:a", "copy", "-movflags", "+faststart", "-f", "mp4", part], true);
                x265.StandardInput.Close();
                var said = x265.StandardError.ReadToEndAsync(cancel);
                try { await x265.WaitForExitAsync(cancel); }
                catch { try { x265.Kill(true); } catch (InvalidOperationException) { } throw; }
                if (x265.ExitCode != 0) throw new InvalidOperationException("ffmpeg stopped: " + (await said).Trim());
                File.Move(part, CopyOf(id, kind), true);
                return;
            }
            using var decoder = Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", "-i", VideoOf(id), "-map", "0:v:0", "-pix_fmt", "yuv420p", "-f", "yuv4mpegpipe", "-"], false, output: true);
            using var encoder = Start(av2, ["-i", "stdin", "-b", part, "--preset", "5", "--crf", "140", "--lp", "0"], true);
            try
            {
                var pipe = decoder.StandardOutput.BaseStream.CopyToAsync(encoder.StandardInput.BaseStream, cancel).ContinueWith(_ => encoder.StandardInput.Close(), TaskScheduler.Default);
                // what the encoder says goes on all the time, so it is read as it comes, and its end kept
                var said = encoder.StandardError.ReadToEndAsync(cancel);
                await pipe;
                await decoder.WaitForExitAsync(cancel);
                await encoder.WaitForExitAsync(cancel);
                if (decoder.ExitCode != 0) throw new InvalidOperationException("ffmpeg stopped.");
                if (encoder.ExitCode != 0) throw new InvalidOperationException("svtav2 stopped: " + string.Join(' ', (await said).Trim().Split('\n').TakeLast(3)));
                File.Move(part, CopyOf(id, kind), true);
            }
            catch
            {
                try { decoder.Kill(true); } catch (InvalidOperationException) { }
                try { encoder.Kill(true); } catch (InvalidOperationException) { }
                throw;
            }
        }
        finally { File.Delete(part); }
    }

    /// <summary>
    /// Videos go 6 hours after they were made (Keep), and those of replays that are gone, and the oldest when there are too many. Those are made again when asked
    /// for. One that a copy is being made from stays until the copy is done, and its hours count from the copy.
    /// </summary>
    internal void Tidy()
    {
        tidied = DateTime.UtcNow;
        long used = Used();
        var busy = new HashSet<long> { Interlocked.Read(ref making) };
        lock (asked)
        {
            foreach (var c in copiesAsked) busy.Add(c.Id);
            if (makingCopy is { } m) busy.Add(m.Id);
        }
        // The videos themselves: copies, such as {id}.hevc.mp4, go with them
        foreach (var old in new DirectoryInfo(folder).GetFiles("*.mp4").Where(f => long.TryParse(Path.GetFileNameWithoutExtension(f.Name), out _)).OrderBy(f => f.LastWriteTimeUtc))
        {
            long id = long.Parse(Path.GetFileNameWithoutExtension(old.Name));
            bool gone = !replays.Has(id), expired = !busy.Contains(id) && DateTime.UtcNow - (MadeAt(id) ?? old.LastWriteTimeUtc) > Keep;
            if (!gone && !expired && used <= room) continue;
            used -= old.Length;
            old.Delete();
            File.Delete(Path.ChangeExtension(old.FullName, ".jpg"));
            File.Delete(Path.ChangeExtension(old.FullName, ".beginning"));
            foreach (var kind in Enum.GetValues<CopyKind>()) File.Delete(CopyOf(id, kind));
            if (expired && !gone) { File.WriteAllText(ExpiredOf(id), ""); log.LogInformation("Deleted the video of replay {Id} after {Hours:0.#} hours", id, Keep.TotalHours); }
        }
        foreach (string mark in Directory.EnumerateFiles(folder, "*.expired")) if (!long.TryParse(Path.GetFileNameWithoutExtension(mark), out long id) || !replays.Has(id)) File.Delete(mark);
        if (Directory.Exists(stills)) foreach (string still in Directory.EnumerateFiles(stills, "*.mp4")) if (long.TryParse(Path.GetFileNameWithoutExtension(still), out long id) && (Has(id) || !replays.Has(id))) File.Delete(still);
    }

    async Task MakeAsync(long id, bool drawn, bool beginning, CancellationToken cancel)
    {
        var score = store.GetScore(id) ?? throw new InvalidOperationException("There is no such score.");
        var bsor = replays.Load(id)?[BsrpFile.Bsor] ?? throw new InvalidOperationException("It has no replay.");
        var (replay, _) = ReplayReader.Read(bsor);
        string mapFolder = await maps.GetFolderAsync(score.Hash, cancel) ?? throw new InvalidOperationException("The map isn't available.");
        string song = MapSceneReader.SongFile(mapFolder) ?? throw new InvalidOperationException("The map has no song.");
        // From just before the first note to the end of the run
        float first = replay.notes.Count > 0 ? replay.notes.Min(n => n.eventTime) : 0, last = replay.frames.Count > 0 ? replay.frames[^1].time : first + (float)Short;
        double start = Math.Max(0, first - 2), whole = Math.Max(1, Math.Min(drawn ? Longest : Short, last - start)), length = beginning ? Math.Min(Beginning, whole) : whole;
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
                "-ss", start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", song,
                "-map", "0:v", "-map", "1:a?", "-t", length.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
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
            if (length < whole) await File.WriteAllTextAsync(MarkOf(id), "", cancel);
            File.Move(part, VideoOf(id), true);
            if (length >= whole) File.Delete(MarkOf(id));
        }
        finally
        {
            try { chrome.Kill(true); } catch (InvalidOperationException) { }
            File.Delete(part);
            File.Delete(PosterOf(id) + ".tmp");
            try { Directory.Delete(profile, true); } catch (IOException) { }
        }
    }

    /// <summary>The song with its cover, for a link that is read before the replay has a video. False when that can't be made, or not in time.</summary>
    public async Task<bool> StillAsync(long id, string logo, CancellationToken cancel)
    {
        if (!File.Exists(ffmpeg) || store.GetScore(id) is not { } score || GameSongs.Is(score.Hash)) return false;
        if (Has(id) || File.Exists(StillOf(id))) return true;
        string part = StillOf(id) + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            await drawing.WaitAsync(limit.Token);
            try
            {
                Directory.CreateDirectory(stills);
                string? map = await maps.GetFolderAsync(score.Hash, limit.Token), song = map == null ? null : MapSceneReader.SongFile(map);
                string cover = map == null ? logo : MapSceneReader.Inside(map, MapSceneReader.Find(map, score.Mode, score.Difficulty)?.Cover) ?? logo;
                double start = 0;
                if (song != null && replays.Load(id)?[BsrpFile.Bsor] is { } bsor && ReplayReader.Read(bsor).Item1 is { notes.Count: > 0 } replay) start = Math.Max(0, replay.notes.Min(n => n.eventTime) - 2);
                string size = $"{Width}:{Height}";
                var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false };
                // The cover in the middle, and large and blurred behind it. It is drawn once, and then repeated
                foreach (string a in (string[])["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", cover, .. song == null ? (string[])[] : ["-ss", start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", song],
                    "-filter_complex", $"[0:v]split[a][b];[a]scale={size}:force_original_aspect_ratio=increase,crop={size},boxblur=40:3,eq=brightness=-0.15[back];[b]scale=480:480:force_original_aspect_ratio=decrease[front];[back][front]overlay=(W-w)/2:(H-h)/2,format=yuv420p,loop=loop=-1:size=1:start=0,fps=5[v]",
                    "-map", "[v]", .. song == null ? (string[])[] : ["-map", "1:a:0"], "-t", Beginning.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "-c:v", "libx264", "-preset", "ultrafast", "-tune", "stillimage", "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-f", "mp4", part]) info.ArgumentList.Add(a);
                using var program = Process.Start(info)!;
                try { await program.WaitForExitAsync(limit.Token); }
                catch (OperationCanceledException) { program.Kill(true); throw; }
                if (program.ExitCode != 0) return false;
                File.Move(part, StillOf(id), true);
                return true;
            }
            finally { drawing.Release(); }
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            log.LogWarning("The song and cover of replay {Id} couldn't be put together: {Why}", id, e.Message);
            return false;
        }
        finally { if (Directory.Exists(stills)) File.Delete(part); }
    }

    /// <summary>A program at the lowest priority.</summary>
    static Process Start(string program, IEnumerable<string> arguments, bool input, bool output = false)
    {
        var info = new ProcessStartInfo("nice") { RedirectStandardInput = input, RedirectStandardError = input, RedirectStandardOutput = output, UseShellExecute = false };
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

/// <summary>The formats that whole videos can be copied into, for the owner.</summary>
public enum CopyKind { Av2, Hevc }
