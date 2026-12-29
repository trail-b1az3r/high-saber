using HighSaber.PC.Server;
using Xunit;

public class UrlTests {
    [Fact]
    public void BoardUrlCarriesKindScopeAndModifiers() {
        var url = Urls.Board("https://h.example", "ABC", "Standard", "ExpertPlus", 2, 10, new BoardFilter { Kind = "nomods", Scope = "friends" }, "SF,DA");
        Assert.Equal("https://h.example/api/leaderboard/ABC/Standard/ExpertPlus?page=2&count=10&kind=nomods&scope=friends&modifiers=SF%2CDA", url);
    }

    [Fact]
    public void BoardUrlWithoutModifiersOmitsThem() {
        Assert.DoesNotContain("modifiers", Urls.Board("http://x", "h", "m", "d", 1, 1, null));
    }

    [Fact]
    public void ModifierCurveAndWorthUrls() {
        Assert.Equal("http://x/api/pp/h/m/d?modifiers=", Urls.PpCurve("http://x", "h", "m", "d", ""));
        Assert.Equal("http://x/api/worth/h/m/d?score=5&pauses=1&modifiers=GN", Urls.Worth("http://x", "h", "m", "d", 5, 1, "GN"));
    }

    [Fact]
    public void FriendAndPictureUrls() {
        Assert.Equal("http://x/api/players/9/friend", Urls.Friend("http://x", 9));
        Assert.Equal("http://x/api/players/9/picture?v=4", Urls.Picture("http://x", 9, 4));
    }

    [Fact]
    public void PostPictureOnlyFromTheSameServer() {
        Assert.Equal("http://x/api/posts/1.png", Urls.PostPicture("http://x", "/api/posts/1.png"));
        Assert.Null(Urls.PostPicture("http://x", "https://evil.example/a.png"));
    }

    [Fact]
    public void PlainKeepsLettersAndDigitsOnly() {
        Assert.Equal("ab12", Urls.Plain("a b-1\"2"));
    }

    [Theory]
    [InlineData("192.168.1.5", "http://192.168.1.5:7490")]
    [InlineData("pc.local", "http://pc.local:7490")]
    [InlineData("me.example.net", "https://me.example.net")]
    [InlineData("HTTPS://Me.Example.net/a?b", "https://me.example.net")]
    [InlineData("me.example.net:8443", "http://me.example.net:8443")]
    [InlineData("ftp://x", "")]
    [InlineData("bad host", "http://badhost:7490")]
    [InlineData("", "")]
    [InlineData("x:0", "")]
    public void NormalizeAddress(string typed, string expected) => Assert.Equal(expected, Address.Normalize(typed));

    [Fact]
    public void TailscaleNameHasAPlainFallback() {
        var all = Address.Candidates("box.tail1234.ts.net");
        Assert.Equal(new[] { "https://box.tail1234.ts.net", "http://box.tail1234.ts.net:7490" }, all);
        Assert.Single(Address.Candidates("https://box.tail1234.ts.net"));
    }
}
