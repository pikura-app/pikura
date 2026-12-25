using Pikura.Core.Models;
using Pikura.Core.Services;
using Xunit;

namespace Pikura.Core.Tests;

public class PixivMetadataCacheTests : IDisposable
{
    private readonly string _tempDir;

    public PixivMetadataCacheTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pikura-metacache-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        PixivMetadataCache.SetRootDirectoryForTests(_tempDir);
    }

    public void Dispose()
    {
        PixivMetadataCache.SetRootDirectoryForTests(null);
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static async Task WaitForFileAsync(string path)
    {
        for (int i = 0; i < 40 && !File.Exists(path); i++)
            await Task.Delay(25);
        Assert.True(File.Exists(path), $"Expected cache file at {path}");
    }

    [Fact]
    public async Task ArtworkPages_SurvivesSimulatedRestartFromDisk()
    {
        var pages = new List<ArtworkPage>
        {
            new() { Urls = new ArtworkPageUrls { Original = "https://i.pximg.net/img-original/img/123_p0.png", Regular = "https://i.pximg.net/img-master/img/123_p0.jpg" }, Width = 1000, Height = 1500 }
        };

        PixivMetadataCache.SetArtworkPages("12345678", pages);
        await WaitForFileAsync(Path.Combine(_tempDir, "pages", "12345678.json"));

        // Simulate app restart (empty in-memory cache)
        PixivMetadataCache.ClearMemoryOnlyForTests();

        Assert.True(PixivMetadataCache.TryGetArtworkPages("12345678", out var restored));
        Assert.Single(restored);
        Assert.Equal("https://i.pximg.net/img-original/img/123_p0.png", restored[0].Urls.Original);
    }

    [Fact]
    public async Task ArtworkDetail_SurvivesSimulatedRestartFromDisk()
    {
        var detail = new ArtworkDetailBody
        {
            IllustId = "99887766",
            IllustTitle = "Cached Sunset",
            UserId = "4242",
            UserName = "ArtistA",
            PageCount = 3,
            BookmarkCount = 1234
        };

        PixivMetadataCache.SetArtworkDetail("99887766", detail);
        await WaitForFileAsync(Path.Combine(_tempDir, "detail", "99887766.json"));

        PixivMetadataCache.ClearMemoryOnlyForTests();

        Assert.True(PixivMetadataCache.TryGetArtworkDetail("99887766", out var restored));
        Assert.NotNull(restored);
        Assert.Equal("Cached Sunset", restored!.IllustTitle);
        Assert.Equal("ArtistA", restored.UserName);
        Assert.Equal(3, restored.PageCount);
    }

    [Fact]
    public async Task ArtistGallery_SurvivesSimulatedRestartAndSupportsInvalidation()
    {
        var snapshot = new PixivMetadataCache.CachedArtistGallery(
            AllIds: ["1", "2", "3"],
            Previews: [new ArtworkPreview { Id = "1", Title = "Work 1", UserId = "555", UserName = "Artist555" }],
            TotalIds: 3,
            LoadedCount: 1,
            CanMore: true,
            CachedAtUtc: DateTimeOffset.UtcNow);

        PixivMetadataCache.SetArtistGallery("555", snapshot);
        await WaitForFileAsync(Path.Combine(_tempDir, "artist", "555.json"));

        PixivMetadataCache.ClearMemoryOnlyForTests();

        Assert.True(PixivMetadataCache.TryGetArtistGallery("555", out var restored));
        Assert.NotNull(restored);
        Assert.Equal(3, restored!.TotalIds);
        Assert.Single(restored.Previews);
        Assert.Equal("Work 1", restored.Previews[0].Title);

        PixivMetadataCache.InvalidateArtistGallery("555");
        Assert.False(PixivMetadataCache.TryGetArtistGallery("555", out _));
    }
}
