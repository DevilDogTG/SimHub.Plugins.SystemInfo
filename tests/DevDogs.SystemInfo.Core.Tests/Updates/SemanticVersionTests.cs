using DevDogs.SystemInfo.Core.Updates;
using static DevDogs.SystemInfo.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.SystemInfo.Core.Tests.Updates;

public class SemanticVersionTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.1.0-dev.1+abc123", "1.1.0-dev.1")]
    public void TryParse_Versions(string text, string expected) => Assert.Equal(expected, SemVer(text).ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.0")]
    [InlineData("01.0.0")]
    [InlineData("latest")]
    public void TryParse_NotVersions(string? text) => Assert.False(SemanticVersion.TryParse(text, out _));

    [Theory]
    [InlineData("1.1.0-dev.1", "1.1.0")]
    [InlineData("1.0.0", "1.0.1")]
    [InlineData("1.1.0-dev.2", "1.1.0-dev.10")]
    [InlineData("1.1.0-dev.9", "1.1.0-rc.1")]
    [InlineData("1.9.9", "2.0.0")]
    public void CompareTo_Orders(string lower, string higher)
    {
        Assert.True(SemVer(lower).CompareTo(SemVer(higher)) < 0);
        Assert.True(SemVer(higher).CompareTo(SemVer(lower)) > 0);
    }
}
