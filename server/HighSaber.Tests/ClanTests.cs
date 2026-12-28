using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Community;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HighSaber.Tests;

/// <summary>Clans, what modifiers add, storage, and the monthly batch that fills itself up.</summary>
public sealed class ClanTests
{
    static async Task<HttpClient> Player(App app, string name, long id)
    {
        using var headset = await app.Headset(name);
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(id));
        return browser;
    }

    static object Wish(string tag, string name = "Night Owls") => new { tag, name, color = "#ff1fff", about = "We play at night." };

    [Fact]
    public void A_map_belongs_to_the_clan_whose_scores_are_worth_most()
    {
        var maps = Clans.Standings([new(1, 7, 1, 100), new(1, 7, 2, 50), new(2, 7, 3, 130), new(1, 8, 1, 10), new(2, 8, 3, 10), new(2, 9, 3, 5)]);
        Assert.Equal(100 + 50 * 0.8, maps[7].Clans[0].Pp, 6);
        Assert.Equal((1L, 2), (maps[7].Holder, maps[7].Clans.Count));
        // Two that are even: nobody's
        Assert.Null(maps[8].Holder);
        Assert.Equal(2, maps[9].Holder);

        // The same player's score in two clans is one shared contribution, not a contest.
        var shared = Clans.Standings([new(1, 10, 7, 100), new(2, 10, 7, 100)]);
        Assert.Equal(1, shared[10].Holder);

        // A real tie between distinct members remains contested, even with a shared member.
        var overlap = Clans.Standings([new(1, 11, 7, 100), new(2, 11, 7, 100), new(1, 11, 8, 50), new(2, 11, 9, 50)]);
        Assert.Null(overlap[11].Holder);
    }

    [Fact]
    public void A_member_with_too_few_maps_is_lent_some_for_an_eye()
    {
        static RankedBest Best(long map, long player) => new(map, player, 100, .9, 1, new(100, 10, 70, 10, 5, 5));
        var eyes = Eyes.Form([1, 2, 3], [.. Enumerable.Range(1, 30).Select(m => Best(m, 1)), Best(100, 2)]);
        Assert.Equal(30, eyes.Single(e => e.Player == 1).Dots.Count);
        var short2 = eyes.Single(e => e.Player == 2).Dots;
        var short3 = eyes.Single(e => e.Player == 3).Dots;
        Assert.Equal((Eyes.Dots, Eyes.Dots), (short2.Count, short3.Count));
        // Each map is lent once
        var lent = short2.Concat(short3).Where(d => d.From == 1).Select(d => d.Difficulty).ToList();
        Assert.Equal(lent.Count, lent.Distinct().Count());
    }

    [Fact]
    public async Task A_player_is_in_four_clans_and_starts_only_one()
    {
        using var app = new App();
        var players = new List<HttpClient>();
        for (int i = 1; i <= 6; i++) players.Add(await Player(app, "P" + i, i));
        for (int i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await players[i].PostAsJsonAsync("/api/clans", Wish("C" + i, "Clan " + i))).StatusCode);
        var clans = app.Services.GetRequiredService<Clans>();
        for (long id = 1; id <= 3; id++) { clans.Invite(id, 6); Assert.Equal(200, clans.Join(id, 6).Status); }
        clans.Invite(4, 6);
        Assert.Equal(200, clans.Join(4, 6).Status);
        Assert.Equal(409, clans.Join(5, 6).Status);
        // Handing a clan over doesn't allow starting another
        clans.Invite(1, 2);
        clans.Join(1, 2);
        clans.Delete(2);
        Assert.Equal(200, clans.HandOver(1, 2).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await players[0].PostAsJsonAsync("/api/clans", Wish("NEW", "Newer"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await players[5].PostAsJsonAsync("/api/clans", Wish("EYES", "Mine"))).StatusCode);
    }

    [Theory]
    [InlineData(0, "E"), InlineData(1, "D"), InlineData(1000, "C"), InlineData(3000, "B"), InlineData(6000, "A"), InlineData(10000, "S"), InlineData(12500, "SS"), InlineData(13750, "SS+"), InlineData(15000, "SS+")]
    public void Ranks_go_by_pp(double pp, string letter) => Assert.Equal(letter, Tiers.Of(pp));

    [Theory]
    [InlineData(15000, 115, "SSS"), InlineData(15000, 116, "SS+"), InlineData(14999, 1, "SS+")]
    public void Sss_takes_pp_and_a_place(double pp, int rank, string letter) => Assert.Equal(letter, Tiers.Of(pp, rank));

    [Fact]
    public async Task The_eye_and_the_map_answer()
    {
        using var app = new App();
        var one = await Player(app, "One", 1);
        Assert.Single((await App.Json(await one.GetAsync("/api/eyes")))["players"]!.AsArray());
        Assert.Empty((await App.Json(await one.GetAsync("/api/clans/map")))["eyes"]!.AsArray());
    }

    [Fact]
    public async Task Clans_are_led_by_whoever_made_them()
    {
        using var app = new App();
        var (one, two, three) = (await Player(app, "One", 1), await Player(app, "Two", 2), await Player(app, "Three", 3));
        async Task<HttpStatusCode> Make(HttpClient who, object wish) => (await who.PostAsJsonAsync("/api/clans", wish)).StatusCode;
        Assert.Equal(HttpStatusCode.Unauthorized, await Make(app.CreateClient(), Wish("OWL")));
        Assert.Equal(HttpStatusCode.BadRequest, await Make(two, Wish("O")));
        Assert.Equal(HttpStatusCode.BadRequest, await Make(two, new { tag = "OWL", name = "Owls", color = "red" }));
        Assert.Equal(HttpStatusCode.OK, await Make(two, Wish("owl")));
        Assert.Equal(HttpStatusCode.Conflict, await Make(two, Wish("OWLS", "Others")));
        Assert.Equal(HttpStatusCode.Conflict, await Make(three, Wish("OWL", "Others")));
        Assert.Equal(HttpStatusCode.Conflict, await Make(three, Wish("OTH", "night owls")));

        async Task<JsonNode> Clan(HttpClient who) => await App.Json(await who.GetAsync("/api/clans/1"));
        async Task<HttpStatusCode> Put(HttpClient who, string path) => (await who.PutAsync("/api/clans/1/" + path, null)).StatusCode;
        async Task<HttpStatusCode> Join(HttpClient who) => (await who.PostAsync("/api/clans/1/join", null)).StatusCode;
        Assert.Equal("OWL", (string?)(await Clan(three))["clan"]!["tag"]);

        // Asked, then let in
        Assert.Equal(HttpStatusCode.OK, await Join(three));
        Assert.Equal("asked", (string?)(await Clan(three))["waiting"]);
        Assert.Null((await Clan(three))["waits"]);
        Assert.Single((await Clan(two))["waits"]!.AsArray());
        // Asking twice lets nobody in
        await Join(three);
        Assert.False((bool)(await Clan(three))["member"]!);
        Assert.Equal(HttpStatusCode.Forbidden, await Put(three, "players/3"));
        Assert.Equal(HttpStatusCode.OK, await Put(two, "players/3"));
        Assert.True((bool)(await Clan(three))["member"]!);

        // Invited, then joined
        Assert.Equal(HttpStatusCode.OK, await Put(two, "players/1"));
        Assert.Single((await App.Json(await one.GetAsync("/api/account")))["invitations"]!.AsArray());
        Assert.Equal(HttpStatusCode.OK, await Join(one));
        Assert.Equal("OWL", (string?)(await App.Json(await one.GetAsync("/api/players/1")))["clans"]![0]!["tag"]);

        // The leader can't leave, only hand over
        async Task<HttpStatusCode> Remove(HttpClient who, long player) => (await who.DeleteAsync("/api/clans/1/players/" + player)).StatusCode;
        Assert.Equal(HttpStatusCode.Conflict, await Remove(two, 2));
        Assert.Equal(HttpStatusCode.Forbidden, await Remove(three, 1));
        Assert.Equal(HttpStatusCode.OK, await Put(two, "leader/3"));
        Assert.Equal(HttpStatusCode.OK, await Remove(two, 2));
        Assert.Equal(HttpStatusCode.Forbidden, (await two.DeleteAsync("/api/clans/1")).StatusCode);
        // The owner of the site is an admin
        Assert.Equal(HttpStatusCode.OK, (await one.DeleteAsync("/api/clans/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await one.GetAsync("/api/clans/1")).StatusCode);
        Assert.Empty((await App.Json(await three.GetAsync("/api/clans"))).AsArray());
    }

    [Fact]
    public async Task Tags_and_names_differ_by_more_than_capitals_and_signs()
    {
        using var app = new App();
        var (two, three) = (await Player(app, "Two", 1), await Player(app, "Three", 2));
        async Task<HttpStatusCode> Make(HttpClient who, string tag, string name) => (await who.PostAsJsonAsync("/api/clans", Wish(tag, name))).StatusCode;
        foreach (var (tag, name) in new[] { ("O.L", "Owls"), ("O L", "Owls"), ("_-", "Owls"), ("OWL", "Owls!"), ("OWL", "Night  Owls"), ("OWL", "$$"), ("OWL", "Owls\u200b"), ("OWL", "Owls\U0001F989") }) Assert.Equal(HttpStatusCode.BadRequest, await Make(two, tag, name));
        Assert.Equal(HttpStatusCode.OK, await Make(two, "a&b", "Night_Owls"));
        foreach (var (tag, name) in new[] { ("AB", "Others"), ("$a-B", "Others"), ("XY", "night owls"), ("XY", "Night & Owls"), ("XY", "\uff2eight Owls") }) Assert.Equal(HttpStatusCode.Conflict, await Make(three, tag, name));
        Assert.Equal(HttpStatusCode.OK, await Make(three, "XY", "Day & $un-Owls"));
        async Task<HttpStatusCode> Change(object change) => (await two.PutAsJsonAsync("/api/clans/1", change)).StatusCode;
        Assert.Equal(HttpStatusCode.Conflict, await Change(new { tag = "X_Y" }));
        // The letters stay as they were at the start
        Assert.Equal(HttpStatusCode.Conflict, await Change(new { tag = "ABC" }));
        Assert.Equal(HttpStatusCode.Conflict, await Change(new { name = "Day Owls" }));
        Assert.Equal(HttpStatusCode.OK, await Change(new { tag = "-ab$", about = "New text" }));
        // Its own name in other capitals is fine
        Assert.Equal(HttpStatusCode.OK, await Change(new { name = "NIGHT-OWLS" }));

        // A clan from before the rules can change the rest
        var store = app.Services.GetRequiredService<Store>();
        store.ChangeClan(1, new(Name: "Owls (old)"));
        Assert.Equal(HttpStatusCode.OK, await Change(new { name = "Owls (old)", outline = false }));
        Assert.False(store.Clans().Single(c => c.Id == 1).Outline);
        Assert.Equal(HttpStatusCode.OK, await Change(new { about = "Hoot" }));
        Assert.False(store.Clans().Single(c => c.Id == 1).Outline);
        Assert.Equal(HttpStatusCode.BadRequest, await Change(new { name = "Owls (new)" }));
        Assert.Equal(HttpStatusCode.OK, await Change(new { name = "Owls-Old" }));
    }

    sealed class FakeDiscord : IDiscord
    {
        public bool Down;
        public Task<DiscordServer?> FindAsync(string invite, CancellationToken cancel) => Down ? throw new HttpRequestException("down")
            : Task.FromResult(invite switch { "owls" => new DiscordServer("Owl <nest>", [0x89, 0x50, 0x4e, 0x47]), "bare" => new DiscordServer("Bare", null), _ => null });
    }

    [Fact]
    public async Task A_clan_shows_its_Discord_server()
    {
        var discord = new FakeDiscord();
        using var app = new App { Extra = s => s.Replace(ServiceDescriptor.Singleton<IDiscord>(discord)) };
        var two = await Player(app, "Two", 1);
        Assert.Equal(HttpStatusCode.OK, (await two.PostAsJsonAsync("/api/clans", Wish("OWL"))).StatusCode);
        async Task<HttpStatusCode> Change(string link) => (await two.PutAsJsonAsync("/api/clans/1", new { discord = link })).StatusCode;
        async Task<System.Text.Json.Nodes.JsonNode?> Shown() => (await App.Json(await app.CreateClient().GetAsync("/api/clans/1")))["clan"]!["discord"];

        Assert.Null(await Shown());
        Assert.Equal(HttpStatusCode.OK, await Change("https://discord.gg/owls"));
        Assert.Equal(("owls", "Owl <nest>", true), ((string?)(await Shown())!["invite"], (string?)(await Shown())!["name"], (bool)(await Shown())!["hasIcon"]!));
        Assert.Equal("image/png", (await app.CreateClient().GetAsync("/api/clans/1/discord")).Content.Headers.ContentType!.MediaType);
        // Other changes leave it alone
        Assert.Equal(HttpStatusCode.OK, (await two.PutAsJsonAsync("/api/clans/1", new { color = "#112233" })).StatusCode);
        Assert.Equal("owls", (string?)(await Shown())!["invite"]);

        Assert.Equal(HttpStatusCode.BadRequest, await Change("https://discord.gg/expired"));
        discord.Down = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await Change("discord.gg/bare"));
        Assert.Equal(HttpStatusCode.OK, await Change("discord.gg/owls"));
        Assert.Equal("owls", (string?)(await Shown())!["invite"]);
        discord.Down = false;
        Assert.Equal(HttpStatusCode.OK, await Change("https://discord.com/invite/bare?event=1"));
        Assert.False((bool)(await Shown())!["hasIcon"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/clans/1/discord")).StatusCode);
        // A link to anything else is removed
        Assert.Equal(HttpStatusCode.OK, await Change("https://example.com/discord.gg/owls"));
        Assert.Null(await Shown());
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Player(app, "Three", 2)).PutAsJsonAsync("/api/clans/1", new { discord = "discord.gg/owls" })).StatusCode);
    }

    [Theory]
    [InlineData("discord.gg/abc", "abc"), InlineData("https://discord.com/invite/a-B9/", "a-B9"), InlineData("HTTPS://DISCORDAPP.COM/invite/abc", "abc")]
    [InlineData("https://discord.gg.evil.com/abc", null), InlineData("https://evil.com/discord.gg/abc", null), InlineData("https://discord.gg@evil.com/abc", null), InlineData("javascript:discord.gg/abc", null), InlineData("https://discord.com/channels/1", null), InlineData("", null)]
    public void Only_invites_to_Discord_count(string link, string? code) => Assert.Equal(code, Discord.CodeOf(link));

    [Theory]
    [InlineData("See https://evil.com/x and play", "See and play"), InlineData("www.shop.org", ""), InlineData("Go to shop.xyz/buy now", "Go to now"), InlineData("youtube.com!", "!")]
    [InlineData("Join https://discord.gg/abc today", "Join https://discord.gg/abc today"), InlineData("https://discord.gg.evil.com/abc", ""), InlineData("https://discord.gg@evil.com", "")]
    [InlineData("Version 1.5, e.g. for 10.5pp at 8/10. Night owls.", "Version 1.5, e.g. for 10.5pp at 8/10. Night owls.")]
    public void Links_leave_a_text(string text, string left) => Assert.Equal(left, Discord.WithoutLinks(text));

    static SpeedRating Map(double sustained, double rhythm = 0.35) => new() { Stars = 8, Pass = 5, Tech = 3, Acc = 7, Reading = 5, PredictedAcc = 0.96, Sustained = sustained, Seconds = 180, Patterns = new(0, rhythm, 0, 0.3, 0.045) };

    [Fact]
    public void Harder_modifiers_add_more_on_harder_maps_and_always_the_same()
    {
        var typical = Map(4.8);
        Assert.InRange(ModifierBonus.Of("GN", typical), 0.36, 0.44);
        Assert.InRange(ModifierBonus.Of("PM", typical), 0.30, 0.40);
        Assert.InRange(ModifierBonus.Of("DA", typical), 0.29, 0.36);
        Assert.InRange(ModifierBonus.Of("SC", typical), 0.20, 0.30);
        foreach (string m in new[] { "FS", "SF", "SS", "NF", "NA", "", "XX" }) Assert.Equal(0, ModifierBonus.Of(m, typical));
        foreach (string m in ModifierBonus.Names)
        {
            Assert.True(ModifierBonus.Of(m, Map(9)) > ModifierBonus.Of(m, Map(3)));
            Assert.Equal(ModifierBonus.Of(m, typical), ModifierBonus.Of(m, Map(4.8)));
            // Broken numbers stay within the limits
            Assert.InRange(ModifierBonus.Of(m, Map(1e9, 50)), 0.05, 0.6);
        }
        double both = ModifierBonus.Together(["GN", "PM"], typical);
        Assert.InRange(both, ModifierBonus.Of("GN", typical) + 0.01, ModifierBonus.Of("GN", typical) + ModifierBonus.Of("PM", typical) - 0.01);
        Assert.Equal(both, ModifierBonus.Together(["PM", "GN", "GN"], typical));
    }

    [Fact]
    public void A_score_with_a_harder_modifier_is_worth_that_much_more()
    {
        var ratings = new Dictionary<string, SpeedRating> { ["none"] = Map(4.8) };
        var plain = PpV1.Score(0.96, "", ratings);
        foreach (string m in new[] { "GN", "PM", "DA", "SC", "SC,PM" })
        {
            double bonus = PpV1.BonusOf(m, ratings);
            var score = PpV1.Score(0.96, m, ratings);
            Assert.True(bonus > 0);
            Assert.Equal(plain.Total * (1 + bonus), score.Total, 6);
        }
        // Each of these raises only its own skill
        var pro = PpV1.Score(0.96, "PM", ratings);
        Assert.True(pro.Acc > plain.Acc);
        Assert.Equal(plain.Total + pro.Acc - plain.Acc, pro.Total, 6);
        var hidden = PpV1.Score(0.96, "DA", ratings);
        Assert.Equal(plain.Acc, hidden.Acc, 6);
        Assert.Equal(plain.Total + hidden.Reading - plain.Reading, hidden.Total, 6);
        // What makes it easier still costs
        Assert.True(PpV1.Score(0.96, "NB", ratings).Total < plain.Total);
        Assert.Equal(PpV1.Score(0.96, "GN", ratings).Total * 0.1, PpV1.Score(0.96, "GN,NF", ratings).Total, 6);
    }

    static string Hash(int i) => i.ToString("x40");

    [Fact]
    public void A_thin_batch_is_filled_with_the_most_requested_maps_once()
    {
        using var app = new App();
        var store = app.Services.GetRequiredService<Store>();
        long before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var players = Enumerable.Range(1, 20).Select(i => store.AddPlayer("Player " + i)).ToList();
        // Map i has i votes
        for (int i = 1; i <= 20; i++)
            foreach (long player in players.Take(i)) store.AddRequest(player, [new(BeatLeaderBatches.Linked, new(Hash(i), "1a", "Song " + i, "", "", "", 120, 60), "Standard", "Expert")]);
        store.JudgeRequest(Hash(3), "open", true, players[0]);
        long began = before + 100;

        var added = store.FillBatch("2999-01", began, 14);
        Assert.Equal(Enumerable.Range(8, 13).Reverse().Select(Hash), added);
        Assert.Empty(store.FillBatch("2999-01", began, 20));
        // Requests from after the batch began wait for the next
        Assert.Empty(store.FillBatch("2999-02", before - 100, 14));
        // This month, in which HighSaber learned to do this, isn't touched
        Assert.True(store.IsFilled(DateTime.Now.ToString("yyyy-MM")));
    }

    [Fact]
    public async Task Rank_admins_mark_replays_that_go_with_the_next_batch()
    {
        using var app = new App();
        var owner = await Player(app, "One", 1);
        using var headset = await app.Headset("Two");
        var sent = await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()))));
        long id = (long)(sent["score"]?["id"] ?? sent["id"])!;
        var other = await Player(app, "Three", 3);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsync($"/api/scores/{id}/removal", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsync($"/api/scores/{id}/removal", null)).StatusCode);
        Assert.True((bool)(await App.Json(await owner.GetAsync("/api/scores/" + id)))["more"]!["removal"]!);
        Assert.Null((await App.Json(await other.GetAsync("/api/scores/" + id)))["more"]!["removal"]);
        var store = app.Services.GetRequiredService<Store>();
        Assert.Empty(store.DueRemovals(0));
        Assert.Equal([id], store.DueRemovals(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 5));
        Assert.Equal(HttpStatusCode.OK, (await owner.DeleteAsync($"/api/scores/{id}/removal")).StatusCode);
        Assert.Empty(store.DueRemovals(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 5));
        // The metrics of the run came with it
        Assert.NotNull(store.MetricsOf(id));
    }

    [Fact]
    public async Task Only_admins_see_how_much_room_everybody_uses()
    {
        using var app = new App();
        var owner = await Player(app, "One", 1);
        using var headset = await app.Headset("Two");
        (await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay())))).EnsureSuccessStatusCode();
        var other = await Player(app, "Three", 3);
        Assert.Null((await App.Json(await other.GetAsync("/api/home")))["storage"]);
        Assert.Null((await App.Json(await app.CreateClient().GetAsync("/api/home")))["storage"]);
        var storage = (await App.Json(await owner.GetAsync("/api/home")))["storage"]!;
        Assert.True((long)storage["used"]! > 0);
        Assert.Equal(2, (long)storage["largest"]![0]!["id"]!);
        Assert.Equal(0, (long)(await App.Json(await other.GetAsync("/api/account")))["storage"]!["used"]!);
    }

    [Fact]
    public async Task A_full_share_lets_go_of_old_attempts_but_never_of_best_scores()
    {
        using var app = new App();
        app.Settings["Storage:PerPlayerMB"] = "1";
        using var headset = await app.Headset("One");
        var sent = await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()))));
        long best = (long)(sent["score"]?["id"] ?? sent["id"])!;
        var (storage, files) = (app.Services.GetRequiredService<StorageService>(), app.Services.GetRequiredService<ReplayFiles>());
        Assert.True(storage.MakeRoom(1, 1000, -1));
        Assert.False(storage.MakeRoom(1, 1024 * 1024, -1));
        Assert.True(files.Has(best));
    }

    [Fact]
    public async Task Pins_friends_and_kinds_of_leaderboards()
    {
        using var app = new App();
        var me = await Player(app, "One", 1);
        using var headset = await app.Headset("Two");
        var sent = await App.Json(await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay()))));
        long id = (long)(sent["score"]?["id"] ?? sent["id"])!;
        Assert.Equal(HttpStatusCode.NotFound, (await me.PutAsync($"/api/scores/{id}/pin", null)).StatusCode);
        var second = app.CreateClient();
        second.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(2));
        Assert.Equal(HttpStatusCode.OK, (await second.PutAsync($"/api/scores/{id}/pin", null)).StatusCode);
        Assert.Single((await App.Json(await me.GetAsync("/api/players/2")))["pinned"]!.AsArray());

        string board = $"/api/leaderboard/{Fixtures.Hash}/Standard/Expert";
        async Task<int> Count(string query) => (await App.Json(await me.GetAsync(board + query)))["scores"]!.AsArray().Count;
        Assert.Equal((1, 1, 0, 0), (await Count(""), await Count("?kind=nomods"), await Count("?kind=scpm"), await Count("?scope=friends")));
        Assert.Equal(HttpStatusCode.BadRequest, (await me.GetAsync(board + "?kind=else")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await me.PutAsync("/api/players/2/friend", null)).StatusCode);
        Assert.Equal((1, 0), (await Count("?scope=friends"), await Count("?scope=clan")));
        Assert.Equal(HttpStatusCode.OK, (await me.DeleteAsync("/api/players/2/friend")).StatusCode);
        Assert.Equal(0, await Count("?scope=friends"));
    }

    [Fact]
    public void Plays_on_maps_BeatLeader_ranks_have_their_own_colours_and_days_have_a_rank()
    {
        const long day = 86400;
        var days = PlayerHistory.Of([new(day, 1, 10, .8, true, false, true), new(day + 5, 1, 12, .9, true, false, true), new(3 * day, 2, 5, .8, true)]);
        Assert.Equal((0, 0, 1, 1), (days[0].Ranked, days[0].RankedImproved, days[0].BlRanked, days[0].BlRankedImproved));
        Assert.Equal((1, 0), (days[1].Ranked, days[1].BlRanked));
        var all = PlayerHistory.WithRanks(days, new Dictionary<long, int> { [2] = 9, [3] = 7 });
        Assert.Equal([(1, 0), (2, 9), (3, 7)], all.Select(d => ((int)d.Day, d.Rank)));
        Assert.Equal(all[0].Pp, all[1].Pp);
    }
}
