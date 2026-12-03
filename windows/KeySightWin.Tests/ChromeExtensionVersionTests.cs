using KeySightWin.Engine;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>Chrome extension version folders are ordered numerically, so the newest manifest names the extension.</summary>
public class ChromeExtensionVersionTests
{
    [Theory]
    [InlineData("1.10.0_0", "1.9.0_0")]
    [InlineData("2.0_1", "2.0_0")]
    [InlineData("10.0.0_0", "9.99.99_0")]
    public void NewerVersionSortsFirst(string newer, string older)
    {
        Assert.True(LiveConfigParser.CompareExtensionVersions(newer, older) > 0);
        Assert.True(LiveConfigParser.CompareExtensionVersions(older, newer) < 0);
    }

    [Fact]
    public void PicksTheNumericallyNewestFolder()
    {
        var folders = new[] { "1.9.0_0", "1.10.0_0", "1.2.0_0" };
        string newest = folders.OrderByDescending(v => v, Comparer<string>.Create(LiveConfigParser.CompareExtensionVersions)).First();
        Assert.Equal("1.10.0_0", newest);
    }
}
