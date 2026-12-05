using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Models;
using Pikura.Core.Settings;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class GalleryArtistTabsTests
{
    [Fact]
    public void TabStateSurvivesSaveAndRestore()
    {
        var tab = new GalleryArtistTab
        {
            UserId = "42", Name = "Artist", TagInclude = "cat", TagExclude = "dog",
            DateFrom = new DateTime(2025, 1, 1), DateTo = new DateTime(2025, 12, 31),
            SortMode = ArtworkSortMode.OldestFirst, Page = 3, AnchorArtworkId = "999", AnchorTop = -140,
        };

        var restored = GalleryArtistTab.FromEntry(tab.ToEntry());

        Assert.Equal("42", restored.UserId);
        Assert.Equal("Artist", restored.Header);
        Assert.Equal("cat", restored.TagInclude);
        Assert.Equal("dog", restored.TagExclude);
        Assert.Equal(tab.DateFrom, restored.DateFrom);
        Assert.Equal(tab.DateTo, restored.DateTo);
        Assert.Equal(ArtworkSortMode.OldestFirst, restored.SortMode);
        Assert.Equal(3, restored.Page);
        Assert.Equal("999", restored.AnchorArtworkId);
        Assert.Equal(-140, restored.AnchorTop);
    }

    [Fact]
    public void BadSavedValuesFallBackToDefaults()
    {
        var restored = GalleryArtistTab.FromEntry(new GalleryTabEntry { UserId = " ", SortMode = "Nope", Page = 0 });

        Assert.Null(restored.UserId);
        Assert.Equal(ArtworkSortMode.Default, restored.SortMode);
        Assert.Equal(1, restored.Page);
    }

    [Fact]
    public void ClosingTheSelectedTabSelectsItsLeftNeighbour()
    {
        var vm = VmWithTabs("1", "2", "3");
        vm.SelectedArtistTab = vm.ArtistTabs[2];

        vm.CloseArtistTab(vm.ArtistTabs[2]);

        Assert.Equal(["1", "2"], vm.ArtistTabs.Select(t => t.UserId));
        Assert.Equal("2", vm.SelectedArtistTab?.UserId);
        Assert.True(vm.SelectedArtistTab!.IsSelected);
    }

    [Fact]
    public void ClosingAnUnselectedTabKeepsTheSelection()
    {
        var vm = VmWithTabs("1", "2", "3");
        vm.SelectedArtistTab = vm.ArtistTabs[0];

        vm.CloseArtistTab(vm.ArtistTabs[1]);

        Assert.Equal("1", vm.SelectedArtistTab?.UserId);
        Assert.Equal(2, vm.ArtistTabs.Count);
    }

    [Fact]
    public void CloseOthersAndCloseToRightKeepTheClickedTab()
    {
        var vm = VmWithTabs("1", "2", "3", "4");
        vm.SelectedArtistTab = vm.ArtistTabs[3];

        vm.CloseArtistTabsToRight(vm.ArtistTabs[1]);
        Assert.Equal(["1", "2"], vm.ArtistTabs.Select(t => t.UserId));
        Assert.Equal("2", vm.SelectedArtistTab?.UserId);

        vm.CloseOtherArtistTabs(vm.ArtistTabs[0]);
        Assert.Equal("1", Assert.Single(vm.ArtistTabs).UserId);
        Assert.Equal("1", vm.SelectedArtistTab?.UserId);
        Assert.True(vm.ShowArtistTabs);
    }

    [Fact]
    public void ClosingTheLastTabLeavesOneBlankTab()
    {
        var vm = VmWithTabs("1");
        vm.SelectedArtistTab = vm.ArtistTabs[0];

        vm.CloseArtistTab(vm.ArtistTabs[0]);

        var blank = Assert.Single(vm.ArtistTabs);
        Assert.Null(blank.UserId);
        Assert.Same(blank, vm.SelectedArtistTab);
    }

    [Fact]
    public async Task OpeningAnArtistAlreadyInATabSwitchesToIt()
    {
        var vm = VmWithTabs("1", "2");
        vm.SelectedArtistTab = vm.ArtistTabs[0];

        await vm.OpenArtistInNewTabAsync("2");

        Assert.Equal(2, vm.ArtistTabs.Count);
        Assert.Equal("2", vm.SelectedArtistTab?.UserId);
    }

    [Fact]
    public async Task NewTabOpensAtTheEndUpToTheLimit()
    {
        var vm = VmWithTabs("1", "2");
        vm.SelectedArtistTab = vm.ArtistTabs[0];

        await vm.OpenArtistInNewTabAsync("3");
        Assert.Equal(["1", "2", "3"], vm.ArtistTabs.Select(t => t.UserId));
        Assert.Equal("3", vm.SelectedArtistTab?.UserId);

        for (var i = 4; vm.ArtistTabs.Count < GalleryViewModel.MaxArtistTabs; i++)
            await vm.OpenArtistInNewTabAsync(i.ToString());
        Assert.False(vm.CanAddArtistTab);

        await vm.OpenArtistInNewTabAsync("100");
        Assert.Equal(GalleryViewModel.MaxArtistTabs, vm.ArtistTabs.Count);
        Assert.DoesNotContain(vm.ArtistTabs, t => t.UserId == "100");
    }

    [Fact]
    public async Task BackgroundTabOpensAtTheEndWithoutSwitching()
    {
        var vm = VmWithTabs("1", "2", "3");
        vm.SelectedArtistTab = vm.ArtistTabs[1];

        await vm.OpenArtistInNewTabAsync("4", activate: false);
        Assert.Equal(["1", "2", "3", "4"], vm.ArtistTabs.Select(t => t.UserId));
        Assert.Equal("2", vm.SelectedArtistTab?.UserId);
        Assert.False(vm.ArtistTabs[3].IsSelected);

        await vm.OpenArtistInNewTabAsync("1", activate: false);
        Assert.Equal(4, vm.ArtistTabs.Count);
        Assert.Equal("2", vm.SelectedArtistTab?.UserId);
    }

    [Fact]
    public void PickingAnArtistWhoHasAnotherTabSwitchesToIt()
    {
        var vm = VmWithTabs("1", "2");
        vm.SelectedArtistTab = vm.ArtistTabs[0];
        var artist = new ArtistCardViewModel(new FollowedArtist { UserId = "2", UserName = "Two" });

        typeof(GalleryViewModel).GetMethod("SyncArtistTab", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, [artist]);

        Assert.Equal(["1", "2"], vm.ArtistTabs.Select(t => t.UserId));
        Assert.Same(vm.ArtistTabs[1], vm.SelectedArtistTab);
    }

    [Fact]
    public void CtrlTabCyclesThroughTabsAndWraps()
    {
        var vm = VmWithTabs("1", "2", "3");
        vm.SelectedArtistTab = vm.ArtistTabs[2];

        vm.SelectAdjacentArtistTab(1);
        Assert.Equal("1", vm.SelectedArtistTab?.UserId);
        vm.SelectAdjacentArtistTab(-1);
        Assert.Equal("3", vm.SelectedArtistTab?.UserId);
        Assert.Single(vm.ArtistTabs, t => t.IsSelected);
    }

    [Fact]
    public async Task NewTabsKeepTheSortButNotTheFilters()
    {
        var vm = VmWithTabs("1");
        vm.SelectedArtistTab = vm.ArtistTabs[0];
        SetField(vm, "_sortMode", ArtworkSortMode.OldestFirst);
        SetField(vm, "_tagIncludeFilter", "cat");

        await vm.OpenArtistInNewTabAsync("2");

        var tab = vm.ArtistTabs[1];
        Assert.Equal(ArtworkSortMode.OldestFirst, tab.SortMode);
        Assert.Equal(string.Empty, tab.TagInclude);
    }

    [Fact]
    public void LeavingATabStampsWhenItWasHidden()
    {
        var vm = VmWithTabs("1", "2");
        vm.SelectedArtistTab = vm.ArtistTabs[0];
        vm.SelectedArtistTab = vm.ArtistTabs[1];

        Assert.True(vm.ArtistTabs[0].HiddenAt <= DateTime.UtcNow);
        Assert.Equal(DateTime.MaxValue, vm.ArtistTabs[1].HiddenAt);
    }

    // Tab bookkeeping doesn't need the services a real Gallery is built with.
    private static GalleryViewModel VmWithTabs(params string[] userIds)
    {
        var vm = (GalleryViewModel)RuntimeHelpers.GetUninitializedObject(typeof(GalleryViewModel));
        SetBackingField(vm, nameof(GalleryViewModel.ArtistTabs),
            new ObservableCollection<GalleryArtistTab>(userIds.Select(id => new GalleryArtistTab { UserId = id })));
        SetBackingField(vm, nameof(GalleryViewModel.Artists), new ObservableCollection<ArtistCardViewModel>());
        return vm;
    }

    private static void SetField(object target, string field, object value) =>
        typeof(GalleryViewModel).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static void SetBackingField(object target, string property, object value) =>
        typeof(GalleryViewModel)
            .GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(target, value);
}
