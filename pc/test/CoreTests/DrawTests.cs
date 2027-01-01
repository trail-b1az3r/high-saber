using System.Collections.Generic;
using HighSaber.PC.Server;
using Xunit;

public class CanvasTests {
    static byte Alpha(Canvas c, int x, int y) => c.Pixels[(y * c.Width + x) * 4 + 3];

    [Fact]
    public void FilledSquareIsOpaqueInsideOnly() {
        var c = new Canvas(20, 20, 1);
        c.Fill(new[] { new Pt(5, 5), new Pt(15, 5), new Pt(15, 15), new Pt(5, 15) }, new Col(1, 0, 0));
        Assert.Equal(255, Alpha(c, 10, 10));
        Assert.Equal(0, Alpha(c, 1, 1));
        Assert.Equal(255, c.Pixels[(10 * 20 + 10) * 4]);
    }

    [Fact]
    public void HalfCoveredEdgeIsPartlyTransparent() {
        var c = new Canvas(10, 10, 1);
        // The square's left edge sits in the middle of pixel 4
        c.Fill(new[] { new Pt(4.5, 2), new Pt(9, 2), new Pt(9, 8), new Pt(4.5, 8) }, new Col(1, 1, 1));
        int edge = Alpha(c, 4, 5);
        Assert.InRange(edge, 100, 160);
    }

    [Fact]
    public void LineCoversItsWidth() {
        var c = new Canvas(20, 20, 1);
        c.Line(new[] { new Pt(2, 10), new Pt(18, 10) }, 4, new Col(1, 1, 1));
        Assert.Equal(255, Alpha(c, 10, 10));
        Assert.Equal(255, Alpha(c, 10, 11));
        Assert.Equal(0, Alpha(c, 10, 16));
    }

    [Fact]
    public void DiscAndRingCentres() {
        var d = new Canvas(20, 20, 1);
        d.Disc(new Pt(10, 10), 4, new Col(0, 1, 0));
        Assert.Equal(255, Alpha(d, 10, 10));
        Assert.Equal(0, Alpha(d, 0, 0));
        var r = new Canvas(40, 40, 1);
        r.Ring(new Pt(20, 20), 10, 3, 1, new Col(1, 1, 1));
        Assert.Equal(255, Alpha(r, 20, 10));
        Assert.Equal(0, Alpha(r, 20, 20));
    }

    [Fact]
    public void BottomUpFlipsRows() {
        var c = new Canvas(1, 2, new byte[] { 1, 0, 0, 255, 2, 0, 0, 255 });
        var flipped = c.BottomUpPixels();
        Assert.Equal(2, flipped[0]);
        Assert.Equal(1, flipped[4]);
    }
}

public class PictureTests {
    [Fact]
    public void SkillStarHasTheWebsitesDrawingSizeTimesScale() {
        var profile = new Profile();
        profile.Skills[0].Share = 0.2;
        profile.Skills[1].Share = 0.5;
        var c = Draw.SkillStar(profile);
        Assert.Equal((int)(Draw.StarWidth * 1.6), c.Width);
        Assert.Equal((int)(Draw.StarHeight * 1.6), c.Height);
    }

    [Fact]
    public void MapTriangleAlwaysDrawsSomething() {
        var c = Draw.MapTriangle(new Stars());
        bool any = false;
        for (int i = 3; i < c.Pixels.Length; i += 4) if (c.Pixels[i] > 0) { any = true; break; }
        Assert.True(any);
        Assert.Equal(320, c.Width);
    }

    [Fact]
    public void AccuracyChartNeedsTwoPointsAndAChart() {
        Assert.Null(Draw.AccuracyChart(new PlayedRun { Graph = new List<double> { 1 } }));
        Assert.Null(Draw.AccuracyChart(new PlayedRun { Graph = new List<double> { 0, 0, 0 } }));
        var chart = Draw.AccuracyChart(new PlayedRun { Graph = new List<double> { 0, 0.99, 0.98, 0.97, 0.96 } });
        Assert.NotNull(chart);
        Assert.True(chart.Low <= 0.99);
        Assert.Equal(4, chart.End);
        Assert.Equal((int)(Draw.ChartWidth * 1.5), chart.Canvas.Width);
    }

    /// The part of the way across the chart where a second is, with three of its 700 left free on each side
    static double PartOf(double second, double end) => (3 + second / end * 694) / 700;

    [Fact]
    public void PointingAtTheChartTellsWhatWasThere() {
        var run = new PlayedRun { Mistakes = new List<Mistake> { new Mistake { Time = 20, Kind = "miss" }, new Mistake { Time = 90, Kind = "bad" }, new Mistake { Time = 90.5, Kind = "bomb" }, new Mistake { Time = 500, Kind = "miss" } } };
        for (int i = 0; i <= 180; i++) run.Graph.Add(i < 3 ? 0 : 0.95 - i / 10000.0);
        ChartMoment At(double second) => Draw.MomentAt(run, PartOf(second, 180));
        Assert.Equal(60, At(60).Time);
        Assert.Equal(run.Graph[60], At(60).Accuracy);
        Assert.Equal((1, 0), (At(60).Mistakes, At(60).Misses));
        Assert.Equal((1, 1), (At(20).Mistakes, At(20).Misses));
        Assert.Equal((3, 0, 1, 1), (At(90).Mistakes, At(90).Misses, At(90).BadCuts, At(90).Bombs));
        // Outside the line, and a mistake that is later than the graph, both count as its end
        Assert.Equal((180, 1, 4), (Draw.MomentAt(run, 1).Time, Draw.MomentAt(run, 1).Misses, Draw.MomentAt(run, 1).Mistakes));
        Assert.Equal((0, 0.0), (Draw.MomentAt(run, 0).Time, Draw.MomentAt(run, 0).Accuracy));
    }

    [Fact]
    public void ASecondWithoutAValueKeepsTheOneBefore() {
        Assert.Equal(0.9, Draw.MomentAt(new PlayedRun { Graph = new List<double> { 0, 0.9, 0, 0.8, 0.7 } }, 0.5).Accuracy);
        Assert.Null(Draw.MomentAt(new PlayedRun { Graph = new List<double> { 0, 0, 0 } }, 0.5));
        Assert.Null(Draw.MomentAt(new PlayedRun(), 0.5));
    }

    [Theory]
    [InlineData(28f, 140f)]
    [InlineData(-60f, 90f)]
    [InlineData(28f, 0f)]
    public void ABentPlaceIsFoundOnTheFlatScreen(float x, float radius) {
        var bent = BentCurve.Bend(x, 5, radius);
        Assert.Equal(x, BentCurve.Flat(bent[0], bent[2], radius), 3);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(60)]
    public void PrestigeAndPostShapesDraw(int n) {
        Assert.NotNull(Draw.PrestigeShape(n));
        Assert.Equal(192, Draw.PostShape(n).Width);
    }

    [Fact]
    public void SpinnerIsSquareAndHasAnArc() {
        var c = Draw.Spinner();
        Assert.Equal(200, c.Width);
        Assert.Equal(200, c.Height);
        Assert.Equal(0, c.Pixels[(100 * 200 + 100) * 4 + 3]);
    }

    [Theory]
    [InlineData("disc")]
    [InlineData("rim")]
    [InlineData("clan")]
    [InlineData("runs")]
    [InlineData("link")]
    [InlineData("ask")]
    [InlineData("done")]
    [InlineData("rise")]
    [InlineData("fall")]
    [InlineData("lock")]
    [InlineData("chains")]
    public void GlyphsDrawSomethingWhite(string name) {
        var c = Draw.Glyph(name);
        Assert.Equal(128, c.Width);
        bool any = false, white = false;
        for (int i = 0; i < c.Pixels.Length; i += 4) {
            if (c.Pixels[i + 3] > 0) any = true;
            // Some parts are dark on purpose (a keyhole, the rims of chains), so only the white parts are checked
            if (c.Pixels[i + 3] == 255 && c.Pixels[i] == 255 && c.Pixels[i + 1] == 255) white = true;
        }
        Assert.True(any, name);
        Assert.True(white, name);
    }

    [Fact]
    public void UnknownGlyphIsEmpty() {
        var c = Draw.Glyph("nothing");
        for (int i = 3; i < c.Pixels.Length; i += 4) Assert.Equal(0, c.Pixels[i]);
    }

    /// A 1 × 1 GIF with two colours: index 1 is blue. Written by hand: header, a 2-colour table, one image, LZW data of the single index 1.
    static readonly byte[] OnePixelGif = {
        0x47, 0x49, 0x46, 0x38, 0x39, 0x61,       // GIF89a
        0x01, 0x00, 0x01, 0x00, 0x80, 0x00, 0x00, // 1 × 1, a global colour table of 2
        0xFF, 0x00, 0x00,                         // colour 0: red
        0x00, 0x00, 0xFF,                         // colour 1: blue
        0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, // image 1 × 1 at 0, 0
        0x02,                                     // LZW minimum code size
        0x02, 0x4C, 0x01,                         // the codes clear, 1, end of information
        0x00,
        0x3B,
    };

    [Fact]
    public void GifFirstFrameIsDecoded() {
        var c = Draw.StillOfGif(OnePixelGif);
        Assert.NotNull(c);
        Assert.Equal(1, c.Width);
        Assert.Equal(1, c.Height);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, c.Pixels);
    }

    [Fact]
    public void NotAGifGivesNothing() {
        Assert.Null(Draw.StillOfGif(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Null(Draw.StillOfGif(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x00, 0x00 }));
    }

    [Fact]
    public void GifWithoutColoursGivesNothing() {
        var broken = (byte[])OnePixelGif.Clone();
        broken[10] = 0x00; // no global colour table
        Assert.Null(Draw.StillOfGif(broken));
    }
}
