using System.Text.Json.Nodes;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Bot;

/// <summary>
/// The bot. Discord sends what people type to this server's address, so nothing has to stay connected.
/// It needs only the token: with it, it tells Discord the commands and where they go, and asks for the key that Discord signs with.
/// </summary>
public sealed class DiscordBot(IDiscordApi discord, DiscordBotOptions options, DiscordAnswers answers, BatchPages batches, Store store, TimeProvider time, string site, ILogger<DiscordBot> log) : BackgroundService
{
    public const string Path = "/api/discord/interactions";
    static readonly TimeSpan Every = TimeSpan.FromMinutes(1), LongestPause = TimeSpan.FromMinutes(30);
    const int MostAtOnce = 20;
    /// <summary>How long a batch may be rated before it is announced as it is.</summary>
    static readonly TimeSpan RatedWithin = TimeSpan.FromDays(2);

    public bool Enabled { get; } = options.Token.Trim().Length > 0 && site.StartsWith("https://", StringComparison.Ordinal);
    /// <summary>What Discord signs with. Empty until it was asked.</summary>
    public string Key { get; private set; } = "";
    /// <summary>Where somebody adds the bot to their server. Null while there is no bot.</summary>
    public string? Invite { get; private set; }

    public bool Trusts(string? signature, string? timestamp, ReadOnlySpan<byte> body) => Key.Length > 0 && DiscordSignature.Fits(Key, signature, timestamp, body, time.GetUtcNow());

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!Enabled)
        {
            if (options.Token.Trim().Length > 0) log.LogWarning("The Discord bot needs PublicUrl to begin with https://");
            return;
        }
        for (var pause = TimeSpan.FromSeconds(5); ; pause = pause * 2 < LongestPause ? pause * 2 : LongestPause)
        {
            // Discord tries the address at once, so this server has to answer by then
            await Task.Delay(pause, time, stop);
            try
            {
                if (await SetUpAsync(stop)) break;
                return;
            }
            catch (Exception e) when (IsPassing(e, stop)) { log.LogWarning("The Discord bot can't be set up yet: {Why}", e.Message); }
        }
        while (true)
        {
            await Task.Delay(Every, time, stop);
            try { await PostAsync(stop); }
            catch (Exception e) when (IsPassing(e, stop)) { log.LogWarning("Discord didn't take the news: {Why}", e.Message); }
        }
    }

    static bool IsPassing(Exception e, CancellationToken stop) => e is HttpRequestException or Microsoft.Data.Sqlite.SqliteException || e is TaskCanceledException && !stop.IsCancellationRequested;

    /// <summary>False when the token is wrong: trying again doesn't help.</summary>
    public async Task<bool> SetUpAsync(CancellationToken cancel)
    {
        var (status, me) = await discord.SendAsync(HttpMethod.Get, "/applications/@me", null, cancel);
        if (status == 401) { log.LogError("Discord doesn't know this bot token. Copy a new one from the developer portal"); return false; }
        if (status != 200 || (string?)me?["id"] is not { } id || (string?)me["verify_key"] is not { } key) throw new HttpRequestException($"Discord answered {status}");
        Key = key;
        (status, var told) = await discord.SendAsync(HttpMethod.Put, $"/applications/{id}/commands", Commands.All(), cancel);
        if (status != 200) throw new HttpRequestException($"Discord answered {status} to the commands: {told?["message"]}");
        string address = site.TrimEnd('/') + Path;
        if ((string?)me["interactions_endpoint_url"] != address)
        {
            (status, told) = await discord.SendAsync(HttpMethod.Patch, "/applications/@me", new JsonObject { ["interactions_endpoint_url"] = address }, cancel);
            if (status != 200) throw new HttpRequestException($"Discord answered {status} to the address {address}: {told?["message"]}");
        }
        Invite = $"https://discord.com/oauth2/authorize?client_id={id}&scope=bot+applications.commands&permissions={Commands.Posting}";
        log.LogInformation("The Discord bot is ready. Add it to a server with {Invite}", Invite);
        return true;
    }

    /// <summary>Posts what is new in every channel that follows.</summary>
    public async Task PostAsync(CancellationToken cancel)
    {
        int newest = 0;
        if (batches.Find() is var (batch, songs) && (BatchPages.IsRated(songs) || time.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(batch.Began) > RatedWithin)) newest = batch.Number;
        foreach (var (channel, clan, after, last) in store.Feeds())
        {
            var changed = store.ClanEvents(clan, MostAtOnce, after);
            if (answers.NewsFor(changed) is { } news)
            {
                if (!await SendAsync(channel, news, cancel)) continue;
                store.FeedSent(channel, changed[^1].Id, last);
            }
            if (clan != 0 || newest <= last) continue;
            if (await SendAsync(channel, answers.BatchFor(newest), cancel)) store.FeedSent(channel, changed.Count > 0 ? changed[^1].Id : after, newest);
        }
    }

    /// <summary>False when the channel is gone or closed to the bot. It is forgotten then. Anything else is tried again with the next round.</summary>
    async Task<bool> SendAsync(string channel, JsonObject message, CancellationToken cancel)
    {
        var (status, told) = await discord.SendAsync(HttpMethod.Post, $"/channels/{channel}/messages", message, cancel);
        if (status is 200 or 201) return true;
        if (status is not (403 or 404)) throw new HttpRequestException($"Discord answered {status}");
        log.LogInformation("A Discord channel no longer takes the news ({Why}), so it stopped following", told?["message"]);
        store.Unfollow(channel);
        return false;
    }
}
