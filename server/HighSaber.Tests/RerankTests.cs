using System.Text.Json.Nodes;
using System.Net;
using System.Net.Http.Json;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;
using Microsoft.Extensions.DependencyInjection;
using RatingAPI.Pp;

namespace HighSaber.Tests;

public sealed class ProgressTests
{
    const long Day = 86400;

    [Fact]
    public void Skills_of_every_month_since_the_first_run()
    {
        static long At(int month, int day) => new DateTimeOffset(2026, month, day, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var months = SkillHistory.Of([
            new(At(9, 30), 1, new(100, 10, 80, 10), 120, false), new(At(9, 30), 2, new(0, 0, 0, 0), 30, true),
            // October has none
            new(At(11, 2), 1, new(90, 9, 72, 9), 120, false), new(At(11, 3), 1, new(150, 10, 40, 100), 120, false), new(At(11, 4), 3, new(50, 5, 40, 5), 120, false, Improved: true)],
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(["2026-09", "2026-10", "2026-11", "2026-12"], months.Select(m => m.Month));
        Assert.Equal([(1, 0), (0, 0), (0, 2), (0, 0)], months.Select(m => (m.Fresh, m.Improved)));
        Assert.Equal(months[0] with { Month = "2026-10", Fresh = 0 }, months[1]);
        Assert.Equal((100, 150), (months[0].Pp, months[0].Level.Xp));
        Assert.Equal(PpV1.PlayerTotal([150, 50]), months[3].Pp);
        Assert.Equal(510, months[3].Level.Xp);
        Assert.True(months[2].Skills.Tech.Share > months[0].Skills.Tech.Share);
        Assert.Empty(SkillHistory.Of([], DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Stamina_and_length_only_add_pp()
    {
        var plain = PpV1.Adjust(new(9, 5, 6, null, 0.975f), new(0, 0, 0, 0, 0));
        var tiring = PpV1.Adjust(new(9, 5, 6, null, 0.975f), new(0, 0, 0, 0, 0), new(6, 240), load: 4);
        ScorePp Score(SpeedRating r) => PpV1.Score(0.95, "", new Dictionary<string, SpeedRating> { ["none"] = r });
        var (before, after) = (Score(plain), Score(tiring));
        Assert.Equal((before.Pass, before.Acc, before.Tech, plain.Stars), (after.Pass, after.Acc, after.Tech, tiring.Stars));
        Assert.True(after.Stamina > 0 && after.Reading > 0);
        Assert.Equal(after.Total, after.Pass + after.Acc + after.Tech + after.Stamina + after.Reading, 2);
        Assert.InRange(after.Total / before.Total, 1, 1 + PpV1.StaminaBonus + PpV1.ReadingBonus);
    }

    [Fact]
    public void Refreshing_a_rating_again_and_again_doesnt_move_it()
    {
        var patterns = new PatternProfile(0.02, 0.5, 0.01, 0.5, 0.1);
        var made = new Dictionary<string, SpeedRating> { ["none"] = PpV1.Adjust(new(9, 5, 6, null, 0.975f), patterns, new(6, 240)) };
        // As they were stored before v4.1's ratings were kept
        var stored = new Dictionary<string, SpeedRating> { ["none"] = made["none"] with { BasePass = 0, BaseAcc = 0, BaseTech = 0, Sustained = 0, Seconds = 0, Stamina = 0, Reading = 0 } };
        var first = PpV1.Refresh(stored, 1200, 240)["none"];
        Assert.Equal(made["none"].Stars, first.Stars, 3);
        Assert.True(first.Stamina > 0 && first.Load > 0 && first.Seconds == 0);
        for (int i = 0; i < 20; i++) made = PpV1.Refresh(made, 1200, 240);
        Assert.Equal((9, 5, 6, 6), (made["none"].BaseAcc, made["none"].BasePass, made["none"].BaseTech, made["none"].Sustained));
    }

    [Fact]
    public void Levels_start_over_with_each_prestige_until_the_last()
    {
        Assert.Equal(new PlayerLevel(0, 1, 0, 100, 0), Levels.Of(0));
        Assert.Equal((0, 2, 0), (Levels.Of(100).Prestige, Levels.Of(100).Level, (int)Levels.Of(100).Into));
        long prestige = Enumerable.Range(1, 50).Sum(l => 90L + 10 * l);
        Assert.Equal((0, 50), (Levels.Of(prestige - 1).Prestige, Levels.Of(prestige - 1).Level));
        Assert.Equal((1, 1), (Levels.Of(prestige).Prestige, Levels.Of(prestige).Level));
        Assert.Equal((10, 51), (Levels.Of(prestige * 11).Prestige, Levels.Of(prestige * 11).Level));
    }

    [Fact]
    public void Skills_add_up_to_the_players_pp()
    {
        ScorePp[] best = [new(200, 50, 110, 20, 12, 8), new(100, 30, 50, 10, 6, 4)];
        var skills = Skills.Of(best);
        Skill[] all = [skills.Pass, skills.Acc, skills.Tech, skills.Stamina, skills.Reading];
        Assert.Equal(PpV1.PlayerTotal(best.Select(b => b.Total)), all.Sum(s => s.Pp), 6);
        Assert.Equal(1, all.Sum(s => s.Share), 6);
        Assert.Equal(0, Skills.Of([]).Acc.Share);
    }

    [Fact]
    public void History_counts_new_and_better_scores_but_not_worse_ones()
    {
        var days = PlayerHistory.Of([new(10, 1, 100, .9, true), new(20, 2, 0, .8, false), new(Day + 1, 1, 90, .85, true), new(2 * Day, 1, 150, .95, true), new(2 * Day + 5, 2, 0, .9, false)]);
        Assert.Equal([new(0, 100, 1, 0, 1, 0), new(1, 100, 0, 0, 0, 0), new(2, 150, 0, 1, 0, 1)], days);
    }
}

public sealed class RerankTests
{
    [Fact]
    public async Task Only_the_owner_can_rank_everything_again()
    {
        using var app = new App();
        using var browser = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/api/rerank", new { measure = false })).StatusCode);
    }

    [Fact]
    public void A_database_from_before_gets_the_new_columns_and_keeps_its_scores()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        try
        {
            var store = new Store(file);
            var song = new SongInfo(Fixtures.Hash, "1a", "Test", "Someone", "Mapper", "", 120, 60);
            var map = store.AddDifficulty(Fixtures.Hash, "Standard", "Expert", song);
            store.SetRating(map.Id, "ranked", song, new(1000, 300, 14, new() { ["none"] = PpV1.Adjust(new(9, 5, 6, null, 0.975f), new(0, 0, 0, 0, 0)) }));
            Assert.Empty(store.OldFormula());
            Assert.Empty(store.Unfinished());
            store.WantRerank(false);
            Assert.Single(store.OldFormula());
            Assert.Empty(store.Unfinished());
            store.WantRerank(true);
            Assert.Single(store.Unfinished());
            // Opening it once more adds nothing twice
            Assert.Single(new Store(file).OldFormula());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(file); }
    }

    [Fact]
    public async Task Maps_show_their_old_stars_for_a_week_after_a_new_pp_version()
    {
        using var app = new App();
        var headset = await app.Headset("Ray");
        var sent = await headset.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay())));
        Assert.True(sent.IsSuccessStatusCode, await sent.Content.ReadAsStringAsync());
        var store = app.Services.GetRequiredService<Store>();
        var map = store.FindDifficulty(Fixtures.Hash, "Standard", "Expert")!;
        async Task<JsonNode> Shown() => (await App.Json(await headset.GetAsync($"/api/leaderboard/{Fixtures.Hash}/Standard/Expert")))["map"]!;
        var rating = PpV1.Adjust(new(9, 5, 6, null, 0.975f), new(0, 0, 0, 0, 0));
        void Stars(double stars) => store.SetRating(map.Id, "ranked", map.Song, new(1000, 300, 14, new() { ["none"] = rating with { Stars = stars } }));
        void Sql(string sql)
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(app.Data, "highsaber.db"));
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        // The version the server began with has nothing before it
        Stars(5);
        Assert.Null((await Shown())["was"]);
        Sql("UPDATE ppReleases SET at = at - 1000");
        store.StartRelease("next");
        Assert.Null((await Shown())["was"]);
        Stars(6.5);
        // Starting the server again, or a change that nobody can see, keeps the first ones
        store.StartRelease("next");
        var was = (await Shown())["was"]!;
        Assert.Equal(5, (double)was["stars"]!);
        Assert.InRange((long)was["until"]!, DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds() - 60, DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds());
        var card = (await App.Json(await headset.GetAsync("/api/maps")))["maps"]!.AsArray().Single(m => (string?)m!["map"]!["difficulty"] == "Expert")!;
        Assert.Equal((5, 1), ((double)card["map"]!["was"]!["stars"]!, (int)card["players"]!));
        Stars(5.001);
        Assert.Null((await Shown())["was"]);

        Stars(6.5);
        Sql("UPDATE ppReleases SET at = at - 7 * 86400");
        Assert.Null((await Shown())["was"]);
        // The next version compares with this one
        store.StartRelease("after");
        Stars(7);
        Assert.Equal(6.5, (double)(await Shown())["was"]!["stars"]!);
    }
}
