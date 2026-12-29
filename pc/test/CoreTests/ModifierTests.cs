using HighSaber.PC.Server;
using Xunit;

public class ModifierTests {
    [Theory]
    [InlineData("IF,DA,NF,SF", "DA,SF")]
    [InlineData("BE,CS", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("PM,,GN", "PM,GN")]
    public void ScoringModifiersOnly(string all, string expected) => Assert.Equal(expected, ModifierList.Scoring(all));
}
