using System.Collections.Generic;
using HighSaber.PC.Server;
using Xunit;

public class FormatTests {
    [Fact]
    public void GainsSayWhatIsNowAndHowMuchItMoved() {
        var s = Protocol.ReadScore(Newtonsoft.Json.Linq.JToken.Parse("{\"hash\":\"ab\",\"mode\":\"Standard\",\"difficulty\":\"Expert\",\"change\":{\"ppBefore\":1000.5,\"pp\":1012.84,\"rankBefore\":15,\"rank\":12,\"countryRankBefore\":3,\"countryRank\":4,\"country\":\"US\"}}"));
        Assert.Equal("abStandardExpert", s.Map);
        Assert.Null(s.Event);
        var g = Format.Gains(s.Change);
        Assert.Equal(new[] { "1012.84pp|12.34|1", "Global #12|3|1", "US #4|1|-1" }, g.ConvertAll(x => $"{x.Now}|{x.By}|{x.Way}"));
        // Nothing moved, and no country
        g = Format.Gains(new Change { PpBefore = 5, Pp = 5.001, RankBefore = 2, Rank = 2 });
        Assert.Equal(new[] { "5.00pp||0", "Global #2||0" }, g.ConvertAll(x => $"{x.Now}|{x.By}|{x.Way}"));
        // What comes from the server never reaches the rich text
        Assert.Equal("Country #1", Format.Gains(new Change { CountryRank = 1, Country = "<b>" })[1].Now);
    }

    [Fact]
    public void EventScoresSayWhatBecomesOfThem() {
        var e = Protocol.ReadScore(Newtonsoft.Json.Linq.JToken.Parse("{\"event\":{\"name\":\"better tech\",\"rank\":2,\"beats\":true}}")).Event;
        Assert.Equal("#2 in the event. It replaces your best when the event ends", Format.EventNews(e));
        e.Beats = false;
        Assert.Equal("#2 in the event. Your best outside of it stays", Format.EventNews(e));
        e.Rank = 0;
        Assert.Equal("Your best in the event stays", Format.EventNews(e));
    }

    [Fact]
    public void PlainReplacesTagsAndCutsLetters() {
        Assert.Equal("‹b›x‹/b›", Format.Plain("<b>x</b>"));
        Assert.Equal("abcd…", Format.Plain("abcdefg", 4));
        Assert.Equal("abc", Format.Plain("abc", 3));
        Assert.Equal("", Format.Plain(null));
    }

    [Fact]
    public void NumberGroupsThousands() {
        Assert.Equal("123", Format.Number(123));
        Assert.Equal("1 234", Format.Number(1234));
        Assert.Equal("1 234 567", Format.Number(1234567));
        Assert.Equal("-1 234", Format.Number(-1234));
        Assert.Equal("-123", Format.Number(-123));
    }

    [Fact]
    public void ClockAndAgo() {
        Assert.Equal("2:05", Format.Clock(125.9));
        Assert.Equal("0:00", Format.Clock(-4));
        Assert.Equal("just now", Format.Ago(1000, 1030));
        Assert.Equal("1 minute ago", Format.Ago(0, 60));
        Assert.Equal("3 hours ago", Format.Ago(0, 3 * 3600 + 5));
        Assert.Equal("2 years ago", Format.Ago(0, 2 * 86400 * 365));
        Assert.Equal("just now", Format.Ago(100, 50));
    }

    [Fact]
    public void AccuracyColoursAndDecimals() {
        // Full accuracy is the red end of the scale: #FF6347 (255, 99, 71), as in the Quest mod
        Assert.Equal("<color=#FF6347>100.00<size=70%>%</size></color>", Format.Accuracy(1));
        Assert.EndsWith("50.00<size=70%>%</size></color>", Format.Accuracy(0.5));
    }

    [Fact]
    public void MomentsOfTheChart() {
        string Plain(ChartMoment m) => System.Text.RegularExpressions.Regex.Replace(Format.Moment(m), "<[^>]*>", "");
        Assert.Equal("1:23   94.31%   3 mistakes so far   Missed ×2   Bomb", Plain(new ChartMoment { Time = 83, Accuracy = 0.9431, Mistakes = 3, Misses = 2, Bombs = 1 }));
        Assert.Equal("0:05   100.00%   1 mistake so far", Plain(new ChartMoment { Time = 5, Accuracy = 1, Mistakes = 1 }));
        Assert.Equal("0:00   Before the first note", Plain(new ChartMoment()));
    }

    [Fact]
    public void PpHasTwoDecimals() => Assert.Equal("<color=#C08BFF>12.50<size=70%>pp</size></color>", Format.Pp(12.5));

    [Fact]
    public void StarRatingAddsModifiers() {
        Assert.Equal("9.81★", Format.StarRating(new Stars { Value = 9.81 }));
        Assert.Equal("9.81★ <size=80%><color=#8CFFFF>SF DA</color></size>", Format.StarRating(new Stars { Value = 9.81, Modifiers = "SF,DA" }));
    }

    [Fact]
    public void ClansShowAtMostTwo() {
        var clans = new List<ClanTag> { new ClanTag { Tag = "A", Color = "#111111" }, new ClanTag { Tag = "BB", Color = "#222222" }, new ClanTag { Tag = "C", Color = "#333333" }, new ClanTag { Tag = "D", Color = "#444444" } };
        Assert.Equal("<color=#111111>A</color> <color=#222222>BB</color> ", Format.Clans(clans));
        Assert.Equal("<color=#111111>A</color> ", Format.Clans(clans, 1));
    }

    [Fact]
    public void ModifiersListsTheShares() {
        Assert.Equal("<color=#B0A8D6>GN</color> +35%   <color=#B0A8D6>PM</color> +32%",
            Format.Modifiers(new[] { new KeyValuePair<string, double>("GN", 0.35), new KeyValuePair<string, double>("PM", 0.32) }));
    }

    [Fact]
    public void MarksShowFullComboAndModifiers() {
        Assert.Equal("FC,SF", Format.Marks(new Score { FullCombo = true, Modifiers = "SF" }));
        Assert.Equal("", Format.Marks(new Score()));
    }

    [Fact]
    public void EndingSaysHowFarItGot() {
        Assert.Equal("Failed at 42%", Format.Ending(new Score { Failed = true, Reached = 0.42 }));
        Assert.Equal("Restarted", Format.Ending(new Score { Failed = true, Ending = "restart", Reached = 1 }));
        Assert.Equal("", Format.Ending(new Score()));
    }

    [Fact]
    public void DateReadsMonthDayYear() {
        var s = Format.Date(0);
        Assert.Matches(@"^[A-Z][a-z]+ \d{1,2}, \d{4}$", s);
    }
}
