using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Models;
using Pikura.Core.Services;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class NovelTranslatedDownloadTests
{
    [Fact]
    public void TargetId_RoundTripsTranslation()
    {
        var id = DownloadCoordinator.NovelTargetId(NovelExportFormat.Pdf, ["1", "2"], "google", "en");
        Assert.Equal("PDF+google.en:1,2", id);
        var (format, ids) = DownloadCoordinator.ParseNovelTargetId(id);
        Assert.Equal(NovelExportFormat.Pdf, format);
        Assert.Equal(["1", "2"], ids);
        Assert.Equal(("google", "en"), DownloadCoordinator.ParseNovelTranslation(id));
    }

    [Fact]
    public void TargetId_WithoutTranslation_IsUnchanged()
    {
        var id = DownloadCoordinator.NovelTargetId(NovelExportFormat.Txt, ["7"]);
        Assert.Equal("TXT:7", id);
        Assert.Equal((null, null), DownloadCoordinator.ParseNovelTranslation(id));
    }

    [Fact]
    public void PrepareContent_KeepsMarkupLinesAndIndentation()
    {
        const string content = "[chapter:序章]\n\u3000本文[[rb:漢字 > かんじ]]です\n\n[pixivimage:123]\n[newpage]\n二ページ目";
        var (texts, rebuild) = NovelTranslation.PrepareContent(content);
        Assert.Equal(["序章", "本文漢字です", "二ページ目"], texts);
        var result = rebuild(["Prologue [1]", "Text kanji.", "Page two"]);
        Assert.Equal("[chapter:Prologue ［1］]\n\u3000Text kanji.\n\n[pixivimage:123]\n[newpage]\nPage two", result);
        var parsed = NovelMarkup.Parse(result);
        Assert.Equal(2, parsed.Count);
    }

    [Fact]
    public void PrepareContent_EmptyTranslationKeepsOriginal()
    {
        var (_, rebuild) = NovelTranslation.PrepareContent("一行目\n二行目");
        Assert.Equal("one\n二行目", rebuild(["one", ""]));
    }

    [Theory]
    [InlineData(new[] { 3, 4, 5, 6, 7 }, "3–7")]
    [InlineData(new[] { 8, 1, 3, 4, 5 }, "1, 3–5, 8")]
    [InlineData(new[] { 2 }, "2")]
    [InlineData(new[] { 1, 2, 4, 5 }, "1–2, 4–5")]
    public void ChapterRange_CompressesRuns(int[] orders, string expected) =>
        Assert.Equal(expected, NovelReaderViewModel.ChapterRange(orders));
}
