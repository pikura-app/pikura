using Pikura.Core.Services;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class UpdateFlowTests
{
    [Theory]
    [InlineData("2.9.3", null, true)]
    [InlineData("2.9.3", "", true)]
    [InlineData("2.9.3", "2.8.0", true)]
    [InlineData("2.9.3", "2.9.2", true)]
    [InlineData("2.9.4", "2.9.2", true)]
    [InlineData("2.9.4", "2.9.3", false)]
    [InlineData("2.9.3", "2.9.3", false)]
    [InlineData("2.9.3", "2.10.0", false)]
    [InlineData("2.9.2", "2.9.2", false)]
    [InlineData("2.9.2", null, true)]
    [InlineData("2.9.2", "", true)]
    [InlineData("2.8.0", "2.7.7", false)]
    [InlineData("2.10.0", null, false)]
    public void HighlightsShownOnceFromFirstBuildWithThePages(string current, string? last, bool expected) =>
        Assert.Equal(expected, App.ShouldShowHighlights(current, last));

    [Fact]
    public void OnboardingPagesArePopulatedWithLocalizedContentAndIcons()
    {
        var pages = App.BuildOnboardingPages();
        Assert.Equal(9, pages.Count);
        foreach (var page in pages)
        {
            Assert.False(string.IsNullOrWhiteSpace(page.Title));
            Assert.False(string.IsNullOrWhiteSpace(page.Subtitle));
            Assert.False(string.IsNullOrWhiteSpace(page.Description));
            Assert.False(string.IsNullOrWhiteSpace(page.IconKey));
            Assert.DoesNotContain("WhatsNew29_", page.Title);
            Assert.DoesNotContain("WhatsNew29_", page.Subtitle);
            Assert.DoesNotContain("WhatsNew29_", page.Description);
        }
    }

    [Fact]
    public void ReleasePageUsesTheReleasesOwnUrl()
    {
        var beta = new UpdateCheckService.GitHubRelease
        {
            TagName = "v2.8.0-beta.1",
            Prerelease = true,
            HtmlUrl = "https://github.com/pikura-app/pikura/releases/tag/v2.8.0-beta.1",
        };
        Assert.Equal(beta.HtmlUrl, UpdateCheckService.ReleasePageFor(beta));
    }

    [Theory]
    [InlineData("v2.7.4")]
    [InlineData("v2.8.0-beta.1")]
    public void ReleasePageFallsBackToTheTag(string tag) =>
        Assert.Equal($"https://github.com/pikura-app/pikura/releases/tag/{tag}",
            UpdateCheckService.ReleasePageFor(new UpdateCheckService.GitHubRelease { TagName = tag }));
}
