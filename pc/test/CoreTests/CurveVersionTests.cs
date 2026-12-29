using HighSaber.PC.Server;
using Xunit;

public class CurveTests {
    [Fact]
    public void FlatScreenMeetsAtTheRay() {
        var t = BentCurve.Meet(new[] { 1f, 2f, -4f }, new[] { 0f, 0f, 2f }, 0.5f);
        Assert.NotNull(t);
        Assert.Equal(2f, t.Value.Times, 4);
        Assert.Equal(1f, t.Value.X, 4);
        Assert.Equal(2f, t.Value.Y, 4);
    }

    [Fact]
    public void RayAwayFromTheScreenMeetsNothing() {
        Assert.Null(BentCurve.Meet(new[] { 0f, 0f, -1f }, new[] { 0f, 0f, -1f }, 0.5f));
    }

    [Fact]
    public void BentScreenBendsSidewaysPoints() {
        var b = BentCurve.Bend(0, 1, 10);
        Assert.Equal(0, b[0], 4);
        Assert.Equal(0, b[2], 4);
        Assert.Equal(1, b[1], 4);
        var flat = BentCurve.Bend(3, 4, 0.5f);
        Assert.Equal(new float[] { 3, 4, 0 }, flat);
    }
}

public class VersionTests {
    [Theory]
    [InlineData("0.1.27", "0.1.9", true)]
    [InlineData("0.1.9", "0.1.27", false)]
    [InlineData("0.1.27", "0.1.27", false)]
    [InlineData("0.2.0", "0.1.99", true)]
    // Early versions come before their release
    [InlineData("0.1.27", "0.1.27-dev", true)]
    [InlineData("0.1.27-dev", "0.1.27", false)]
    [InlineData("0.0.1-dev.r26", "0.1.1", false)]
    public void Newer(string version, string than, bool expected) => Assert.Equal(expected, Versions.IsNewer(version, than));
}
