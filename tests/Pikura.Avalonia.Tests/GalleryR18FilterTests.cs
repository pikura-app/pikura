using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Models;
using Pikura.Core.Settings;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class GalleryR18FilterTests
{
    [Fact]
    public void ThreeWayFilter_SafeAllOnly_FiltersArtworksAndSyncsShowR18()
    {
        var (vm, settings) = CreateVm(R18Mode.Show, R18TypeFilter.Both);

        // Safe: hides R-18 and R-18G
        vm.SetR18FilterCommand.Execute("safe");
        Assert.Equal("safe", vm.R18Filter);
        Assert.True(vm.IsR18FilterSafe);
        Assert.False(vm.ShowR18);
        Assert.Equal(["1"], vm.FilteredArtworks.Select(a => a.Id));

        // All: shows Safe, R-18, and R-18G
        vm.SetR18FilterCommand.Execute("all");
        Assert.Equal("all", vm.R18Filter);
        Assert.True(vm.IsR18FilterAll);
        Assert.True(vm.ShowR18);
        Assert.Equal(["1", "2", "3"], vm.FilteredArtworks.Select(a => a.Id));

        // R-18 Only: shows only R-18 / R-18G
        vm.SetR18FilterCommand.Execute("only");
        Assert.Equal("only", vm.R18Filter);
        Assert.True(vm.IsR18FilterOnly);
        Assert.True(vm.ShowR18);
        Assert.Equal(["2", "3"], vm.FilteredArtworks.Select(a => a.Id));
        Assert.Equal("only", settings.Current.GalleryR18Filter);
        Assert.True(settings.Current.GalleryShowR18);
    }

    [Fact]
    public void SafeFilterRetainsLoadedR18CardsAndDownloadLoadedUsesFilteredSnapshot()
    {
        var (vm, _) = CreateVm(R18Mode.Show, R18TypeFilter.Both);

        vm.SetR18FilterCommand.Execute("safe");
        Assert.Equal(["1", "2", "3"], vm.VisibleArtworks.Select(a => a.Id));
        Assert.Equal(["1"], vm.FilteredArtworks.Select(a => a.Id));
        Assert.Equal(["1"], vm.GetDownloadLoadedSnapshot().Select(a => a.Id));

        vm.SetR18FilterCommand.Execute("only");
        Assert.Equal(["1", "2", "3"], vm.VisibleArtworks.Select(a => a.Id));
        Assert.Equal(["2", "3"], vm.FilteredArtworks.Select(a => a.Id));

        vm.SetR18FilterCommand.Execute("all");
        Assert.Equal(["1", "2", "3"], vm.FilteredArtworks.Select(a => a.Id));
    }

    [Fact]
    public void GlobalR18ModeOff_AlwaysHidesR18RegardlessOfFilter()
    {
        var (vm, _) = CreateVm(R18Mode.Off, R18TypeFilter.Both);

        vm.SetR18FilterCommand.Execute("only");
        Assert.Equal(["1"], vm.FilteredArtworks.Select(a => a.Id));
    }

    [Fact]
    public void OnlyFilter_RespectsR18TypeFilter()
    {
        var (vm, _) = CreateVm(R18Mode.Show, R18TypeFilter.R18);

        vm.SetR18FilterCommand.Execute("only");
        Assert.Equal(["2"], vm.FilteredArtworks.Select(a => a.Id));
    }

    private static (GalleryViewModel Vm, SettingsService Settings) CreateVm(R18Mode mode, R18TypeFilter typeFilter)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), $"pikura-r18-test-{Guid.NewGuid():N}.json");
        var settings = new SettingsService(settingsPath);
        settings.Update(s =>
        {
            s.R18Mode = mode;
            s.R18Type = typeFilter;
            s.GalleryR18Filter = "all";
            s.GalleryShowR18 = true;
        });

        var vm = (GalleryViewModel)RuntimeHelpers.GetUninitializedObject(typeof(GalleryViewModel));
        SetField(vm, "_settingsService", settings);
        SetField(vm, "_r18Filter", "all");
        SetField(vm, "_showR18", true);
        SetField(vm, "_tagIncludeFilter", string.Empty);
        SetField(vm, "_tagExcludeFilter", string.Empty);

        var cards = new ObservableCollection<ArtworkCardViewModel>
        {
            MakeCard("1", isR18: false, isR18G: false),
            MakeCard("2", isR18: true, isR18G: false),
            MakeCard("3", isR18: true, isR18G: true),
        };
        SetBackingField(vm, nameof(GalleryViewModel.VisibleArtworks), cards);
        SetBackingField(vm, nameof(GalleryViewModel.FilteredArtworks), new ObservableCollection<ArtworkCardViewModel>());

        return (vm, settings);
    }

    private static ArtworkCardViewModel MakeCard(string id, bool isR18, bool isR18G) =>
        new(new ArtworkPreview
        {
            Id = id,
            Title = $"Art {id}",
            XRestrict = isR18G ? 2 : isR18 ? 1 : 0,
            Tags = [],
            CreateDate = DateTime.UtcNow,
        });

    private static void SetField(object target, string field, object value) =>
        typeof(GalleryViewModel).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static void SetBackingField(object target, string property, object value) =>
        typeof(GalleryViewModel)
            .GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(target, value);
}
