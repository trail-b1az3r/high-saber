using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HighSaber.Server;
using HighSaber.Server.Accounts;
using HighSaber.Server.Bot;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Coach;
using HighSaber.Server.Community;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Relay;
using HighSaber.Server.Scores;
using HighSaber.Server.Viewer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

const long MaxUpload = 64 * 1024 * 1024;
const string ReplayType = "application/x-bsor";
const int PageSize = 20, MapsPerPage = 24;
// Each this many pp here allow one video a month made by the server
const double RenderPp = 2100;
const string SessionCookie = "highsaber_session", StateCookie = "highsaber_signin", DeviceCookie = "highsaber_device";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("System.Net.Http", LogLevel.Warning).AddFilter("RatingAPI", LogLevel.Warning);
int port = builder.Configuration.GetValue("Port", 7490);
string data = Path.GetFullPath(builder.Configuration["DataFolder"] is { Length: > 0 } folder ? folder
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "HighSaber"));
// true, false, or the time from which it is true, on this PC's clock unless it says otherwise
DateTimeOffset? From(string setting) => builder.Configuration[setting] is not { Length: > 0 } text || text.Equals("false", StringComparison.OrdinalIgnoreCase) ? null
    : text.Equals("true", StringComparison.OrdinalIgnoreCase) ? DateTimeOffset.MinValue
    : DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var when) ? when : throw new InvalidOperationException($"{setting} must be true, false or a time such as 2026-12-26T12:00.");
var downloadsFrom = From("Downloads");
// When the mod may bring itself up to date. Without a day of its own, together with the downloads
var updatesFrom = string.IsNullOrEmpty(builder.Configuration["Updates"]) ? downloadsFrom : From("Updates");
// From when the site counts down to the release, which is when the downloads open. Never without a time
var countdownFrom = From("Countdown");
// From when too many requests in a minute are refused. Without a time, never
var limitsFrom = From("Limits:From") ?? DateTimeOffset.MaxValue;
// Lets the owner link headsets from another device, for a server without a screen
string adminKey = builder.Configuration["AdminKey"] ?? "";
if (adminKey.Length is > 0 and < 16) throw new InvalidOperationException("AdminKey needs at least 16 characters.");
// Where others reach this server, for signing in through a tunnel or proxy
string publicUrl = builder.Configuration["PublicUrl"] ?? "";
if (publicUrl.Length > 0 && !(Uri.TryCreate(publicUrl, UriKind.Absolute, out var known) && known.Scheme is "https" or "http")) throw new InvalidOperationException("PublicUrl must look like https://example.com.");
// The name this server had before. Pages opened there lead to PublicUrl, while headsets are still answered.
string movedFrom = builder.Configuration["MovedFrom"] ?? "";
string maps = Path.Combine(data, "maps");
Directory.CreateDirectory(maps);
if (string.IsNullOrEmpty(builder.Configuration["urls"])) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// A second server that stands in while this one is away, or that this one stands in for
RelayService? relay = null;
if (builder.Configuration.GetSection("Relay").Get<RelayOptions>() is { Key.Length: > 0 } relayOptions)
{
    var early = LoggerFactory.Create(l => l.AddSimpleConsole(c => c.SingleLine = true));
    relay = new RelayService(relayOptions, data, AppContext.BaseDirectory, publicUrl, early.CreateLogger("HighSaber.Relay"), TimeProvider.System);
    if (relayOptions.Backup && !relay.State.Leads)
    {
        await relay.RunFollowerAsync($"http://0.0.0.0:{port}", l => l.AddFilter("Microsoft", LogLevel.Warning));
        relay.Dispose();
        return;
    }
    // Right after the PC started, its network may need a moment
    if (!relayOptions.Backup && await relay.CollectAsync(TimeSpan.FromSeconds(relayOptions.WaitSeconds > 0 && Environment.TickCount64 < 300_000 ? 60 : relayOptions.WaitSeconds), CancellationToken.None))
    {
        relay.Dispose();
        Environment.ExitCode = RelayService.Restart;
        return;
    }
    if (relayOptions.Backup)
    {
        // Models only run on the main server
        builder.Configuration["Coach:Address"] = builder.Configuration["Coach:Ollama"] = builder.Configuration["Groove:Key"] = builder.Configuration["Batches:Range"] = "";
        builder.Configuration["Discovery"] = "false";
    }
    builder.Services.AddSingleton(relay);
    builder.Services.AddHostedService<RelayWatch>();
}

// It says how long each map took
builder.Logging.AddFilter("RatingAPI", LogLevel.Error);

var services = builder.Services;
var logFiles = builder.Configuration.GetSection("Log").Get<FileLogOptions>() ?? new();
if (logFiles.Days > 0) services.AddSingleton<ILoggerProvider>(_ => new FileLog(Path.Combine(data, "logs"), logFiles));
services.AddSingleton(new Store(Path.Combine(data, "highsaber.db")));
services.AddSingleton(new ReplayFiles(Path.Combine(data, "replays")));
services.AddSingleton(s => new ClipService(builder.Configuration, data, port, s.GetRequiredService<Store>(), s.GetRequiredService<ReplayFiles>(), s.GetRequiredService<IMapSource>(), s.GetRequiredService<ILogger<ClipService>>()));
services.AddHostedService(s => s.GetRequiredService<ClipService>());
services.AddSingleton(builder.Configuration.GetSection("Coach").Get<CoachOptions>() ?? new());
services.AddSingleton(TimeProvider.System);
services.AddHttpClient("beatsaver", c =>
{
    c.Timeout = TimeSpan.FromSeconds(60);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("HighSaber/0.1");
});
// A home PC that is off never answers: don't keep the player waiting
services.AddHttpClient("ollama", c => c.Timeout = Timeout.InfiniteTimeSpan).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) });
services.AddSingleton<IMapSource>(s => new BeatSaverSource(s.GetRequiredService<IHttpClientFactory>().CreateClient("beatsaver"), maps));
services.AddHostedService<MapCacheCleaner>();
services.AddSingleton(s => new BundleSource(s.GetRequiredService<IHttpClientFactory>().CreateClient("beatsaver"), s.GetRequiredService<ILogger<BundleSource>>()));
services.AddSingleton(s => new MapRater(s.GetRequiredService<ILoggerFactory>()) { Off = relay?.Options.Backup == true });
services.AddSingleton<MapSheets>();
services.AddSingleton(builder.Configuration.GetSection("Ranking").Get<RankingOptions>() ?? new());
services.AddSingleton(s => new GameSongs(s.GetRequiredService<RankingOptions>().GameSongs, builder.Configuration["Ranking:GameSongsAudioPath"]));
services.AddSingleton(s => ActivatorUtilities.CreateInstance<GameCharts>(s, Path.Combine(data, "charts")));
services.AddSingleton<RuleService>();
services.AddSingleton<RankingService>();
services.AddHostedService(s => s.GetRequiredService<RankingService>());
services.AddSingleton(builder.Configuration.GetSection("Batches").Get<BatchOptions>() ?? new());
services.AddSingleton<IBatchSource, BeatLeaderBatches>();
services.AddSingleton<BatchService>();
services.AddHostedService(s => s.GetRequiredService<BatchService>());
services.AddSingleton(builder.Configuration.GetSection("Monthly").Get<MonthlyOptions>() ?? new());
services.AddSingleton(builder.Configuration.GetSection("Storage").Get<StorageOptions>() ?? new());
services.AddSingleton<StorageService>();
services.AddSingleton<Clans>();
services.AddSingleton<Tiers>();
services.AddHostedService<DailyService>();
services.AddSingleton<Rewinds>();
services.AddSingleton<GenreFinder>();
services.AddHostedService(s => s.GetRequiredService<GenreFinder>());
services.AddSingleton<RequestService>();
services.AddSingleton(builder.Configuration.GetSection("Attempts").Get<AttemptOptions>() ?? new());
services.AddHostedService(s => s.GetRequiredService<RequestService>());
services.AddSingleton<RateLimits>();
services.AddSingleton(builder.Configuration.GetSection("Limits").Get<RequestLimitOptions>() ?? new());
services.AddSingleton<RequestLimits>();
services.AddSingleton(builder.Configuration.GetSection("NewAccounts").Get<NewAccountOptions>() ?? new());
services.AddSingleton<PasswordService>();
services.AddSingleton(builder.Configuration.GetSection("Playlists").Get<PlaylistOptions>() ?? new());
services.AddSingleton<Playlists>();
services.AddSingleton(s => new Events(s.GetRequiredService<Store>(), s.GetRequiredService<TimeProvider>(), Events.Read(builder.Configuration["Events"] is { Length: > 0 } events ? events : Path.Combine(AppContext.BaseDirectory, "events.json"))));
services.AddSingleton(s => new EventPictures(s.GetRequiredService<Events>(), s.GetRequiredService<IHttpClientFactory>().CreateClient("beatsaver"), Path.Combine(data, "events"), Path.Combine(AppContext.BaseDirectory, "EventPictures"), s.GetRequiredService<ILogger<EventPictures>>()));
services.AddSingleton(s => new EventDesk(s.GetRequiredService<Store>(), s.GetRequiredService<IBatchSource>(), s.GetRequiredService<StorageService>(), s.GetRequiredService<TimeProvider>(), Path.Combine(data, "events"), s.GetRequiredService<ILogger<EventDesk>>()));
services.AddSingleton<EventMaps>();
services.AddHostedService(s => s.GetRequiredService<EventMaps>());
services.AddSingleton(s => new News(s.GetRequiredService<Events>(), s.GetRequiredService<Store>(), s.GetRequiredService<TimeProvider>(), builder.Configuration["News"] is { Length: > 0 } news ? news : Path.Combine(AppContext.BaseDirectory, "news.json"), s.GetRequiredService<ILogger<News>>()));
services.AddSingleton<ScoreService>();
services.AddSingleton<IMusicEar>(s => new Groove(builder.Configuration.GetSection("Groove").Get<GrooveOptions>() ?? new(), data, s.GetRequiredService<ILogger<Groove>>()));
services.AddSingleton(s => new MusicService(s.GetRequiredService<IMapSource>(), s.GetRequiredService<IMusicEar>(), Path.Combine(data, "music"), s.GetRequiredService<ILogger<MusicService>>()));
services.AddSingleton<CoachService>();
services.AddSingleton<LinkService>();
services.AddSingleton(s => new SecretService(s.GetRequiredService<Store>(), Path.Combine(data, "secret.key"), s.GetRequiredService<TimeProvider>()));
services.AddHttpClient("accounts", c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("HighSaber/0.1");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });
var accountOptions = builder.Configuration.GetSection("BeatLeader").Get<BeatLeaderOptions>() ?? new();
accountOptions.LaunchedFrom = From("Launched");
services.AddSingleton(accountOptions);
services.AddSingleton<IPlayerSource, BeatLeaderApi>();
services.AddHttpClient("discord", c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
    c.MaxResponseContentBufferSize = 4 * 1024 * 1024;
    c.DefaultRequestHeaders.UserAgent.ParseAdd("HighSaber/0.1");
});
services.AddSingleton<IDiscord, Discord>();
services.AddHostedService<ClanNews>();
services.AddSingleton<BatchPages>();
services.AddSingleton(builder.Configuration.GetSection("Discord").Get<DiscordBotOptions>() ?? new());
services.AddSingleton<IDiscordApi, DiscordApi>();
services.AddSingleton<DiscordLogins>();
services.AddSingleton(s => ActivatorUtilities.CreateInstance<DiscordAnswers>(s, publicUrl));
services.AddSingleton(s => ActivatorUtilities.CreateInstance<DiscordBot>(s, publicUrl));
services.AddHostedService(s => s.GetRequiredService<DiscordBot>());
services.AddSingleton(builder.Configuration.GetSection("Mail").Get<MailOptions>() ?? new());
services.AddSingleton<IMailer, CloudflareMailer>();
services.AddSingleton(s => ActivatorUtilities.CreateInstance<EmailService>(s, publicUrl));
services.AddSingleton<OwnerDoor>();
services.AddSingleton<SignIn>();
services.AddSingleton<AccountService>();
services.AddSingleton<ImportService>();
services.AddSingleton(s => new PrivateLinks(Path.Combine(data, "links.json"), s.GetRequiredService<BeatLeaderOptions>()));
services.AddSingleton(new AvatarFiles(Path.Combine(data, "avatars")));
services.AddSingleton(s => new SaberFiles(Path.Combine(data, "sabers"), s.GetRequiredService<ILogger<SaberFiles>>()));
services.AddSingleton(s => new Profiles(s.GetRequiredService<Store>(), Path.Combine(data, "pictures"), s.GetRequiredService<ILogger<Profiles>>()));
services.AddHostedService(s => s.GetRequiredService<ImportService>());
services.AddSingleton<DeletionService>();
services.AddHostedService(s => s.GetRequiredService<DeletionService>());
services.AddSingleton<LookCarrier>();
services.AddHostedService(s => s.GetRequiredService<LookCarrier>());
services.AddHostedService<ReplayPacker>();
services.AddHostedService<ImprovementFinder>();
services.AddHostedService<MovementFinder>();
services.AddSingleton<Bios>();
if (builder.Configuration.GetValue("Discovery", true)) services.AddHostedService(s => new Discovery(port, port, s.GetRequiredService<ILogger<Discovery>>()));
services.AddResponseCompression(o => { o.EnableForHttps = true; o.MimeTypes = [.. ResponseCompressionDefaults.MimeTypes, ReplayType]; });
services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

services.AddHttpClient("indexnow", c => { c.Timeout = TimeSpan.FromSeconds(30); c.DefaultRequestHeaders.UserAgent.ParseAdd("HighSaber/0.1"); });
services.AddSingleton(s => new SearchEngines(publicUrl, Uri.TryCreate(publicUrl, UriKind.Absolute, out var searchSite) && searchSite.Scheme == "https" ? "mbs." + searchSite.Host : null, data,
    builder.Configuration["IndexNow"] ?? "", relay?.Options.Backup == true, s.GetRequiredService<Store>(), s.GetRequiredService<Events>(), s.GetRequiredService<IHttpClientFactory>(), s.GetRequiredService<ILogger<SearchEngines>>()));
services.AddHostedService(s => s.GetRequiredService<SearchEngines>());
var app = builder.Build();
app.Services.GetRequiredService<Store>().BadgeOf = app.Services.GetRequiredService<BeatLeaderOptions>().BadgeOf;
app.Services.GetRequiredService<Store>().HasReplay = app.Services.GetRequiredService<ReplayFiles>().Has;
// events.json can have changed since the last start
app.Services.GetRequiredService<Events>().Release();
var requests = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("HighSaber.Requests");
app.Use(async (context, next) =>
{
    long started = Stopwatch.GetTimestamp();
    try { await next(); }
    finally
    {
        // No addresses, no query and no link keys: those are secrets or say who somebody is
        var path = context.Request.Path;
        string shown = path.StartsWithSegments("/api/link") && path != "/api/link/start" && path != "/api/link/approve" ? "/api/link" : path.ToString();
        double took = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        int status = context.Response.StatusCode;
        // Reading that went well is only shown with Logging:LogLevel:HighSaber.Requests set to Debug
        requests.Log(status >= 500 ? LogLevel.Error : status >= 400 || took > 5000 || !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) ? LogLevel.Information : LogLevel.Debug,
            "{Method} {Path} {Status} in {Took:F0} ms", context.Request.Method, shown, status, took);
    }
});
var replayer = new ReplayerFiles(app.Environment);
app.UseResponseCompression();
if (relay != null) app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/relay")) { await relay.AnswerAsync(context, IsForwarded(context)); return; }
    if (context.Request.Path == "/api/moving") { await context.Response.WriteAsJsonAsync(relay.Moving); return; }
    if (!relay.Paused && await relay.StillLeadsAsync(context.RequestAborted)) { await next(); return; }
    context.Response.Headers.RetryAfter = "20";
    await Problem(503, "This site is moving to its other server. Try again in a moment.").ExecuteAsync(context);
});
var mbs = new ModsBeforeSunday(app.Environment, publicUrl);
if (app.Services.GetRequiredService<SearchEngines>().KeyPath is { } mbsKey) mbs.Own.Add(mbsKey);
app.Use(async (context, next) => { if (!mbs.Lead(context)) await next(); });
app.Use(async (context, next) =>
{
    // The list at mods.mbs. is a page on Cloudflare (cloudflare/mbs-mods). It reads which mods were approved and which of HighSaber's can be downloaded, and sends requests
    var path = context.Request.Path;
    if (mbs.ModsOrigin is { } origin && context.Request.Headers.Origin == origin
        && (path == "/api/downloads" || path == "/api/mbs/mods" || path == "/api/mbs/requests" && HttpMethods.IsPost(context.Request.Method)))
    {
        context.Response.Headers.AccessControlAllowOrigin = origin;
        context.Response.Headers.Append("Vary", "Origin");
    }
    await next();
});
var siteFiles = new SiteFiles(app.Environment.WebRootPath);
app.Use(async (context, next) => { siteFiles.Lead(context); await next(); });
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    // The viewer is shown inside the watch page, makes sound and pictures out of what it unpacks, and translates shaders with a small WebAssembly program
    // Embedded, on any site: it shows a public replay and has nothing to click that acts for whoever is signed in
    if (context.Request.Path.StartsWithSegments("/hyperviewer")) headers.ContentSecurityPolicy = "default-src 'self'; connect-src 'self' blob:; media-src 'self' blob:; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'wasm-unsafe-eval'; frame-ancestors " + (context.Request.Query.ContainsKey("embed") ? "*" : "'self'");
    else if (context.Request.Path.StartsWithSegments(ReplayerFiles.Root)) headers.ContentSecurityPolicy = replayer.Policy;
    else if (context.Request.Path.StartsWithSegments(ReplayerFiles.Old)) headers.ContentSecurityPolicy = replayer.OldPolicy;
    else if (context.Request.Path.StartsWithSegments(ModsBeforeSunday.Root)) headers.ContentSecurityPolicy = ModsBeforeSunday.Policy;
    else headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' https://*.beatsaver.com https://cdn.assets.beatleader.com data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'";
    headers.XContentTypeOptions = "nosniff";
    // Pages, scripts and answers change with updates and new scores
    headers.CacheControl = "no-cache";
    // A page that was open during an update loads itself again at the next click
    if (context.Request.Path.StartsWithSegments("/api")) headers[SiteFiles.Header] = siteFiles.Version;
    try { await next(); }
    catch (RejectedException e) when (!context.Response.HasStarted) { await Problem(400, e.Message).ExecuteAsync(context); }
});
app.Use(async (context, next) =>
{
    // The tunnel also takes visitors who came without https
    if (Uri.TryCreate(publicUrl, UriKind.Absolute, out var ours) && ours.Scheme == "https" && context.Request.Headers["X-Forwarded-Proto"] == "http" && HttpMethods.IsGet(context.Request.Method)
        && ("." + context.Request.Host.Host).EndsWith("." + ours.Host, StringComparison.OrdinalIgnoreCase)) context.Response.Redirect($"https://{context.Request.Host}{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}", permanent: true);
    else await next();
});
var sideSites = new SideSites(builder.Configuration["Sites"] ?? "", publicUrl, data, builder.Configuration["SiteServer"] ?? "");
app.Use(async (context, next) => { if (!await sideSites.SendAsync(context)) await next(); });
app.Use(async (context, next) =>
{
    // This PC asks itself for replays to make videos of
    if (!RequestLimits.Counts(context.Request.Path.Value ?? "") || IsThisPc(context)) { await next(); return; }
    var store = context.RequestServices.GetRequiredService<Store>();
    long? player = HeadsetOf(context, store) ?? SignedIn(context, store);
    var (most, left, wait) = context.RequestServices.GetRequiredService<RequestLimits>().Take(player is { } id ? "player:" + id : "address:" + RequestLimits.Home(AddressOf(context)), player != null);
    (context.Response.Headers["X-RateLimit-Limit"], context.Response.Headers["X-RateLimit-Remaining"]) = (most.ToString(), left.ToString());
    // Until they begin, they only count
    if (wait is not { } pause || DateTimeOffset.UtcNow < limitsFrom) { await next(); return; }
    int seconds = Math.Max(1, (int)Math.Ceiling(pause.TotalSeconds));
    context.Response.Headers.RetryAfter = seconds.ToString();
    await Problem(429, $"That was a lot in one minute. Try again in {seconds} second{(seconds == 1 ? "" : "s")}{(player == null ? ", or sign in to do more" : "")}.").ExecuteAsync(context);
});
app.Use(async (context, next) =>
{
    var store = context.RequestServices.GetRequiredService<Store>();
    if (HeadsetOf(context, store) is { } player && store.BanOf(player) is { } ban)
    {
        string until = ban.Until == 0 ? "You are banned" : "You are banned until " + DateTimeOffset.FromUnixTimeSeconds(ban.Until).ToString("d MMMM yyyy, HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);
        // The mod keeps a refused score for later, except with 400: runs from during a ban don't count
        await Problem(context.Request.Path.Value is "/api/scores" or "/api/attempts" ? 400 : 403, until + (ban.Reason == "" ? "." : $": {ban.Reason}")).ExecuteAsync(context);
        return;
    }
    await next();
});
app.Use(async (context, next) => { if (!await replayer.SendAsync(context)) await next(); });
app.Use(async (context, next) =>
{
    // Browsers keep what follows the #, so links to a player or a map still lead there
    if (movedFrom.Length > 0 && publicUrl.Length > 0 && context.Request.Path.Value is "/" or "/index.html" && context.Request.Host.Host.Equals(movedFrom, StringComparison.OrdinalIgnoreCase)
        && !publicUrl.Contains("//" + movedFrom, StringComparison.OrdinalIgnoreCase)) context.Response.Redirect(publicUrl.TrimEnd('/') + "/");
    else await next();
});
app.Use(async (context, next) =>
{
    if (siteFiles.PageAt(context.Request.Path.Value) is { } page && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))) await Results.Content(page, "text/html; charset=utf-8").ExecuteAsync(context);
    else await next();
});
app.UseDefaultFiles();
app.UseStaticFiles(mbs.Files);
// The replayer's headset is a model in plain text
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = new FileExtensionContentTypeProvider { Mappings = { [".obj"] = "text/plain" } } });

// ---- signing in ----

// ---- sharing replays ----
string OriginOf(HttpContext context) => publicUrl.Length > 0 ? publicUrl.TrimEnd('/') : $"{context.Request.Scheme}://{context.Request.Host}";
// Plays have addresses without a #, so that whatever reads a pasted link sees which one it is
foreach (string kind in (string[])["watch", "replay", "score"]) app.MapGet($"/{kind}/{{id:long}}", async (long id, HttpContext context, Store store, ClipService clips, CancellationToken cancel) =>
{
    if (store.GetScore(id) is not { } score || IsPrivate(context, store, id)) return Results.Redirect($"/#/{kind}/{id}");
    // Somebody is about to share it, or just did. Search engines read every play, and get no video made for them
    bool crawler = SearchEngines.IsCrawler(context.Request.Headers.UserAgent.ToString());
    if (score.Replay && !crawler) clips.Ask(id);
    // Whoever makes a card of the link looks only once, so it waits a moment for something to play. People don't have to
    if (score.Replay && !crawler && clips.Playable(id) == null && System.Text.RegularExpressions.Regex.IsMatch(context.Request.Headers.UserAgent.ToString(), "bot|facebookexternalhit|preview|embed", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        await clips.StillAsync(id, Path.Combine(app.Environment.WebRootPath ?? "", "logo.webp"), cancel);
    context.Response.Headers.CacheControl = "no-cache";
    return Results.Content(Sharing.Page(score, OriginOf(context), siteFiles.Main, clips.Playable(id)), "text/html; charset=utf-8");
});
// A Rewind's link shows a card too
app.MapGet("/rewind/{id:long}/{month:regex(^\\d{{4}}-\\d{{2}}$)}", (long id, string month, HttpContext context, Store store, Rewinds rewinds) =>
{
    context.Response.Headers.CacheControl = "no-cache";
    return store.Players().FirstOrDefault(p => p.Id == id) is { } player && rewinds.Of(player, month, false) is { } rewind
        ? Results.Content(Sharing.RewindPage(rewind, OriginOf(context), siteFiles.Main), "text/html; charset=utf-8") : Results.Redirect($"/#/rewind/{id}/{month}");
});
// Videos of replays, which Discord and others play where the link is pasted
// A video can be there a minute later, so nobody on the way may keep that it isn't
static IResult NotYet(HttpContext context) { context.Response.Headers.CacheControl = "no-store"; return Results.NotFound(); }
app.MapGet("/clips/{id:long}.mp4", (long id, HttpContext context, Store store, ClipService clips) =>
{
    if (IsPrivate(context, store, id)) return NotYet(context);
    // A better one takes the place of these soon
    if (!clips.Whole(id)) context.Response.Headers.CacheControl = "no-store";
    return clips.Playable(id) == null ? Results.NotFound() : Results.File(clips.Has(id) ? clips.VideoOf(id) : clips.StillOf(id), "video/mp4", enableRangeProcessing: true);
});
// Copies in other formats, for the owner alone: SVT-AV2 is too slow to make them for everyone, and nothing plays AV2 yet
foreach (var (kind, ending, type) in new[] { (CopyKind.Av2, "av2.ivf", "video/x-ivf"), (CopyKind.Hevc, "hevc.mp4", "video/mp4") })
    app.MapGet($"/clips/{{id:long}}.{ending}", (long id, HttpContext context, Store store, ClipService clips, BeatLeaderOptions accounts) =>
        SignedIn(context, store) is { } me && me == accounts.Owner && !clips.Barred(id) && File.Exists(clips.CopyOf(id, kind)) ? Results.File(clips.CopyOf(id, kind), type, $"{id}.{ending}", enableRangeProcessing: true) : NotYet(context));
app.MapGet("/clips/{id:long}.jpg", (long id, HttpContext context, Store store, ClipService clips) => !IsPrivate(context, store, id) && !clips.Barred(id) && File.Exists(clips.PosterOf(id)) ? Results.File(clips.PosterOf(id), "image/jpeg") : NotYet(context));
// The trailers, if this server has them: trailer.mp4 and trailer.jpg in its data folder, and trailer-pc.mp4 and trailer-pc.jpg for the PC beta
foreach (var trailer in Sharing.Trailers)
{
    foreach (var (kind, type) in new[] { ("mp4", "video/mp4"), ("jpg", "image/jpeg") })
        app.MapGet($"{trailer.Path}.{kind}", (HttpContext context) => File.Exists(Path.Combine(data, $"{trailer.File}.{kind}")) ? Results.File(Path.Combine(data, $"{trailer.File}.{kind}"), type, enableRangeProcessing: true) : NotYet(context));
    app.MapGet(trailer.Path, (HttpContext context) => File.Exists(Path.Combine(data, trailer.File + ".mp4")) ? Results.Content(Sharing.Trailer(OriginOf(context), trailer), "text/html; charset=utf-8") : Results.Redirect("/"));
}
// For search engines. MBS's name gets its own. Cloudflare's managed robots.txt goes in front of this one.
var searchEngines = app.Services.GetRequiredService<SearchEngines>();
app.MapGet("/robots.txt", (HttpContext context) => Results.Text(SearchEngines.Robots(SiteOf(context)), "text/plain; charset=utf-8"));
app.MapGet("/sitemap.xml", (HttpContext context) => Results.Text(searchEngines.Sitemap(SiteOf(context)), "application/xml; charset=utf-8"));
if (searchEngines.KeyPath is { } indexNowKey) app.MapGet(indexNowKey, () => Results.Text(searchEngines.Key!, "text/plain; charset=utf-8"));
// The website's own pages at addresses without a #, so that search engines can tell them apart (Paths in app.js)
// /artifact/{id}: where the video the server made of a replay is saved from, while it is kept
foreach (string path in (string[])[.. SearchEngines.Fixed.Skip(1), "/player/{id:long}", "/map/{hash}/{mode}/{difficulty}", "/clan/{id:long}", "/event/{plan}", "/playlist/{id:long}", "/artifact/{id:long}"])
    app.MapGet(path, () => Results.Content(siteFiles.Main, "text/html; charset=utf-8"));
string SiteOf(HttpContext context) => mbs.Host != null && context.Request.Host.Host.Equals(mbs.Host, StringComparison.OrdinalIgnoreCase) ? "https://" + mbs.Host : OriginOf(context);
// What other sites put in a frame
app.MapGet("/embed/{id:long}", (long id) => Results.Redirect($"/hyperviewer/index.html?score={id}&embed=1"));
app.MapGet("/api/oembed", (string? url, int? maxwidth, int? maxheight, string? format, HttpContext context, Store store) =>
{
    if (format is not (null or "" or "json")) return Results.StatusCode(501);
    string origin = OriginOf(context);
    return url is null || Sharing.ScoreOf(url, origin) is not { } id || IsPrivate(context, store, id) || store.GetScore(id) is not { Replay: true } score ? Results.NotFound()
        : Results.Text(Sharing.OEmbed(score, origin, maxwidth, maxheight), "application/json; charset=utf-8");
});
app.MapGet("/auth/{provider:regex(^(steam|beatleader)$)}/start", (string provider, HttpContext context, SignIn signIn) =>
{
    if (!signIn.Has(provider)) return SignInProblem("missing");
    if (SignIn.Origin(context, publicUrl) is not { } origin) return SignInProblem("address");
    string state = SignIn.NewState();
    context.Response.Cookies.Append(StateCookie, state, Cookie(origin, TimeSpan.FromMinutes(10), "/auth"));
    return Results.Redirect(signIn.Address(provider, origin, state));
});
app.MapGet("/auth/{provider:regex(^(steam|beatleader)$)}/callback", async (string provider, HttpContext context, SignIn signIn, AccountService accounts, ImportService imports, LookCarrier looks, Store store, CancellationToken cancel) =>
{
    if (!signIn.Has(provider) || SignIn.Origin(context, publicUrl) is not { } origin) return SignInProblem("address");
    string state = context.Request.Cookies[StateCookie] ?? "";
    context.Response.Cookies.Delete(StateCookie, new() { Path = "/auth" });
    // Without this, a link could sign somebody in as another person
    if (!HasKey(context.Request.Query["state"], state)) return SignInProblem("refused");
    try
    {
        string id = await signIn.WhoAsync(provider, context.Request.Query, origin, state, cancel);
        long player = await accounts.SignInAsync(provider, id, SignedIn(context, store), cancel);
        if (store.BanOf(player) is { } ban) return SignInProblem("banned&until=" + ban.Until);
        if (context.Request.Cookies[SessionCookie] is { } old) store.EndSession(old);
        context.Response.Cookies.Append(SessionCookie, store.AddSession(player), Cookie(origin, TimeSpan.FromDays(30), "/"));
        app.Logger.LogInformation("Player {Player} signed in with {Provider}", player, provider);
        looks.Start(player);
        imports.Start(player);
        return Results.Redirect("/#/account");
    }
    catch (SignInException e)
    {
        app.Logger.LogWarning("Signing in with {Provider} failed ({Problem}): {Reason}", provider, e.Problem, e.Message);
        return SignInProblem(e.Problem);
    }
});

var api = app.MapGroup("/api");
api.MapGet("/account", (HttpContext context, SignIn signIn, ImportService imports, Store store, BeatLeaderOptions accounts) =>
{
    var providers = new { steam = signIn.Has(SignIn.Steam), beatLeader = signIn.Has(SignIn.BeatLeader) };
    bool mails = context.RequestServices.GetRequiredService<EmailService>().Ready;
    if (SignedIn(context, store) is not { } id || store.Players().FirstOrDefault(p => p.Id == id) is not { } player) return Results.Ok(new { player = (Player?)null, providers, mails });
    var newAccounts = context.RequestServices.GetRequiredService<NewAccountOptions>();
    var roles = accounts.RolesOf(id, store);
    return Results.Ok(new { player, roles, launched = accounts.Launched, password = store.HasPassword(id), limitedUntil = context.RequestServices.GetRequiredService<PasswordService>().IsLimited(id) ? newAccounts.FreeAbovePp : (double?)null, batch = RequestService.MonthOf(context.RequestServices.GetRequiredService<TimeProvider>(), 1).ToUnixTimeSeconds(), blocked = store.BlockedBy(id).Select(b => new { id = b.Key, name = b.Value }),  openRequests = roles.Ranker ? store.OpenRequests() : 0, providers, connected = new { steam = store.AccountOf(id, SignIn.Steam) != null, beatLeader = store.AccountOf(id, SignIn.BeatLeader) != null }, import = imports.StateOf(id),
        storage = context.RequestServices.GetRequiredService<StorageService>().ShareOf(id), mayHaveBanner = store.MayHaveBanner(id), bannerFrom = Store.BannerFrom, hasPlus = store.HasPlus(id), plusFrom = store.PlusFrom, mayHaveBio = store.MayHaveBio(id), bioAbove = Bios.Above, mails, discord = store.DiscordOf(id), email = store.EmailOf(id), mayHaveEmail = store.MayHaveEmail(id), emailAbove = Store.EmailAbove, friends = store.FriendsOf(id), leads = store.LedBy(id), invitations = store.InvitationsOf(id), owner = id == accounts.Owner, links = context.RequestServices.GetRequiredService<PrivateLinks>().For(id) });
});
// An account of HighSaber's own, without Steam or BeatLeader
api.MapPost("/account/signup", async (Credentials wish, HttpContext context, PasswordService passwords, Store store) =>
{
    if (SignedIn(context, store) != null) return Problem(409, "You are signed in already.");
    var (player, status, problem) = await passwords.SignUpAsync(wish.Name, wish.Password, AddressOf(context));
    return player is { } made ? Enter(context, store, made) : Problem(status, problem!);
});
api.MapPost("/account/signin", async (Credentials wish, HttpContext context, PasswordService passwords, Store store) =>
{
    var (player, status, problem) = await passwords.SignInAsync(wish.Name, wish.Password, AddressOf(context), byEmail: true);
    return player is not { } known ? Problem(status, problem!) : store.BanOf(known) != null ? Problem(403, "This account is banned.") : Enter(context, store, known);
});
api.MapPut("/account/password", async (PasswordChange change, HttpContext context, PasswordService passwords, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    var (status, problem) = await passwords.ChangeAsync(id, change.Old, change.Password);
    return problem != null ? Problem(status, problem) : Enter(context, store, id);
});
// The player's own email, to sign in with and for a forgotten password. Only when this server can send mail
var email = api.MapGroup("/account/email").AddEndpointFilter(async (call, next) => call.HttpContext.RequestServices.GetRequiredService<EmailService>().Ready ? await next(call) : Problem(404, "This server doesn't send mail."));
email.MapPut("", async (EmailWish wish, HttpContext context, EmailService emails, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    var (status, problem) = await emails.AskAsync(id, wish.Address, wish.Password);
    return problem != null ? Problem(status, problem) : Results.Ok(new { });
});
email.MapDelete("", (HttpContext context, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    store.RemoveEmail(id);
    return Results.Ok(new { });
});
email.MapPost("/confirm", (EmailLink link, EmailService emails) => emails.Confirm(link.Key) is { } problem ? Problem(403, problem) : Results.Ok(new { }));
email.MapPost("/forgot", (EmailWish wish, HttpContext context, EmailService emails) => emails.Forgot(wish.Address, AddressOf(context)) is { Problem: { } problem } no ? Problem(no.Status, problem) : Results.Ok(new { }));
email.MapPost("/password", async (EmailLink link, HttpContext context, EmailService emails, Store store) =>
{
    var (player, status, problem) = await emails.ResetAsync(link.Key, link.Password);
    return player is { } known ? Enter(context, store, known) : Problem(status, problem!);
});
// The owner's mailbox, see cloudflare/mail
string mailbox = builder.Configuration["Mailbox"] ?? (Uri.TryCreate(publicUrl, UriKind.Absolute, out var home) && home.Scheme == "https" ? "https://mail." + home.Host : "");
api.MapGet("/mailbox", (HttpContext context, Store store, BeatLeaderOptions accounts, OwnerDoor door) =>
    mailbox.Length == 0 ? Problem(404, "This server has no mailbox.") : SignedIn(context, store) is not { } id ? Results.Redirect("/#/signin") : id != accounts.Owner ? Problem(403, "Only the owner of this server can open the mailbox.")
        : Results.Redirect($"{mailbox.TrimEnd('/')}/enter?code={door.Open(OwnerDoor.Mailbox)}"));
api.MapPost("/mailbox/check", (EmailLink link, OwnerDoor door) => door.Knows(link.Key, OwnerDoor.Mailbox) ? Results.Ok(new { owner = true }) : Problem(403, "This code isn't known."));
// The same for the side sites with a program of their own, which decides what the owner may do there
api.MapGet("/sites/{name}/enter", (string name, HttpContext context, Store store, BeatLeaderOptions accounts, OwnerDoor door) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return sideSites.EntranceOf(name) is not { } site ? Problem(404, "There is no such site.") : SignedIn(context, store) is not { } id ? Results.Redirect("/#/signin?to=" + site.Name)
        : Results.Redirect(site.Address + (id == accounts.Owner ? "?code=" + door.Open("site:" + site.Name) : "?problem=not-owner"));
});
api.MapPost("/sites/{name}/check", (string name, EmailLink link, OwnerDoor door) => door.Knows(link.Key, "site:" + name.ToLowerInvariant()) ? Results.Ok(new { owner = true }) : Problem(403, "This code isn't known."));
// Name\password, or only the name when there is no password. What is left goes with the next monthly batch
api.MapPost("/account/delete", async (AccountDeletion wish, HttpContext context, DeletionService deletions, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    var (status, problem) = await deletions.LeaveAsync(id, wish.Typed);
    if (problem != null) return Problem(status, problem);
    context.Response.Cookies.Delete(SessionCookie);
    return Results.Ok(new { });
});
api.MapPost("/account/import", (HttpContext context, ImportService imports, Store store) =>
    SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : imports.Start(id) ? Results.Ok(imports.StateOf(id)) : Problem(429, "Your plays were just updated. Try again in a few minutes."));
api.MapPut("/account/profile", (ProfileChange change, HttpContext context, Profiles profiles, Store store) =>
    SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : profiles.Change(id, change) is { } wrong ? Problem(400, wrong) : Results.Ok(store.Players().First(p => p.Id == id)));
api.MapPut("/account/{kind:regex(^(picture|banner)$)}", async (string kind, HttpContext context, Profiles profiles, Store store, CancellationToken cancel) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    if (await ReadAsync(context, Profiles.MostBytes, cancel) is not { } picture) return Problem(413, "This picture is too large.");
    return profiles.SetImage(id, kind, picture) is { } wrong ? Problem(400, wrong) : Results.Ok(new { });
});
api.MapDelete("/account/{kind:regex(^(picture|banner)$)}", (string kind, HttpContext context, Profiles profiles, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    profiles.RemoveImage(id, kind);
    return Results.Ok(new { });
});
// The ReeSabers presets that replays without their own are shown with
api.MapGet("/account/reesabers", (HttpContext context, SaberFiles sabers, Store store) => SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : Results.Ok(sabers.Of(id)));
api.MapPut("/account/reesabers", async (string? name, HttpContext context, SaberFiles sabers, Store store, PasswordService passwords, CancellationToken cancel) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    if (passwords.IsLimited(id)) return Problem(403, "Your account can't add files yet.");
    if (await ReadAsync(context, SaberFiles.MostBytes, cancel) is not { } file) return Problem(413, "This preset is over 8 MB.");
    return sabers.Save(id, name ?? "", file) is { } wrong ? Problem(400, wrong) : Results.Ok(sabers.Of(id));
});
api.MapPut("/account/reesabers/places/{place}", (string place, string? name, HttpContext context, SaberFiles sabers, Store store) =>
    SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : sabers.Pick(id, place, string.IsNullOrEmpty(name) ? null : name) is { } wrong ? Problem(400, wrong) : Results.Ok(sabers.Of(id)));
api.MapDelete("/account/reesabers/{kind}/{name}", (string kind, string name, HttpContext context, SaberFiles sabers, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    sabers.Remove(id, kind, name);
    return Results.Ok(sabers.Of(id));
});
// The avatars a player can be shown with when somebody watches a replay from outside: in their own replays the picked one, and in others' any that they choose
api.MapGet("/account/avatars", (HttpContext context, AvatarFiles avatars, Store store) => SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : Results.Ok(avatars.Of(id)));
api.MapPut("/account/avatars", async (string? name, HttpContext context, AvatarFiles avatars, Store store, PasswordService passwords, CancellationToken cancel) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    if (passwords.IsLimited(id)) return Problem(403, "Your account can't add files yet.");
    if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = AvatarFiles.MostBytes + 1024;
    if (context.Request.ContentLength > AvatarFiles.MostBytes || await ReadAsync(context, AvatarFiles.MostBytes, cancel) is not { } file) return Problem(413, "This avatar is over 40 MB.");
    return avatars.Save(id, name ?? "", file) is { } wrong ? Problem(400, wrong) : Results.Ok(avatars.Of(id));
});
// Whether others see the player's avatar in the player's replays, and whether others who wore the same file are shown with it
api.MapGet("/account/avatar-settings", (HttpContext context, AvatarFiles avatars, Store store) => SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : Results.Ok(new { shown = avatars.Shown(id) }));
api.MapPut("/account/avatar-settings", (bool shown, HttpContext context, AvatarFiles avatars, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    avatars.Show(id, shown);
    return Results.Ok(new { shown = avatars.Shown(id) });
});
api.MapPut("/account/avatars/{stamp}/shared", (string stamp, bool on, HttpContext context, AvatarFiles avatars, Store store) =>
    SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : avatars.Share(id, stamp, on) ? Results.Ok(avatars.Of(id)) : Problem(404, "This avatar isn't there anymore."));
api.MapGet("/account/avatars/{stamp}", (string stamp, HttpContext context, AvatarFiles avatars, Store store) =>
    SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : AvatarFile(context, avatars.Open(id, stamp)));
api.MapPut("/account/avatars/{stamp}/pick", (string stamp, HttpContext context, AvatarFiles avatars, Store store) =>
    SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : avatars.Pick(id, stamp) ? Results.Ok(avatars.Of(id)) : Problem(404, "This avatar isn't there anymore."));
api.MapDelete("/account/avatars/{stamp}", (string stamp, HttpContext context, AvatarFiles avatars, Store store) =>
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    avatars.Remove(id, stamp);
    return Results.Ok(avatars.Of(id));
});
IResult AvatarFile(HttpContext context, Stream? file)
{
    if (file == null) return Problem(404, "This avatar isn't there anymore.");
    // Its address changes with the file
    context.Response.Headers.CacheControl = "private, max-age=604800";
    return Results.Stream(file, "application/octet-stream");
}
api.MapGet("/players/{id:long}/{kind:regex(^(picture|banner)$)}", (long id, string kind, HttpContext context, Profiles profiles, Store store) =>
{
    if (store.IsLeaving(id) || profiles.FileOf(id, kind) is not { } file) return Problem(404, "There is no picture.");
    // Its address has a new number each time it changes
    context.Response.Headers.CacheControl = "public, max-age=31536000";
    return Results.File(file, Profiles.TypeOf(file));
});
// ---- bios ----

api.MapGet("/account/bio", (HttpContext context, Store store) => SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : Results.Ok(store.BioOf(id) ?? new("", "", "")));
IResult SaveBio(BioPage page, HttpContext context, Store store, Bios bios, bool draft)
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    var (status, problem) = bios.Save(id, page, draft);
    return problem != null ? Problem(status, problem) : Results.Ok(new { });
}
api.MapPut("/account/bio", (BioPage page, HttpContext context, Store store, Bios bios) => SaveBio(page, context, store, bios, false));
api.MapPut("/account/bio/draft", (BioPage page, HttpContext context, Store store, Bios bios) => SaveBio(page, context, store, bios, true));
IResult ShowBio(HttpContext context, BioPage? page, string elsewhere)
{
    if (page == null) return Problem(404, "There is no bio.");
    // Nobody can send a link to the bare page and have it pass for one of HighSaber's
    // Browsers leave the header out on plain http, and the policy below still holds there
    if (context.Request.Headers["Sec-Fetch-Dest"] is { Count: 1 } kind && kind != "iframe") return Results.Redirect(elsewhere);
    string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    context.Response.Headers.ContentSecurityPolicy = Bios.Policy(nonce);
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), fullscreen=(), payment=(), usb=(), display-capture=()";
    return Results.Content(Bios.Document(page, nonce), "text/html; charset=utf-8");
}
api.MapGet("/account/bio/draft", (HttpContext context, Store store, Bios bios) => SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : ShowBio(context, bios.Draft(id), "/#/account"));
api.MapDelete("/players/{id:long}/bio", (long id, HttpContext context, Store store, BeatLeaderOptions accounts) =>
{
    if (SignedIn(context, store) is not { } me || me != id) return Judge(context, store, accounts, id, "removed the bio of", _ => store.SetBio(id, null));
    store.SetBio(id, null);
    return Results.Ok(new { });
});
// Only ever the secret of whoever is signed in
api.MapGet("/account/secret", (HttpContext context, SecretService secrets, Store store) => SecretFor(context, store, secrets.Of));
api.MapPost("/account/secret", (HttpContext context, SecretService secrets, Store store) => SecretFor(context, store, secrets.Renew));
api.MapPost("/account/signout", (HttpContext context, Store store) =>
{
    if (SignedIn(context, store) != null) store.EndSession(context.Request.Cookies[SessionCookie]!);
    context.Response.Cookies.Delete(SessionCookie);
    return Results.Ok(new { });
});
api.MapGet("/ping", () => new { name = "HighSaber", version = 1 });

// ---- linking a headset ----

api.MapPost("/link/start", (LinkService links) => links.Start() is { } made ? Results.Ok(new { code = made.Code, poll = made.Poll }) : Problem(429, "Too many headsets are waiting. Try again in a few minutes."));
api.MapPost("/link/secret", (SecretLogin login, SecretService secrets) => secrets.Link(login.Secret) switch
{
    { Busy: true } => Problem(429, "Too many wrong secrets were tried. Wait a minute, or link with a code."),
    { Token: { } token, Name: var name } => Results.Ok(new { linked = true, token, name }),
    _ => Problem(403, "This secret is wrong. On the website, click your name and then Edit profile to see yours."),
});
api.MapGet("/link/{poll}", (string poll, LinkService links) =>
{
    var (known, token, name) = links.Poll(poll);
    return known ? Results.Ok(new { linked = token != null, token, name }) : Problem(404, "This code is no longer valid.");
});
api.MapGet("/link", (HttpContext context, Store store) => new { allowed = IsThisPc(context), player = SignedIn(context, store) is { } id ? store.NameOf(id) : null, key = adminKey.Length > 0, addresses = IsThisPc(context) ? Discovery.LocalAddresses().Select(a => $"{a}:{port}") : [] });
api.MapPost("/link/approve", (Approval approval, HttpContext context, LinkService links, Store store) =>
{
    // Whoever signed in links their own headset, and only to their own name
    if (approval.Name == null && SignedIn(context, store) is { } player)
        return links.Approve(approval.Code ?? "", player) ? Results.Ok(new { name = store.NameOf(player) }) : Problem(404, "No headset is waiting with this code.");
    if (!IsThisPc(context) && !HasKey(approval.Key, adminKey))
    {
        return Problem(403, adminKey.Length > 0 ? "The admin key is wrong." : "Open this page on the PC that runs HighSaber.");
    }
    string name = (approval.Name ?? "").Trim();
    if (name.Length is 0 or > 40 || name.Any(char.IsControl)) return Problem(400, "Choose a name of 1 to 40 characters.");
    return links.Approve(approval.Code ?? "", name) ? Results.Ok(new { name }) : Problem(404, "No headset is waiting with this code.");
});

// ---- headset ----

api.MapPost("/scores", (HttpContext context, Store store, ScoreService scores, CancellationToken cancel) => TakeAsync(context, store, "scores", cancel, (player, body) => scores.SubmitAsync(player, body, CancellationToken.None)));
// A run that ended early. The body is an ordinary BSOR, or a BSRP of a player of whom everything is kept
api.MapPost("/attempts", (string? ending, HttpContext context, Store store, ScoreService scores, CancellationToken cancel) => !ScoreService.Endings.Contains(ending) ? Task.FromResult(Problem(400, "Say how the run ended: failed, quit or restart."))
    : TakeAsync(context, store, "attempts", cancel, (player, body) => scores.AttemptAsync(player, body, ending!, CancellationToken.None)));
api.MapGet("/attempts/{hash}/{mode}/{difficulty}", (string hash, string mode, string difficulty, int? page, int? count, HttpContext context, Store store) =>
{
    if ((HeadsetOf(context, store) ?? SignedIn(context, store)) is not { } player) return Problem(401, "Sign in to see your attempts.");
    int size = Math.Clamp(count ?? PageSize, 1, 50);
    var rows = store.FindDifficulty(hash.ToLowerInvariant(), mode, difficulty) is { } map ? store.Runs(player, map.Id, size + 1, (Page(page) - 1) * size) : [];
    return Results.Ok(new { scores = rows.Take(size), more = rows.Count > size, page = Page(page), pageSize = size });
});
api.MapGet("/me", (HttpContext context, Store store) =>
    HeadsetOf(context, store) is { } id && store.Players().FirstOrDefault(p => p.Id == id) is { } me ? Results.Ok(me) : Problem(401, "This headset isn't linked."));

// ---- reading ----

api.MapGet("/leaderboard/{hash}/{mode}/{difficulty}", (string hash, string mode, string difficulty, int? page, int? count, string? kind, string? scope, HttpContext context, Store store, ScoreService scores, RuleService rules, RequestService requests, Clans clans, Events events) =>
{
    long? player = HeadsetOf(context, store) ?? SignedIn(context, store);
    var map = player is { } looking ? scores.Look(looking, hash, mode, difficulty) : store.FindDifficulty(hash.ToLowerInvariant(), mode, difficulty);
    if (map == null) return Problem(404, "Nobody has played this yet.");
    if (!BoardFilter.Kinds.Contains(kind ?? "") || scope is not (null or "" or "friends" or "clan")) return Problem(400, "This kind of leaderboard doesn't exist.");
    HashSet<long>? only = scope is null or "" ? null : player is not { } me ? [] : [me, .. scope == "friends" ? store.FriendsOf(me) : store.ClansOf(me).SelectMany(store.Members)];
    var plan = events.With(map);
    var all = store.Leaderboard(map.Id, new(kind ?? "", only, kind == "event" && plan != null ? events.TimeOf(plan) : null));
    var tags = store.ClanTags();
    int size = Math.Clamp(count ?? PageSize, 1, 50), at = Page(page);
    var looks = store.Looks();
    var mine = all.FirstOrDefault(s => s.PlayerId == player);
    return Results.Ok(new { map = View(map), @event = plan != null ? new { plan.Id, plan.Name, state = events.StateOf(plan) } : null, looks = all.Skip((at - 1) * size).Take(size).Append(mine).OfType<ScoreRow>().Select(s => s.PlayerId).Distinct().Where(looks.ContainsKey).ToDictionary(p => p, p => looks[p]), badges = all.Skip((at - 1) * size).Take(size).Select(s => s.PlayerId).Distinct().ToDictionary(p => p, store.BadgeOf), clans = all.Skip((at - 1) * size).Take(size).Append(mine).OfType<ScoreRow>().Select(s => s.PlayerId).Distinct().Where(tags.ContainsKey).ToDictionary(p => p, p => tags[p]), standing = Standing(clans, clans.OnMap(map.Id), 50), others = store.OtherDifficulties(map), total = all.Count, page = at, pageSize = size, scores = all.Skip((at - 1) * size).Take(size), mine, broken = rules.Broken(map), request = map.State == "ranked" ? null : requests.StateOf(map, player), passed = player is { } one && store.HasPassed(one, map.Id) });
});
// The rest of a map's page. It can take a while for a map nobody has opened yet, so the leaderboard doesn't wait for it
api.MapGet("/leaderboard/{hash}/{mode}/{difficulty}/sheet", async (string hash, string mode, string difficulty, Store store, MapSheets sheets, GameCharts charts, CancellationToken cancel) =>
{
    if (store.FindDifficulty(hash.ToLowerInvariant(), mode, difficulty) is not { } map) return Problem(404, "Nobody has played this yet.");
    try
    {
        if (await (GameSongs.Is(map.Hash) ? charts.SheetAsync(map, cancel) : sheets.GetAsync(map, cancel)) is not { } sheet) return Problem(404, "The map's files can't be read.");
        return Results.Ok(new { sheet, at96 = map.State == "ranked" ? PpV1.Score(.96, "", map.Ratings) : null });
    }
    catch (MapUnavailableException) { return Problem(503, "BeatSaver can't be reached right now."); }
});
// What every accuracy from 60% on is worth, in steps of half a percent
api.MapGet("/leaderboard/{hash}/{mode}/{difficulty}/curve", (string hash, string mode, string difficulty, string? modifiers, Store store) =>
{
    if (modifiers?.Length > 100) return Problem(400, "These modifiers don't exist.");
    if (store.FindDifficulty(hash.ToLowerInvariant(), mode, difficulty) is not { State: "ranked" } map) return Problem(404, "This map isn't ranked.");
    string clean = ScoreService.CleanModifiers(modifiers ?? "");
    return Results.Ok(new { modifiers = clean, from = .6, step = .005, pp = Enumerable.Range(0, 81).Select(i => Math.Round(PpV1.Score(.6 + i * .005, clean, map.Ratings).Total, 2)) });
});
// Everybody's best run as one point
api.MapGet("/leaderboard/{hash}/{mode}/{difficulty}/graph", (string hash, string mode, string difficulty, Store store) =>
    store.FindDifficulty(hash.ToLowerInvariant(), mode, difficulty) is { } map
        ? Results.Ok(store.Leaderboard(map.Id).Take(500).Select(s => new { s.Id, player = s.PlayerName, s.Rank, s.Accuracy, s.Pp, s.SetAt })) : Problem(404, "Nobody has played this yet."));
// For the pp shown during a run
api.MapGet("/pp/{hash}/{mode}/{difficulty}", (string hash, string mode, string difficulty, string? modifiers, HttpContext context, Store store, ScoreService scores) =>
{
    if (HeadsetOf(context, store) is not { } player) return Problem(401, "This headset isn't linked.");
    if (modifiers?.Length > 100) return Problem(400, "These modifiers don't exist.");
    if (scores.Look(player, hash, mode, difficulty) is not { } map) return Problem(404, "This map isn't ranked.");
    bool ranked = map.State == "ranked";
    var rating = ranked || map.State == "rated" ? PpV1.With(modifiers ?? "", map.Ratings) : null;
    return Results.Ok(new { map.State, pp = ranked ? PpV1.PpCurve(modifiers ?? "", map.Ratings) : [], rating = rating == null ? null : new { rating.Stars, rating.Pass, rating.Acc, rating.Tech } });
});
// The headset asks before it sends a finished run: only one that beats the player's best is sent
api.MapGet("/worth/{hash}/{mode}/{difficulty}", (string hash, string mode, string difficulty, int score, int? pauses, string? modifiers, HttpContext context, Store store, ScoreService scores) =>
{
    if (HeadsetOf(context, store) is not { } player) return Problem(401, "This headset isn't linked.");
    if (modifiers?.Length > 100) return Problem(400, "These modifiers don't exist.");
    var (send, best) = scores.Beats(player, hash.ToLowerInvariant(), mode, difficulty, score, pauses ?? 0, modifiers ?? "");
    // all: also what isn't their best, and attempts as a whole BSRP
    return Results.Ok(new { send, all = scores.KeepsAll(player), best = best == null ? null : new { best.Pp, best.Accuracy } });
});
// Who holds a map, with names
static object? Standing(Clans clans, MapStanding? map, int most) => map == null ? null : new
{
    holder = map.Holder,
    clans = map.Clans.Take(most).Select(c => clans.Find(c.Clan) is { } clan ? new { clan.Id, clan.Tag, clan.Name, clan.Color, c.Pp, c.Players } : null).Where(c => c != null),
};
api.MapGet("/players", (Store store) => store.Players());
var players = api.MapGroup("/players/{id:long}");
players.AddEndpointFilter(async (call, next) =>
    long.TryParse(call.HttpContext.Request.RouteValues["id"]?.ToString(), out long id) && IsBlocked(call.HttpContext, id) ? Problem(403, "This player has blocked you.") : await next(call));
players.MapGet("", (long id, Store store, Events events) => store.Players().FirstOrDefault(p => p.Id == id) is { } player ? Results.Ok(store.Profile(player, events.AwardsOf(id))) : Problem(404, "There is no such player."));
players.MapGet("/bio", (long id, HttpContext context, Store store) => ShowBio(context, store.MayHaveBio(id) && store.BanOf(id) == null ? store.BioOf(id) : null, "/#/player/" + id));
players.MapGet("/tier", (long id, Tiers tiers) => new { letter = tiers.Of(id) });
players.MapGet("/history", (long id, Store store) => store.History(id));
players.MapGet("/skills", (long id, Store store) => store.SkillMonths(id));
// HighSaber Rewind: a player's month. Others don't get to know about private attempts from it
players.MapGet("/rewind", (long id, HttpContext context, Store store, Rewinds rewinds) =>
    store.NameOf(id) == null || store.BanOf(id) is { Until: 0 } ? Problem(404, "There is no such player.") : Results.Ok(rewinds.Months(id, (HeadsetOf(context, store) ?? SignedIn(context, store)) == id)));
players.MapGet("/rewind/{month}", (long id, string month, string? zone, HttpContext context, Store store, Rewinds rewinds) =>
    store.Players().FirstOrDefault(p => p.Id == id) is not { } player ? Problem(404, "There is no such player.")
        : rewinds.Of(player, month, (HeadsetOf(context, store) ?? SignedIn(context, store)) == id, zone) is { } rewind ? Results.Ok(rewind) : Problem(404, "There is no Rewind for this month. It comes when the month is over, and needs at least one play."));
players.MapGet("/attempts", (long id, int? page, HttpContext context, Store store) =>
{
    var rows = store.Attempts(id, (HeadsetOf(context, store) ?? SignedIn(context, store)) != id, PageSize + 1, (Page(page) - 1) * PageSize);
    return Results.Ok(new { scores = rows.Take(PageSize), more = rows.Count > PageSize, page = Page(page), pageSize = PageSize });
});
players.MapGet("/scores", (long id, string? sort, int? page, Store store) =>
{
    int skip = (Page(page) - 1) * PageSize;
    // One more shows whether there is a next page
    var rows = sort == "recent" ? store.RecentPlays(id, PageSize + 1, skip) : Store.IsPlayOrder(sort) ? store.PlaysBy(sort!, id, PageSize + 1, skip) : store.TopPlays(id, PageSize + 1, skip);
    return new { scores = rows.Take(PageSize), more = rows.Count > PageSize, page = Page(page), pageSize = PageSize };
});
api.MapGet("/maps", (string? search, string? sort, string? difficulty, double? from, double? to, bool? played, string? status, int? page, Store store) =>
{
    var (rows, total) = store.Maps(new(search ?? "", sort ?? "", difficulty ?? "", from, to, played == true, status ?? ""), Page(page), MapsPerPage);
    return new { maps = rows.Select(r => new { map = View(r.Map), players = r.Players }), total, page = Page(page), pageSize = MapsPerPage };
});
// Everything ranked, for mods that search songs. One difficulty a line: hash, difficulty, stars, mode
api.MapGet("/ranked", (Store store) => Results.Text(string.Concat(store.RankedDifficulties())));
api.MapGet("/home", (HttpContext context, Store store, BatchService batches, RankingService ranking, StorageService storage, BeatLeaderOptions accounts) => new { counts = store.Counts(), plays = store.LatestPlays(8), batches = batches.State, rerank = ranking.Rerank,
    // Only for the owner and admins
    storage = SignedIn(context, store) is { } id && accounts.RolesOf(id, store).Admin ? storage.Overview(5) : null });
// Only for admins
api.MapPost("/rerank", (RerankWish wish, HttpContext context, Store store, RankingService ranking, BeatLeaderOptions accounts) =>
    SignedIn(context, store) is not { } id ? Problem(401, "Sign in first.") : !accounts.RolesOf(id, store).Ranker ? Problem(403, "Only a rank admin of this server can do this.")
        : ranking.StartRerank(wish.Measure) ? Results.Ok(new { }) : Problem(409, "The maps are already being ranked again."));
// Not even admins may know of these
IResult OwnerOnly(HttpContext context, Store store, BeatLeaderOptions accounts, Func<IResult> then) =>
    SignedIn(context, store) is not { } me ? Problem(401, "Sign in first.") : me != accounts.Owner ? Problem(403, "Only the owner of this server can do this.") : then();
IResult ShowLinks(PrivateLinks links, Store store) => Results.Ok(links.All().Select(l => new { l.Text, l.Address, players = l.Players.Select(p => new { id = p, name = store.NameOf(p) }) }));
api.MapGet("/links", (HttpContext context, PrivateLinks links, Store store, BeatLeaderOptions accounts) => OwnerOnly(context, store, accounts, () => ShowLinks(links, store)));
api.MapPut("/links", (PrivateLink[] wanted, HttpContext context, PrivateLinks links, Store store, BeatLeaderOptions accounts) => OwnerOnly(context, store, accounts, () =>
    wanted.SelectMany(l => l.Players ?? []).FirstOrDefault(p => store.NameOf(p) == null) is var nobody and not 0 ? Problem(404, $"There is no player {nobody}.") : links.Save(wanted) is { } wrong ? Problem(400, wrong) : ShowLinks(links, store)));
// Only the owner decides who helps
api.MapPut("/players/{id:long}/roles", (long id, Roles roles, HttpContext context, Store store, BeatLeaderOptions accounts) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (me != accounts.Owner) return Problem(403, "Only the owner of this server can do this.");
    if (id == accounts.Owner) return Problem(400, "The owner can already do everything.");
    if (store.NameOf(id) == null) return Problem(404, "There is no such player.");
    store.SetRoles(id, roles);
    app.Logger.LogInformation("Player {Player} now has the roles {Roles}", id, roles);
    return Results.Ok(roles);
});

// ---- kicks, bans and blocks ----

api.MapGet("/suspects", (HttpContext context, Store store, BeatLeaderOptions accounts) => SignedIn(context, store) is not { } me ? Problem(401, "Sign in first.")
    : !accounts.RolesOf(me, store).Admin ? Problem(403, "Only an admin of this server can do this.") : Results.Ok(store.Suspects()));
api.MapGet("/bans", (HttpContext context, Store store, BeatLeaderOptions accounts) => SignedIn(context, store) is not { } me ? Problem(401, "Sign in first.")
    : !accounts.RolesOf(me, store).Admin ? Problem(403, "Only an admin of this server can do this.") : Results.Ok(store.Bans()));
IResult Enter(HttpContext context, Store store, long player)
{
    string origin = SignIn.Origin(context, publicUrl) ?? "http://" + context.Request.Host;
    if (context.Request.Cookies[SessionCookie] is { } old) store.EndSession(old);
    context.Response.Cookies.Append(SessionCookie, store.AddSession(player), Cookie(origin, TimeSpan.FromDays(30), "/"));
    return Results.Ok(new { player, name = store.NameOf(player) });
}
// For what admins do to a player
IResult Judge(HttpContext context, Store store, BeatLeaderOptions accounts, long id, string what, Action<long> action)
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (!accounts.RolesOf(me, store).Admin) return Problem(403, "Only an admin of this server can do this.");
    if (store.NameOf(id) == null) return Problem(404, "There is no such player.");
    if (!accounts.MayBan(me, id, store)) return Problem(403, me == id ? "You can't do this to yourself." : "Only the owner of this server can do this to an admin.");
    action(me);
    app.Logger.LogInformation("Player {Me}: {What} player {Player}", me, what, id);
    return Results.Ok(new { });
}
api.MapPost("/players/{id:long}/kick", (long id, HttpContext context, Store store, BeatLeaderOptions accounts) => Judge(context, store, accounts, id, "kicked", _ => store.Kick(id)));
api.MapPut("/players/{id:long}/ban", (long id, BanWish wish, HttpContext context, Store store, BeatLeaderOptions accounts) =>
{
    string reason = (wish.Reason ?? "").Trim();
    if (wish.Hours is < 1 or > 24 * 365) return Problem(400, "A temporary ban takes 1 hour to 365 days.");
    if (reason.Length > 200 || reason.Any(char.IsControl)) return Problem(400, "The reason can have up to 200 characters.");
    return Judge(context, store, accounts, id, "banned", me => store.SetBan(id, wish.Hours is { } hours ? DateTimeOffset.UtcNow.AddHours(hours).ToUnixTimeSeconds() : 0, reason, me));
});
api.MapDelete("/players/{id:long}/ban", (long id, HttpContext context, Store store, BeatLeaderOptions accounts) => Judge(context, store, accounts, id, "unbanned", _ => store.Unban(id)));
IResult Block(long id, HttpContext context, Store store, bool block)
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (me == id) return Problem(400, "You can't block yourself.");
    if (store.NameOf(id) == null) return Problem(404, "There is no such player.");
    store.SetBlock(me, id, block);
    return Results.Ok(new { });
}
IResult Friend(long id, HttpContext context, Store store, bool on)
{
    if ((HeadsetOf(context, store) ?? SignedIn(context, store)) is not { } me) return Problem(401, "Sign in first.");
    if (me == id || store.NameOf(id) == null) return Problem(404, "There is no such player.");
    store.SetFriend(me, id, on);
    return Results.Ok(new { friend = on });
}
api.MapPut("/players/{id:long}/friend", (long id, HttpContext context, Store store) => Friend(id, context, store, true));
api.MapDelete("/players/{id:long}/friend", (long id, HttpContext context, Store store) => Friend(id, context, store, false));
api.MapPut("/players/{id:long}/block", (long id, HttpContext context, Store store) => Block(id, context, store, true));
api.MapDelete("/players/{id:long}/block", (long id, HttpContext context, Store store) => Block(id, context, store, false));

// ---- clans ----

api.MapGet("/clans", (Clans clans) => clans.All());
// Every ranked map that members of a clan have played and whose it is, and the eyes around them
api.MapGet("/clans/map", (Clans clans, Store store) =>
{
    var maps = clans.Maps();
    var all = clans.All();
    var bests = store.RankedBests();
    var players = store.Players().ToDictionary(p => p.Id);
    var tags = store.ClanTags();
    var founders = store.Founders();
    var eyes = Eyes.Form(players.Values.Where(Eyes.IsIn).Select(p => p.Id), bests);
    var boards = bests.GroupBy(b => b.Difficulty).ToDictionary(g => g.Key, g => g.ToList());
    var inClan = tags.SelectMany(t => t.Value.Select(c => (c.Id, Player: t.Key))).ToLookup(m => m.Id, m => m.Player);
    var seen = new HashSet<long>();
    object? Play(long difficulty, long player)
    {
        if (!boards.TryGetValue(difficulty, out var board) || board.FindIndex(b => b.Player == player) is var at && at < 0) return null;
        seen.Add(player);
        return new { player, board[at].Pp, board[at].Accuracy, board[at].Score, rank = at + 1 };
    }
    var about = store.Difficulties(maps.Keys.Union(eyes.SelectMany(e => e.Dots.Select(d => d.Difficulty)))).Select(d =>
    {
        var standing = maps.GetValueOrDefault(d.Id);
        // Whose dot it is: the best player of the clan in front
        var front = standing == null ? null : boards.GetValueOrDefault(d.Id)?.FirstOrDefault(b => inClan[standing.Clans[0].Clan].Contains(b.Player));
        return new { d.Id, d.Hash, d.Mode, difficulty = d.Name, song = d.Song.Name, d.Song.Cover, d.Stars, holder = standing?.Holder, clans = standing?.Clans.Take(3) ?? [], play = front == null ? null : Play(d.Id, front.Player) };
    }).ToList();
    var shown = eyes.Select(e =>
    {
        // Filled with their own maps: the colour of the clan they started, else of the one they joined first
        var mine = tags.GetValueOrDefault(e.Player);
        var own = mine?.FirstOrDefault(c => c.Id == founders.GetValueOrDefault(e.Player)) ?? mine?.FirstOrDefault();
        seen.Add(e.Player);
        return new { e.Player, color = e.Dots.All(d => d.From == null) && e.Dots.Count >= Eyes.Dots && own != null ? own.Color : Eyes.Color, dots = e.Dots.Select(d => new { map = d.Difficulty, d.From, play = Play(d.Difficulty, d.From ?? e.Player) }).ToList() };
    }).ToList();
    return new
    {
        clans = all.Select(c => new { c.Id, c.Tag, c.Name, c.Color, c.Captured }), maps = about, eyes = shown,
        players = seen.Where(players.ContainsKey).ToDictionary(p => p, p => new { players[p].Name, players[p].Look, clans = (tags.GetValueOrDefault(p) ?? []).Select(c => c.Id) }),
        ranked = store.RankedCount(),
    };
});
api.MapGet("/pp-releases", (Store store) => store.PpReleases());
api.MapGet("/eyes", (Store store) =>
{
    var members = Eyes.Members(store);
    var ids = members.Select(p => p.Id).ToHashSet();
    var bests = store.RankedBests();
    return new { tag = Eyes.Tag, name = Eyes.Name, players = members, held = bests.GroupBy(b => b.Difficulty).Count(g => ids.Contains(g.First().Player)), ranked = store.RankedCount(), skills = Eyes.SkillsOf(ids, bests) };
});
api.MapGet("/clans/{id:long}", (long id, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts) =>
{
    if (clans.Find(id) is not { } clan) return Problem(404, "There is no such clan.");
    var members = store.Members(id);
    long? me = SignedIn(context, store);
    bool leads = me == clan.Leader;
    var held = clans.Maps().Values.Where(m => m.Holder == id).ToDictionary(m => m.Difficulty);
    // Maps others hold, those with the least pp missing first
    var near = clans.Maps().Values.Where(m => m.Holder != id && m.Clans.Any(c => c.Clan == id)).ToDictionary(m => m.Difficulty, m => m.Clans[0].Pp - m.Clans.First(c => c.Clan == id).Pp).OrderBy(m => m.Value).Take(20).ToDictionary();
    return Results.Ok(new
    {
        clan, players = store.Players().Where(p => members.Contains(p.Id)), skills = Eyes.SkillsOf(members, store.RankedBests()),
        captured = store.Difficulties(held.Keys).OrderByDescending(d => d.Stars).Take(60).Select(d => new { map = View(d), pp = held[d.Id].Clans[0].Pp }),
        near = store.Difficulties(near.Keys).OrderBy(d => near[d.Id]).Select(d => new { map = View(d), missing = near[d.Id] }),
        ranked = store.RankedCount(), leads, member = me is { } m && members.Contains(m), waiting = me is { } w ? store.WaitOf(id, w) switch { true => "invited", false => "asked", _ => null } : null,
        mayDelete = leads || me is { } a && accounts.RolesOf(a, store).Admin, waits = leads ? store.Waits(id).Select(x => new { id = x.Player, name = x.Name, invited = x.Invited }) : null,
    });
});
api.MapGet("/clans/{id:long}/picture", (long id, HttpContext context, Profiles profiles) =>
{
    if (profiles.ClanFileOf(id) is not { } file) return Problem(404, "There is no picture.");
    context.Response.Headers.CacheControl = "public, max-age=31536000";
    return Results.File(file, Profiles.TypeOf(file));
});
api.MapGet("/clans/{id:long}/discord", (long id, HttpContext context, Store store) =>
{
    if (store.ClanDiscordIcon(id) is not { } icon) return Problem(404, "There is no picture.");
    context.Response.Headers.CacheControl = "public, max-age=31536000";
    return Results.File(icon, "image/png");
});
api.MapPost("/clans", async (ClanChange wish, HttpContext context, Clans clans, Store store, CancellationToken cancel) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (context.RequestServices.GetRequiredService<Tiers>().Refusal(me, Tiers.StartClan) is { } low) return Problem(403, low);
    var (id, status, problem) = await clans.MakeAsync(me, wish, cancel);
    return problem != null ? Problem(status, problem) : Results.Ok(new { id });
});
// What only the leader may do. Admins may delete a clan
IResult Lead(long id, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts, bool admins, Func<(int Status, string? Problem)> action)
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (clans.Find(id) is not { } clan) return Problem(404, "There is no such clan.");
    if (clan.Leader != me && !(admins && accounts.RolesOf(me, store).Admin)) return Problem(403, "Only the clan's leader can do this.");
    var (status, problem) = action();
    return problem != null ? Problem(status, problem) : Results.Ok(new { });
}
api.MapPut("/clans/{id:long}", async (long id, ClanChange change, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts, CancellationToken cancel) =>
{
    var result = (Status: 200, Problem: (string?)null);
    if (SignedIn(context, store) is { } me && clans.Find(id)?.Leader == me) result = await clans.ChangeAsync(id, change, cancel);
    return Lead(id, context, clans, store, accounts, false, () => result);
});
api.MapDelete("/clans/{id:long}", (long id, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts) => Lead(id, context, clans, store, accounts, true, () => { clans.Delete(id); return (200, null); }));
api.MapPut("/clans/{id:long}/picture", async (long id, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts, CancellationToken cancel) =>
    clans.Find(id) is not { } clan || SignedIn(context, store) != clan.Leader ? Problem(403, "Only the clan's leader can do this.") : await ReadAsync(context, Profiles.MostBytes, cancel) is not { } picture ? Problem(413, "This picture is too large.")
        : clans.SetPicture(id, picture) is { } wrong ? Problem(400, wrong) : Results.Ok(new { }));
api.MapPut("/clans/{id:long}/players/{player:long}", (long id, long player, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts) => Lead(id, context, clans, store, accounts, false, () => clans.Invite(id, player)));
api.MapPut("/clans/{id:long}/leader/{player:long}", (long id, long player, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts) => Lead(id, context, clans, store, accounts, false, () => clans.HandOver(id, player)));
api.MapDelete("/clans/{id:long}/players/{player:long}", (long id, long player, HttpContext context, Clans clans, Store store, BeatLeaderOptions accounts) =>
{
    // Everybody can leave, and turn an invitation down
    if (SignedIn(context, store) == player && clans.Find(id) != null) { var (status, problem) = clans.Remove(id, player); return problem != null ? Problem(status, problem) : Results.Ok(new { }); }
    return Lead(id, context, clans, store, accounts, false, () => clans.Remove(id, player));
});
api.MapPost("/clans/{id:long}/join", (long id, HttpContext context, Clans clans, Store store) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (clans.Find(id) == null) return Problem(404, "There is no such clan.");
    if (context.RequestServices.GetRequiredService<Tiers>().Refusal(me, Tiers.JoinClans) is { } low) return Problem(403, low);
    var (status, problem) = clans.Join(id, me);
    return problem != null ? Problem(status, problem) : Results.Ok(new { });
});

// ---- maps that players want ranked ----

api.MapGet("/rules", (RuleService rules) => new { from = rules.From.ToUnixTimeSeconds(), inForce = rules.InForce, madeFrom = rules.MadeFrom.ToUnixTimeSeconds(), likesAbove = rules.LikesAbove });

// For everyone, without who asked and who answered
api.MapGet("/requests", (HttpContext context, Store store, RequestService requests) =>
{
    var mine = (HeadsetOf(context, store) ?? SignedIn(context, store)) is { } id ? store.Requests(id, most: int.MaxValue) : [];
    var asked = mine.Select(r => r.Song.Hash).ToHashSet();
    object Shown(MapRequest r) => new { r.Song, r.State, r.Count, r.At, r.Difficulties, mine = asked.Contains(r.Song.Hash) };
    return new { next = requests.Next.ToUnixTimeSeconds(), open = store.Requests(null, "open").Select(Shown), approved = store.Requests(null, "approved").Select(Shown), answered = mine.Where(r => r.State is "done" or "declined").Take(50).Select(Shown) };
});
api.MapPost("/requests", async (RequestWish wish, HttpContext context, Store store, RequestService requests, BeatLeaderOptions accounts, CancellationToken cancel) =>
{
    if ((HeadsetOf(context, store) ?? SignedIn(context, store)) is not { } id) return Problem(401, context.Request.Headers.Authorization.Count > 0 ? "This headset isn't linked." : "Sign in first.");
    if (context.RequestServices.GetRequiredService<PasswordService>().TooOften(id, "requests") is { } often) return Problem(429, often);
    if (context.RequestServices.GetRequiredService<Tiers>().Refusal(id, Tiers.RequestMaps) is { } low) return Problem(403, low);
    var (song, count, status, problem) = await requests.AskAsync(id, wish.Link ?? "", wish.Hash, accounts.RolesOf(id, store).Ranker, cancel);
    return problem != null ? Problem(status, problem) : Results.Ok(new { song, count });
});
// Hidden: for everyone else these don't exist
api.MapGet("/requests/all", (HttpContext context, Store store, RequestService requests, BeatLeaderOptions accounts) =>
    SignedIn(context, store) is not { } id || !accounts.RolesOf(id, store).Ranker ? Problem(404, "This page doesn't exist.")
        : Results.Ok(new { next = requests.Next.ToUnixTimeSeconds(), running = requests.Running, open = store.Requests(null, "open"), approved = store.Requests(null, "approved"), declined = store.Requests(null, "declined", 30), done = store.Requests(null, "done", 30), overrules = store.Overrules(), overruleVotes = RequestService.OverruleVotes }));
api.MapPost("/requests/{hash}/overrule", (string hash, HttpContext context, Store store, RequestService requests, BeatLeaderOptions accounts) =>
    SignedIn(context, store) is not { } id || !accounts.RolesOf(id, store).Ranker ? Problem(404, "This page doesn't exist.")
        : requests.Overrule(hash.ToLowerInvariant(), id) is { } votes ? Results.Ok(new { votes, needed = RequestService.OverruleVotes })
        : Problem(400, "Paste a valid BeatSaver map hash."));
api.MapPost("/requests/beatsaver/{mapId}/overrule", async (string mapId, HttpContext context, Store store, RequestService requests, BeatLeaderOptions accounts) =>
{
    if (SignedIn(context, store) is not { } id || !accounts.RolesOf(id, store).Ranker) return Problem(404, "This page doesn't exist.");
    try
    {
        return await requests.OverruleByBeatSaverIdAsync(mapId, id, context.RequestAborted) is { } votes
            ? Results.Ok(new { votes, needed = RequestService.OverruleVotes })
            : Problem(404, "BeatSaver couldn't find that map ID.");
    }
    catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException)
    {
        return Problem(503, "BeatSaver couldn't be reached. Try again in a few minutes.");
    }
});
api.MapPost("/requests/{hash}", (string hash, RequestAnswer answer, HttpContext context, Store store, RequestService requests, BeatLeaderOptions accounts) =>
    SignedIn(context, store) is not { } id || !accounts.RolesOf(id, store).Ranker ? Problem(404, "This page doesn't exist.")
        : answer.Approve && requests.IsBroken(hash.ToLowerInvariant(), answer.From) ? Problem(409, "This map breaks the ranking rules, so it can't be approved.")
        : requests.Judge(hash.ToLowerInvariant(), answer.From, answer.Approve, id) ? Results.Ok(new { }) : Problem(409, "Somebody else has already answered this request."));
// ---- playlists ----

api.MapGet("/playlists", (long? player, int? page, HttpContext context, Store store, Playlists playlists) =>
{
    long? me = HeadsetOf(context, store) ?? SignedIn(context, store);
    if (player is { } of && IsBlocked(context, of)) return Problem(403, "This player has blocked you.");
    var rows = player is { } maker ? store.PlaylistsOf(maker) : store.LatestPlaylists(me, MapsPerPage + 1, (Page(page) - 1) * MapsPerPage);
    // An empty one is only of use to who fills it
    if (player != null && player != me) rows = [.. rows.Where(r => r.Maps > 0)];
    return Results.Ok(new { playlists = player != null ? rows : rows.Take(MapsPerPage), more = player == null && rows.Count > MapsPerPage, page = Page(page), from = playlists.FromPp, pp = me is { } id ? store.PpOf(id) : (double?)null });
});
api.MapGet("/playlists/{id:long}", (long id, HttpContext context, Store store, Playlists playlists) =>
    store.FindPlaylist(id) is not { } list ? Problem(404, "There is no such playlist.") : IsBlocked(context, list.Player) ? Problem(403, "This player has blocked you.")
        : Results.Ok(new { list, maps = store.MapsOfPlaylist(id).Select(View), mine = SignedIn(context, store) == list.Player, mayChange = SignedIn(context, store) == list.Player && playlists.MayMake(list.Player) }));
api.MapGet("/playlists/{id:long}/file", (long id, HttpContext context, Store store) =>
    store.FindPlaylist(id) is not { } list ? Problem(404, "There is no such playlist.") : IsBlocked(context, list.Player) ? Problem(403, "This player has blocked you.")
        : Results.File(Playlists.File(list.Name, list.PlayerName, list.About, store.MapsOfPlaylist(id)), "application/octet-stream", $"highsaber-playlist-{id}.bplist"));
IResult SaveList(long? id, PlaylistChange change, HttpContext context, Store store, Playlists playlists)
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    var (made, status, problem) = playlists.Save(me, id, change);
    return problem != null ? Problem(status, problem) : Results.Ok(new { id = made });
}
api.MapPost("/playlists", (PlaylistChange change, HttpContext context, Store store, Playlists playlists, Tiers tiers) =>
    SignedIn(context, store) is { } me && tiers.Refusal(me, Tiers.Playlists) is { } low ? Problem(403, low) : SaveList(null, change, context, store, playlists));
api.MapPut("/playlists/{id:long}", (long id, PlaylistChange change, HttpContext context, Store store, Playlists playlists) => SaveList(id, change, context, store, playlists));
api.MapDelete("/playlists/{id:long}", (long id, HttpContext context, Store store, BeatLeaderOptions accounts) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (store.FindPlaylist(id) is not { } list || list.Player != me && !accounts.RolesOf(me, store).Admin) return Problem(404, "This isn't one of your playlists.");
    store.DeletePlaylist(id);
    return Results.Ok(new { });
});

// ---- events ----

object Shown(EventPlan plan, Events events) => new { made = plan.Made?.Id, picture = plan.Made is { } made ? News.PictureOf(made) : plan.Picture is { Length: > 0 } ? $"/api/events/{plan.Id}/picture" : "", plan.Id, plan.Name, plan.About, state = events.StateOf(plan), starts = events.TimeOf(plan).Starts, ends = events.TimeOf(plan).Ends, maps = events.MapsOf(plan).Select(View) };
api.MapGet("/events", (Events events) => events.All.Select(e => Shown(e, events)));
api.MapGet("/events/{id}", (string id, Events events, Store store) =>
{
    if (events.Find(id) is not { } plan) return Problem(404, "There is no such event.");
    var ranking = events.Ranking(plan);
    var looks = store.Looks();
    return Results.Ok(new { @event = Shown(plan, events), ranking, looks = ranking.Where(r => looks.ContainsKey(r.Player)).ToDictionary(r => r.Player, r => looks[r.Player]), badges = ranking.ToDictionary(r => r.Player, r => store.BadgeOf(r.Player)) });
});
async Task<byte[]?> EventPicture(EventPlan plan, EventPictures pictures, EventDesk desk, CancellationToken cancel) =>
    plan.Made is { } made && desk.PictureOf(made) is { } own ? await File.ReadAllBytesAsync(own, cancel) : await pictures.OfAsync(plan, cancel);
api.MapGet("/events/{id}/file", async (string id, Events events, EventPictures pictures, EventDesk desk, CancellationToken cancel) =>
{
    if (events.Find(id) is not { } plan) return Problem(404, "There is no such event.");
    // A playlist without its cover is better than one that takes too long
    using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
    limit.CancelAfter(TimeSpan.FromSeconds(10));
    byte[]? cover = null;
    try { cover = await EventPicture(plan, pictures, desk, limit.Token); } catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
    return Results.File(Playlists.File(plan.Name, "HighSaber", plan.About, events.MapsOf(plan), cover), "application/octet-stream", $"highsaber-{plan.Id}.bplist");
});
api.MapGet("/events/{id}/picture", async (string id, HttpContext context, Events events, EventPictures pictures, EventDesk desk, CancellationToken cancel) =>
{
    if (events.Find(id) is not { } plan) return Problem(404, "There is no such event.");
    if (await EventPicture(plan, pictures, desk, cancel) is not { } png) return Problem(404, "There is no picture.");
    context.Response.Headers.CacheControl = "public, max-age=300";
    return Results.File(png, "image/png");
});

// ---- what event managers make ----

IResult? NoManager(HttpContext context, Store store, BeatLeaderOptions accounts, out long me)
{
    me = SignedIn(context, store) ?? 0;
    return me == 0 ? Problem(401, "Sign in first.") : !accounts.RolesOf(me, store).Manager ? Problem(403, "Only an event manager of this server can do this.") : null;
}
api.MapGet("/made", (HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk, TimeProvider time) =>
{
    if (NoManager(context, store, accounts, out _) is { } no) return no;
    object Line(Made m) => new { m.Id, m.Kind, m.Slug, m.Title, m.Text, m.At, ends = m.Kind == Made.Event ? Events.EndOf(m.At, time) : (long?)null, picture = News.PictureOf(m), by = m.PlayerName,
        maps = m.Maps.GroupBy(r => r.Hash).Select(g => new { hash = g.Key, song = store.DifficultiesOf(g.Key).FirstOrDefault()?.Song,
            chosen = g.Select(r => new { r.Mode, r.Difficulty, points = store.FindDifficulty(r.Hash, r.Mode, r.Difficulty) is { } d && d.State != "ranked" && store.EventRatingOf(d.Id) is { Ratings.Count: 0 } ? "none" : "" }) }) };
    return Results.Ok(new { events = store.AllMade(Made.Event).Select(Line), posts = store.AllMade(Made.Post).Select(Line), mostMaps = EventDesk.MostMaps, longestTitle = EventDesk.LongestTitle, longestAbout = EventDesk.LongestAbout, longestPost = EventDesk.LongestPost, days = Events.Days, side = desk.SideNow });
});
api.MapGet("/made/map", async (string of, HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk, CancellationToken cancel) =>
{
    if (NoManager(context, store, accounts, out _) is { } no) return no;
    var (map, status, problem) = await desk.FindAsync(of, cancel);
    return problem != null ? Problem(status, problem) : Results.Ok(map);
});
async Task<IResult> SaveMade(long? id, MadeWish wish, HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk, CancellationToken cancel)
{
    if (NoManager(context, store, accounts, out long me) is { } no) return no;
    var (saved, status, problem) = await desk.SaveAsync(me, id, wish, cancel);
    if (problem == null) context.RequestServices.GetRequiredService<Events>().Release();
    return problem != null ? Problem(status, problem) : Results.Ok(new { id = saved, store.FindMade(saved)!.Slug });
}
api.MapPost("/made", (MadeWish wish, HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk, CancellationToken cancel) => SaveMade(null, wish, context, store, accounts, desk, cancel));
api.MapPut("/made/{id:long}", (long id, MadeWish wish, HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk, CancellationToken cancel) => SaveMade(id, wish, context, store, accounts, desk, cancel));
api.MapDelete("/made/{id:long}", (long id, HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk, Events events) =>
{
    if (NoManager(context, store, accounts, out long me) is { } no) return no;
    if (!desk.Delete(me, id)) return Problem(404, "It has been deleted.");
    events.Release();
    return Results.Ok(new { });
});
api.MapGet("/made/{id:long}/picture", (long id, HttpContext context, Store store, EventDesk desk) =>
{
    if (store.FindMade(id) is not { } made || desk.PictureOf(made) is not { } file) return Problem(404, "There is no picture.");
    context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    return Results.File(file, "image/png");
});
api.MapPut("/made/{id:long}/picture", async (long id, HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk, CancellationToken cancel) =>
{
    if (NoManager(context, store, accounts, out _) is { } no) return no;
    if (await ReadAsync(context, EventDesk.MostBytes, cancel) is not { } picture) return Problem(413, "This picture is too large.");
    return desk.SetPicture(id, picture) is { } problem ? Problem(400, problem) : Results.Ok(new { });
});
api.MapDelete("/made/{id:long}/picture", (long id, HttpContext context, Store store, BeatLeaderOptions accounts, EventDesk desk) =>
{
    if (NoManager(context, store, accounts, out _) is { } no) return no;
    desk.RemovePicture(id);
    return Results.Ok(new { });
});

// The newest monthly batch or another one, and what most play right now
api.MapGet("/discover", (int? batch, Store store, BatchPages batches, TimeProvider time, DiscordBot bot) =>
{
    var found = batches.Find(batch);
    if (batch != null && found == null) return Problem(404, "There is no batch with this number.");
    return Results.Ok(new
    {
        batch = found is var (one, songs) ? new
        {
            one.Number, name = BatchPages.NameOf(one), one.Began, rated = BatchPages.IsRated(songs),
            songs = songs.Select(s => new { s.Song, s.Votes, difficulties = s.Difficulties.Select(d => new { d.Mode, difficulty = d.Name, state = d.Map?.State ?? "pending", stars = d.Map?.Stars ?? 0, d.Players, here = d.Map != null }) }),
        } : null,
        batches = batches.All().Select(b => new { b.Number, name = BatchPages.NameOf(b) }).Reverse(), next = batches.Next,
        trending = store.Trending(time.GetUtcNow().AddDays(-30).ToUnixTimeSeconds(), 12).Select(t => new { map = View(t.Map), players = t.Players }),
        bot = bot.Invite,
    });
});

// ---- the Discord bot ----

// Discord sends here what people type. Without its signature nobody gets an answer
app.MapPost(DiscordBot.Path, async (HttpContext context, DiscordBot bot, DiscordAnswers answers, CancellationToken cancel) =>
{
    if (!bot.Enabled) return Problem(404, "This server has no Discord bot.");
    if (await ReadAsync(context, 256 * 1024, cancel) is not { } body) return Problem(413, "This is too large.");
    if (!bot.Trusts(context.Request.Headers["X-Signature-Ed25519"], context.Request.Headers["X-Signature-Timestamp"], body)) return Problem(401, "The signature is wrong.");
    try { return System.Text.Json.Nodes.JsonNode.Parse(body) is { } interaction ? Results.Json(answers.Answer(interaction)) : Problem(400, "This can't be read."); }
    catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException) { return Problem(400, "This can't be read."); }
});
// The code is in the query, which isn't logged
api.MapGet("/discord/login", (string? code, HttpContext context, Store store, DiscordLogins logins) =>
    SignedIn(context, store) is not { } me ? Problem(401, "Sign in first.") : logins.Find(code) is { } found ? Results.Ok(new { discord = found.Name, player = store.NameOf(me), before = store.DiscordOf(me) }) : Problem(404, "This link was used or is too old. Type /login on Discord again."));
api.MapPost("/discord/login", (DiscordLogin login, HttpContext context, Store store, DiscordLogins logins) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (logins.Take(login.Code) is not { } found) return Problem(404, "This link was used or is too old. Type /login on Discord again.");
    store.LinkDiscord(found.Discord, me, found.Name);
    return Results.Ok(new { discord = found.Name });
});
api.MapDelete("/discord/login", (HttpContext context, Store store) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    store.UnlinkDiscord(me);
    return Results.Ok(new { });
});

// What to offer while somebody types in the search box
api.MapGet("/suggest", (string? text, Store store) =>
{
    text = text?.Trim() ?? "";
    if (text.Length is 0 or > 100) return Results.Ok(new { maps = Array.Empty<object>(), players = Array.Empty<object>() });
    var (maps, found) = store.Suggest(text, 6, 3);
    var looks = store.Looks();
    return Results.Ok(new { maps = maps.Select(m => new { m.Hash, m.Mode, difficulty = m.Name, m.State, m.Stars, m.Song }), players = found.Select(p => new { p.Id, p.Name, look = looks.GetValueOrDefault(p.Id) }) });
});

// What the panel in the main menu shows
api.MapGet("/news", (News news) => new { news = news.All() });

// ---- the mod ----

string downloads = Path.Combine(AppContext.BaseDirectory, "Downloads");
string pcDownloads = Path.Combine(AppContext.BaseDirectory, "PCDownloads");
// PC builds are a public alpha: anyone may download them
// The owner and admins can try it first
bool MayDownload(HttpContext context, Store store, BeatLeaderOptions accounts) => downloadsFrom <= DateTimeOffset.UtcNow || (HeadsetOf(context, store) ?? SignedIn(context, store)) is { } id && accounts.RolesOf(id, store).Admin;
var updates = new ModUpdates(downloads);
bool MayUpdate(HttpContext context, Store store, BeatLeaderOptions accounts) => updatesFrom <= DateTimeOffset.UtcNow || MayDownload(context, store, accounts);
// In seconds from now, so a clock that is wrong doesn't matter
api.MapGet("/release", () =>
{
    var now = DateTimeOffset.UtcNow;
    return countdownFrom is { } from && downloadsFrom is { } release && release > now ? new { begins = Math.Max(0, (from - now).TotalSeconds), left = (double?)(release - now).TotalSeconds } : new { begins = 0.0, left = (double?)null };
});
// The mod asks this when the game starts, with the version of the game
api.MapGet("/mod", (string game, HttpContext context, Store store, BeatLeaderOptions accounts) => MayUpdate(context, store, accounts) && updates.For(game) is { } update ? Results.Ok(update) : Problem(404, "There is no mod for this version of the game."));
// Downloads: how many times the site handed out each file
api.MapGet("/downloads", (HttpContext context, Store store, BeatLeaderOptions accounts) =>
{
    var counts = store.DownloadCounts();
    object[] Files(string folder, string pattern) => Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, pattern).Order(StringComparer.Ordinal)
        .Select(f => Path.GetFileName(f)).Select(n => new { name = n, size = new FileInfo(Path.Combine(folder, n)).Length, downloads = counts.GetValueOrDefault(n) })] : [];
    return new
    {
        from = downloadsFrom is { } day && day > DateTimeOffset.UtcNow ? day.ToUnixTimeSeconds() : (long?)null, open = MayDownload(context, store, accounts),
        files = Files(downloads, "*.qmod"), pcFiles = Files(pcDownloads, "*.zip"),
    };
});
IResult Handed(Store store, string file, string type, string name) { store.CountDownload(name); return Results.File(file, type, name); }
api.MapGet("/downloads/pc/{name}", (string name, Store store) =>
    !Directory.Exists(pcDownloads) || Directory.EnumerateFiles(pcDownloads, "*.zip").FirstOrDefault(f => Path.GetFileName(f) == name) is not { } file ? Problem(404, "This file isn't here.")
        : Handed(store, file, "application/zip", name));
api.MapGet("/downloads/{name}", (string name, HttpContext context, Store store, BeatLeaderOptions accounts) =>
    !(updates.Has(name) ? MayUpdate(context, store, accounts) : MayDownload(context, store, accounts)) || !Directory.Exists(downloads) || Directory.EnumerateFiles(downloads, "*.qmod").FirstOrDefault(f => Path.GetFileName(f) == name) is not { } file ? Problem(404, "This file isn't here.")
        : Handed(store, file, "application/octet-stream", name));

// ---- Mods Before Sunday: requests to put a mod on its list ----

// From the page at mods.mbs., under another name. It sends the form as text/plain, which a browser sends to another name without asking it first
api.MapPost("/mbs/requests", async (HttpContext context, Store store, CancellationToken cancel) =>
{
    if (context.Request.ContentLength is not (> 0 and <= 16 * 1024)) return Problem(400, "Fill in the form.");
    ModRequestWish? sent;
    try { sent = await JsonSerializer.DeserializeAsync<ModRequestWish>(context.Request.Body, JsonSerializerOptions.Web, cancel); }
    catch (JsonException) { sent = null; }
    if (sent == null) return Problem(400, "Fill in the form.");
    // Only programs fill in the field that people don't see. They are told that it went
    if (!string.IsNullOrEmpty(sent.Website)) return Results.Ok(new { });
    var (wish, problem) = ModRequests.Check(sent);
    if (wish == null) return Problem(400, problem!);
    string address = AddressOf(context);
    if (store.ModRequestsFrom(address) >= ModRequests.PerDay) return Problem(429, $"You can send {ModRequests.PerDay} requests a day. Try again tomorrow.");
    if (store.OpenModRequests() >= ModRequests.MostOpen) return Problem(503, "Many requests are waiting already. Try again in a few days.");
    if (store.HasModRequest(wish.Id!, wish.Version!, wish.Game!)) return Problem(409, "This version of the mod was asked for already.");
    long id = store.AddModRequest(wish, address);
    app.Logger.LogInformation("Mod request {Id}: {Mod} {Version} for {Game}", id, wish.Id, wish.Version, wish.Game);
    return Results.Ok(new { id });
});
// What Mods Before Sunday adds to its list, and the page at mods.mbs. shows
api.MapGet("/mbs/mods", (Store store) => Results.Ok(ModRequests.Listed(store.ModRequests("approved", int.MaxValue))));
api.MapGet("/mbs/requests", (HttpContext context, Store store, BeatLeaderOptions accounts) => SignedIn(context, store) is not { } me ? Problem(401, "Sign in first.")
    : !accounts.RolesOf(me, store).Admin ? Problem(403, "Only an admin of this server can do this.")
    : Results.Ok(new { open = store.ModRequests("open"), approved = store.ModRequests("approved"), declined = store.ModRequests("declined", 30) }));
api.MapPost("/mbs/requests/{id:long}", (long id, ModRequestAnswer answer, HttpContext context, Store store, BeatLeaderOptions accounts) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (!accounts.RolesOf(me, store).Admin) return Problem(403, "Only an admin of this server can do this.");
    if (!(answer.Withdraw ? store.WithdrawModRequest(id, me) : store.JudgeModRequest(id, answer.Approve, me))) return Problem(409, "Somebody else has already answered this request.");
    app.Logger.LogInformation("Player {Me} {What} mod request {Id}", me, answer.Withdraw ? "withdrew" : answer.Approve ? "approved" : "declined", id);
    return Results.Ok(new { });
});

// A map's files never change under the same hash, so the browser can keep them
api.MapGet("/maps/{hash}/files.zip", async (string hash, HttpContext context, IMapSource source, BundleSource bundles, Store store, CancellationToken cancel) =>
{
    if (!store.HasMap(hash)) return Problem(404, "The map isn't available.");
    string? folder;
    try { folder = await source.GetFolderAsync(hash, cancel); }
    catch (MapUnavailableException) { return Problem(503, "BeatSaver could not be reached."); }
    if (folder == null) return Problem(404, "The map isn't available.");
    // Without its bundle, a map isn't worth keeping
    context.Response.Headers.CacheControl = await bundles.AddAsync(folder, cancel) ? "private, max-age=31536000, immutable" : "no-store";
    return Results.File(MapPackage.Pack(folder), "application/zip");
});
// Newer numbers for how the player of previews moves, if there are any. human.js has its own
api.MapGet("/habits", () => Path.Combine(data, "habits.json") is var habits && File.Exists(habits) ? Results.File(habits, "application/json") : Results.Json(new { }));
// Previews have no player of their own, so those who watch decide which network plays them
api.MapGet("/plus", (HttpContext context, Store store) => Results.Ok(new { plus = store.HasPlus(SignedIn(context, store) ?? 0) }));
api.MapGet("/maps/{hash}/{mode}/{difficulty}/scene", async (string hash, string mode, string difficulty, IMapSource source, Store store, GameCharts charts, CancellationToken cancel) =>
{
    if (store.FindDifficulty(hash.ToLowerInvariant(), mode, difficulty) is not { } map) return Problem(404, "The map isn't available.");
    if (GameSongs.Is(hash))
    {
        try { return await charts.SceneAsync(map, cancel) is { } seen ? Results.Bytes(seen, "application/json") : Problem(404, "This map has no preview yet. It is made from the first whole run somebody plays."); }
        catch (MapUnavailableException) { return Problem(503, "BeatLeader could not be reached. Try again later."); }
    }
    string? folder;
    try { folder = await source.GetFolderAsync(hash, cancel); }
    catch (MapUnavailableException) { return Problem(503, "BeatSaver could not be reached."); }
    return folder != null && MapSceneReader.Read(folder, mode, difficulty) is { } scene ? Results.Ok(new { lights = scene.Lights, objects = scene.Objects, played = new { } }) : Problem(404, "The map isn't available.");
});
api.MapGet("/maps/{hash}/audio", async (string hash, IMapSource source, Store store, GameSongs songs, CancellationToken cancel) =>
{
    // Official OST audio is supplied by the server owner; never fetch or redistribute paid game assets.
    if (songs.AudioFile(hash) is { } gameSong) return Results.File(gameSong, "audio/ogg", enableRangeProcessing: true);
    // Or anyone could fill this PC with maps
    if (!store.HasMap(hash)) return Problem(404, "The song isn't available.");
    string? folder;
    try { folder = await source.GetFolderAsync(hash, cancel); }
    catch (MapUnavailableException) { return Problem(503, "BeatSaver could not be reached."); }
    return folder != null && MapSceneReader.SongFile(folder) is { } file ? Results.File(file, "audio/ogg", enableRangeProcessing: true) : Problem(404, "The song isn't available.");
});
// A run brought over from BeatLeader gets its replay when somebody first opens it
var run = api.MapGroup("/scores/{id:long}");
run.AddEndpointFilter(async (call, next) =>
{
    var store = call.HttpContext.RequestServices.GetRequiredService<Store>();
    if (!long.TryParse(call.HttpContext.Request.RouteValues["id"]?.ToString(), out long id) || store.PlayerOfScore(id) is not { } player) return await next(call);
    if (store.BanOf(player) is { Until: 0 }) return Problem(404, "There is no such score.");
    if (IsPrivate(call.HttpContext, store, id)) return Problem(404, "There is no such score.");
    return IsBlocked(call.HttpContext, player) ? Problem(403, "This player has blocked you.") : await next(call);
});
run.AddEndpointFilter(async (call, next) =>
{
    if (long.TryParse(call.HttpContext.Request.RouteValues["id"]?.ToString(), out long id)) await call.HttpContext.RequestServices.GetRequiredService<ImportService>().NeedReplayAsync(id, call.HttpContext.RequestAborted);
    return await next(call);
});
run.MapGet("", (long id, HttpContext context, Store store, ReplayFiles files, BeatLeaderOptions accounts) =>
{
    if (store.GetScore(id) is not { } score) return Problem(404, "There is no such score.");
    var map = store.GetDifficulty(score.DifficultyId)!;
    long? me = HeadsetOf(context, store) ?? SignedIn(context, store);
    bool ranker = me is { } judge && accounts.RolesOf(judge, store).Ranker;
    object More(RunMetrics? metrics) => new
    {
        watched = store.TimesWatched(id), pinned = store.IsPinned(id), metrics,
        // What the run was worth without its mistakes
        fcPp = metrics is { FcAccuracy: > 0 } && score.Pp > 0 && map.State == "ranked" ? PpV1.Score(metrics.FcAccuracy, score.Modifiers, map.Ratings).Total : (double?)null,
        bonus = map.State == "ranked" ? PpV1.BonusOf(score.Modifiers, map.Ratings) : 0,
        headset = Gear.Headset(score.Hmd), around = Around(score, store),
        removal = ranker ? store.WillBeRemoved(id) : (bool?)null, clans = store.ClanTags().GetValueOrDefault(score.PlayerId),
        friend = me is { } viewer && viewer != score.PlayerId ? store.FriendsOf(viewer).Contains(score.PlayerId) : (bool?)null,
    };
    if (files.Load(id)?[BsrpFile.Bsor] is not { } bsor) return Results.Ok(new { score, replay = false, map = View(map), more = More(store.MetricsOf(id)) });
    var (replay, statistic) = ReplayReader.Read(bsor);
    // BeatLeader lists plays without what they were played with
    if (score.Hmd == "" && score.Controller == "" && replay.info is { } info && (info.hmd + info.controller).Length > 0)
    {
        score = score with { Hmd = ScoreService.Shorten(info.hmd), Controller = ScoreService.Shorten(info.controller) };
        store.SetGear(id, score.Hmd, score.Controller);
    }
    var metrics = store.MetricsOf(id);
    if (metrics == null) store.SaveMetrics(id, metrics = ScoreService.MetricsOf(statistic));
    return Results.Ok(new
    {
        score, replay = true, bsrp = !files.IsPlain(id) && !GameSongs.Is(score.Hash), more = More(metrics), win = statistic.winTracker, map = View(map), graph = statistic.scoreGraphTracker.graph, hits = statistic.hitTracker, accuracy = statistic.accuracyTracker, sheet = RunSheet.Of(replay),
        mistakes = replay.notes.Where(n => n.eventType != ReplayDecoder.NoteEventType.good).Select(n => new { time = n.eventTime, kind = n.eventType.ToString() }),
    });
});
// A video of the replay: anyone signed in can ask for one, which is made in the background. Each player may have one made a month for every
// 2,100 pp they have here, and the owner as many as they like. A video that is made or on its way already costs nothing
// The video is deleted 6 hours after it was made (made and gone, in seconds since 1970), and made again when asked for
static long? Seconds(DateTime? at) => at is { } t ? new DateTimeOffset(t, TimeSpan.Zero).ToUnixTimeSeconds() : null;
run.MapGet("/clip", (long id, HttpContext context, Store store, ClipService clips, BeatLeaderOptions accounts) =>
    new { state = clips.State(id), whole = clips.Whole(id), made = Seconds(clips.MadeAt(id)), gone = Seconds(clips.GoneAt(id)), keepHours = clips.Keep.TotalHours, renders = SignedIn(context, store) is { } me ? Renders(me, store, accounts) : null });
run.MapPost("/clip", (long id, HttpContext context, Store store, ClipService clips, BeatLeaderOptions accounts) =>
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (store.GetScore(id) is not { Replay: true }) return Problem(404, "This play has no replay.");
    string before = clips.State(id);
    if (before == "off" || clips.Whole(id) || before is "making" or "waiting") return Results.Ok(new { state = before, whole = clips.Whole(id), made = Seconds(clips.MadeAt(id)), gone = Seconds(clips.GoneAt(id)), keepHours = clips.Keep.TotalHours, renders = Renders(me, store, accounts) });
    var renders = Renders(me, store, accounts);
    if (renders.Left == 0) return Problem(429, renders.Month == 0
        ? $"Videos on this server need at least {RenderPp:N0} pp here. You can still make one on your own device."
        : $"You've had this month's {renders.Month} video{(renders.Month == 1 ? "" : "s")} made on this server. You can still make one on your own device.");
    string state = clips.Ask(id);
    if (state is "making" or "waiting") store.AddRender(me, id);
    return Results.Ok(new { state, whole = clips.Whole(id), made = Seconds(clips.MadeAt(id)), gone = Seconds(clips.GoneAt(id)), keepHours = clips.Keep.TotalHours, renders = Renders(me, store, accounts) });
});
foreach (var (kind, path) in new[] { (CopyKind.Av2, "av2"), (CopyKind.Hevc, "hevc") })
{
    run.MapGet($"/clip/{path}", (long id, HttpContext context, Store store, ClipService clips, BeatLeaderOptions accounts) =>
        SignedIn(context, store) is { } me && me == accounts.Owner ? Results.Ok(new { state = clips.CopyState(id, kind) }) : Problem(403, "Only the owner can have copies made."));
    run.MapPost($"/clip/{path}", (long id, HttpContext context, Store store, ClipService clips, BeatLeaderOptions accounts) =>
    {
        if (SignedIn(context, store) is not { } me || me != accounts.Owner) return Problem(403, "Only the owner can have copies made.");
        if (store.GetScore(id) is not { Replay: true }) return Problem(404, "This play has no replay.");
        return Results.Ok(new { state = clips.AskCopy(id, kind) });
    });
}
run.MapGet("/scene", async (long id, HttpContext context, Store store, ScoreService scores, AvatarFiles avatars, IMapSource maps, CancellationToken cancel) =>
{
    if (store.GetScore(id) is not { } score || await scores.SceneAsync(score, cancel) is not { } scene) return Problem(404, "The map isn't available.");
    // Scene requests are replay views too; refresh the map-cache lifetime without counting a second view.
    maps.MarkWatched(score.Hash, DateTimeOffset.UtcNow);
    // What every accuracy is worth, for the pp that counts along
    var curve = store.GetDifficulty(score.DifficultyId) is { State: "ranked" } map ? PpV1.PpCurve(score.Modifiers, map.Ratings) : [];
    var look = avatars.For(score.PlayerId, scene.Avatar, SignedIn(context, store));
    // The first two are JSON already
    return Results.Text($$"""{"lights":{{Encoding.UTF8.GetString(scene.Lights)}},"objects":{{Encoding.UTF8.GetString(scene.Objects)}},"played":{{JsonSerializer.Serialize(scene.Played)}},"sabers":{{JsonSerializer.Serialize(scene.Sabers, JsonSerializerOptions.Web)}},"tricks":{{JsonSerializer.Serialize(scene.Tricks, JsonSerializerOptions.Web)}},"avatar":{{JsonSerializer.Serialize(look?.Stamp)}},"worn":{{JsonSerializer.Serialize(scene.Avatar is { } worn ? new { name = worn.Name, here = look is { Worn: true } } : null)}},"pp":{{JsonSerializer.Serialize(curve)}},"plus":{{JsonSerializer.Serialize(store.HasPlus(score.PlayerId))}}}""", "application/json");
});
run.MapGet("/avatar", (long id, Store store, ScoreService scores, AvatarFiles avatars, HttpContext context) =>
    AvatarFile(context, store.GetScore(id) is { Replay: true } score && avatars.For(score.PlayerId, scores.WornIn(score), SignedIn(context, store)) is { } look ? avatars.Open(look.Player, look.Stamp) : null));
// A replay that breaks no rule but shouldn't stay. It goes when the next batch begins, so that it can be thought over
IResult Removal(long id, HttpContext context, Store store, BeatLeaderOptions accounts, bool on)
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (!accounts.RolesOf(me, store).Ranker) return Problem(403, "Only a rank admin of this server can do this.");
    if (store.GetScore(id) is not { } score || on && !score.Replay) return Problem(404, "There is no such replay.");
    store.SetRemoval(id, me, on);
    app.Logger.LogInformation("Player {Player}: the replay of score {Score} {What}", me, id, on ? "goes with the next batch" : "stays");
    return Results.Ok(new { removal = on });
}
run.MapPut("/removal", (long id, HttpContext context, Store store, BeatLeaderOptions accounts) => Removal(id, context, store, accounts, true));
run.MapDelete("/removal", (long id, HttpContext context, Store store, BeatLeaderOptions accounts) => Removal(id, context, store, accounts, false));
IResult Pin(long id, HttpContext context, Store store, bool on) => SignedIn(context, store) is not { } me ? Problem(401, "Sign in first.")
    : store.GetScore(id) is not { Failed: false } score || score.PlayerId != me ? Problem(404, "This isn't one of your scores.")
    : store.Pin(me, id, on) ? Results.Ok(new { pinned = on }) : Problem(409, $"You can pin {Store.MostPins} scores. Unpin one first.");
run.MapPut("/pin", (long id, HttpContext context, Store store) => Pin(id, context, store, true));
run.MapDelete("/pin", (long id, HttpContext context, Store store) => Pin(id, context, store, false));
// Attempts are for the one who played them, until they show them to everybody
IResult Share(long id, HttpContext context, Store store, bool on)
{
    if (SignedIn(context, store) is not { } me) return Problem(401, "Sign in first.");
    if (store.PlayerOfScore(id) != me || !store.IsAttempt(id)) return Problem(404, "This isn't one of your attempts.");
    store.Share(id, on);
    return Results.Ok(new { shared = on });
}
run.MapPut("/shared", (long id, HttpContext context, Store store) => Share(id, context, store, true));
run.MapDelete("/shared", (long id, HttpContext context, Store store) => Share(id, context, store, false));
void Watched(long id, long owner, HttpContext context, Store store, IMapSource maps)
{
    if (store.GetScore(id) is { } score) maps.MarkWatched(score.Hash, DateTimeOffset.UtcNow);
    long? viewer = HeadsetOf(context, store) ?? SignedIn(context, store);
    if (viewer != owner) store.CountWatch(id, viewer, DateTimeOffset.UtcNow);
}
run.MapGet("/replay.{kind:regex(^(bsrp|bsor)$)}", (long id, string kind, HttpContext context, Store store, ReplayFiles files, IMapSource maps) =>
{
    if (store.GetScore(id) is not { } score || files.Load(id) is not { } file || kind == "bsrp" && files.IsPlain(id)) return Problem(404, "There is no such replay.");
    if (kind == "bsrp" && GameSongs.Is(score.Hash)) return Problem(403, "Replays of the game's own songs can't be downloaded.");
    // BeatLeader's viewer asks for it piece by piece: only the first one is somebody starting to watch
    if (kind == "bsor" && context.Request.GetTypedHeaders().Range?.Ranges.FirstOrDefault()?.From is null or 0) Watched(id, score.PlayerId, context, store, maps);
    return Results.File(kind == "bsor" ? file[BsrpFile.Bsor]! : file.Write(), kind == "bsor" ? ReplayType : "application/octet-stream", $"highsaber-{score.Id}.{kind}", enableRangeProcessing: true);
});
// For BeatLeader's viewer, which draws them itself
run.MapGet("/reesabers", (long id, Store store, ReplayFiles files, SaberFiles sabers) => store.PlayerOfScore(id) is not { } owner || files.Load(id) is not { } file ? Problem(404, "There is no such replay.")
    : Results.Ok(sabers.For(file[BsrpFile.Sabers], owner).Select(p => new { p.Name, p.Hands, file = $"/api/scores/{id}/reesabers/{p.Part}.reesaber" })));
run.MapGet("/reesabers/{part}.reesaber", (long id, string part, Store store, ReplayFiles files, SaberFiles sabers) =>
    store.PlayerOfScore(id) is not { } owner || files.Load(id) is not { } file || sabers.Pack(file[BsrpFile.Sabers], owner, part) is not { } preset ? Problem(404, "There is no such preset.")
    : Results.File(preset, "application/octet-stream", $"highsaber-{id}-{part}.reesaber"));
// For the website, which unpacks it: this PC only sends what is on its disk
run.MapGet("/replay.packed", (long id, HttpContext context, Store store, ReplayFiles files, IMapSource maps) =>
{
    if (store.PlayerOfScore(id) is not { } owner || !files.Has(id)) return Problem(404, "There is no such replay.");
    Watched(id, owner, context, store, maps);
    if (files.Packed(id) is not { } packed) return files.Load(id)?[BsrpFile.Bsor] is { } plain ? Results.Bytes(plain, ReplayType) : Problem(404, "There is no such replay.");
    var headers = context.Response.Headers;
    headers["X-Replay-Layout"] = "split";
    headers.Vary = "Accept-Encoding";
    // Browsers only take Brotli over https and from this PC itself. The others get it compressed in the way they know
    if (context.Request.GetTypedHeaders().AcceptEncoding.Any(e => e.Value == "br" && e.Quality != 0))
    {
        headers.ContentEncoding = "br";
        return Results.Bytes(packed, ReplayType);
    }
    return Results.Stream(new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress), ReplayType);
});
run.MapGet("/coach", (long id, CoachService coach) => coach.Cached(id) is { } report ? Results.Ok(report) : Problem(404, "This run hasn't been coached yet."));
// The model runs on this PC, so a visitor from the internet has to be known here
run.MapPost("/coach", async (long id, HttpContext context, Store store, CoachService coach) =>
    IsForwarded(context) && HeadsetOf(context, store) == null && SignedIn(context, store) == null ? Problem(401, "Sign in to ask Ayva.") : store.GetScore(id) is { } score && await coach.CoachAsync(score, Device(context), CancellationToken.None) is { } report ? Results.Ok(report) : Problem(404, "There is no such replay."));
api.MapFallback("/{**rest}", () => Problem(404, "Not found."));

app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogInformation("HighSaber is at http://localhost:{Port} (data in {Folder})", port, data));
app.Run();

/// <summary>A recording from a headset.</summary>
static async Task<IResult> TakeAsync(HttpContext context, Store store, string what, CancellationToken cancel, Func<long, byte[], Task<ScoreRow>> add)
{
    if (HeadsetOf(context, store) is not { } player) return Problem(401, "This headset isn't linked.");
    if (context.RequestServices.GetRequiredService<PasswordService>().TooOften(player, what) is { } often) return Problem(429, often);
    if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxUpload;
    if (context.Request.ContentLength > MaxUpload) return Problem(413, "The replay is too large.");
    if (await ReadAsync(context, MaxUpload, cancel) is not { } body) return Problem(413, "The replay is too large.");
    // The headset may go to sleep meanwhile: finish anyway
    return Results.Ok(await add(player, body));
}

static IResult Problem(int status, string message) => Results.Json(new { error = message }, statusCode: status);
static int Page(int? page) => Math.Clamp(page ?? 1, 1, 100_000);

/// <summary>Who asks, for counting how often. A tunnel or proxy on this PC adds the address it forwards for at the end.</summary>
static string AddressOf(HttpContext context) =>
    context.Connection.RemoteIpAddress is { } address && !IPAddress.IsLoopback(address) ? address.ToString() : context.Request.Headers["X-Forwarded-For"].ToString().Split(',')[^1].Trim();

static long? HeadsetOf(HttpContext context, Store store) =>
    context.Request.Headers.Authorization.ToString() is { Length: > 7 } header && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? store.PlayerOf(header[7..].Trim()) : null;

// Whether this run is an attempt of somebody else who doesn't show it
static bool IsPrivate(HttpContext context, Store store, long id) => store.IsPrivate(id) && (HeadsetOf(context, store) ?? SignedIn(context, store)) != store.PlayerOfScore(id);

// Admins have to see every page
static bool IsBlocked(HttpContext context, long player)
{
    var services = context.RequestServices;
    var store = services.GetRequiredService<Store>();
    return (HeadsetOf(context, store) ?? SignedIn(context, store)) is { } id && store.HasBlocked(player, id) && !services.GetRequiredService<BeatLeaderOptions>().RolesOf(id, store).Admin;
}

// A website of someone else can make a browser send requests here, but not hide that it did
static IResult SecretFor(HttpContext context, Store store, Func<long, string> get)
{
    if (SignedIn(context, store) is not { } id) return Problem(401, "Sign in first.");
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new { secret = get(id) });
}

/// <summary>How many videos a player may have the server make this month, and how many are left. Null: no limit, for the owner.</summary>
static RenderAllowance Renders(long player, Store store, BeatLeaderOptions accounts)
{
    if (player == accounts.Owner) return new(null, null, 0);
    int month = (int)Math.Floor(store.PpOf(player) / RenderPp), used = store.RendersThisMonth(player);
    return new(month, Math.Max(0, month - used), used);
}

static long? SignedIn(HttpContext context, Store store) =>
    context.Request.Cookies[SessionCookie] is { Length: > 0 } session && (HttpMethods.IsGet(context.Request.Method) || context.Request.Headers["Sec-Fetch-Site"].ToString() is "" or "same-origin")
        ? store.PlayerOfSession(session) : null;

/// <summary>The request's body, or null when it is larger than allowed.</summary>
static async Task<byte[]?> ReadAsync(HttpContext context, long most, CancellationToken cancel)
{
    using var body = new MemoryStream();
    var buffer = new byte[81920];
    int read;
    while ((read = await context.Request.Body.ReadAsync(buffer, cancel)) > 0)
    {
        if (body.Length + read > most) return null;
        body.Write(buffer, 0, read);
    }
    return body.ToArray();
}

// A random value for each headset and browser. Groove's license counts devices, never people
string Device(HttpContext context)
{
    if (context.Request.Headers.Authorization is { Count: > 0 } token) return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("device " + token)));
    if (context.Request.Cookies[DeviceCookie] is { } known && Guid.TryParseExact(known, "N", out _)) return known;
    string device = Guid.NewGuid().ToString("N");
    if (context.RequestServices.GetRequiredService<MusicService>().On) context.Response.Cookies.Append(DeviceCookie, device, Cookie(context.Request.IsHttps ? "https:" : "", TimeSpan.FromDays(365), "/api"));
    return device;
}

static CookieOptions Cookie(string origin, TimeSpan age, string path) => new() { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = origin.StartsWith("https:", StringComparison.Ordinal), MaxAge = age, Path = path };
static IResult SignInProblem(string problem) => Results.Redirect("/#/signin?problem=" + problem);

static bool HasKey(string? given, string key) => key.Length > 0
    && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given ?? "")), SHA256.HashData(Encoding.UTF8.GetBytes(key)));

// The host name too, so another website can't reach this through a name that points here. A tunnel or proxy on this PC also
// connects from here, but says who it forwards for.
static bool IsForwarded(HttpContext context) => context.Request.Headers.Keys.Any(h => h.StartsWith("X-Forwarded", StringComparison.OrdinalIgnoreCase) || h.StartsWith("Cf-", StringComparison.OrdinalIgnoreCase) || h.Equals("Forwarded", StringComparison.OrdinalIgnoreCase));
static bool IsThisPc(HttpContext context) =>
    !IsForwarded(context) && (context.Connection.RemoteIpAddress is null || IPAddress.IsLoopback(context.Connection.RemoteIpAddress)) && context.Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]";

// The places around a score on its leaderboard
static object? Around(ScoreRow score, Store store)
{
    if (score.Failed) return null;
    var all = store.Leaderboard(score.DifficultyId);
    int at = all.FindIndex(s => s.PlayerId == score.PlayerId);
    if (at < 0) return null;
    var some = all.Skip(Math.Max(0, at - 4)).Take(9).ToList();
    var looks = store.Looks();
    var tags = store.ClanTags();
    return new { total = all.Count, page = at / PageSize + 1, scores = some, looks = some.Where(s => looks.ContainsKey(s.PlayerId)).ToDictionary(s => s.PlayerId, s => looks[s.PlayerId]), clans = some.Where(s => tags.ContainsKey(s.PlayerId)).ToDictionary(s => s.PlayerId, s => tags[s.PlayerId]) };
}

// Without the pp curves, which only the server uses
static object View(Difficulty d) => new
{
    d.Hash, d.Mode, difficulty = d.Name, d.LightShow, d.State, d.MaxScore, d.Notes, d.Njs, d.Stars, d.Type, d.Signs, d.Song,
    // In the first week of a PP version: the stars from before it, where they show as others
    was = d.HasStars && d.Was is { } old && Math.Round(old.Stars, 2) != Math.Round(d.Stars, 2) ? new { old.Stars, old.Until, release = PpV1.Release } : null,
    // What one play takes a player of 70 kg, roughly
    effort = Movement.Expected(d) is { } effort ? new { effort.Kcal, effort.Metres } : null,
    ratings = d.Ratings.ToDictionary(r => r.Key, r => r.Value with { Curve = [] }),
    // What each harder modifier adds to the pp here
    modifiers = d.State == "ranked" && d.Ratings.ContainsKey("none") ? ModifierBonus.Names.ToDictionary(m => m, m => Math.Round(PpV1.BonusOf(m, d.Ratings), 3)) : null,
};

public sealed record Approval(string? Code, string? Name, string? Key = null);
sealed record Credentials(string? Name, string? Password);
/// <summary>Month: how many videos the server makes a month for a player, Left: of those this month. Both null: no limit.</summary>
sealed record RenderAllowance(int? Month, int? Left, int Used);
sealed record DiscordLogin(string? Code);
sealed record AccountDeletion(string? Typed);
sealed record PasswordChange(string? Old, string? Password);
sealed record EmailWish(string? Address, string? Password);
sealed record EmailLink(string? Key, string? Password);
sealed record SecretLogin(string? Secret);
sealed record RerankWish(bool Measure);
// Without hours: for good
sealed record BanWish(int? Hours, string? Reason);
sealed record RequestWish(string? Link, string? Hash = null);
sealed record RequestAnswer(bool Approve, string From = "open");
sealed record ModRequestAnswer(bool Approve, bool Withdraw = false);

public partial class Program;
