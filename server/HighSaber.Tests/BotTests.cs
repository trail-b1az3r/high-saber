using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using HighSaber.Server.Bot;
using HighSaber.Server.Community;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace HighSaber.Tests;

/// <summary>The Discord bot, the log of clan changes and the numbered batches.</summary>
public sealed class BotTests
{
    /// <summary>Discord, as far as the bot talks to it.</summary>
    sealed class FakeDiscord : IDiscordApi
    {
        readonly Ed25519PrivateKeyParameters key = new(new SecureRandom());
        public List<(string Method, string Path, JsonNode? Body)> Calls { get; } = [];
        public int Posting { get; set; } = 200;
        public int Known { get; set; } = 200;
        string? address;

        public Task<(int Status, JsonNode? Body)> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
        {
            Calls.Add((method.Method, path, body?.DeepClone()));
            if (method == HttpMethod.Patch) address = (string?)body!["interactions_endpoint_url"];
            return Task.FromResult(path.StartsWith("/channels/", StringComparison.Ordinal) ? (Posting, (JsonNode?)new JsonObject())
                : path == "/applications/@me" ? (Known, new JsonObject { ["id"] = "42", ["verify_key"] = Convert.ToHexStringLower(key.GeneratePublicKey().GetEncoded()), ["interactions_endpoint_url"] = address })
                : (200, new JsonArray()));
        }

        public HttpRequestMessage Signed(JsonNode interaction, long? at = null, string? say = null)
        {
            string body = interaction.ToJsonString(), time = (at ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ToString();
            var signer = new Ed25519Signer();
            signer.Init(true, key);
            byte[] message = Encoding.UTF8.GetBytes(time + body);
            signer.BlockUpdate(message, 0, message.Length);
            var request = new HttpRequestMessage(HttpMethod.Post, DiscordBot.Path) { Content = new StringContent(say ?? body, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Signature-Ed25519", Convert.ToHexStringLower(signer.GenerateSignature()));
            request.Headers.Add("X-Signature-Timestamp", time);
            return request;
        }
    }

    static (App App, FakeDiscord Discord, Store Store) Start()
    {
        var discord = new FakeDiscord();
        var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IDiscordApi>(discord)) };
        (app.Settings["Discord:Token"], app.Settings["PublicUrl"]) = ("token", "https://example.com");
        return (app, discord, app.Services.GetRequiredService<Store>());
    }

    static JsonObject Typed(string command, string user = "7", params (string Name, object Value)[] options) => new()
    {
        ["type"] = 2, ["guild_id"] = "1", ["channel_id"] = "5", ["app_permissions"] = Commands.Posting.ToString(),
        ["member"] = new JsonObject { ["permissions"] = "0", ["user"] = new JsonObject { ["id"] = user, ["username"] = "ann.on.discord" } },
        ["data"] = new JsonObject { ["name"] = command, ["options"] = new JsonArray([.. options.Select(o => new JsonObject { ["name"] = o.Name, ["value"] = JsonValue.Create(o.Value) })]) },
    };

    static JsonNode Say(App app, JsonNode interaction) => app.Services.GetRequiredService<DiscordAnswers>().Answer(JsonNode.Parse(interaction.ToJsonString())!);
    static string Text(JsonNode answer) => (string?)answer["data"]!["embeds"]?[0]?["description"] ?? (string)answer["data"]!["content"]!;
    static bool Alone(JsonNode answer) => (int?)answer["data"]!["flags"] == 64;

    static long Score(Store store, long player, double pp, double accuracy = .93, bool failed = false)
    {
        var map = store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", new(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60), false);
        store.AddScore(new(player, map.Id, Guid.NewGuid().ToString(), DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 930, 1000, accuracy, pp, new(pp, 0, pp, 0, 0, 0), "", failed, 1, 0, 0, 0, 0, 90, false, "", "", failed ? "failed" : ""));
        return map.Id;
    }

    [Fact]
    public async Task Only_what_Discord_signed_just_now_is_answered()
    {
        var (app, discord, _) = Start();
        using var _1 = app;
        using var http = app.CreateClient();
        var ping = new JsonObject { ["type"] = 1 };
        // Before the bot knows the key it trusts nobody
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(discord.Signed(ping))).StatusCode);
        Assert.True(await app.Services.GetRequiredService<DiscordBot>().SetUpAsync(default));

        Assert.Equal(1, (int)(await App.Json(await http.SendAsync(discord.Signed(ping))))["type"]!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(discord.Signed(ping, say: """{"type":2}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(discord.Signed(ping, at: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync(DiscordBot.Path, ping)).StatusCode);
    }

    [Fact]
    public async Task Without_a_token_there_is_no_bot()
    {
        using var app = new App();
        using var http = app.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsJsonAsync(DiscordBot.Path, new { type = 1 })).StatusCode);
        Assert.Null((await App.Json(await http.GetAsync("/api/discover")))["bot"]);
    }

    [Fact]
    public async Task It_tells_Discord_its_commands_and_address_once()
    {
        var (app, discord, _) = Start();
        using var _1 = app;
        var bot = app.Services.GetRequiredService<DiscordBot>();
        Assert.True(await bot.SetUpAsync(default));
        Assert.Equal("https://example.com/api/discord/interactions", (string?)discord.Calls.Single(c => c.Method == "PATCH").Body!["interactions_endpoint_url"]);
        Assert.Contains("client_id=42", bot.Invite);
        Assert.True(await bot.SetUpAsync(default));
        Assert.Single(discord.Calls, c => c.Method == "PATCH");
        discord.Known = 401;
        Assert.False(await bot.SetUpAsync(default));
    }

    [Fact]
    public void Commands_fit_Discords_limits_and_all_are_answered()
    {
        var (app, _, store) = Start();
        using var _1 = app;
        store.AddPlayer("Ann");
        foreach (var command in Commands.All())
        {
            Assert.Matches("^[a-z]{1,32}$", (string)command!["name"]!);
            Assert.InRange(((string)command["description"]!).Length, 1, 100);
            var options = command["options"]!.AsArray();
            Assert.All(options, o => { Assert.Matches("^[a-z]{1,32}$", (string)o!["name"]!); Assert.InRange(((string)o["description"]!).Length, 1, 100); });
            // Required ones have to come first
            var needed = options.Select(o => (bool?)o!["required"] == true).ToList();
            Assert.True((string)command["name"]! == "compare" || needed.SequenceEqual(needed.OrderByDescending(n => n)));
            var answer = Say(app, Typed((string)command["name"]!, options: [.. options.Where(o => (bool?)o!["required"] == true).Select(o => ((string)o!["name"]!, (object)"nothing"))]));
            Assert.Equal(4, (int)answer["type"]!);
            Assert.DoesNotContain("This command is gone", answer.ToJsonString());
        }
    }

    [Fact]
    public void Rank_shows_the_letter_PP_and_places()
    {
        var (app, _, store) = Start();
        using var _1 = app;
        long ann = store.AddPlayer("Ann_*");
        Score(store, ann, 700);
        var answer = Say(app, Typed("rank", options: ("player", "ann")));
        double pp = store.PpOf(ann);
        Assert.Contains($"# {Tiers.Of(pp, 1)}\n**{pp.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} PP**", Text(answer));
        // A name makes no formatting
        Assert.Equal(@"Ann\_\*", (string?)answer["data"]!["embeds"]![0]!["title"]);
        Assert.Empty(answer["data"]!["allowed_mentions"]!["parse"]!.AsArray());
        Assert.Contains("#1", answer.ToJsonString());

        var scores = Say(app, Typed("scores", options: ("player", "player:" + ann)));
        Assert.Contains("**SS**", Text(scores));
        Assert.Contains("93.00%", Text(scores));
        Assert.True(Alone(Say(app, Typed("rank", options: ("player", "nobody")))));
    }

    [Fact]
    public void Banned_players_private_attempts_and_blocks_stay_hidden()
    {
        var (app, _, store) = Start();
        using var _1 = app;
        long ann = store.AddPlayer("Ann"), bob = store.AddPlayer("Bob");
        Score(store, ann, 0, failed: true);
        Assert.Contains("No scores yet", Text(Say(app, Typed("scores", options: ("player", "Ann")))));
        store.LinkDiscord("7", bob, "ann.on.discord");
        store.SetBlock(ann, bob, true);
        Assert.Contains("blocked you", Text(Say(app, Typed("rank", options: ("player", "Ann")))));
        store.SetBan(ann, 0, "", bob);
        Assert.Contains("No player", Text(Say(app, Typed("rank", "8", ("player", "Ann")))));
    }

    [Theory]
    [InlineData(1, "SSS"), InlineData(.95, "SS+"), InlineData(.94, "SS"), InlineData(.85, "S+"), InlineData(.8, "S"), InlineData(.5, "A")]
    public void Grades_are_those_of_the_website(double accuracy, string grade) => Assert.Equal(grade, DiscordAnswers.Grade(accuracy));

    [Fact]
    public async Task Login_connects_a_player_once_they_confirm()
    {
        var (app, _, store) = Start();
        using var _1 = app;
        long ann = store.AddPlayer("Ann");
        using var browser = app.CreateClient();
        var answer = Say(app, Typed("login"));
        Assert.True(Alone(answer));
        string code = ((string)answer["data"]!["components"]![0]!["components"]![0]!["url"]!).Split('/')[^1];
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/api/discord/login", new { code })).StatusCode);

        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(ann));
        Assert.Equal("ann.on.discord", (string?)(await App.Json(await browser.GetAsync("/api/discord/login?code=" + code)))["discord"]);
        Assert.Null(store.PlayerOnDiscord("7"));
        (await browser.PostAsJsonAsync("/api/discord/login", new { code })).EnsureSuccessStatusCode();
        Assert.Equal(ann, store.PlayerOnDiscord("7"));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsJsonAsync("/api/discord/login", new { code })).StatusCode);
        // Now their name can be left out
        Assert.Equal("Ann", (string?)Say(app, Typed("rank"))["data"]!["embeds"]![0]!["title"]);

        // It goes with the account
        store.Leave(ann);
        Assert.Null(store.PlayerOnDiscord("7"));
    }

    [Fact]
    public void Clan_changes_are_told_together()
    {
        ClanSeen owls = new(1, "OWL", "Owls", "#ff0000", 10, 2, [10, 11]), cats = new(2, "CAT", "Cats", "#00ff00", 20, 1, [20]), gone = new(3, "OLD", "Old", "#0000ff", 30, 3, [30]);
        var events = ClanNews.Compare([owls, cats, gone], new() { [100] = 2, [101] = 2, [102] = 1 }, [owls with { Rank = 1, Players = [10, 12], Leader = 12 }, cats with { Rank = 2 }, new(4, "NEW", "New", "#ffffff", 40, 3, [40])],
            new() { [100] = 1, [101] = 1, [103] = 1 }, 5, id => "Song " + id);
        string[] told = [.. events.Select(e => e.Tag + " " + ClanNews.Say(e with { Player = e.PlayerId == 0 ? "" : "P" + e.PlayerId }))];
        Assert.Equal(["OLD was closed", "OWL P12 joined", "OWL P11 left", "OWL P12 leads it now", "NEW was started by P40", "OWL took Song 103", "OWL took 2 maps from CAT", "OWL no longer holds Song 102 alone", "OWL passed CAT and is #1 now"], told);
    }

    [Fact]
    public void The_first_look_at_the_clans_is_no_news()
    {
        var (app, _, store) = Start();
        using var _1 = app;
        long ann = store.AddPlayer("Ann"), bob = store.AddPlayer("Bob");
        var clans = app.Services.GetRequiredService<Clans>();
        var news = ActivatorUtilities.CreateInstance<ClanNews>(app.Services);
        news.Look();
        long clan = store.AddClan(ann, "OWL", "Owls", "#ff0000", "")!.Value;
        clans.Forget();
        news.Look();
        store.AddMember(clan, bob);
        clans.Forget();
        news.Look();
        Assert.Empty(news.Look());
        Assert.Equal(["Bob joined", "was started by Ann"], store.ClanEvents(0, 10).Select(ClanNews.Say));
        string text = Text(Say(app, Typed("clanchanges")));
        Assert.Contains(@"**OWL** Bob joined", text);
        // The name goes with the account, here as well
        store.Leave(bob);
        Assert.Contains("UNKNOWN joined", Text(Say(app, Typed("clanchanges"))));
    }

    [Fact]
    public async Task A_channel_that_follows_gets_what_is_new_until_it_is_closed()
    {
        var (app, discord, store) = Start();
        using var _1 = app;
        var bot = app.Services.GetRequiredService<DiscordBot>();
        Assert.Contains("may manage", Text(Say(app, Typed("feed"))));
        var feed = Typed("feed");
        feed["member"]!["permissions"] = Commands.ManageServer.ToString();
        feed["app_permissions"] = "1024";
        Assert.Contains("may not post", Text(Say(app, feed.DeepClone())));
        feed["app_permissions"] = Commands.Posting.ToString();
        Say(app, feed);
        ClanEvent Joined(long clan) => new(0, 1, "joined", clan, "OWL", "Owls", "#ff0000", store.AddPlayer("Player " + clan));
        store.SeeClans([], [], [Joined(1), Joined(2)]);
        await bot.PostAsync(default);
        await bot.PostAsync(default);
        var sent = Assert.Single(discord.Calls, c => c.Path == "/channels/5/messages");
        Assert.Contains("Player 2 joined", sent.Body!.ToJsonString());

        // While Discord has trouble nothing is lost
        store.SeeClans([], [], [Joined(3)]);
        discord.Posting = 500;
        await Assert.ThrowsAsync<HttpRequestException>(() => bot.PostAsync(default));
        Assert.Single(store.Feeds());
        discord.Posting = 403;
        await bot.PostAsync(default);
        Assert.Empty(store.Feeds());

        // Another server can't stop this one's
        store.Follow("5", "1", 0, 0);
        var other = Typed("feed", "7", ("channel", "5"), ("stop", true));
        (other["guild_id"], other["member"]!["permissions"]) = ("2", Commands.ManageServer.ToString());
        Say(app, other);
        Assert.Single(store.Feeds());
    }

    [Fact]
    public void Batches_are_counted_from_the_first_one()
    {
        var (app, _, store) = Start();
        using var _1 = app;
        long ann = store.AddPlayer("Ann"), now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Func<DateTime, long> began = m => m.Year == 2999 ? now + 100 + m.Month : now - 100;
        Assert.Empty(store.MonthlyBatches(began));
        SongInfo song = new(Fixtures.Hash, "1a", "Test", "", "", "", 120, 60);
        store.AddRequest(ann, [new(BeatLeaderBatches.Linked, song, "Standard", "Hard"), new(BeatLeaderBatches.Linked, song, "Standard", "Expert")]);
        store.JudgeRequest(Fixtures.Hash, "open", true, ann);
        store.FillBatch("2999-01", now + 101, 0);
        store.FillBatch("2999-02", now + 102, 0);

        var all = store.MonthlyBatches(began);
        Assert.Equal([(1, "2999-01"), (2, "2999-02")], all.Select(b => (b.Number, b.Month)));
        var one = Assert.Single(store.BatchSongs(all[0].From, all[0].Began));
        Assert.Equal(["Hard", "Expert"], one.Difficulties.Select(d => d.Name));
        Assert.Equal(1, one.Votes);
        Assert.Empty(store.BatchSongs(all[1].From, all[1].Began));
    }

    [Fact]
    public async Task Discover_shows_the_batch_and_what_is_played()
    {
        var (app, _, store) = Start();
        using var _1 = app;
        using var http = app.CreateClient();
        Assert.Null((await App.Json(await http.GetAsync("/api/discover")))["batch"]);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/discover?batch=3")).StatusCode);
        store.FillBatch("2999-01", 1, 0);
        var found = await App.Json(await http.GetAsync("/api/discover"));
        Assert.Equal((1, "January 2999"), ((int)found["batch"]!["number"]!, (string)found["batch"]!["name"]!));
        Assert.Contains("<title>", await http.GetStringAsync("/discover"));
        Assert.Contains("/discover</loc>", await http.GetStringAsync("/sitemap.xml"));
    }
}
