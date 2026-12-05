using System.Text.Json;
using Pikura.Avalonia.Services;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class NovelTranslationProviderTests
{
    [Theory]
    [InlineData("google", "google")]
    [InlineData("hoshi", "hoshi")]
    [InlineData("deepl", "deepl")]
    [InlineData(null, "google")]
    [InlineData("other", "google")]
    public void SavedSettingMapsToAProvider(string? setting, string expected) =>
        Assert.Equal(expected, NovelTranslation.Provider(setting));

    [Fact]
    public void DeepLRequestSendsEachLineAsItsOwnText()
    {
        var body = NovelTranslation.BuildDeepLBody(["一行目", "\"二\"行目"], "EN-US");

        using var doc = JsonDocument.Parse(body);
        var texts = doc.RootElement.GetProperty("text").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.Equal(["一行目", "\"二\"行目"], texts);
        Assert.Equal("EN-US", doc.RootElement.GetProperty("target_lang").GetString());
    }

    [Theory]
    [InlineData("novel:123", "123")]
    [InlineData("novel:", null)]
    [InlineData("pixiv:123", null)]
    [InlineData(null, null)]
    public void HoshiNovelSessionsAreFoundByTheirSource(string? source, string? expected) =>
        Assert.Equal(expected, NovelHoshiContext.NovelIdOf(source));
}
