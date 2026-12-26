using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HighSaber.Server.Scores;
using Microsoft.Data.Sqlite;

namespace HighSaber.Server.Relay;

public sealed class RelayOptions
{
    /// <summary>The same long secret on both servers. Empty: there is no second server.</summary>
    public string Key { get; set; } = "";
    /// <summary>Where the other server is on a private network, such as http://100.64.0.2:7490.</summary>
    public string Other { get; set; } = "";
    /// <summary>True on the server that only helps out while the other one is away. It never runs a model.</summary>
    public bool Backup { get; set; }
    /// <summary>The command that connects PublicUrl to this server. It only runs while this server leads.</summary>
    public string Tunnel { get; set; } = "";
    /// <summary>How long PublicUrl has to be without a server before the backup takes over.</summary>
    public int AfterSeconds { get; set; } = 60;
    /// <summary>How long the main server waits at its start for the backup's answer. After the PC started it is a minute, as its network may need that.</summary>
    public int WaitSeconds { get; set; } = 5;
    /// <summary>How often the backup copies what changed.</summary>
    public int EverySeconds { get; set; } = 60;
    /// <summary>More folders that both servers keep the same, by a name that is the same on both, such as those of the program at SiteServer.</summary>
    public Dictionary<string, string> Also { get; set; } = [];
}

/// <summary>
/// Two servers with one address. The main one leads and the backup copies it. When the main one is gone, the backup leads;
/// when it comes back, it first collects everything from the backup and then leads again.
/// Changing between the two is a restart, so a server never has to swap its database while it is used.
/// </summary>
public sealed class RelayService : IDisposable
{
    /// <summary>systemd starts the program again after this.</summary>
    public const int Restart = 75;
    static readonly TimeSpan look = TimeSpan.FromSeconds(10), stale = TimeSpan.FromSeconds(30), pauseLasts = TimeSpan.FromMinutes(3);

    readonly RelayOptions options;
    readonly string data, program, publicUrl, file;
    readonly Dictionary<string, string> also;
    readonly ILogger log;
    readonly TimeProvider time;
    readonly HttpClient open;
    readonly SemaphoreSlim checking = new(1, 1);
    DateTimeOffset lastLook, pausedUntil;

    public RelayFiles Files { get; }
    public RelayClient Other { get; }
    public RelayState State { get; private set; }
    public RelayOptions Options => options;
    public bool Paused => time.GetUtcNow() < pausedUntil;
    /// <summary>When the other server last asked something here.</summary>
    DateTimeOffset otherSeen;
    bool leaving;
    /// <summary>For the page that visitors get while neither server is connected (cloudflare/moving.js): whether the other one would take over, and after how long.</summary>
    public object Moving => new { ready = leaving || time.GetUtcNow() - otherSeen < pauseLasts, seconds = leaving ? handingOver : options.AfterSeconds + 30 };
    const int handingOver = 30;

    /// <summary>Has that page's program ask again now. Without one, nothing happens.</summary>
    public async Task AnnounceAsync(CancellationToken cancel)
    {
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        soon.CancelAfter(TimeSpan.FromSeconds(4));
        try { using var _ = await open.GetAsync(publicUrl.TrimEnd('/') + "/moving", HttpCompletionOption.ResponseHeadersRead, soon.Token); }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested) { }
    }

    /// <summary>Ends the program so that it starts again in its new part.</summary>
    public Action Leave { get; set; } = () => { };

    /// <summary>other and open can be given for tests: how to reach the other server, and PublicUrl.</summary>
    public RelayService(RelayOptions options, string data, string program, string publicUrl, ILogger log, TimeProvider time, HttpClient? other = null, HttpClient? open = null)
    {
        if (options.Key.Length < 32) throw new InvalidOperationException("Relay:Key needs at least 32 characters.");
        (this.options, this.data, this.program, this.publicUrl, this.log, this.time) = (options, data, program.TrimEnd('/'), publicUrl, log, time);
        other ??= new HttpClient { BaseAddress = new Uri(options.Other.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(10) };
        other.DefaultRequestHeaders.Authorization = new("Relay", options.Key);
        this.open = open ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
        Other = new(other);
        if (options.Also.FirstOrDefault(a => a.Key.ToLowerInvariant() is RelayFiles.Data or RelayFiles.Program || !a.Key.All(char.IsAsciiLetterOrDigit) || !Path.IsPathFullyQualified(a.Value)) is { Key: not null } odd)
            throw new InvalidOperationException($"Relay:Also:{odd.Key} needs a name of letters and digits, other than data and program, and a full path.");
        also = options.Also.ToDictionary(a => a.Key.ToLowerInvariant(), a => a.Value);
        Files = new(data, program, also);
        file = Path.Combine(data, "relay.json");
        State = File.Exists(file) ? JsonSerializer.Deserialize<RelayState>(File.ReadAllText(file))! : new(!options.Backup, 0);
        Copied = File.Exists(CopiedMark);
    }

    string Database => Path.Combine(data, "highsaber.db");
    string Next => Database + ".new";
    string CopiedMark => Path.Combine(data, "relay-copied");
    string Again => Path.Combine(data, "relay-again");
    /// <summary>Whether everything has been copied at least once. Before that the backup can't stand in.</summary>
    public bool Copied { get; private set; }

    void Set(RelayState state)
    {
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(state));
        File.Move(file + ".tmp", file, true);
        State = state;
    }

    // ---- answering the other server ----

    public bool Knows(HttpContext context) =>
        context.Request.Headers.Authorization.ToString() is { } header && header.StartsWith("Relay ", StringComparison.Ordinal)
        && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(header[6..])), SHA256.HashData(Encoding.UTF8.GetBytes(options.Key)));

    /// <summary>Everything under /api/relay. To anybody without the key, or through a tunnel, there is nothing here.</summary>
    public async Task AnswerAsync(HttpContext context, bool forwarded)
    {
        var (request, response) = (context.Request, context.Response);
        string[] path = (request.Path.Value ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries)[2..];
        if (forwarded || !Knows(context) || path.Length == 0) { response.StatusCode = 404; return; }
        otherSeen = time.GetUtcNow();
        bool post = HttpMethods.IsPost(request.Method);
        switch (path[0], post)
        {
            case ("state", false):
                await response.WriteAsJsonAsync(State with { Program = RelayFiles.Mark(Files.List(RelayFiles.Program)), Built = Files.Built });
                return;
            // A server that doesn't lead has no newer data to give, but maybe a newer program
            case ("database", false) when State.Leads: await response.WriteAsJsonAsync(Files.Take()); return;
            case ("database", true) when State.Leads && path.Length == 2:
                if (Files.Read(path[1], await request.ReadFromJsonAsync<int[]>() ?? []) is { } blocks) await response.Body.WriteAsync(blocks);
                else response.StatusCode = 404;
                return;
            case ("files", false) when path.Length == 2 && (path[1] == RelayFiles.Program || State.Leads && (path[1] == RelayFiles.Data || MayGive(path[1]))): await response.WriteAsJsonAsync(Files.List(path[1])); return;
            case ("file", false) when path.Length == 2 && (path[1] == RelayFiles.Program || State.Leads && (path[1] == RelayFiles.Data || MayGive(path[1]))):
                if (Files.PathOf(path[1], request.Query["name"].ToString()) is { } found && Readable(found)) await response.SendFileAsync(found, context.RequestAborted);
                else response.StatusCode = 404;
                return;
            // The main server is about to lead: nothing may change here any more
            case ("pause", true) when options.Backup && State.Leads:
                leaving = true;
                await AnnounceAsync(context.RequestAborted);
                pausedUntil = time.GetUtcNow() + pauseLasts;
                log.LogInformation("The main server is back. Handing over");
                return;
            case ("back", true) when options.Backup && (await request.ReadFromJsonAsync<RelayState>())!.Turn is var turn && turn > State.Turn:
                bool led = State.Leads;
                Set(new(false, turn));
                log.LogInformation("The main server leads again");
                if (led) context.Response.OnCompleted(() => { Leave(); return Task.CompletedTask; });
                return;
            default: response.StatusCode = 404; return;
        }
    }

    /// <summary>
    /// Whether a file can be read, after its mode is mended when it can't. One that stays unreadable is left out, so that the other server copies
    /// everything else instead of asking for it again and again.
    /// </summary>
    bool Readable(string path)
    {
        for (int round = 0; round < 2; round++)
        {
            try { using (File.OpenRead(path)) return true; }
            catch (UnauthorizedAccessException) when (round == 0) { HighSaber.Server.Maps.MapHealth.MakeReadable(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { break; }
        }
        log.LogWarning("{File} can't be read, so the other server doesn't get it", path);
        return false;
    }

    // ---- folders of other programs ----

    string AlsoMark(string area) => Path.Combine(data, $"relay-copied-{area}");
    /// <summary>The backup only gives back what it once had whole. Otherwise the main server would lose what is missing here.</summary>
    bool MayGive(string area) => also.ContainsKey(area) && Files.Has(area) && (!options.Backup || File.Exists(AlsoMark(area)));

    async Task CopyAlsoAsync(CancellationToken cancel)
    {
        foreach (var (area, folder) in also)
            if (await Other.AlsoAsync(area, folder, cancel) && options.Backup && !File.Exists(AlsoMark(area))) File.WriteAllText(AlsoMark(area), "");
    }

    // ---- new versions ----

    /// <summary>The version that was taken over last. If this isn't it, that one didn't start, and it isn't tried again.</summary>
    string Tried => Path.Combine(data, "relay-tried");

    /// <summary>Gets the other server's program ready beside this one. The service's start (start.sh) puts it in place, so true means: start again.</summary>
    async Task<bool> UpdateAsync(RelayState there, CancellationToken cancel)
    {
        string next = program + ".next", version = $"{there.Built} {there.Program}";
        if (there.Program == "" || there.Program == RelayFiles.Mark(Files.List(RelayFiles.Program))) return false;
        if (File.Exists(Tried) && File.ReadAllText(Tried) == version) return false;
        File.Delete(next + ".ready");
        await Other.FilesAsync(RelayFiles.Program, next, program, cancel);
        if (RelayFiles.Mark(RelayFiles.List(RelayFiles.Program, next)) != there.Program) return false;
        File.WriteAllText(Tried, version);
        File.WriteAllText(next + ".ready", "");
        log.LogInformation("Taking over the other server's new version");
        return true;
    }

    /// <summary>This version runs, so start.sh doesn't go back to the one before.</summary>
    public void Works() => File.Delete(program + ".trying");

    // ---- the main server ----

    /// <summary>Before the main server opens its database: takes over a newer version from the backup, and then collects what happened there meanwhile.
    /// True: start again with that version. Until then the backup goes on leading.</summary>
    public async Task<bool> CollectAsync(TimeSpan patience, CancellationToken cancel)
    {
        RelayState? there;
        for (long started = time.GetTimestamp(); (there = await Other.StateAsync(cancel)) == null && time.GetElapsedTime(started) < patience;) await Task.Delay(TimeSpan.FromSeconds(1), cancel);
        lastLook = time.GetUtcNow();
        if (there == null) { log.LogWarning("The backup server doesn't answer. Going on without it"); return false; }
        if (there.Built > Files.Built)
            try { if (await UpdateAsync(there, cancel)) return true; }
            catch (Exception e) when (e is HttpRequestException or IOException) { log.LogWarning("The backup's newer version can't be taken over now: {Reason}", e.Message); }
        if (!there.Leads) return false;
        if (there.Turn <= State.Turn) { await Other.TellAsync("back", State.Turn, cancel); return false; }
        log.LogInformation("The backup server led meanwhile. Collecting everything from it");
        KeepUnknown(there);
        // Most of it while players still use the backup, and the rest while everything stands still
        await Other.FilesAsync(RelayFiles.Data, data, null, cancel);
        await CopyAlsoAsync(cancel);
        string? known = await Other.DatabaseAsync(Database, Next, null, cancel);
        await Other.TellAsync("pause", there.Turn, cancel);
        File.Move(Next, Next + "2", true);
        if (await Other.DatabaseAsync(Next + "2", Next, known, cancel) == null) File.Move(Next + "2", Next, true);
        await Other.FilesAsync(RelayFiles.Data, data, null, cancel);
        await CopyAlsoAsync(cancel);
        File.Delete(Next + "2");
        foreach (string part in (string[])["", "-wal", "-shm"])
        {
            string before = Path.Combine(data, "highsaber.before-relay.db" + part);
            File.Delete(before);
            if (File.Exists(Database + part)) File.Move(Database + part, before);
        }
        File.Move(Next, Database);
        Set(new(true, there.Turn + 1));
        try { await Other.TellAsync("back", State.Turn, cancel); }
        catch (HttpRequestException e) { log.LogWarning("The backup server doesn't know yet that this one leads again: {Reason}", e.Message); } // LookAsync tells it later
        log.LogInformation("Everything is here. This server leads again");
        return false;
    }

    /// <summary>Scores that came here after the last copy, before this server went away. The backup never saw them, so they are added again later.</summary>
    void KeepUnknown(RelayState there)
    {
        // Once for each absence: at a second try the files already are the other server's
        string mark = Path.Combine(Again, $"{there.Turn}.mark");
        if (!File.Exists(Database) || File.Exists(mark)) return;
        Directory.CreateDirectory(Again);
        using (var old = RelayFiles.Open(Database))
        using (var command = old.CreateCommand())
        {
            command.CommandText = "SELECT id, player, ending FROM scores WHERE id > $last";
            command.Parameters.AddWithValue("$last", there.LastScore);
            using var row = command.ExecuteReader();
            while (row.Read())
                foreach (string ending in (string[])[".bsrp", ".bsor"])
                    if (Path.Combine(data, "replays", row.GetInt64(0) + ending) is var replay && File.Exists(replay))
                        File.Copy(replay, Path.Combine(Again, $"{row.GetInt64(1)}_{row.GetInt64(0)}_{(row.GetString(2) is { Length: > 0 } how ? how : "clear")}{ending}"), true);
        }
        SqliteConnection.ClearAllPools();
        File.WriteAllText(mark, "");
    }

    public async Task AddAgainAsync(ScoreService scores, CancellationToken cancel)
    {
        if (!Directory.Exists(Again)) return;
        foreach (string path in Directory.GetFiles(Again, "*.bs*r*").Order())
        {
            string[] parts = Path.GetFileNameWithoutExtension(path).Split('_');
            byte[] bytes = await File.ReadAllBytesAsync(path, cancel);
            // The same run twice is the same score
            try
            {
                if (path.EndsWith(".bsrp")) await scores.SubmitAsync(long.Parse(parts[0]), bytes, cancel);
                else await scores.AttemptAsync(long.Parse(parts[0]), bytes, parts[2] == "clear" ? "" : parts[2], cancel);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("A run from before this server went away can't be added again: {Reason}", e.Message); }
            File.Delete(path);
        }
    }

    /// <summary>Waits for a look at the backup when the last one is long ago, as after the PC slept. False: this server doesn't lead any more.</summary>
    public async ValueTask<bool> StillLeadsAsync(CancellationToken cancel)
    {
        if (!State.Leads) return false;
        if (options.Backup || time.GetUtcNow() - lastLook < stale) return true;
        await checking.WaitAsync(cancel);
        try { return time.GetUtcNow() - lastLook < stale || await LookAsync(cancel); }
        finally { checking.Release(); }
    }

    /// <summary>False when the backup took over.</summary>
    public async Task<bool> LookAsync(CancellationToken cancel)
    {
        var there = await Other.StateAsync(cancel);
        if (there is { Leads: true } && there.Turn > State.Turn)
        {
            log.LogWarning("The backup server took over while this one was away. Starting again to collect everything");
            State = State with { Leads = false };
            Leave();
            return false;
        }
        lastLook = time.GetUtcNow();
        if (there is { Leads: true })
            try { await Other.TellAsync("back", State.Turn, cancel); }
            catch (HttpRequestException) { }
        return true;
    }

    // ---- the backup ----

    /// <summary>So that a look at the main server never waits long for them.</summary>
    static readonly TimeSpan mapsAtOnce = TimeSpan.FromSeconds(45);
    bool allMaps;
    string? copied;
    DateTimeOffset copiedAt, goneSince;

    /// <summary>Copies what changed.</summary>
    public async Task CopyAsync(CancellationToken cancel)
    {
        string? id = await Other.DatabaseAsync(Database, Next, copied, cancel);
        // Files after the database: a score never comes without its replay
        bool all = await Other.FilesAsync(RelayFiles.Data, data, null, cancel, mapsAtOnce);
        if (id != null)
        {
            File.Delete(Database + "-wal");
            File.Delete(Database + "-shm");
            File.Move(Next, Database, true);
            copied = id;
        }
        if (!Copied) { File.WriteAllText(CopiedMark, ""); log.LogInformation("The scores and replays are copied. This server can stand in from now on"); }
        if (all && !allMaps) log.LogInformation("All maps are here too");
        (Copied, allMaps) = (true, all);
        await CopyAlsoAsync(cancel);
        copiedAt = time.GetUtcNow();
    }

    /// <summary>One look at the main server. True: start again, with a new part or a new program.</summary>
    public async Task<bool> FollowAsync(CancellationToken cancel)
    {
        if (await Other.StateAsync(cancel) is { } there)
        {
            goneSince = default;
            if (!there.Leads) return false;
            if (there.Turn > State.Turn) Set(new(false, there.Turn));
            if (time.GetUtcNow() - copiedAt < TimeSpan.FromSeconds(options.EverySeconds)) return false;
            await CopyAsync(cancel);
            // A version that was released here first stays, and the main server takes it at its next start
            return there.Built >= Files.Built && await UpdateAsync(there, cancel);
        }
        // Not answering here may be only this server's network. PublicUrl knows whether players can reach the main one
        if (!await IsGoneAsync(cancel)) { goneSince = default; return false; }
        if (goneSince == default) { goneSince = time.GetUtcNow(); await AnnounceAsync(cancel); }
        if (time.GetUtcNow() - goneSince < TimeSpan.FromSeconds(options.AfterSeconds)) return false;
        if (!Copied) { log.LogWarning("The main server is gone, but not everything was copied yet"); return false; }
        long last;
        using (var database = RelayFiles.Open(Database)) last = RelayFiles.Number(database, "SELECT coalesce(max(id), 0) FROM scores");
        Set(new(true, State.Turn + 1, last));
        log.LogWarning("The main server is gone. This one leads now");
        return true;
    }

    /// <summary>Cloudflare answers 530 when no server is connected to the address.</summary>
    async Task<bool> IsGoneAsync(CancellationToken cancel)
    {
        try
        {
            using var answer = await open.GetAsync(publicUrl.TrimEnd('/') + "/api/ping", HttpCompletionOption.ResponseHeadersRead, cancel);
            return (int)answer.StatusCode == 530;
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested) { return false; }
    }

    /// <summary>The backup while it doesn't lead: a tiny server that only the main one can talk to.</summary>
    public async Task RunFollowerAsync(string address, Action<ILoggingBuilder> logging)
    {
        var builder = WebApplication.CreateSlimBuilder();
        logging(builder.Logging);
        builder.WebHost.UseUrls(address);
        await using var app = builder.Build();
        app.Run(context =>
        {
            if (context.Request.Path.StartsWithSegments("/api/relay")) return AnswerAsync(context, false);
            context.Response.StatusCode = 503;
            return context.Response.WriteAsync("This is HighSaber's backup server. It is waiting.");
        });
        await app.StartAsync();
        Works();
        log.LogInformation("Waiting beside the main server at {Address}", options.Other);
        var stopping = app.Lifetime.ApplicationStopping;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                if (await FollowAsync(stopping)) { Environment.ExitCode = Restart; break; }
                await Task.Delay(look, stopping);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                log.LogWarning("Copying from the main server stopped: {Reason}. Trying again", e.Message);
                try { await Task.Delay(look, stopping); }
                catch (OperationCanceledException) { break; }
            }
        }
        await app.StopAsync();
    }

    public void Dispose() => Files.Dispose();
}

/// <summary>Beside a leading server: looks at the other one, and keeps the tunnel to PublicUrl open.</summary>
public sealed class RelayWatch(RelayService relay, ScoreService scores, IHostApplicationLifetime app, ILogger<RelayWatch> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        relay.Leave = () => { Environment.ExitCode = RelayService.Restart; app.StopApplication(); };
        // Players come only once this server can answer them
        var started = new TaskCompletionSource();
        app.ApplicationStarted.Register(started.SetResult);
        await started.Task.WaitAsync(stopping);
        relay.Works();
        // The other token only comes after open requests ended: a tunnel opened again in between would be cut off, and Cloudflare misses that for a minute
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(stopping, app.ApplicationStopping);
        await Task.WhenAll(TunnelAsync(ending.Token), LookAsync(ending.Token), AnnounceAsync(ending.Token));
    }

    async Task AnnounceAsync(CancellationToken stopping)
    {
        while (relay.Options.Tunnel.Length > 0 && !stopping.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stopping);
            if (!relay.Paused) await relay.AnnounceAsync(stopping);
        }
    }

    async Task LookAsync(CancellationToken stopping)
    {
        if (relay.Options.Backup) return;
        await relay.AddAgainAsync(scores, stopping);
        while (!stopping.IsCancellationRequested)
        {
            try { if (!await relay.LookAsync(stopping)) return; }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("The backup server can't be asked: {Reason}", e.Message); }
            await Task.Delay(TimeSpan.FromSeconds(10), stopping);
        }
    }

    async Task TunnelAsync(CancellationToken stopping)
    {
        string[] command = relay.Options.Tunnel.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (command.Length == 0) return;
        while (!stopping.IsCancellationRequested)
        {
            while (relay.Paused) await Task.Delay(500, stopping);
            var start = new ProcessStartInfo(command[0], command[1..]);
            // It needs its own token and none of this server's keys
            foreach (string name in start.Environment.Keys.Where(n => n is not ("PATH" or "HOME" or "TUNNEL_TOKEN" or "LANG")).ToList()) start.Environment.Remove(name);
            try
            {
                using var tunnel = Process.Start(start)!;
                try { while (!relay.Paused && !tunnel.HasExited) await Task.Delay(500, stopping); }
                finally
                {
                    // Asked to end, it signs off at Cloudflare, so nobody is sent here any more
                    if (!tunnel.HasExited)
                    {
                        using (Process.Start("kill", ["-TERM", tunnel.Id.ToString()])) { }
                        if (!tunnel.WaitForExit(8000)) tunnel.Kill();
                    }
                }
                if (!relay.Paused) log.LogWarning("The tunnel ended. Opening it again");
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.LogError("The tunnel can't be opened: {Reason}", e.Message); }
            await Task.Delay(TimeSpan.FromSeconds(3), stopping);
        }
    }
}
