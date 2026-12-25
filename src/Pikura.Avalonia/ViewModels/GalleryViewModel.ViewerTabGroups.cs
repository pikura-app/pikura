using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Pikura.Core.Models;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.ViewModels;

public partial class GalleryViewModel
{
    public ObservableCollection<TabGroup> ViewerTabGroups { get; } = [];
    private TabGroup? _viewerGroupSelectionAnchor;

    public List<TabGroup> GetMultiSelectedViewerTabGroups()
        => ViewerTabGroups.Where(g => g.IsMultiSelected).ToList();

    public void ClearViewerTabGroupMultiSelection()
    {
        foreach (var g in ViewerTabGroups)
            g.IsMultiSelected = false;
        _viewerGroupSelectionAnchor = null;
    }

    public void ToggleViewerTabGroupMultiSelect(TabGroup group)
    {
        group.IsMultiSelected = !group.IsMultiSelected;
        _viewerGroupSelectionAnchor = group;
    }

    public void SelectViewerTabGroupRange(TabGroup toGroup)
    {
        var ordered = ViewerTabs
            .Where(t => t.Group != null)
            .Select(t => t.Group!)
            .Distinct()
            .ToList();
        var anchor = _viewerGroupSelectionAnchor ?? ordered.FirstOrDefault();
        var i1 = anchor != null ? ordered.IndexOf(anchor) : -1;
        var i2 = ordered.IndexOf(toGroup);
        if (i1 < 0 || i2 < 0)
        {
            ToggleViewerTabGroupMultiSelect(toGroup);
            return;
        }
        var lo = Math.Min(i1, i2);
        var hi = Math.Max(i1, i2);
        for (int i = lo; i <= hi; i++)
            ordered[i].IsMultiSelected = true;
    }

    public void SetViewerTabGroupsCollapsed(IReadOnlyList<TabGroup> groups, bool collapsed)
    {
        if (groups.Count == 0) return;
        foreach (var g in groups)
            g.IsCollapsed = collapsed;
        RefreshViewerTabGroupLayout();

        if (collapsed)
        {
            if (SelectedViewerTab != null && !SelectedViewerTab.IsVisibleInStrip)
                SelectedViewerTab = ViewerTabs.FirstOrDefault(t => t.IsVisibleInStrip);
        }
        else if (SelectedViewerTab == null || !SelectedViewerTab.IsVisibleInStrip)
        {
            var first = groups
                .Select(g => ViewerTabs.FirstOrDefault(t => t.GroupId == g.Id))
                .FirstOrDefault(t => t != null);
            if (first != null)
                SelectedViewerTab = first;
        }

        SaveViewerTabsState();
    }

    public void CloseViewerTabGroups(IReadOnlyList<TabGroup> groups)
    {
        foreach (var g in groups.ToList())
            CloseViewerTabGroup(g);
        ClearViewerTabGroupMultiSelection();
    }

    public void UngroupViewerTabGroups(IReadOnlyList<TabGroup> groups)
    {
        foreach (var g in groups.ToList())
            UngroupViewerTabGroup(g);
        ClearViewerTabGroupMultiSelection();
    }

    public int MultiSelectedViewerTabCount => ViewerTabs.Count(t => t.IsMultiSelected);

    public IReadOnlyList<ViewerTab> GetMultiSelectedViewerTabs()
        => ViewerTabs.Where(t => t.IsMultiSelected).ToList();

    public void ToggleViewerTabMultiSelect(ViewerTab tab)
    {
        if (!ViewerTabs.Contains(tab)) return;
        // Include the currently active tab on the first Ctrl+Click so selecting a second tab forms a 2-tab selection intuitively.
        if (MultiSelectedViewerTabCount == 0 && SelectedViewerTab != null && !ReferenceEquals(SelectedViewerTab, tab))
            SelectedViewerTab.IsMultiSelected = true;
        tab.IsMultiSelected = !tab.IsMultiSelected;

        var remaining = ViewerTabs.Where(t => t.IsMultiSelected).ToList();
        if (remaining.Count == 0 || (remaining.Count == 1 && ReferenceEquals(remaining[0], SelectedViewerTab)))
        {
            ClearViewerTabMultiSelection();
            return;
        }
        OnPropertyChanged(nameof(MultiSelectedViewerTabCount));
    }

    public void SelectViewerTabRange(ViewerTab target)
    {
        var toIdx = ViewerTabs.IndexOf(target);
        if (toIdx < 0) return;
        var fromIdx = SelectedViewerTab != null ? ViewerTabs.IndexOf(SelectedViewerTab) : toIdx;
        if (fromIdx < 0) fromIdx = toIdx;
        var lo = Math.Min(fromIdx, toIdx);
        var hi = Math.Max(fromIdx, toIdx);
        for (int i = 0; i < ViewerTabs.Count; i++)
            ViewerTabs[i].IsMultiSelected = i >= lo && i <= hi && ViewerTabs[i].IsVisibleInStrip;
        OnPropertyChanged(nameof(MultiSelectedViewerTabCount));
    }

    public void ClearViewerTabMultiSelection()
    {
        bool changed = false;
        foreach (var t in ViewerTabs)
        {
            if (t.IsMultiSelected)
            {
                t.IsMultiSelected = false;
                changed = true;
            }
        }
        if (changed) OnPropertyChanged(nameof(MultiSelectedViewerTabCount));
    }

    public void RefreshViewerTabGroupLayout()
    {
        if (ViewerTabGroups == null || ViewerTabs == null) return;
        var byId = ViewerTabGroups.ToDictionary(g => g.Id, StringComparer.Ordinal);
        foreach (var g in ViewerTabGroups) g.MemberCount = 0;

        foreach (var tab in ViewerTabs)
        {
            if (!string.IsNullOrWhiteSpace(tab.GroupId) && byId.TryGetValue(tab.GroupId, out var g))
            {
                tab.Group = g;
                g.MemberCount++;
            }
            else
            {
                tab.Group = null;
                tab.GroupId = null;
            }
        }

        // Prune empty groups automatically.
        for (int i = ViewerTabGroups.Count - 1; i >= 0; i--)
        {
            if (ViewerTabGroups[i].MemberCount == 0)
                ViewerTabGroups.RemoveAt(i);
        }

        var seenGroups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tab in ViewerTabs)
        {
            if (tab.Group is { } g)
            {
                tab.IsGroupFirst = seenGroups.Add(g.Id);
                tab.IsHiddenByCollapse = g.IsCollapsed;
            }
            else
            {
                tab.IsGroupFirst = false;
                tab.IsHiddenByCollapse = false;
            }
        }
    }

    /// <summary>
    /// Ensures each given artwork card has a <see cref="ViewerTab"/> ready for <paramref name="targetGroupId"/>:
    /// - If the card only exists as an ungrouped tab, reuses that ungrouped tab.
    /// - Otherwise (not open yet, already in a different group, or <paramref name="allowDuplicateInSameGroup"/> is true),
    ///   creates a fresh <see cref="ViewerTab"/> copy so existing groups keep their tabs untouched.
    /// </summary>
    public List<ViewerTab> EnsureViewerTabsForCards(
        IReadOnlyList<ArtworkCardViewModel> cards,
        IReadOnlyList<ArtworkCardViewModel>? navList = null,
        string source = "Gallery",
        string? targetGroupId = null,
        bool allowDuplicateInSameGroup = true)
    {
        var result = new List<ViewerTab>(cards.Count);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var effectiveNav = navList ?? cards;

        foreach (var card in cards)
        {
            if (card == null || string.IsNullOrWhiteSpace(card.Id) || !seenIds.Add(card.Id))
                continue;

            if (!allowDuplicateInSameGroup && !string.IsNullOrEmpty(targetGroupId))
            {
                var sameGroup = ViewerTabs.FirstOrDefault(
                    t => !t.IsCollage && t.Card?.Id == card.Id && t.GroupId == targetGroupId);
                if (sameGroup != null)
                {
                    result.Add(sameGroup);
                    continue;
                }
            }

            // Existing ungrouped tab -> reuse it cleanly.
            var ungrouped = ViewerTabs.FirstOrDefault(
                t => !t.IsCollage && t.Card?.Id == card.Id && string.IsNullOrEmpty(t.GroupId));
            if (ungrouped != null)
            {
                result.Add(ungrouped);
                continue;
            }

            // Otherwise create a new ViewerTab copy so existing groups stay intact.
            var tab = new ViewerTab(card, effectiveNav, effectiveNav.Count, null, source);
            ViewerTabs.Add(tab);
            result.Add(tab);
        }

        if (result.Count > 0)
            ShowPreview = true;
        return result;
    }

    /// <summary>
    /// Expands <paramref name="group"/> if collapsed and activates <paramref name="tabToOpen"/>
    /// so adding an image to a group opens it immediately.
    /// </summary>
    public void ActivateTabInGroup(ViewerTab tabToOpen, TabGroup group)
    {
        if (group.IsCollapsed)
        {
            group.IsCollapsed = false;
            RefreshViewerTabGroupLayout();
        }
        ShowPreview = true;
        SelectedViewerTab = tabToOpen;
        SaveViewerTabsState();
    }

    public TabGroup CreateViewerTabGroup(ViewerTab tab, string? name = null, string? colorHex = null)
        => CreateViewerTabGroupForTabs([tab], name, colorHex);

    public TabGroup CreateViewerTabGroupForTabs(IReadOnlyList<ViewerTab> tabs, string? name = null, string? colorHex = null)
    {
        var hex = colorHex ?? TabGroup.PickRandomColor(ViewerTabGroups);
        var singleTabName = tabs.Count == 1 ? tabs[0].Header : null;
        var resolvedName = TabGroup.ResolveDefaultName(ViewerTabGroups, name, singleTabName);
        var group = new TabGroup
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = resolvedName,
            ColorHex = hex,
        };
        ViewerTabGroups.Add(group);
        foreach (var tab in tabs)
        {
            if (ViewerTabs.Contains(tab))
                tab.GroupId = group.Id;
        }
        ReorderViewerGroupTogether(group);
        RefreshViewerTabGroupLayout();
        ClearViewerTabMultiSelection();
        SaveViewerTabsState();
        return group;
    }

    /// <summary>Creates independent copies of the given viewer tabs (leaving the originals intact).</summary>
    public List<ViewerTab> DuplicateViewerTabs(IReadOnlyList<ViewerTab> tabs)
    {
        var copies = new List<ViewerTab>(tabs.Count);
        foreach (var src in tabs)
        {
            var copy = new ViewerTab(
                src.Card,
                src.NavList,
                src.TotalCount,
                src.LoadMoreAsync,
                src.Source,
                src.Header,
                src.IsCollage)
            {
                Novel = src.Novel,
                NovelId = src.NovelId,
            };
            if (src.IsCollage)
            {
                foreach (var item in src.CollageItems)
                    copy.CollageItems.Add(item);
            }
            ViewerTabs.Add(copy);
            copies.Add(copy);
        }
        return copies;
    }

    public TabGroup CopyViewerTabsToNewGroup(IReadOnlyList<ViewerTab> tabs, string? name = null, string? colorHex = null)
    {
        var copies = DuplicateViewerTabs(tabs);
        return CreateViewerTabGroupForTabs(copies, name, colorHex);
    }

    public void CopyViewerTabsToGroup(IReadOnlyList<ViewerTab> tabs, TabGroup group)
    {
        if (!ViewerTabGroups.Contains(group)) return;
        var copies = DuplicateViewerTabs(tabs);
        AddViewerTabsToGroup(copies, group);
    }

    public void AddViewerTabToGroup(ViewerTab tab, TabGroup group)
        => AddViewerTabsToGroup([tab], group);

    public void AddViewerTabsToGroup(IReadOnlyList<ViewerTab> tabs, TabGroup group)
    {
        if (!ViewerTabGroups.Contains(group)) return;
        foreach (var tab in tabs)
        {
            if (ViewerTabs.Contains(tab))
                tab.GroupId = group.Id;
        }
        ReorderViewerGroupTogether(group);
        RefreshViewerTabGroupLayout();
        ClearViewerTabMultiSelection();
        SaveViewerTabsState();
    }

    public void RemoveViewerTabFromGroup(ViewerTab tab)
        => RemoveViewerTabsFromGroup([tab]);

    public void RemoveViewerTabsFromGroup(IReadOnlyList<ViewerTab> tabs)
    {
        var removedList = new List<(ViewerTab Tab, string FormerGroupId)>();
        foreach (var tab in tabs)
        {
            if (string.IsNullOrEmpty(tab.GroupId)) continue;
            removedList.Add((tab, tab.GroupId));
            tab.GroupId = null;
        }
        if (removedList.Count == 0)
        {
            ClearViewerTabMultiSelection();
            return;
        }

        // Move removed tabs right after the last remaining member of their former group
        // so removing a middle tab never splits the remaining group into two pieces.
        foreach (var (tab, formerGroupId) in removedList)
        {
            var lastRemainingIdx = -1;
            for (int i = 0; i < ViewerTabs.Count; i++)
                if (ViewerTabs[i].GroupId == formerGroupId)
                    lastRemainingIdx = i;
            var curIdx = ViewerTabs.IndexOf(tab);
            if (lastRemainingIdx >= 0 && curIdx >= 0 && curIdx < lastRemainingIdx)
                ViewerTabs.Move(curIdx, lastRemainingIdx);
        }

        RefreshViewerTabGroupLayout();
        ClearViewerTabMultiSelection();
        SaveViewerTabsState();
    }

    public void ToggleViewerTabGroupCollapse(TabGroup group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        RefreshViewerTabGroupLayout();

        if (group.IsCollapsed)
        {
            if (SelectedViewerTab?.GroupId == group.Id)
                SelectedViewerTab = ViewerTabs.FirstOrDefault(t => t.IsVisibleInStrip);
        }
        else if (SelectedViewerTab == null || !SelectedViewerTab.IsVisibleInStrip)
        {
            var first = ViewerTabs.FirstOrDefault(t => t.GroupId == group.Id);
            if (first != null)
                SelectedViewerTab = first;
        }

        SaveViewerTabsState();
    }

    public void RenameViewerTabGroup(TabGroup group, string? name)
    {
        group.Name = (name ?? string.Empty).Trim();
        RefreshViewerTabGroupLayout();
        SaveViewerTabsState();
    }

    public void RecolorViewerTabGroup(TabGroup group, string colorHex)
    {
        group.ColorHex = colorHex;
        foreach (var t in ViewerTabs.Where(t => t.Group == group))
            t.NotifyGroupBrushChanged();
        SaveViewerTabsState();
    }

    public void UngroupViewerTabGroup(TabGroup group)
    {
        foreach (var t in ViewerTabs.Where(t => t.GroupId == group.Id))
            t.GroupId = null;
        ViewerTabGroups.Remove(group);
        RefreshViewerTabGroupLayout();
        SaveViewerTabsState();
    }

    public void CloseViewerTabGroup(TabGroup group)
    {
        var members = ViewerTabs.Where(t => t.GroupId == group.Id).ToList();
        foreach (var m in members)
            CloseViewerTab(m);
        ViewerTabGroups.Remove(group);
        RefreshViewerTabGroupLayout();
        SaveViewerTabsState();
    }

    private void ReorderViewerGroupTogether(TabGroup group)
    {
        var members = ViewerTabs.Where(t => t.GroupId == group.Id).ToList();
        if (members.Count <= 1) return;
        var firstIdx = ViewerTabs.IndexOf(members[0]);
        if (firstIdx < 0) return;

        var wasRestoring = _restoringTabs;
        _restoringTabs = true;
        try
        {
            var insertAt = firstIdx + 1;
            for (int i = 1; i < members.Count; i++)
            {
                var curIdx = ViewerTabs.IndexOf(members[i]);
                if (curIdx >= 0 && curIdx != insertAt)
                {
                    ViewerTabs.Move(curIdx, curIdx < insertAt ? insertAt - 1 : insertAt);
                    if (curIdx >= insertAt) insertAt++;
                }
                else if (curIdx == insertAt)
                {
                    insertAt++;
                }
            }
        }
        finally
        {
            _restoringTabs = wasRestoring;
        }
    }

    /// <summary>
    /// Collects all unique downloadable artworks from the given viewer tabs (both single-artwork tabs
    /// and collage tabs), skipping local-only library files that don't have a Pixiv artwork ID.
    /// </summary>
    public static List<ArtworkCardViewModel> CollectDownloadableArtworks(IEnumerable<ViewerTab> tabs)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ArtworkCardViewModel>();

        static bool IsDownloadable(ArtworkCardViewModel? card)
            => card != null
               && !string.IsNullOrWhiteSpace(card.Id)
               && !card.Id.StartsWith("local-", StringComparison.OrdinalIgnoreCase);

        foreach (var tab in tabs)
        {
            if (tab.IsCollage)
            {
                foreach (var item in tab.CollageItems)
                {
                    if (IsDownloadable(item) && seen.Add(item.Id))
                        result.Add(item);
                }
            }
            else if (IsDownloadable(tab.Card) && seen.Add(tab.Card!.Id))
            {
                result.Add(tab.Card!);
            }
        }

        return result;
    }

    public int GetDownloadableArtworkCount(TabGroup group)
        => CollectDownloadableArtworks(ViewerTabs.Where(t => t.GroupId == group.Id)).Count;

    /// <summary>Optional test hook to intercept download execution without hitting Pixiv.</summary>
    internal Func<IReadOnlyList<ArtworkCardViewModel>, SettingsOverride?, string?, Task>? ViewerTabDownloadRunner { get; set; }

    /// <summary>
    /// Downloads a list of artwork cards (deduplicating by ID and skipping local-only files).
    /// When <paramref name="folderName"/> is provided, files are saved under a sanitized subfolder
    /// of the effective DownloadRoot.
    /// </summary>
    public async Task<int> DownloadArtworkCardsAsync(
        IEnumerable<ArtworkCardViewModel> rawCards,
        string? folderName = null,
        string? jobName = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var cards = new List<ArtworkCardViewModel>();
        foreach (var card in rawCards)
        {
            if (card == null || string.IsNullOrEmpty(card.Id)) continue;
            if (card.Id.StartsWith("local-", StringComparison.OrdinalIgnoreCase)) continue;
            if (seen.Add(card.Id)) cards.Add(card);
        }

        if (cards.Count == 0)
        {
            StatusMessage = "No downloadable artworks selected.";
            return 0;
        }

        SettingsOverride? acctOverride = null;
        string effectiveJobName = jobName ?? $"{cards.Count} artwork(s)";

        if (!string.IsNullOrWhiteSpace(folderName))
        {
            var baseRoot = _accountService?.GetEffectiveDownloadRoot() ?? _settingsService.Current.DownloadRoot;
            var safeName = SanitizeCollageFolderName(folderName);
            var folder = Path.Combine(baseRoot, safeName);
            Directory.CreateDirectory(folder);

            acctOverride = BuildAccountSettingsOverride() ?? new SettingsOverride();
            acctOverride.UseGlobalSettings = false;
            acctOverride.DownloadRoot = folder;
            if (string.IsNullOrWhiteSpace(jobName))
                effectiveJobName = safeName;
        }

        if (ViewerTabDownloadRunner != null)
            await ViewerTabDownloadRunner(cards, acctOverride, effectiveJobName);
        else
            await DownloadCoreAsync(cards, acctOverride, jobName: effectiveJobName);
        return cards.Count;
    }

    /// <summary>
    /// Downloads all downloadable artworks from one or more viewer tabs.
    /// When <paramref name="folderName"/> is provided, files are saved under a sanitized subfolder
    /// of the effective DownloadRoot (creating or reusing that named folder cleanly).
    /// </summary>
    public Task<int> DownloadViewerTabsAsync(
        IReadOnlyList<ViewerTab> tabs,
        string? folderName = null,
        string? jobName = null)
    {
        var cards = CollectDownloadableArtworks(tabs);
        if (cards.Count == 0)
        {
            StatusMessage = "No downloadable artworks in the selected tab(s).";
            return Task.FromResult(0);
        }

        string effectiveJobName = jobName ?? (tabs.Count == 1 ? tabs[0].Header : $"{tabs.Count} viewer tabs");
        return DownloadArtworkCardsAsync(cards, folderName, effectiveJobName);
    }

    /// <summary>
    /// Downloads all artworks in a named/colored viewer tab group.
    /// When <paramref name="intoGroupFolder"/> is true, saves into a subfolder named after the group.
    /// </summary>
    public Task<int> DownloadViewerTabGroupAsync(TabGroup group, bool intoGroupFolder = true)
    {
        var members = ViewerTabs.Where(t => t.GroupId == group.Id).ToList();
        var label = string.IsNullOrWhiteSpace(group.Name) ? group.DisplayName : group.Name;
        return DownloadViewerTabsAsync(members, folderName: intoGroupFolder ? label : null, jobName: $"Tab group \"{label}\"");
    }

    /// <summary>
    /// Moves an entire tab group (all of its member tabs together as one contiguous block)
    /// to the slot of <paramref name="targetIndex"/> without splitting any other group in half.
    /// </summary>
    public void MoveViewerTabGroup(TabGroup group, int targetIndex, bool save = true)
    {
        if (targetIndex < 0 || targetIndex >= ViewerTabs.Count) return;
        var members = ViewerTabs.Where(t => t.GroupId == group.Id).ToList();
        if (members.Count == 0) return;

        var firstMemberIdx = ViewerTabs.IndexOf(members[0]);
        var lastMemberIdx = ViewerTabs.IndexOf(members[^1]);
        if (targetIndex >= firstMemberIdx && targetIndex <= lastMemberIdx) return;

        // Snap targetIndex past any other group so we never drop inside the middle of another group.
        var targetTab = ViewerTabs[targetIndex];
        var movingRight = targetIndex > lastMemberIdx;
        if (!string.IsNullOrEmpty(targetTab.GroupId) && targetTab.GroupId != group.Id)
        {
            var otherGroupId = targetTab.GroupId;
            if (movingRight)
            {
                while (targetIndex + 1 < ViewerTabs.Count && ViewerTabs[targetIndex + 1].GroupId == otherGroupId)
                    targetIndex++;
            }
            else
            {
                while (targetIndex - 1 >= 0 && ViewerTabs[targetIndex - 1].GroupId == otherGroupId)
                    targetIndex--;
            }
        }

        // Rebuild order cleanly: remove members, then insert at the adjusted index.
        var remaining = ViewerTabs.Where(t => t.GroupId != group.Id).ToList();
        var anchor = ViewerTabs[targetIndex];
        var insertAt = remaining.IndexOf(anchor);
        if (insertAt < 0) return;
        if (movingRight) insertAt++;

        var wasRestoring = _restoringTabs;
        _restoringTabs = true;
        try
        {
            var desired = new List<ViewerTab>(ViewerTabs.Count);
            desired.AddRange(remaining.Take(insertAt));
            desired.AddRange(members);
            desired.AddRange(remaining.Skip(insertAt));

            for (int i = 0; i < desired.Count; i++)
            {
                var cur = ViewerTabs.IndexOf(desired[i]);
                if (cur >= 0 && cur != i)
                    ViewerTabs.Move(cur, i);
            }
        }
        finally
        {
            _restoringTabs = wasRestoring;
        }

        RefreshViewerTabGroupLayout();
        if (save) SaveViewerTabsState();
    }

    /// <summary>
    /// Moves a single viewer tab to <paramref name="targetIndex"/>, skipping cleanly over collapsed groups
    /// and immediately syncing group membership and pill layout.
    /// </summary>
    public void MoveViewerTab(ViewerTab tab, int targetIndex, bool save = true)
    {
        var fromIndex = ViewerTabs.IndexOf(tab);
        if (fromIndex < 0 || targetIndex < 0 || targetIndex >= ViewerTabs.Count || fromIndex == targetIndex)
            return;

        var movingRight = targetIndex > fromIndex;
        var targetTab = ViewerTabs[targetIndex];
        if (targetTab.Group is { IsCollapsed: true } collapsedGroup && targetTab.GroupId != tab.GroupId)
        {
            if (movingRight)
            {
                while (targetIndex + 1 < ViewerTabs.Count && ViewerTabs[targetIndex + 1].GroupId == collapsedGroup.Id)
                    targetIndex++;
            }
            else
            {
                while (targetIndex - 1 >= 0 && ViewerTabs[targetIndex - 1].GroupId == collapsedGroup.Id)
                    targetIndex--;
            }
        }
        if (fromIndex == targetIndex) return;

        ViewerTabs.Move(fromIndex, targetIndex);
        SyncDraggedTabGroupMembership(tab, save);
    }

    /// <summary>
    /// Chrome-style group membership update after dragging a single tab:
    /// dropping between two members of an expanded group joins that group; dragging away from all
    /// members of a multi-tab group detaches it (single-tab groups stay intact).
    /// </summary>
    public void SyncDraggedTabGroupMembership(ViewerTab tab, bool save = true)
    {
        var idx = ViewerTabs.IndexOf(tab);
        if (idx < 0) return;

        var prevTab = idx > 0 ? ViewerTabs[idx - 1] : null;
        var nextTab = idx < ViewerTabs.Count - 1 ? ViewerTabs[idx + 1] : null;
        var prevGroupId = prevTab?.Group is { IsCollapsed: false } ? prevTab.GroupId : null;
        var nextGroupId = nextTab?.Group is { IsCollapsed: false } ? nextTab.GroupId : null;

        if (!string.IsNullOrEmpty(prevGroupId) && prevGroupId == nextGroupId)
        {
            // Dropped squarely inside an expanded group -> join that group.
            tab.GroupId = prevGroupId;
        }
        else if (!string.IsNullOrEmpty(tab.GroupId)
                 && prevTab?.GroupId != tab.GroupId
                 && nextTab?.GroupId != tab.GroupId
                 && ViewerTabs.Any(t => !ReferenceEquals(t, tab) && t.GroupId == tab.GroupId))
        {
            // Dragged completely outside its old multi-tab group -> detach from group.
            tab.GroupId = null;
        }

        RefreshViewerTabGroupLayout();
        if (save) SaveViewerTabsState();
    }

    /// <summary>
    /// Downloads selected tabs across multiple groups, saving each group's selected images
    /// into that group's named subfolder (and any ungrouped selected images into the default root).
    /// </summary>
    public async Task<int> DownloadViewerTabsByGroupFolderAsync(IReadOnlyList<ViewerTab> tabs)
    {
        if (tabs.Count == 0) return 0;

        int total = 0;
        var grouped = tabs
            .GroupBy(t => t.Group?.Id ?? string.Empty)
            .ToList();

        foreach (var bucket in grouped)
        {
            var bucketTabs = bucket.ToList();
            if (string.IsNullOrEmpty(bucket.Key))
            {
                total += await DownloadViewerTabsAsync(bucketTabs, folderName: null, jobName: $"Selected tabs ({bucketTabs.Count})");
            }
            else
            {
                var group = bucketTabs[0].Group;
                var label = group != null && !string.IsNullOrWhiteSpace(group.Name) ? group.Name : group?.DisplayName ?? "Group";
                total += await DownloadViewerTabsAsync(bucketTabs, folderName: label, jobName: label);
            }
        }
        return total;
    }

    /// <summary>
    /// Downloads artworks from multiple selected tab groups — either each group into its own
    /// named folder, or combined into a single deduplicated batch download.
    /// </summary>
    public async Task<int> DownloadMultipleViewerTabGroupsAsync(
        IReadOnlyList<TabGroup> groups,
        bool separateFoldersPerGroup = true)
    {
        if (groups.Count == 0) return 0;

        if (!separateFoldersPerGroup)
        {
            var groupIds = groups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
            var members = ViewerTabs.Where(t => t.GroupId != null && groupIds.Contains(t.GroupId)).ToList();
            return await DownloadViewerTabsAsync(members, folderName: null, jobName: $"{groups.Count} tab groups");
        }

        int totalQueued = 0;
        foreach (var g in groups)
            totalQueued += await DownloadViewerTabGroupAsync(g, intoGroupFolder: true);
        return totalQueued;
    }
}
