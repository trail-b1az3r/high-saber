using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HighSaber.Server;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Coach;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Scores;
using HighSaber.Server.Viewer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

const long MaxUpload = 64 * 1024 * 1024;
const int PageSize = 20;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("System.Net.Http", LogLevel.Warning).AddFilter("RatingAPI", LogLevel.Warning);
int port = builder.Configuration.GetValue("Port", 7490);
string data = Path.GetFullPath(builder.Configuration["DataFolder"] is { Length: > 0 } folder ? folder
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "HighSaber"));
// Lets the owner link headsets from another device, for a server without a screen
string adminKey = builder.Configuration["AdminKey"] ?? "";
if (adminKey.Length is > 0 and < 16) throw new InvalidOperationException("AdminKey needs at least 16 characters.");
string maps = Path.Combine(data, "maps");
Directory.CreateDirectory(maps);
if (string.IsNullOrEmpty(builder.Configuration["urls"])) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var services = builder.Services;
services.AddSingleton(new Store(Path.Combine(data, "highsaber.db")));
services.AddSingleton(new ReplayFiles(Path.Combine(data, "replays")));
services.AddSingleton(builder.Configuration.GetSection("Coach").Get<CoachOptions>() ?? new());
services.AddSingleton(TimeProvider.System);
services.AddHttpClient("beatsaver", c =>
{
    c.Timeout = TimeSpan.FromSeconds(60);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("HighSaber/0.1");
});
// A home PC that is off never answers: don't keep the player waiting
services.AddHttpClient("ollama", c => c.Timeout = Timeout.InfiniteTimeSpan).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) });
services.AddHttpClient("arcviewer", c => c.Timeout = TimeSpan.FromMinutes(30));
services.AddSingleton(s => new ArcViewer(builder.Configuration.GetSection("Viewer").Get<ViewerOptions>() ?? new(), data, s.GetRequiredService<IHttpClientFactory>(), s.GetRequiredService<ILogger<ArcViewer>>()));
services.AddHostedService(s => s.GetRequiredService<ArcViewer>());
services.AddSingleton<IMapSource>(s => new BeatSaverSource(s.GetRequiredService<IHttpClientFactory>().CreateClient("beatsaver"), maps));
services.AddSingleton<MapRater>();
services.AddSingleton<RankingService>();
services.AddHostedService(s => s.GetRequiredService<RankingService>());
services.AddSingleton<ScoreService>();
services.AddSingleton<CoachService>();
services.AddSingleton<LinkService>();
if (builder.Configuration.GetValue("Discovery", true)) services.AddHostedService(s => new Discovery(port, port, s.GetRequiredService<ILogger<Discovery>>()));
services.AddResponseCompression(o => o.EnableForHttps = true);
services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

var app = builder.Build();
app.UseResponseCompression();
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    // ArcViewer is a Unity program: it compiles code while it starts, and is shown inside the watch page
    if (context.Request.Path.StartsWithSegments("/viewer")) headers.ContentSecurityPolicy = "default-src 'self'; connect-src 'self' blob: data:; img-src 'self' blob: data:; media-src 'self' blob: data:; worker-src 'self' blob:; style-src 'self' 'unsafe-inline'; script-src 'self' blob: 'unsafe-eval' 'wasm-unsafe-eval'; frame-ancestors 'self'";
    else headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' https://*.beatsaver.com data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'";
    headers.XContentTypeOptions = "nosniff";
    // Pages, scripts and answers change with updates and new scores
    headers.CacheControl = "no-cache";
    try { await next(); }
    catch (RejectedException e) when (!context.Response.HasStarted) { await Problem(400, e.Message).ExecuteAsync(context); }
});
app.UseDefaultFiles();
app.UseStaticFiles();
var viewer = app.Services.GetRequiredService<ArcViewer>();
Directory.CreateDirectory(viewer.Folder);
app.UseStaticFiles(new StaticFileOptions
{
    RequestPath = "/viewer", FileProvider = new PhysicalFileProvider(viewer.Folder),
    ContentTypeProvider = new FileExtensionContentTypeProvider { Mappings = { [".data"] = "application/octet-stream", [".wasm"] = "application/wasm" } },
});

var api = app.MapGroup("/api");
api.MapGet("/ping", () => new { name = "HighSaber", version = 1 });

// ---- linking a headset ----

api.MapPost("/link/start", (LinkService links) => links.Start() is { } made ? Results.Ok(new { code = made.Code, poll = made.Poll }) : Problem(429, "Too many headsets are waiting. Try again in a few minutes."));
api.MapGet("/link/{poll}", (string poll, LinkService links) =>
{
    var (known, token, name) = links.Poll(poll);
    return known ? Results.Ok(new { linked = token != null, token, name }) : Problem(404, "This code is no longer valid.");
});
api.MapGet("/link", (HttpContext context) => new { allowed = IsThisPc(context), key = adminKey.Length > 0, addresses = IsThisPc(context) ? Discovery.LocalAddresses().Select(a => $"{a}:{port}") : [] });
api.MapPost("/link/approve", (Approval approval, HttpContext context, LinkService links) =>
{
    if (!IsThisPc(context) && !HasKey(approval.Key, adminKey))
    {
        return Problem(403, adminKey.Length > 0 ? "The admin key is wrong." : "Open this page on the PC that runs HighSaber.");
    }
    string name = (approval.Name ?? "").Trim();
    if (name.Length is 0 or > 40 || name.Any(char.IsControl)) return Problem(400, "Choose a name of 1 to 40 characters.");
    return links.Approve(approval.Code ?? "", name) ? Results.Ok(new { name }) : Problem(404, "No headset is waiting with this code.");
});

// ---- headset ----

api.MapPost("/scores", async (HttpContext context, Store store, ScoreService scores, CancellationToken cancel) =>
{
    if (PlayerOf(context, store) is not { } player) return Problem(401, "This headset isn't linked.");
    if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxUpload;
    if (context.Request.ContentLength > MaxUpload) return Problem(413, "The replay is too large.");
    using var body = new MemoryStream();
    var buffer = new byte[81920];
    int read;
    while ((read = await context.Request.Body.ReadAsync(buffer, cancel)) > 0)
    {
        if (body.Length + read > MaxUpload) return Problem(413, "The replay is too large.");
        body.Write(buffer, 0, read);
    }
    // The headset may go to sleep meanwhile: finish anyway
    return Results.Ok(await scores.SubmitAsync(player, body.ToArray(), CancellationToken.None));
});
api.MapGet("/me", (HttpContext context, Store store) =>
    PlayerOf(context, store) is { } id && store.Players().FirstOrDefault(p => p.Id == id) is { } me ? Results.Ok(me) : Problem(401, "This headset isn't linked."));

// ---- reading ----

api.MapGet("/leaderboard/{hash}/{mode}/{difficulty}", (string hash, string mode, string difficulty, int? page, int? count, HttpContext context, Store store, ScoreService scores) =>
{
    long? player = PlayerOf(context, store);
    // A linked headset sees the stars of a map before anyone has played it
    var map = player != null ? scores.Look(hash, mode, difficulty) : store.FindDifficulty(hash.ToLowerInvariant(), mode, difficulty);
    if (map == null) return Problem(404, "Nobody has played this yet.");
    var all = store.Leaderboard(map.Id);
    int size = Math.Clamp(count ?? PageSize, 1, 50), at = Page(page);
    return Results.Ok(new { map = View(map), total = all.Count, page = at, pageSize = size, scores = all.Skip((at - 1) * size).Take(size), mine = all.FirstOrDefault(s => s.PlayerId == player) });
});
api.MapGet("/players", (Store store) => store.Players());
api.MapGet("/players/{id:long}", (long id, Store store) => store.Players().FirstOrDefault(p => p.Id == id) is { } player ? Results.Ok(player) : Problem(404, "There is no such player."));
api.MapGet("/players/{id:long}/scores", (long id, string? sort, int? page, Store store) =>
{
    int skip = (Page(page) - 1) * PageSize;
    // One more shows whether there is a next page
    var rows = sort == "recent" ? store.RecentPlays(id, PageSize + 1, skip) : store.TopPlays(id, PageSize + 1, skip);
    return new { scores = rows.Take(PageSize), more = rows.Count > PageSize, page = Page(page), pageSize = PageSize };
});
api.MapGet("/maps", (string? search, string? sort, int? page, Store store) =>
{
    var (rows, total) = store.Maps(search ?? "", sort ?? "", Page(page), PageSize);
    return new { maps = rows.Select(r => new { map = View(r.Map), players = r.Players }), total, page = Page(page), pageSize = PageSize };
});
api.MapGet("/maps/{hash}/audio", async (string hash, IMapSource source, CancellationToken cancel) =>
{
    string? folder;
    try { folder = await source.GetFolderAsync(hash, cancel); }
    catch (MapUnavailableException) { return Problem(503, "BeatSaver could not be reached."); }
    return folder != null && MapSceneReader.SongFile(folder) is { } file ? Results.File(file, "audio/ogg", enableRangeProcessing: true) : Problem(404, "The song isn't available.");
});
api.MapGet("/scores/{id:long}", (long id, Store store, ReplayFiles files) =>
{
    if (store.GetScore(id) is not { } score) return Problem(404, "There is no such score.");
    if (files.Load(id)?[BsrpFile.Bsor] is not { } bsor) return Results.Ok(new { score, map = View(store.GetDifficulty(score.DifficultyId)!) });
    var (replay, statistic) = ReplayReader.Read(bsor);
    return Results.Ok(new
    {
        score, map = View(store.GetDifficulty(score.DifficultyId)!), graph = statistic.scoreGraphTracker.graph, hits = statistic.hitTracker, accuracy = statistic.accuracyTracker,
        mistakes = replay.notes.Where(n => n.eventType != ReplayDecoder.NoteEventType.good).Select(n => new { time = n.eventTime, kind = n.eventType.ToString() }),
    });
});
api.MapGet("/scores/{id:long}/scene", async (long id, Store store, ScoreService scores, CancellationToken cancel) =>
{
    if (store.GetScore(id) is not { } score || await scores.SceneAsync(score, cancel) is not { } scene) return Problem(404, "The map isn't available.");
    // The first two are JSON already
    return Results.Text($$"""{"lights":{{Encoding.UTF8.GetString(scene.Lights)}},"objects":{{Encoding.UTF8.GetString(scene.Objects)}},"played":{{JsonSerializer.Serialize(scene.Played)}}}""", "application/json");
});
api.MapGet("/viewer", (ArcViewer arc) => new { ready = arc.Ready, progress = arc.Progress, error = arc.Error });
api.MapMethods("/scores/{id:long}/map.zip", ["GET", "HEAD"], async (long id, Store store, ScoreService scores, CancellationToken cancel) =>
    store.GetScore(id) is { } score && await scores.ViewerMapAsync(score, cancel) is { } zip ? Results.File(zip, "application/zip", $"highsaber-map-{id}.zip") : Problem(404, "The map isn't on BeatSaver, so this replay can't be shown."));
api.MapGet("/scores/{id:long}/replay.{kind:regex(^(bsrp|bsor)$)}", (long id, string kind, Store store, ReplayFiles files) =>
{
    if (store.GetScore(id) is not { } score || files.Load(id) is not { } file) return Problem(404, "There is no such replay.");
    return Results.File(kind == "bsor" ? file[BsrpFile.Bsor]! : file.Write(), "application/octet-stream", $"highsaber-{score.Id}.{kind}");
});
api.MapGet("/scores/{id:long}/coach", (long id, CoachService coach) => coach.Cached(id) is { } report ? Results.Ok(report) : Problem(404, "This run hasn't been coached yet."));
api.MapPost("/scores/{id:long}/coach", async (long id, Store store, CoachService coach) =>
    store.GetScore(id) is { } score && await coach.CoachAsync(score, CancellationToken.None) is { } report ? Results.Ok(report) : Problem(404, "There is no such replay."));
api.MapFallback("/{**rest}", () => Problem(404, "Not found."));

app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogInformation("HighSaber is at http://localhost:{Port} (data in {Folder})", port, data));
app.Run();

static IResult Problem(int status, string message) => Results.Json(new { error = message }, statusCode: status);
static int Page(int? page) => Math.Clamp(page ?? 1, 1, 100_000);

static long? PlayerOf(HttpContext context, Store store) =>
    context.Request.Headers.Authorization.ToString() is { Length: > 7 } header && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? store.PlayerOf(header[7..].Trim()) : null;

static bool HasKey(string? given, string key) => key.Length > 0
    && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given ?? "")), SHA256.HashData(Encoding.UTF8.GetBytes(key)));

// The host name too, so another website can't reach this through a name that points here. A tunnel or proxy on this PC also
// connects from here, but says who it forwards for.
static bool IsThisPc(HttpContext context) =>
    !context.Request.Headers.Keys.Any(h => h.StartsWith("X-Forwarded", StringComparison.OrdinalIgnoreCase) || h.StartsWith("Cf-", StringComparison.OrdinalIgnoreCase) || h.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)) &&
    (context.Connection.RemoteIpAddress is null || IPAddress.IsLoopback(context.Connection.RemoteIpAddress)) && context.Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]";

// Without the pp curves, which only the server uses
static object View(Difficulty d) => new
{
    d.Hash, d.Mode, difficulty = d.Name, d.State, d.MaxScore, d.Notes, d.Njs, d.Stars, d.Song,
    ratings = d.Ratings.ToDictionary(r => r.Key, r => r.Value with { Curve = [] }),
};

public sealed record Approval(string? Code, string? Name, string? Key = null);

public partial class Program;
