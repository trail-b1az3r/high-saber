using System.Collections.Generic;
using HighSaber.PC.Server;
using Xunit;

public class NewsTests {
    [Fact]
    public void StateFollowsTheTimes() {
        var e = new NewsItem { Id = "e", Starts = 100, Ends = 200 };
        Assert.Equal(NewsState.Soon, News.StateOf(e, 50));
        Assert.Equal(NewsState.On, News.StateOf(e, 150));
        Assert.Equal(NewsState.Over, News.StateOf(e, 200));
    }

    [Theory]
    [InlineData(3 * 86400L, "3 days")]
    [InlineData(86400L, "1 day")]
    [InlineData(3600L, "1 hour")]
    [InlineData(30L, "1 minute")]
    [InlineData(5 * 60L, "5 minutes")]
    public void SpanWords(long seconds, string text) => Assert.Equal(text, News.Span(seconds));

    [Fact]
    public void PlaylistFileIsSafe() {
        var file = News.PlaylistFile("Better/Tech ✓?");
        Assert.Equal("HighSaber_Better_Tech___.bplist", file);
        Assert.DoesNotContain("/", file);
    }

    [Fact]
    public void DeadlineForAnEventSaysWhatIsLeft() {
        var e = new NewsItem { Id = "e", Starts = 0, Ends = 2 * 86400 + 10 };
        Assert.StartsWith("Deadline ", News.Deadline(e, 1));
        Assert.Contains("(in 2 days)", News.Deadline(e, 1));
        Assert.StartsWith("Ended ", News.Deadline(e, 10 * 86400));
    }

    [Fact]
    public void LeftEdgeMovesPastWhatTouches() {
        var beside = new List<NewsArea> { new NewsArea { Left = 0, Right = 50, Bottom = -5, Top = 5 } };
        Assert.Equal(52f, News.LeftEdge(beside, new List<NewsArea>(), 30, 20, 2), 3);
        // Area beyond the panel's reach to the right is ignored
        var far = new List<NewsArea> { new NewsArea { Left = 40, Right = 60, Bottom = -5, Top = 5 } };
        Assert.Equal(-15f, News.LeftEdge(new List<NewsArea>(), far, 30, 20, 2), 3);
        // Nothing beside: in the middle, pushed past the area that overlaps it
        var others = new List<NewsArea> { new NewsArea { Left = -10, Right = 10, Bottom = -5, Top = 5 } };
        Assert.Equal(12f, News.LeftEdge(new List<NewsArea>(), others, 30, 20, 2), 3);
        // Too far right: gives up and stays where it started
        var wall = new List<NewsArea> { new NewsArea { Left = -100, Right = 200, Bottom = -5, Top = 5 } };
        Assert.Equal(-15f, News.LeftEdge(new List<NewsArea>(), wall, 30, 20, 2), 3);
    }
}
