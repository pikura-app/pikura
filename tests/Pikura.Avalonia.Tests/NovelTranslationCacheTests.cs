using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Models;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class NovelTranslationCacheTests
{
    private static readonly IReadOnlyList<NovelBlock> Page =
    [
        new(NovelBlockKind.Chapter, [new NovelSpan("第一章")]),
        new(NovelBlockKind.PixivImage, [], "123-1"),
        new(NovelBlockKind.Text, [new NovelSpan("漢字", "かんじ"), new NovelSpan("です\n\u3000二行目")]),
    ];

    [Fact]
    public void TranslatedPageSurvivesASaveAndLoad()
    {
        var translated = Page.ToList();
        translated[0] = translated[0] with { Spans = [new NovelSpan("Chapter 1")] };
        translated[2] = translated[2] with { Spans = [new NovelSpan("It's kanji\n\u3000Line two")] };
        var texts = NovelTranslationCache.Extract(Page, translated);
        Assert.Equal([0, 2], texts.Keys.Order());

        var rebuilt = NovelTranslationCache.Apply(Page, texts);
        Assert.NotNull(rebuilt);
        Assert.Equal(translated.Select(b => string.Concat(b.Spans.Select(s => s.Text))),
            rebuilt!.Select(b => string.Concat(b.Spans.Select(s => s.Text))));
        Assert.Equal("123-1", rebuilt[1].Value);
    }

    [Fact]
    public void SavedTextThatDoesNotFitThePageIsIgnored() =>
        Assert.Null(NovelTranslationCache.Apply(Page, new Dictionary<int, string> { [1] = "image" }));

    [Fact]
    public async Task EntryIsKeptPerNovelTranslatorAndLanguage()
    {
        var dir = NovelTranslationCache.Dir;
        NovelTranslationCache.Dir = Path.Combine(Path.GetTempPath(), "pikura-tr-" + Guid.NewGuid().ToString("N"));
        try
        {
            var entry = new NovelTranslationCache.Entry { PageCount = 2, On = true, Title = "Title" };
            entry.Pages[1] = new() { [0] = "Hello" };
            await NovelTranslationCache.SaveAsync("42", "deepl", "en", entry);

            var loaded = NovelTranslationCache.Load("42", "deepl", "en");
            Assert.NotNull(loaded);
            Assert.True(loaded!.On);
            Assert.Equal("Title", loaded.Title);
            Assert.Equal("Hello", loaded.Pages[1][0]);
            Assert.Null(NovelTranslationCache.Load("42", "google", "en"));
            Assert.Null(NovelTranslationCache.Load("42", "deepl", "ja"));
        }
        finally
        {
            Directory.Delete(NovelTranslationCache.Dir, true);
            NovelTranslationCache.Dir = dir;
        }
    }

    [Fact]
    public void ChatMessagesPairIntoQuestionsAndAnswers()
    {
        var pairs = AiViewModel.PairExchanges(
        [
            ("system", "ignored"), ("user", "Story"), ("assistant", "It begins…"),
            ("user", "unanswered"), ("user", "Characters"), ("assistant", "Rozemyne…"), ("assistant", "extra"),
        ]);
        Assert.Equal([("Story", "It begins…"), ("Characters", "Rozemyne…")], pairs);
    }
}
