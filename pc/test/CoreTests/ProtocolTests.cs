using System.Linq;
using HighSaber.PC.Server;
using Newtonsoft.Json.Linq;
using Xunit;

public class ProtocolTests {
    static JToken J(string json) => JToken.Parse(json);

    [Fact]
    public void ScoreWithMissingAndWrongFieldsGivesDefaults() {
        var s = Protocol.ReadScore(J("{\"id\":7,\"accuracy\":null,\"pp\":\"12\",\"ending\":\"failed\",\"failed\":true,\"pauses\":3}"));
        Assert.Equal(7, s.Id);
        Assert.Equal(0, s.Accuracy);
        Assert.Equal(0, s.Pp);
        Assert.Equal("failed", s.Ending);
        Assert.True(s.Failed);
        Assert.Equal(3, s.Pauses);
        Assert.Equal(1, s.Reached);
    }

    [Fact]
    public void ScoreReadsReachedWhenPresent() {
        Assert.Equal(0.5, Protocol.ReadScore(J("{\"reached\":0.5}")).Reached);
    }

    [Fact]
    public void HugeNumberBecomesZeroInsteadOfThrowing() {
        var s = Protocol.ReadScore(J("{\"pp\":1e400,\"id\":1e30}"));
        Assert.Equal(0, s.Pp);
        Assert.Equal(0, s.Id);
    }

    [Fact]
    public void ClanColourIsKeptOnlyWhenPlain() {
        var clans = Protocol.ReadClans(J("[{\"tag\":\"AB\",\"color\":\"#FF00aa\"},{\"tag\":\"CD\",\"color\":\"red;\"},{\"tag\":\"\",\"color\":\"#000000\"}]"));
        Assert.Equal(2, clans.Count);
        Assert.Equal("#FF00aa", clans[0].Color);
        Assert.Equal("#B0A8D6", clans[1].Color);
    }

    [Fact]
    public void BoardReadsStandingCaptorAndPictures() {
        var b = Protocol.ReadBoard(J(@"{
          ""map"":{""state"":""ranked"",""type"":""tech"",
                   ""ratings"":{""none"":{""stars"":9.5,""pass"":2,""acc"":3,""tech"":4}},
                   ""signs"":[{""icon"":""rattlesnake"",""kind"":""type"",""name"":""Tech""}],
                   ""modifiers"":{""SF"":0.35,""GN"":""x""}},
          ""event"":{""name"":""better tech""},
          ""request"":{""state"":""approved"",""mine"":true,""until"":0},
          ""total"":12,""page"":2,""pageSize"":10,
          ""scores"":[{""id"":1,""playerId"":9,""playerName"":""A<b>"",""rank"":11,""pp"":100}],
          ""looks"":{""9"":{""picture"":42}},
          ""clans"":{""9"":[{""tag"":""T"",""color"":""#112233""}]},
          ""standing"":{""clans"":[{""name"":""Clan"",""tag"":""T"",""color"":""#112233"",""pp"":500}]}}"));
        Assert.Equal("ranked", b.State);
        Assert.Equal(9.5, b.Stars.Value);
        Assert.Equal("tech", b.Stars.Type);
        Assert.Equal("rattlesnake", b.Stars.Signs[0].Icon);
        Assert.Equal("better tech", b.Event);
        Assert.Equal(12, b.Total);
        Assert.Equal(42, b.Scores[0].Picture);
        Assert.Equal("T", b.Scores[0].Clans[0].Tag);
        Assert.Equal("Clan", b.Captor.Name);
        Assert.Equal(500, b.Captor.Pp);
        Assert.Single(b.Modifiers);
        Assert.Equal("SF", b.Modifiers[0].Key);
        Assert.True(b.Passed);
    }

    [Fact]
    public void AttemptsTotalCountsAMoreFlag() {
        var b = Protocol.ReadAttempts(J("{\"scores\":[{\"id\":1},{\"id\":2}],\"more\":true}"), 2, 10);
        Assert.Equal(10 + 2 + 1, b.Total);
    }

    [Fact]
    public void RunWithReplayReadsStatsAndGrid() {
        var run = Protocol.ReadRun(J(@"{
          ""replay"":true,""graph"":[1,0.5,""x""],""mistakes"":[{""time"":3.5,""kind"":""miss""}],
          ""accuracy"":{""accLeft"":80,""accRight"":90,""leftAverageCut"":[20,30,25],""rightPreswing"":0.4,
                        ""gridAcc"":[1,2,3],""fcAcc"":0.97},
          ""hits"":{""leftMiss"":2,""rightBombs"":1,""maxStreak"":33,""leftTiming"":-0.01},
          ""win"":{""jumpDistance"":1.5,""averageHeight"":1.7,""averageHeadPosition"":{""x"":0.1,""y"":1.6,""z"":-0.2}},
          ""more"":{""fcPp"":200,""bonus"":0.2,""watched"":3,""clans"":[{""tag"":""Q"",""color"":""#000000""}],""friend"":false}}"));
        Assert.True(run.Replay);
        Assert.Equal(new double[] { 1, 0.5, 0 }, run.Graph.ToArray());
        Assert.Equal(3.5, run.Mistakes[0].Time);
        Assert.Equal(80, run.Left);
        Assert.Equal(new double[] { 20, 30, 25 }, run.Stats.Left.Cut);
        Assert.Equal(0.4, run.Stats.Right.Before);
        Assert.Equal(2, run.Stats.Left.Misses);
        Assert.Equal(1, run.Stats.Right.Bombs);
        Assert.Equal(33, run.Stats.Streak);
        Assert.Equal(3, run.Stats.Grid[2]);
        Assert.Equal(0.1, run.Stats.Head[0]);
        Assert.False(run.IsFriend);
        Assert.Equal(3, run.Watched);
    }

    [Fact]
    public void RunWithoutReplayHasNoStats() {
        var run = Protocol.ReadRun(J("{\"replay\":false,\"accuracy\":{\"fcAcc\":1}}"));
        Assert.Null(run.Stats);
        Assert.Null(run.IsFriend);
    }

    [Fact]
    public void ProfileReadsSkillsAndLevel() {
        var p = Protocol.ReadProfile(J(@"{""id"":5,""name"":""N"",""pp"":900,""rank"":3,""look"":{""picture"":8},
          ""skills"":{""acc"":{""pp"":100,""share"":0.25},""tech"":{""pp"":50,""share"":0.1}},
          ""level"":{""prestige"":1,""level"":12,""into"":30,""needed"":100}}"));
        Assert.Equal(8, p.Picture);
        Assert.Equal(100, p.Skills[0].Pp);
        Assert.Equal(0.1, p.Skills[4].Share);
        Assert.Equal(12, p.Level);
        Assert.Equal(1, p.Prestige);
    }

    [Fact]
    public void NewsKeepsOnlyTitledItems() {
        var news = Protocol.ReadNews(J("{\"news\":[{\"id\":\"e1\",\"title\":\"T\",\"starts\":10,\"ends\":20,\"maps\":3},{\"title\":\"\"},{\"title\":\"Post\",\"number\":2}]}"));
        Assert.Equal(2, news.Count);
        Assert.True(news[0].IsEvent);
        Assert.False(news[1].IsEvent);
        Assert.Equal(2, news[1].Number);
    }

    [Fact]
    public void CoachingReadsFindingsWithOptionalTime() {
        var c = Protocol.ReadCoaching(J("{\"advice\":\"Slow down\",\"findings\":[{\"title\":\"a\",\"time\":12.5},{\"title\":\"b\"}]}"));
        Assert.Equal("Slow down", c.Advice);
        Assert.Equal(12.5, c.Findings[0].Time);
        Assert.Null(c.Findings[1].Time);
    }

    [Fact]
    public void PpCurveInterpolates() {
        var curve = new PpCurve { Pp = { 0, 100, 200 } };
        Assert.Equal(0, curve.At(0));
        Assert.Equal(100, curve.At(0.5));
        Assert.Equal(150, curve.At(0.75));
        Assert.Equal(200, curve.At(2));
        Assert.Equal(0, new PpCurve().At(0.5));
    }

    [Fact]
    public void EscapeMatchesTheQuestMod() {
        Assert.Equal("a-b_c.d%20%2F", Protocol.Escape("a-b_c.d /"));
        Assert.Equal("%C3%A9", Protocol.Escape("é"));
    }
}
