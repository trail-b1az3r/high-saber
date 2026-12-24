using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HighSaber.Server.Data;
using HighSaber.Server.Relay;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HighSaber.Tests;

public sealed class RelayTests : IDisposable
{
    const string Key = "a-key-both-servers-know-and-nobody-else";
    readonly string folder = Directory.CreateTempSubdirectory("highsaber-relay").FullName;

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A network that can be cut, and that counts what goes through.</summary>
    sealed class Wire(HttpMessageHandler to) : DelegatingHandler(to)
    {
        public bool Cut;
        public List<string> Seen { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Cut) throw new HttpRequestException("cut");
            Seen.Add(request.RequestUri!.AbsolutePath);
            return base.SendAsync(request, cancel);
        }
    }

    sealed class Public : HttpMessageHandler
    {
        public int Status = 200;
        public int Announced;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.AbsolutePath == "/moving") Announced++;
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)Status));
        }
    }

    static App Server(bool backup) => new()
    {
        Settings = { ["Relay:Key"] = Key, ["Relay:Other"] = "http://127.0.0.1:1", ["Relay:WaitSeconds"] = "0", ["Relay:Backup"] = backup.ToString(), ["PublicUrl"] = "http://localhost" },
    };

    static RelayService Service(bool backup, string data, HttpMessageHandler wire, Public open, TimeProvider clock, string? program = null, string? also = null) =>
        new(new() { Key = Key, Backup = backup, WaitSeconds = 0, Also = also == null ? [] : new() { ["Sites"] = also } }, data, program ?? AppContext.BaseDirectory, "https://scores.example", NullLogger.Instance, clock,
            new HttpClient(wire) { BaseAddress = new Uri("http://localhost/") }, new HttpClient(open));

    static async Task<long> Send(HttpClient headset, string stamp) =>
        (long)(await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(change: r => r.info.timestamp = stamp))))))["id"]!;

    [Fact]
    public async Task Only_the_other_server_gets_the_data()
    {
        using var app = Server(backup: false);
        var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/relay/state")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Relay", Key + "x");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/relay/database")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Relay", Key);
        async Task<(bool, int)> Moving() { var says = await App.Json(await app.CreateClient().GetAsync("/api/moving")); return ((bool)says["ready"]!, (int)says["seconds"]!); }
        Assert.Equal((false, 90), await Moving());
        Assert.True((await client.GetFromJsonAsync<RelayState>("/api/relay/state"))!.Leads);
        Assert.Equal((true, 90), await Moving());
        await File.WriteAllTextAsync(Path.Combine(app.Data, "secret.key"), "x");
        Directory.CreateDirectory(Path.Combine(app.Data, "ayva"));
        await File.WriteAllTextAsync(Path.Combine(app.Data, "ayva", "model"), "x");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/relay/file/data?name=secret.key")).StatusCode);
        foreach (string name in (string[])["ayva/model", "highsaber.db", "relay.json", "maps/../highsaber.db", "../data/highsaber.db", "/etc/passwd"])
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/relay/file/data?name=" + Uri.EscapeDataString(name))).StatusCode);
        Assert.DoesNotContain("ayva", await client.GetStringAsync("/api/relay/files/data"));
        // Never from the internet, not even with the key
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/relay/state")).StatusCode);
    }

    [Fact]
    public async Task The_backup_stands_in_and_the_main_server_collects_everything_when_it_is_back()
    {
        var clock = new Clock();
        var open = new Public();
        using var main = Server(backup: false);
        var headset = await main.Headset("Ann");
        long first = await Send(headset, "1");
        await Task.Delay(1500); // The replay is packed in the background

        using var wire = new Wire(main.Server.CreateHandler());
        string copy = Path.Combine(folder, "backup");
        Directory.CreateDirectory(copy);
        using (var backup = Service(true, copy, wire, open, clock))
        {
            Assert.False(backup.State.Leads);
            Assert.False(await backup.FollowAsync(default));
            Assert.True(backup.Copied);
            Assert.True(File.Exists(Path.Combine(copy, "replays", first + ".bsrp")));

            // Without anything new only questions go over the wire
            clock.Now += TimeSpan.FromMinutes(2);
            await backup.FollowAsync(default);
            clock.Now += TimeSpan.FromMinutes(2);
            wire.Seen.Clear();
            await backup.FollowAsync(default);
            Assert.Equal(["/api/relay/state", "/api/relay/database", "/api/relay/files/data"], wire.Seen);

            // Not reaching the main server isn't enough: players may still reach it
            wire.Cut = true;
            clock.Now += TimeSpan.FromMinutes(5);
            Assert.False(await backup.FollowAsync(default));
            clock.Now += TimeSpan.FromMinutes(5);
            Assert.False(await backup.FollowAsync(default));
            open.Status = 530;
            Assert.False(await backup.FollowAsync(default));
            Assert.Equal(1, open.Announced);
            clock.Now += TimeSpan.FromSeconds(61);
            Assert.True(await backup.FollowAsync(default));
            Assert.Equal((true, 1, first), (backup.State.Leads, backup.State.Turn, backup.State.LastScore));
        }

        // This one came after the last copy
        long unseen = await Send(headset, "2");
        string mine = Path.Combine(folder, "main");
        main.Services.GetRequiredService<Store>();
        CopyAll(main.Data, mine);

        using var second = Server(backup: true);
        CopyAll(copy, second.Data);
        var elsewhere = second.CreateClient();
        elsewhere.DefaultRequestHeaders.Authorization = headset.DefaultRequestHeaders.Authorization;
        long meanwhile = await Send(elsewhere, "3");
        Assert.Equal(unseen, meanwhile);

        using var line = new Wire(second.Server.CreateHandler());
        using (var back = Service(false, mine, line, open, clock))
        {
            Assert.True(back.State.Leads);
            Assert.False(await back.LookAsync(default));
        }
        using (var back = Service(false, mine, line, open, clock))
        {
            await back.CollectAsync(TimeSpan.Zero, default);
            Assert.Equal((true, 2), (back.State.Leads, back.State.Turn));
            Assert.Single(Directory.GetFiles(Path.Combine(mine, "relay-again"), "*.bsor"));
            Assert.Contains("/api/relay/pause", line.Seen);
        }
        Assert.Equal(new(false, 2), JsonSerializer.Deserialize<RelayState>(await File.ReadAllTextAsync(Path.Combine(second.Data, "relay.json"))));

        // The first server again, with all three runs
        using var again = Server(backup: false);
        CopyAll(mine, again.Data);
        var client = again.CreateClient();
        var store = again.Services.GetRequiredService<Store>();
        for (int i = 0; i < 100 && Directory.GetFiles(Path.Combine(again.Data, "relay-again"), "*.bs*").Length > 0; i++) await Task.Delay(100);
        client.DefaultRequestHeaders.Authorization = headset.DefaultRequestHeaders.Authorization;
        long third = await Send(client, "2");
        Assert.Equal(meanwhile + 1, third);
        Assert.Equal(first, await Send(client, "1"));
        Assert.Equal(meanwhile, await Send(client, "3"));
        // A run that isn't the best one is a BSOR
        Assert.All((long[])[first, meanwhile, third], id => Assert.True(File.Exists(Path.Combine(again.Replays, id + (id == first ? ".bsrp" : ".bsor")))));
    }

    [Fact]
    public async Task A_version_released_on_the_backup_comes_to_the_main_server_before_it_leads()
    {
        string Program(string where, string text, long built)
        {
            string path = Path.Combine(folder, where, "highsaber");
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "HighSaber.Server"), text);
            File.WriteAllText(Path.Combine(path, "built.txt"), built + "\n");
            return path;
        }
        string Data(string where, RelayState state)
        {
            string path = Path.Combine(folder, where, "data");
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "relay.json"), JsonSerializer.Serialize(state));
            using var database = RelayFiles.Open(Path.Combine(path, "highsaber.db"));
            using var command = database.CreateCommand();
            command.CommandText = "CREATE TABLE IF NOT EXISTS scores (id INTEGER PRIMARY KEY, player INTEGER, ending TEXT)";
            command.ExecuteNonQuery();
            return path;
        }
        var clock = new Clock();
        var open = new Public();
        string old = Program("main", "old", 100), mine = Data("main", new(true, 1)), newer = Program("backup", "new", 200);
        using var backup = Service(true, Data("backup", new(true, 2)), new Public(), open, clock, newer);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.Run(context => backup.AnswerAsync(context, false));
        await app.StartAsync();
        using var line = new Wire(app.GetTestServer().CreateHandler());

        using (var main = Service(false, mine, line, open, clock, old)) Assert.True(await main.CollectAsync(TimeSpan.Zero, default));
        // The backup still leads, and nothing here has changed yet
        Assert.True(backup.State.Leads);
        Assert.DoesNotContain("/api/relay/pause", line.Seen);
        Assert.Equal("old", File.ReadAllText(Path.Combine(old, "HighSaber.Server")));
        Start(old);
        Assert.Equal("new", File.ReadAllText(Path.Combine(old, "HighSaber.Server")));

        using (var main = Service(false, mine, line, open, clock, old))
        {
            Assert.False(await main.CollectAsync(TimeSpan.Zero, default));
            Assert.Equal((true, 3), (main.State.Leads, main.State.Turn));
            Assert.True(File.Exists(old + ".trying"));
            main.Works();
            Assert.False(File.Exists(old + ".trying"));
            Assert.False(backup.State.Leads);

            // The other way round: what is older on the main server never replaces what is newer on the backup
            using var there = new RelayService(new() { Key = Key }, mine, Program("older", "older", 50), "https://scores.example", NullLogger.Instance, clock, new HttpClient(line) { BaseAddress = new("http://localhost/") }, new HttpClient(open));
            var second = WebApplication.CreateSlimBuilder();
            second.WebHost.UseTestServer();
            await using var leads = second.Build();
            leads.Run(context => there.AnswerAsync(context, false));
            await leads.StartAsync();
            using var follower = Service(true, Path.Combine(folder, "backup", "data"), leads.GetTestServer().CreateHandler(), open, clock, newer);
            Assert.False(await follower.FollowAsync(default));
            Assert.False(File.Exists(newer + ".next.ready"));
        }

        // A version that never gets to run: three starts, and the one before is back. It isn't tried again, and the main server leads with what it has
        Program("backup", "broken", 300);
        using var broken = Service(true, Data("backup", new(true, 4)), new Public(), open, clock, newer);
        var third = WebApplication.CreateSlimBuilder();
        third.WebHost.UseTestServer();
        await using var again = third.Build();
        again.Run(context => broken.AnswerAsync(context, false));
        await again.StartAsync();
        using var wire = new Wire(again.GetTestServer().CreateHandler());
        using (var main = Service(false, mine, wire, open, clock, old)) Assert.True(await main.CollectAsync(TimeSpan.Zero, default));
        for (int i = 0; i < 3; i++) { Start(old); Assert.Equal("broken", File.ReadAllText(Path.Combine(old, "HighSaber.Server"))); }
        Start(old);
        Assert.Equal("new", File.ReadAllText(Path.Combine(old, "HighSaber.Server")));
        using (var main = Service(false, mine, wire, open, clock, old))
        {
            Assert.False(await main.CollectAsync(TimeSpan.Zero, default));
            Assert.Equal((true, 5), (main.State.Leads, main.State.Turn));
        }
    }

    [Fact]
    public async Task Folders_of_other_programs_go_both_ways()
    {
        string Data(string where, RelayState state)
        {
            string path = Path.Combine(folder, where);
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "relay.json"), JsonSerializer.Serialize(state));
            using var database = RelayFiles.Open(Path.Combine(path, "highsaber.db"));
            using var command = database.CreateCommand();
            command.CommandText = "CREATE TABLE IF NOT EXISTS scores (id INTEGER PRIMARY KEY, player INTEGER, ending TEXT)";
            command.ExecuteNonQuery();
            return path;
        }
        async Task<(WebApplication, Wire)> Reach(RelayService service)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            var app = builder.Build();
            app.Run(context => service.AnswerAsync(context, false));
            await app.StartAsync();
            return (app, new(app.GetTestServer().CreateHandler()));
        }
        string Files(string root) => string.Join(' ', Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f) + "=" + File.ReadAllText(f)).Order(StringComparer.Ordinal));
        var clock = new Clock();
        var open = new Public();
        string mine = Path.Combine(folder, "a-sites"), theirs = Path.Combine(folder, "b-sites"), first = Data("a", new(true, 0)), second = Data("b", new(false, 0));
        Directory.CreateDirectory(Path.Combine(mine, "one"));
        File.WriteAllText(Path.Combine(mine, "one", "text"), "1");
        File.WriteAllText(Path.Combine(mine, "top"), "t");

        // A backup that never had the folder whole gives nothing back, so nothing is lost here
        Directory.CreateDirectory(theirs);
        using (var empty = Service(true, Data("c", new(true, 1)), new Public(), open, clock, also: theirs))
        {
            var (app, wire) = await Reach(empty);
            using var back = Service(false, Data("d", new(true, 0)), wire, open, clock, also: mine);
            Assert.False(await back.CollectAsync(TimeSpan.Zero, default));
            Assert.Equal("one/text=1 top=t", Files(mine));
            await app.DisposeAsync();
        }

        using (var main = Service(false, first, new Public(), open, clock, also: mine))
        {
            var (app, wire) = await Reach(main);
            using var backup = Service(true, second, wire, open, clock, also: theirs);
            await backup.CopyAsync(default);
            Assert.Equal("one/text=1 top=t", Files(theirs));
            File.Delete(Path.Combine(mine, "one", "text"));
            await backup.CopyAsync(default);
            Assert.Equal("top=t", Files(theirs));
            // While it is being replaced, the copy stays
            Directory.Move(mine, mine + "2");
            await backup.CopyAsync(default);
            Assert.Equal("top=t", Files(theirs));
            Directory.Move(mine + "2", mine);
            await app.DisposeAsync();
        }

        // What was added on the backup while it led
        File.WriteAllText(Path.Combine(second, "relay.json"), JsonSerializer.Serialize(new RelayState(true, 1)));
        File.WriteAllText(Path.Combine(theirs, "new"), "n");
        using (var backup = Service(true, second, new Public(), open, clock, also: theirs))
        {
            var (app, wire) = await Reach(backup);
            using var main = Service(false, first, wire, open, clock, also: mine);
            Assert.False(await main.CollectAsync(TimeSpan.Zero, default));
            Assert.Equal("new=n top=t", Files(mine));
            await app.DisposeAsync();
        }
        Assert.Throws<InvalidOperationException>(() => new RelayService(new() { Key = Key, Also = new() { ["data"] = mine } }, first, mine, "https://scores.example", NullLogger.Instance, clock));
    }

    [Fact]
    public void A_map_that_is_still_downloading_is_not_copied()
    {
        foreach (string name in (string[])["maps/abc/map.zip", "maps/def.123.tmp/map.zip", "replays/1.bsor.tmp"])
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }
        Assert.Equal(["maps/abc/map.zip"], RelayFiles.List(RelayFiles.Data, folder).Select(f => f.Name));
    }

    /// <summary>What the service does before it starts the program.</summary>
    void Start(string program)
    {
        File.Copy(Path.Combine(ProfileTests.Site(), "start.sh"), Path.Combine(program, "start.sh"), true);
        using var run = System.Diagnostics.Process.Start("bash", [Path.Combine(program, "start.sh")])!;
        run.WaitForExit();
        Assert.Equal(0, run.ExitCode);
        // Not one of the program's own files here
        File.Delete(Path.Combine(program, "start.sh"));
    }

    [Fact]
    public async Task The_backup_runs_no_model_and_rates_no_map()
    {
        using var app = Server(backup: true);
        Directory.CreateDirectory(app.Data);
        app.Settings["Coach:Address"] = app.Settings["Coach:Ollama"] = "http://127.0.0.1:2";
        app.Settings["Groove:Key"] = "key";
        await File.WriteAllTextAsync(Path.Combine(app.Data, "relay.json"), JsonSerializer.Serialize(new RelayState(true, 1)));
        var headset = await app.Headset("Ann");
        var sent = await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()))));
        Assert.Equal("pending", (string?)sent["state"]);
        Assert.Equal("", app.Services.GetRequiredService<HighSaber.Server.Coach.CoachOptions>().Address);
        Assert.False(app.Services.GetRequiredService<HighSaber.Server.Coach.IMusicEar>().On);
    }

    static void CopyAll(string from, string to)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string path = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path, true);
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(file));
        }
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, true);
    }
}
