using Offhand.Server;
using Xunit;

namespace Offhand.Tests;

public class AboutTests
{
    [Theory]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("2.0", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0", "1.0.0", false)]
    [InlineData("0.9.0", "1.0.0", false)]
    [InlineData("beta", "1.0.0", false)]
    [InlineData(null, "1.0.0", false)]
    public void Knows_a_newer_version(string? latest, string current, bool newer) => Assert.Equal(newer, About.IsNewer(latest, current));

    [Fact]
    public void Only_opens_its_own_links()
    {
        foreach (var name in new[] { "website", "repository", "issues", "download", "licenses" })
            Assert.StartsWith("http", About.Link(name, 8777));
        Assert.Null(About.Link("https://example.com", 8777));
        Assert.Null(About.Link("calc.exe", 8777));
    }
}
