using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Models;
using Pikura.Core.Settings;
using Xunit;

namespace Pikura.Avalonia.Tests;

public sealed class ViewerTabGroupsDownloadTests : IDisposable
{
    private readonly string _tempRoot;

    public ViewerTabGroupsDownloadTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "pikura-vtab-dl-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    private static ArtworkCardViewModel MakeCard(string id, string title) =>
        new(new ArtworkPreview { Id = id, Title = title, UserId = "100", UserName = "Artist", PageCount = 1 });

    private GalleryViewModel CreateVm(params ViewerTab[] tabs)
    {
        var vm = (GalleryViewModel)RuntimeHelpers.GetUninitializedObject(typeof(GalleryViewModel));
        SetBackingField(vm, nameof(GalleryViewModel.ViewerTabs), new ObservableCollection<ViewerTab>(tabs));
        SetBackingField(vm, nameof(GalleryViewModel.ViewerTabGroups), new ObservableCollection<TabGroup>());
        SetBackingField(vm, nameof(GalleryViewModel.ArtistTabs), new ObservableCollection<GalleryArtistTab>());
        SetBackingField(vm, nameof(GalleryViewModel.ArtistTabGroups), new ObservableCollection<TabGroup>());
        SetBackingField(vm, nameof(GalleryViewModel.Artists), new ObservableCollection<ArtistCardViewModel>());
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        var settingsService = new SettingsService(settingsPath);
        settingsService.Update(s => s.DownloadRoot = _tempRoot);
        SetField(vm, "_settingsService", settingsService);
        return vm;
    }

    private static void SetField(object target, string field, object value) =>
        typeof(GalleryViewModel).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static void SetBackingField(object target, string property, object value) =>
        typeof(GalleryViewModel)
            .GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(target, value);

    [Fact]
    public void CollectDownloadableArtworks_DeduplicatesRegularAndCollageTabsAndSkipsLocalOnly()
    {
        var c1 = MakeCard("101", "One");
        var c2 = MakeCard("102", "Two");
        var c3 = MakeCard("103", "Three");
        var localOnly = MakeCard("local-99", "Local File");

        var t1 = new ViewerTab(c1);
        var t2 = new ViewerTab(c2);
        var collage = new ViewerTab(null, isCollage: true, header: "My Collage");
        collage.CollageItems.Add(c2); // duplicate of t2
        collage.CollageItems.Add(c3);
        var localTab = new ViewerTab(localOnly);

        var collected = GalleryViewModel.CollectDownloadableArtworks([t1, t2, collage, localTab]);

        Assert.Equal(["101", "102", "103"], collected.Select(c => c.Id));
    }

    [Fact]
    public void MultiSelect_ToggleAndRangeWorkAsExpected()
    {
        var t1 = new ViewerTab(MakeCard("1", "A"));
        var t2 = new ViewerTab(MakeCard("2", "B"));
        var t3 = new ViewerTab(MakeCard("3", "C"));
        var t4 = new ViewerTab(MakeCard("4", "D"));
        var vm = CreateVm(t1, t2, t3, t4);
        SetField(vm, "_selectedViewerTab", t1);

        // Ctrl+Click t3 automatically includes active tab t1 + t3
        vm.ToggleViewerTabMultiSelect(t3);
        Assert.Equal(["1", "3"], vm.GetMultiSelectedViewerTabs().Select(t => t.Card!.Id));

        // Shift+Click t4 selects contiguous range t1..t4
        vm.SelectViewerTabRange(t4);
        Assert.Equal(["1", "2", "3", "4"], vm.GetMultiSelectedViewerTabs().Select(t => t.Card!.Id));

        vm.ClearViewerTabMultiSelection();
        Assert.Empty(vm.GetMultiSelectedViewerTabs());
    }

    [Fact]
    public async Task DownloadViewerTabGroup_CreatesNamedGroupFolderAndQueuesGroupArtworks()
    {
        var t1 = new ViewerTab(MakeCard("201", "Snow 1"));
        var t2 = new ViewerTab(MakeCard("202", "Snow 2"));
        var t3 = new ViewerTab(MakeCard("203", "Other"));
        var vm = CreateVm(t1, t2, t3);

        var group = vm.CreateViewerTabGroupForTabs([t1, t2], name: "Winter: Snow?", colorHex: "#4C8BF5");
        var calls = new List<(List<string> Ids, string? Root, string? Job)>();
        vm.ViewerTabDownloadRunner = (cards, ov, job) =>
        {
            calls.Add((cards.Select(c => c.Id).ToList(), ov?.DownloadRoot, job));
            return Task.CompletedTask;
        };

        var count = await vm.DownloadViewerTabGroupAsync(group, intoGroupFolder: true);

        Assert.Equal(2, count);
        Assert.Single(calls);
        Assert.Equal(["201", "202"], calls[0].Ids);
        Assert.Equal("Tab group \"Winter: Snow?\"", calls[0].Job);
        Assert.True(Pikura.Avalonia.Services.NotificationService.IsGroupDownloadJob(calls[0].Job));
        Assert.True(Pikura.Avalonia.Services.NotificationService.IsGroupDownloadJob("Artist group \"Favorites\" (24 loaded)"));
        Assert.False(Pikura.Avalonia.Services.NotificationService.IsGroupDownloadJob("Single Artwork"));
        var expectedFolder = Path.Combine(_tempRoot, "Winter_ Snow_");
        Assert.Equal(expectedFolder, calls[0].Root);
        Assert.True(Directory.Exists(expectedFolder));
    }

    [Fact]
    public async Task DownloadMultipleViewerTabGroups_SupportsSeparateFoldersAndCombinedBatch()
    {
        var t1 = new ViewerTab(MakeCard("301", "A1"));
        var t2 = new ViewerTab(MakeCard("302", "A2"));
        var t3 = new ViewerTab(MakeCard("303", "B1"));
        var vm = CreateVm(t1, t2, t3);

        var g1 = vm.CreateViewerTabGroupForTabs([t1, t2], name: "Blue Group", colorHex: "#4C8BF5");
        var g2 = vm.CreateViewerTabGroupForTabs([t3], name: "Pink Group", colorHex: "#EC4899");

        var separateCalls = new List<(List<string> Ids, string? Root)>();
        vm.ViewerTabDownloadRunner = (cards, ov, _) =>
        {
            separateCalls.Add((cards.Select(c => c.Id).ToList(), ov?.DownloadRoot));
            return Task.CompletedTask;
        };

        var totalSeparate = await vm.DownloadMultipleViewerTabGroupsAsync([g1, g2], separateFoldersPerGroup: true);
        Assert.Equal(3, totalSeparate);
        Assert.Equal(2, separateCalls.Count);
        Assert.Equal(["301", "302"], separateCalls[0].Ids);
        Assert.Equal(Path.Combine(_tempRoot, "Blue Group"), separateCalls[0].Root);
        Assert.Equal(["303"], separateCalls[1].Ids);
        Assert.Equal(Path.Combine(_tempRoot, "Pink Group"), separateCalls[1].Root);

        var combinedCalls = new List<(List<string> Ids, string? Root, string? Job)>();
        vm.ViewerTabDownloadRunner = (cards, ov, job) =>
        {
            combinedCalls.Add((cards.Select(c => c.Id).ToList(), ov?.DownloadRoot, job));
            return Task.CompletedTask;
        };

        var totalCombined = await vm.DownloadMultipleViewerTabGroupsAsync([g1, g2], separateFoldersPerGroup: false);
        Assert.Equal(3, totalCombined);
        Assert.Single(combinedCalls);
        Assert.Equal(["301", "302", "303"], combinedCalls[0].Ids);
        Assert.Null(combinedCalls[0].Root);
        Assert.Equal("2 tab groups", combinedCalls[0].Job);
    }

    [Fact]
    public void CollapseAndUngroup_UpdateVisibilityAndPruneEmptyGroups()
    {
        var t1 = new ViewerTab(MakeCard("401", "One"));
        var t2 = new ViewerTab(MakeCard("402", "Two"));
        var vm = CreateVm(t1, t2);
        SetField(vm, "_selectedViewerTab", t1);

        var group = vm.CreateViewerTabGroupForTabs([t1, t2], name: "Favs");
        Assert.True(t1.IsGroupFirst);
        Assert.False(t2.IsGroupFirst);
        Assert.Equal(2, group.MemberCount);

        vm.ToggleViewerTabGroupCollapse(group);
        Assert.False(t1.IsVisibleInStrip); // all tabs hide when collapsed, leaving only the group pill
        Assert.False(t2.IsVisibleInStrip);

        vm.UngroupViewerTabGroup(group);
        Assert.Empty(vm.ViewerTabGroups);
        Assert.Null(t1.Group);
        Assert.True(t2.IsVisibleInStrip);
    }

    [Fact]
    public void DefaultGroupName_UsesSingleTabHeaderOrSequentialGroupNumber()
    {
        var t1 = new ViewerTab(MakeCard("501", "Autumn Breeze"));
        var t2 = new ViewerTab(MakeCard("502", "Winter Snow"));
        var t3 = new ViewerTab(MakeCard("503", "Spring Rain"));
        var t4 = new ViewerTab(MakeCard("504", "Summer Sky"));
        var vm = CreateVm(t1, t2, t3, t4);

        var singleGroup = vm.CreateViewerTabGroup(t1);
        Assert.Equal("Autumn Breeze", singleGroup.Name);

        var multiGroup1 = vm.CreateViewerTabGroupForTabs([t2, t3]);
        Assert.Equal("Group 1", multiGroup1.Name);

        var multiGroup2 = vm.CreateViewerTabGroupForTabs([t4, t3]);
        Assert.Equal("Group 2", multiGroup2.Name);

        var unnamed = new TabGroup { Name = "" };
        Assert.Equal("Group", unnamed.DisplayName);
    }

    [Fact]
    public void MoveViewerTabGroup_MovesWholeGroupWithoutSplittingOtherGroups()
    {
        var t1 = new ViewerTab(MakeCard("601", "A1"));
        var t2 = new ViewerTab(MakeCard("602", "A2"));
        var t3 = new ViewerTab(MakeCard("603", "B1"));
        var t4 = new ViewerTab(MakeCard("604", "B2"));
        var vm = CreateVm(t1, t2, t3, t4);

        var g1 = vm.CreateViewerTabGroupForTabs([t1, t2], name: "Group A");
        var g2 = vm.CreateViewerTabGroupForTabs([t3, t4], name: "Group B");

        // Drag Group A right past Group B (even targeting index 2 inside Group B snaps past Group B)
        vm.MoveViewerTabGroup(g1, 2);
        Assert.Equal(["603", "604", "601", "602"], vm.ViewerTabs.Select(t => t.Card!.Id));
        Assert.True(t3.IsGroupFirst);
        Assert.True(t1.IsGroupFirst);

        // Drag Group A back left before Group B
        vm.MoveViewerTabGroup(g1, 1);
        Assert.Equal(["601", "602", "603", "604"], vm.ViewerTabs.Select(t => t.Card!.Id));
        Assert.Equal(g2.Id, t3.GroupId);
    }

    [Fact]
    public void SyncDraggedTabGroupMembership_JoinsWhenDroppedInsideAndDetachesWhenDraggedOut()
    {
        var t1 = new ViewerTab(MakeCard("701", "G1"));
        var t2 = new ViewerTab(MakeCard("702", "G2"));
        var t3 = new ViewerTab(MakeCard("703", "Free"));
        var vm = CreateVm(t1, t2, t3);

        var g = vm.CreateViewerTabGroupForTabs([t1, t2], name: "Blue");

        // Move ungrouped t3 between t1 and t2 -> joins Blue
        vm.ViewerTabs.Move(2, 1);
        vm.SyncDraggedTabGroupMembership(t3);
        Assert.Equal(g.Id, t3.GroupId);

        // Move t1 to the far right past an ungrouped tab -> detaches
        var free = new ViewerTab(MakeCard("704", "Other"));
        vm.ViewerTabs.Add(free);
        vm.ViewerTabs.Move(0, 3); // order: t3(Blue), t2(Blue), free(null), t1(was Blue)
        vm.SyncDraggedTabGroupMembership(t1);
        Assert.Null(t1.GroupId);
    }

    [Fact]
    public async Task DownloadViewerTabsByGroupFolder_RoutesSelectedTabsAcrossGroupsIntoGroupFolders()
    {
        var t1 = new ViewerTab(MakeCard("801", "Blue 1"));
        var t2 = new ViewerTab(MakeCard("802", "Blue 2"));
        var t3 = new ViewerTab(MakeCard("803", "Pink 1"));
        var t4 = new ViewerTab(MakeCard("804", "Ungrouped"));
        var vm = CreateVm(t1, t2, t3, t4);

        vm.CreateViewerTabGroupForTabs([t1, t2], name: "Blue");
        vm.CreateViewerTabGroupForTabs([t3], name: "Pink");

        var calls = new List<(List<string> Ids, string? Root)>();
        vm.ViewerTabDownloadRunner = (cards, ov, _) =>
        {
            calls.Add((cards.Select(c => c.Id).ToList(), ov?.DownloadRoot));
            return Task.CompletedTask;
        };

        // Select 1 tab from Blue, 1 from Pink, and 1 ungrouped tab
        var count = await vm.DownloadViewerTabsByGroupFolderAsync([t1, t3, t4]);

        Assert.Equal(3, count);
        Assert.Equal(3, calls.Count);
        Assert.Equal(["801"], calls[0].Ids);
        Assert.Equal(Path.Combine(_tempRoot, "Blue"), calls[0].Root);
        Assert.Equal(["803"], calls[1].Ids);
        Assert.Equal(Path.Combine(_tempRoot, "Pink"), calls[1].Root);
        Assert.Equal(["804"], calls[2].Ids);
        Assert.Null(calls[2].Root);
    }

    [Fact]
    public void PickRandomColor_PrefersUnusedColors()
    {
        var existing = TabGroup.Palette.Take(TabGroup.Palette.Length - 1)
            .Select(p => new TabGroup { Name = p.Name, ColorHex = p.Hex })
            .ToList();
        var picked = TabGroup.PickRandomColor(existing);
        Assert.Equal(TabGroup.Palette[^1].Hex, picked);
    }

    [Fact]
    public void CopyViewerTabsToGroup_DuplicatesTabsWhileKeepingOriginalsInOriginalGroup()
    {
        var t1 = new ViewerTab(MakeCard("901", "Work A"));
        var t2 = new ViewerTab(MakeCard("902", "Work B"));
        var vm = CreateVm(t1, t2);

        var g1 = vm.CreateViewerTabGroupForTabs([t1], name: "G1");
        var g2 = vm.CopyViewerTabsToNewGroup([t1], name: "G2", colorHex: "#22C55E");

        Assert.Equal(3, vm.ViewerTabs.Count);
        Assert.Equal(g1.Id, t1.GroupId); // original stays in G1
        Assert.Equal("#22C55E", g2.ColorHex);
        var copy = vm.ViewerTabs.Single(t => t.GroupId == g2.Id);
        Assert.NotSame(t1, copy);
        Assert.Equal("901", copy.Card?.Id);
    }

    [Fact]
    public void SyncDraggedTabGroupMembership_PreservesSingleTabGroup()
    {
        var t1 = new ViewerTab(MakeCard("911", "Solo"));
        var t2 = new ViewerTab(MakeCard("912", "Other"));
        var vm = CreateVm(t1, t2);

        var soloGroup = vm.CreateViewerTabGroupForTabs([t1], name: "Solo Group");
        vm.ViewerTabs.Move(0, 1);
        vm.SyncDraggedTabGroupMembership(t1);

        Assert.Single(vm.ViewerTabGroups);
        Assert.Equal(soloGroup.Id, t1.GroupId);
    }

    [Fact]
    public void ToggleViewerTabGroupCollapse_ParksActiveGroupAndReopensOnExpand()
    {
        var t1 = new ViewerTab(MakeCard("921", "Grouped A"));
        var t2 = new ViewerTab(MakeCard("922", "Grouped B"));
        var vm = CreateVm(t1, t2);
        var group = vm.CreateViewerTabGroupForTabs([t1, t2], name: "G");
        vm.SelectedViewerTab = t1;

        // Collapsing the only group parks the active image (SelectedViewerTab = null) while keeping tabs intact.
        vm.ToggleViewerTabGroupCollapse(group);
        Assert.True(group.IsCollapsed);
        Assert.Null(vm.SelectedViewerTab);
        Assert.Equal(2, vm.ViewerTabs.Count);

        // Expanding it brings its first tab right back.
        vm.ToggleViewerTabGroupCollapse(group);
        Assert.False(group.IsCollapsed);
        Assert.Same(t1, vm.SelectedViewerTab);
    }

    [Fact]
    public void CloseViewerTab_NeverSelectsTabInsideCollapsedGroup()
    {
        var grouped = new ViewerTab(MakeCard("931", "Hidden"));
        var ungrouped = new ViewerTab(MakeCard("932", "Active"));
        var vm = CreateVm(grouped, ungrouped);
        var group = vm.CreateViewerTabGroupForTabs([grouped], name: "G");
        vm.ToggleViewerTabGroupCollapse(group);
        vm.SelectedViewerTab = ungrouped;

        vm.CloseViewerTab(ungrouped);

        Assert.Single(vm.ViewerTabs);
        Assert.Null(vm.SelectedViewerTab);
    }

    [Fact]
    public void EnsureViewerTabsForCards_ReusesExistingAndOpensMissingTabs()
    {
        var c1 = MakeCard("941", "Existing");
        var c2 = MakeCard("942", "New Card");
        var existingTab = new ViewerTab(c1);
        var vm = CreateVm(existingTab);

        var tabs = vm.EnsureViewerTabsForCards([c1, c2], source: "Rankings");

        Assert.Equal(2, tabs.Count);
        Assert.Same(existingTab, tabs[0]);
        Assert.Equal("942", tabs[1].Card?.Id);
        Assert.Equal(2, vm.ViewerTabs.Count);
    }

    [Fact]
    public void EnsureViewerTabsForCards_CopiesCardAlreadyInAnotherGroup()
    {
        var c1 = MakeCard("951", "Shared Art");
        var t1 = new ViewerTab(c1);
        var t2 = new ViewerTab(MakeCard("952", "Other"));
        var vm = CreateVm(t1, t2);
        var g1 = vm.CreateViewerTabGroupForTabs([t1], name: "Group A");
        var g2 = vm.CreateViewerTabGroupForTabs([t2], name: "Group B");

        // Adding c1 to g2 should create a copy instead of moving t1 out of g1.
        var forG2 = vm.EnsureViewerTabsForCards([c1], source: "Rankings", targetGroupId: g2.Id);
        vm.AddViewerTabsToGroup(forG2, g2);

        Assert.Equal(g1.Id, t1.GroupId); // original stays in Group A
        Assert.Single(forG2);
        Assert.NotSame(t1, forG2[0]);
        Assert.Equal(g2.Id, forG2[0].GroupId);
    }

    [Fact]
    public void EnsureViewerTabsForCards_CopiesMultipleCardsIntoMultipleGroupsIncludingExistingInstance()
    {
        var c1 = MakeCard("961", "Art 1");
        var c2 = MakeCard("962", "Art 2");
        var existing = new ViewerTab(c1);
        var vm = CreateVm(existing);
        var g1 = vm.CreateViewerTabGroupForTabs([existing], name: "G1");

        // Adding [c1, c2] into G1 and a new G2 should add BOTH cards to both groups (copying c1 even though G1 already had it).
        var tabsForG1 = vm.EnsureViewerTabsForCards([c1, c2], source: "Rankings", targetGroupId: g1.Id, allowDuplicateInSameGroup: true);
        vm.AddViewerTabsToGroup(tabsForG1, g1);

        var tabsForG2 = vm.EnsureViewerTabsForCards([c1, c2], source: "Rankings", allowDuplicateInSameGroup: true);
        var g2 = vm.CreateViewerTabGroupForTabs(tabsForG2, name: "G2");

        Assert.Equal(3, vm.ViewerTabs.Count(t => t.GroupId == g1.Id)); // original c1 + copied c1 + c2
        Assert.Equal(2, vm.ViewerTabs.Count(t => t.GroupId == g2.Id)); // c1 + c2
    }

    [Fact]
    public void MultiSelectGroups_BulkCollapseExpandAndClose()
    {
        var t1 = new ViewerTab(MakeCard("971", "A"));
        var t2 = new ViewerTab(MakeCard("972", "B"));
        var t3 = new ViewerTab(MakeCard("973", "C"));
        var vm = CreateVm(t1, t2, t3);
        var g1 = vm.CreateViewerTabGroupForTabs([t1], name: "G1");
        var g2 = vm.CreateViewerTabGroupForTabs([t2], name: "G2");
        vm.SelectedViewerTab = t1;

        vm.ToggleViewerTabGroupMultiSelect(g1);
        vm.SelectViewerTabGroupRange(g2);
        var selected = vm.GetMultiSelectedViewerTabGroups();
        Assert.Equal(2, selected.Count);

        vm.SetViewerTabGroupsCollapsed(selected, collapsed: true);
        Assert.True(g1.IsCollapsed);
        Assert.True(g2.IsCollapsed);
        Assert.Same(t3, vm.SelectedViewerTab); // switched to remaining visible tab

        vm.SetViewerTabGroupsCollapsed(selected, collapsed: false);
        Assert.False(g1.IsCollapsed);
        Assert.False(g2.IsCollapsed);

        vm.CloseViewerTabGroups(selected);
        Assert.Empty(vm.ViewerTabGroups);
        Assert.Single(vm.ViewerTabs);
        Assert.Same(t3, vm.ViewerTabs[0]);
    }

    [Fact]
    public void SelectArtistGroupArtworkIds_SupportsAllPerArtistAndGlobalRoundRobinCaps()
    {
        var artists = new List<(string ArtistId, IReadOnlyList<string> ArtworkIds)>
        {
            ("a1", ["101", "102", "103", "104"]),
            ("a2", ["201", "202", "203"]),
            ("a3", ["301", "302"]),
        };

        var all = GalleryViewModel.SelectArtistGroupArtworkIds(artists, GalleryViewModel.ArtistGroupDownloadMode.AllArtworks, 0);
        Assert.Equal(9, all.Sum(x => x.ArtworkIds.Count));

        var perArtist = GalleryViewModel.SelectArtistGroupArtworkIds(artists, GalleryViewModel.ArtistGroupDownloadMode.PerArtistCap, 2);
        Assert.All(perArtist, x => Assert.Equal(2, x.ArtworkIds.Count));
        Assert.Equal(6, perArtist.Sum(x => x.ArtworkIds.Count));

        var global = GalleryViewModel.SelectArtistGroupArtworkIds(artists, GalleryViewModel.ArtistGroupDownloadMode.GlobalCap, 5);
        Assert.Equal(5, global.Sum(x => x.ArtworkIds.Count));
        Assert.Equal(["101", "102"], global[0].ArtworkIds);
        Assert.Equal(["201", "202"], global[1].ArtworkIds);
        Assert.Equal(["301"], global[2].ArtworkIds);
    }

    [Fact]
    public void AddArtistTabsToGroup_KeepsGroupMembersContiguous()
    {
        var vm = CreateVm();
        vm.ArtistTabs.Clear();
        var t1 = new GalleryArtistTab { UserId = "1", Name = "A1" };
        var t2 = new GalleryArtistTab { UserId = "2", Name = "A2" };
        var t3 = new GalleryArtistTab { UserId = "3", Name = "A3" };
        var t4 = new GalleryArtistTab { UserId = "4", Name = "A4" };
        vm.ArtistTabs.Add(t1);
        vm.ArtistTabs.Add(t2);
        vm.ArtistTabs.Add(t3);
        vm.ArtistTabs.Add(t4);

        var group = vm.CreateArtistTabGroupForTabs([t1, t4], "Favs", "#3B82F6");

        Assert.Equal(group.Id, t1.GroupId);
        Assert.Equal(group.Id, t4.GroupId);
        Assert.Equal(1, Math.Abs(vm.ArtistTabs.IndexOf(t1) - vm.ArtistTabs.IndexOf(t4)));
        Assert.True(t1.IsGroupFirst);
        Assert.False(t4.IsGroupFirst);
    }

    [Fact]
    public void OpenFreshArtistTabInstance_CreatesSeparateDuplicateInstancesAcrossGroups()
    {
        var vm = CreateVm();
        vm.ArtistTabs.Clear();
        var first = vm.OpenFreshArtistTabInstance("42", "Artist 42", activate: false);
        Assert.NotNull(first);
        var g1 = vm.CreateArtistTabGroupForTabs([first!], "G1", "#EF4444");

        var second = vm.OpenFreshArtistTabInstance("42", "Artist 42", targetGroup: g1, activate: false);
        Assert.NotNull(second);
        Assert.NotSame(first, second);
        Assert.Equal(2, vm.ArtistTabs.Count(t => t.UserId == "42"));
        Assert.Equal(g1.Id, second!.GroupId);
        Assert.Equal(1, Math.Abs(vm.ArtistTabs.IndexOf(first) - vm.ArtistTabs.IndexOf(second)));
    }

    [Fact]
    public void MoveArtistTab_ReordersWithinGroupJoinsDetachesAndSkipsCollapsedGroup()
    {
        var vm = CreateVm();
        vm.ArtistTabs.Clear();
        var a = new GalleryArtistTab { UserId = "1", Name = "A" };
        var b = new GalleryArtistTab { UserId = "2", Name = "B" };
        var c = new GalleryArtistTab { UserId = "3", Name = "C" };
        var d = new GalleryArtistTab { UserId = "4", Name = "D" };
        vm.ArtistTabs.Add(a);
        vm.ArtistTabs.Add(b);
        vm.ArtistTabs.Add(c);
        vm.ArtistTabs.Add(d);

        var g1 = vm.CreateArtistTabGroupForTabs([a, b], "G1", "#3B82F6");

        // Reorder within G1
        vm.MoveArtistTab(a, 1, save: false);
        Assert.Same(b, vm.ArtistTabs[0]);
        Assert.Same(a, vm.ArtistTabs[1]);
        Assert.Equal(g1.Id, a.GroupId);

        // Drag ungrouped C between B and A -> joins G1
        vm.MoveArtistTab(c, 1, save: false);
        Assert.Equal(g1.Id, c.GroupId);

        // Drag C past D -> detaches from G1
        vm.MoveArtistTab(c, 3, save: false);
        Assert.Null(c.GroupId);

        // Collapse G1 and drag D left over G1 -> skips collapsed block without joining
        g1.IsCollapsed = true;
        vm.RefreshArtistTabGroupLayout();
        vm.MoveArtistTab(d, 1, save: false);
        Assert.Same(d, vm.ArtistTabs[0]);
        Assert.Null(d.GroupId);
    }

    [Fact]
    public void MoveArtistTabGroup_MovesWholeGroupBlockTogether()
    {
        var vm = CreateVm();
        vm.ArtistTabs.Clear();
        var a = new GalleryArtistTab { UserId = "1", Name = "A" };
        var b = new GalleryArtistTab { UserId = "2", Name = "B" };
        var c = new GalleryArtistTab { UserId = "3", Name = "C" };
        var d = new GalleryArtistTab { UserId = "4", Name = "D" };
        vm.ArtistTabs.Add(a);
        vm.ArtistTabs.Add(b);
        vm.ArtistTabs.Add(c);
        vm.ArtistTabs.Add(d);

        var g1 = vm.CreateArtistTabGroupForTabs([a, b], "G1", "#10B981");
        vm.MoveArtistTabGroup(g1, 3, save: false);

        Assert.Equal([c, d, a, b], vm.ArtistTabs.ToList());
        Assert.True(a.IsGroupFirst);
        Assert.False(b.IsGroupFirst);
    }

    [Fact]
    public void CloseArtistTab_SkipsTabsInsideCollapsedGroup()
    {
        var vm = CreateVm();
        vm.ArtistTabs.Clear();
        var a = new GalleryArtistTab { UserId = "1", Name = "A" };
        var b = new GalleryArtistTab { UserId = "2", Name = "B" };
        var c = new GalleryArtistTab { UserId = "3", Name = "C" };
        vm.ArtistTabs.Add(a);
        vm.ArtistTabs.Add(b);
        vm.ArtistTabs.Add(c);

        var g1 = vm.CreateArtistTabGroupForTabs([a], "G1", "#8B5CF6");
        g1.IsCollapsed = true;
        vm.RefreshArtistTabGroupLayout();

        vm.SelectedArtistTab = b;
        vm.CloseArtistTab(b);

        Assert.Same(c, vm.SelectedArtistTab);
        Assert.True(c.IsVisibleInStrip);
    }

    [Fact]
    public void MoveViewerTab_ReordersSkipsCollapsedGroupsAndSyncsMembership()
    {
        var t1 = new ViewerTab(MakeCard("1", "One"), [], 0);
        var t2 = new ViewerTab(MakeCard("2", "Two"), [], 0);
        var t3 = new ViewerTab(MakeCard("3", "Three"), [], 0);
        var t4 = new ViewerTab(MakeCard("4", "Four"), [], 0);
        var vm = CreateVm(t1, t2, t3, t4);

        var g1 = vm.CreateViewerTabGroupForTabs([t1, t2], "G1", "#3B82F6");

        // Reorder within G1
        vm.MoveViewerTab(t1, 1, save: false);
        Assert.Same(t2, vm.ViewerTabs[0]);
        Assert.Same(t1, vm.ViewerTabs[1]);
        Assert.Equal(g1.Id, t1.GroupId);

        // Collapse G1 and drag t3 left over G1 -> skips collapsed block without joining
        g1.IsCollapsed = true;
        vm.RefreshViewerTabGroupLayout();
        vm.MoveViewerTab(t3, 1, save: false);
        Assert.Same(t3, vm.ViewerTabs[0]);
        Assert.Null(t3.GroupId);
    }

    [Fact]
    public void ChromeTabStripDragSession_ComputesContiguousInsertAndTargetIndicesAcrossVariableWidthsAndCollapsedGroups()
    {
        // Group 1 (collapsed, idx 0, hidden 1..6), Toko (idx 7, W=100), retoposy (idx 8, W=115), dragged Ichigo (idx 9, W=115)
        double[] otherWidths = [70, 100, 115];
        int[] otherCollectionIndices = [0, 7, 8];

        Assert.Equal(0, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeInsertIndex(otherWidths, 0, 20));
        Assert.Equal(1, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeInsertIndex(otherWidths, 0, 90));
        Assert.Equal(2, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeInsertIndex(otherWidths, 0, 200));
        Assert.Equal(3, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeInsertIndex(otherWidths, 0, 350));

        // Original insertAt = 3 (after all 3 others), fromIndex = 9
        Assert.Equal(9, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeTargetCollectionIndex(otherCollectionIndices, 3, 3, 9));
        Assert.Equal(8, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeTargetCollectionIndex(otherCollectionIndices, 3, 2, 9));
        Assert.Equal(7, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeTargetCollectionIndex(otherCollectionIndices, 3, 1, 9));
        Assert.Equal(0, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeTargetCollectionIndex(otherCollectionIndices, 3, 0, 9));

        // Dragging right: Toko (fromIndex = 7, originalInsertAt = 1) past Ichigo (idx 9)
        int[] otherWhenDraggingToko = [0, 8, 9];
        Assert.Equal(9, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeTargetCollectionIndex(otherWhenDraggingToko, 1, 3, 7));
        Assert.Equal(8, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeTargetCollectionIndex(otherWhenDraggingToko, 1, 2, 7));
        Assert.Equal(0, Pikura.Avalonia.Views.Gallery.ChromeTabStripDragSession.ComputeTargetCollectionIndex(otherWhenDraggingToko, 1, 0, 7));
    }

    [Fact]
    public void MultiSelect_ClearsAfterGroupActions_CleansUpDeselect_SkipsCollapsedRange_AndKeepsGroupsContiguousOnRemove()
    {
        var t1 = new ViewerTab(MakeCard("1", "One"), [], 0);
        var t2 = new ViewerTab(MakeCard("2", "Two"), [], 0);
        var t3 = new ViewerTab(MakeCard("3", "Three"), [], 0);
        var t4 = new ViewerTab(MakeCard("4", "Four"), [], 0);
        var vm = CreateVm(t1, t2, t3, t4);
        vm.SelectedViewerTab = t1;

        // Ctrl+Click t2 -> selects t1 & t2; Ctrl+Click t2 again -> clears phantom 1-tab selection on t1
        vm.ToggleViewerTabMultiSelect(t2);
        Assert.Equal(2, vm.MultiSelectedViewerTabCount);
        vm.ToggleViewerTabMultiSelect(t2);
        Assert.Equal(0, vm.MultiSelectedViewerTabCount);
        Assert.False(t1.IsMultiSelected);

        // Multi-select t1 & t3 -> Create group -> clears multi-selection
        vm.ToggleViewerTabMultiSelect(t3);
        Assert.Equal(2, vm.MultiSelectedViewerTabCount);
        var g1 = vm.CreateViewerTabGroupForTabs([t1, t2, t3], "G1", "#3B82F6");
        Assert.Equal(0, vm.MultiSelectedViewerTabCount);

        // Removing middle tab t2 from G1 keeps remaining members [t1, t3] contiguous
        vm.RemoveViewerTabsFromGroup([t2]);
        Assert.Null(t2.GroupId);
        Assert.Equal(g1.Id, vm.ViewerTabs[0].GroupId);
        Assert.Equal(g1.Id, vm.ViewerTabs[1].GroupId);
        Assert.Null(vm.ViewerTabs[2].GroupId);

        // Shift+Click range selection skips hidden tabs inside collapsed groups
        g1.IsCollapsed = true;
        vm.RefreshViewerTabGroupLayout();
        vm.SelectedViewerTab = t2;
        vm.SelectViewerTabRange(t4);
        Assert.False(t1.IsMultiSelected);
        Assert.False(t3.IsMultiSelected);
        Assert.True(t2.IsMultiSelected);
        Assert.True(t4.IsMultiSelected);

        // Copy clears multi-selection cleanly
        vm.CopyViewerTabsToGroup([t2, t4], g1);
        Assert.Equal(0, vm.MultiSelectedViewerTabCount);
    }
}
