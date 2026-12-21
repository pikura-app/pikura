using Pikura.Avalonia.ViewModels;
using Xunit;

namespace Pikura.Avalonia.Tests;

public sealed class CollageNamingTests
{
    [Theory]
    [InlineData("Collage", 1, "Collage")]
    [InlineData("Collage", 2, "Collage 2")]
    [InlineData("星南きゃわＢＤ２０２６", 1, "星南きゃわＢＤ２０２６")]
    [InlineData("星南きゃわＢＤ２０２６", 2, "星南きゃわＢＤ２０２６ 2")]
    public void GetCollageHeader_UsesBaseNameAndNumbersDuplicates(string baseName, int number, string expected)
    {
        Assert.Equal(expected, GalleryViewModel.GetCollageHeader(baseName, number));
    }

    [Theory]
    [InlineData("星南きゃわＢＤ２０２６", "星南きゃわＢＤ２０２６")]
    [InlineData("  My Collection  ", "My Collection")]
    [InlineData("Art: Best/2026?", "Art_ Best_2026_")]
    [InlineData("Collection...", "Collection")]
    [InlineData("", "Collage")]
    [InlineData("   ", "Collage")]
    [InlineData(null, "Collage")]
    public void SanitizeCollageFolderName_PreservesCollectionTitleAndStripsInvalidChars(string? rawName, string expected)
    {
        Assert.Equal(expected, GalleryViewModel.SanitizeCollageFolderName(rawName));
    }
}
