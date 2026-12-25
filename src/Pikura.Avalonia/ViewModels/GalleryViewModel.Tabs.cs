using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Pikura.Avalonia.Localization;
using Pikura.Core.Settings;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace Pikura.Avalonia.ViewModels;

/// <summary>One artist gallery open in a Gallery tab, with the view state it had when last shown.</summary>
public partial class GalleryArtistTab : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    [NotifyPropertyChangedFor(nameof(IsBlank))]
    private string? _userId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    [NotifyPropertyChangedFor(nameof(Initial))]
    private string? _name;

    /// <summary>Shared with the artist's sidebar card, so it costs no extra memory.</summary>
    [ObservableProperty] private Bitmap? _avatar;

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isMultiSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroup))]
    [NotifyPropertyChangedFor(nameof(GroupBrush))]
    private TabGroup? _group;

    [ObservableProperty] private bool _isGroupFirst;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisibleInStrip))]
    private bool _isHiddenByCollapse;

    public string? GroupId { get; set; }
    public bool HasGroup => Group != null;
    public global::Avalonia.Media.IBrush? GroupBrush => Group?.Brush;
    public bool IsVisibleInStrip => !IsHiddenByCollapse;
    internal void NotifyGroupBrushChanged() => OnPropertyChanged(nameof(GroupBrush));

    public string Header => !string.IsNullOrWhiteSpace(Name) ? Name!
        : UserId ?? LocalizationService.Instance["Gallery_NewArtistTab"];
    public string Initial => string.IsNullOrEmpty(Name) ? "+" : Name[0].ToString().ToUpperInvariant();
    public bool IsBlank => UserId == null;

    internal DateTime HiddenAt { get; set; } = DateTime.MaxValue;
    internal bool ThumbnailsReleased { get; set; }

    public string TagInclude { get; set; } = string.Empty;
    public string TagExclude { get; set; } = string.Empty;
    public DateTime? DateFrom { get; set; }
    public DateTime? DateTo { get; set; }
    public ArtworkSortMode SortMode { get; set; } = ArtworkSortMode.Default;
    public int Page { get; set; } = 1;
    public string? AnchorArtworkId { get; set; }
    public double AnchorTop { get; set; } = 8;

    public static GalleryArtistTab FromEntry(GalleryTabEntry e) => new()
    {
        UserId = string.IsNullOrWhiteSpace(e.UserId) ? null : e.UserId,
        Name = e.Name,
        GroupId = string.IsNullOrWhiteSpace(e.GroupId) ? null : e.GroupId,
        TagInclude = e.TagInclude ?? string.Empty,
        TagExclude = e.TagExclude ?? string.Empty,
        DateFrom = e.DateFrom,
        DateTo = e.DateTo,
        SortMode = Enum.TryParse<ArtworkSortMode>(e.SortMode, out var m) ? m : ArtworkSortMode.Default,
        Page = Math.Max(1, e.Page),
        AnchorArtworkId = e.AnchorArtworkId,
        AnchorTop = double.IsFinite(e.AnchorTop) ? e.AnchorTop : 8,
    };

    public GalleryTabEntry ToEntry() => new()
    {
        UserId = UserId,
        Name = Name,
        GroupId = Group?.Id ?? GroupId,
        TagInclude = TagInclude,
        TagExclude = TagExclude,
        DateFrom = DateFrom,
        DateTo = DateTo,
        SortMode = SortMode.ToString(),
        Page = Page,
        AnchorArtworkId = AnchorArtworkId,
        AnchorTop = AnchorTop,
    };
}

public partial class GalleryViewModel
{
    public const int MaxArtistTabs = 50;

    public ObservableCollection<GalleryArtistTab> ArtistTabs { get; } = [];
    public ObservableCollection<TabGroup> ArtistTabGroups { get; } = [];
    private TabGroup? _artistGroupSelectionAnchor;
    private GalleryArtistTab? _artistTabSelectionAnchor;

    public List<GalleryArtistTab> GetMultiSelectedArtistTabs()
        => ArtistTabs.Where(t => t.IsMultiSelected).ToList();

    public void ClearArtistTabMultiSelection()
    {
        foreach (var t in ArtistTabs)
            t.IsMultiSelected = false;
        _artistTabSelectionAnchor = null;
    }

    public void ToggleArtistTabMultiSelect(GalleryArtistTab tab)
    {
        if (!ArtistTabs.Contains(tab)) return;
        if (!ArtistTabs.Any(t => t.IsMultiSelected) && SelectedArtistTab != null && !ReferenceEquals(SelectedArtistTab, tab))
            SelectedArtistTab.IsMultiSelected = true;
        tab.IsMultiSelected = !tab.IsMultiSelected;

        var remaining = ArtistTabs.Where(t => t.IsMultiSelected).ToList();
        if (remaining.Count == 0 || (remaining.Count == 1 && ReferenceEquals(remaining[0], SelectedArtistTab)))
        {
            ClearArtistTabMultiSelection();
            return;
        }
        _artistTabSelectionAnchor = tab.IsMultiSelected ? tab : remaining[^1];
    }

    public void SelectArtistTabRange(GalleryArtistTab toTab)
    {
        var anchor = _artistTabSelectionAnchor ?? SelectedArtistTab ?? ArtistTabs.FirstOrDefault();
        var i1 = anchor != null ? ArtistTabs.IndexOf(anchor) : -1;
        var i2 = ArtistTabs.IndexOf(toTab);
        if (i1 < 0 || i2 < 0)
        {
            ToggleArtistTabMultiSelect(toTab);
            return;
        }
        var lo = Math.Min(i1, i2);
        var hi = Math.Max(i1, i2);
        for (int i = 0; i < ArtistTabs.Count; i++)
            ArtistTabs[i].IsMultiSelected = i >= lo && i <= hi && ArtistTabs[i].IsVisibleInStrip;
    }

    public List<GalleryArtistTab> DuplicateArtistTabs(IReadOnlyList<GalleryArtistTab> tabs)
    {
        var copies = new List<GalleryArtistTab>(tabs.Count);
        foreach (var src in tabs)
        {
            if (ArtistTabs.Count >= MaxArtistTabs) break;
            var copy = GalleryArtistTab.FromEntry(src.ToEntry());
            copy.Avatar = src.Avatar;
            copy.GroupId = null;
            copy.Group = null;
            ArtistTabs.Add(copy);
            copies.Add(copy);
        }
        OnPropertyChanged(nameof(CanAddArtistTab));
        OnPropertyChanged(nameof(AddArtistTabTip));
        return copies;
    }

    public void AddArtistTabsToGroup(IReadOnlyList<GalleryArtistTab> tabs, TabGroup group)
    {
        if (!ArtistTabGroups.Contains(group)) return;
        foreach (var t in tabs)
        {
            if (!ArtistTabs.Contains(t)) continue;
            t.GroupId = group.Id;
            t.Group = group;
            var lastMemberIdx = -1;
            for (int i = 0; i < ArtistTabs.Count; i++)
                if (!ReferenceEquals(ArtistTabs[i], t) && ArtistTabs[i].GroupId == group.Id)
                    lastMemberIdx = i;
            var curIdx = ArtistTabs.IndexOf(t);
            if (lastMemberIdx >= 0 && curIdx >= 0 && curIdx != lastMemberIdx + 1)
            {
                var target = curIdx < lastMemberIdx ? lastMemberIdx : lastMemberIdx + 1;
                ArtistTabs.Move(curIdx, target);
            }
        }
        RefreshArtistTabGroupLayout();
        ClearArtistTabMultiSelection();
        SaveArtistTabs();
    }

    public void CopyArtistTabsToGroup(IReadOnlyList<GalleryArtistTab> tabs, TabGroup group)
    {
        if (!ArtistTabGroups.Contains(group)) return;
        var copies = DuplicateArtistTabs(tabs);
        if (copies.Count > 0) AddArtistTabsToGroup(copies, group);
        else ClearArtistTabMultiSelection();
    }

    public TabGroup? CopyArtistTabsToNewGroup(IReadOnlyList<GalleryArtistTab> tabs, string? name = null, string? colorHex = null)
    {
        var copies = DuplicateArtistTabs(tabs);
        if (copies.Count == 0)
        {
            ClearArtistTabMultiSelection();
            return null;
        }
        return CreateArtistTabGroupForTabs(copies, name, colorHex);
    }

    public void RemoveArtistTabsFromGroup(IReadOnlyList<GalleryArtistTab> tabs)
    {
        var removedList = new List<(GalleryArtistTab Tab, string FormerGroupId)>();
        foreach (var t in tabs)
        {
            if (string.IsNullOrEmpty(t.GroupId)) continue;
            removedList.Add((t, t.GroupId));
            t.GroupId = null;
            t.Group = null;
        }

        // Move removed tabs right after the last remaining member of their former group
        // so removing a middle tab never splits the remaining group into two pieces.
        foreach (var (tab, formerGroupId) in removedList)
        {
            var lastRemainingIdx = -1;
            for (int i = 0; i < ArtistTabs.Count; i++)
                if (ArtistTabs[i].GroupId == formerGroupId)
                    lastRemainingIdx = i;
            var curIdx = ArtistTabs.IndexOf(tab);
            if (lastRemainingIdx >= 0 && curIdx >= 0 && curIdx < lastRemainingIdx)
                ArtistTabs.Move(curIdx, lastRemainingIdx);
        }

        RefreshArtistTabGroupLayout();
        ClearArtistTabMultiSelection();
        SaveArtistTabs();
    }

    public void CloseSelectedArtistTabs(IReadOnlyList<GalleryArtistTab> tabs)
    {
        if (tabs.Count == 0) return;
        CloseArtistTabs(tabs.ToList(), tabs[0]);
        ClearArtistTabMultiSelection();
    }

    public enum ArtistGroupDownloadMode
    {
        LoadedOnly,
        AllArtworks,
        PerArtistCap,
        GlobalCap
    }

    public sealed record ArtistGroupDownloadOptions(
        ArtistGroupDownloadMode Mode,
        int CapCount = 20,
        bool SingleBatchJob = true,
        bool IntoGroupFolder = true);

    /// <summary>
    /// Selects artwork IDs per artist according to <paramref name="mode"/> and <paramref name="capCount"/>.
    /// For <see cref="ArtistGroupDownloadMode.GlobalCap"/>, distributes slots round-robin across artists so
    /// every artist in the group is represented fairly.
    /// </summary>
    public static List<(string ArtistId, List<string> ArtworkIds)> SelectArtistGroupArtworkIds(
        IReadOnlyList<(string ArtistId, IReadOnlyList<string> ArtworkIds)> artistLists,
        ArtistGroupDownloadMode mode,
        int capCount)
    {
        var cap = Math.Max(1, capCount);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(string ArtistId, List<string> ArtworkIds)>();

        if (mode == ArtistGroupDownloadMode.GlobalCap)
        {
            var buckets = artistLists.Select(a => (a.ArtistId, List: new List<string>())).ToList();
            int remaining = cap;
            int round = 0;
            bool anyLeft = true;
            while (remaining > 0 && anyLeft)
            {
                anyLeft = false;
                for (int i = 0; i < artistLists.Count && remaining > 0; i++)
                {
                    var ids = artistLists[i].ArtworkIds;
                    if (round < ids.Count)
                    {
                        anyLeft = true;
                        var id = ids[round];
                        if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                        {
                            buckets[i].List.Add(id);
                            remaining--;
                        }
                    }
                }
                round++;
            }
            return buckets.Where(b => b.List.Count > 0).ToList();
        }

        foreach (var (artistId, ids) in artistLists)
        {
            var picked = new List<string>();
            foreach (var id in ids)
            {
                if (string.IsNullOrWhiteSpace(id) || !seen.Add(id)) continue;
                picked.Add(id);
                if (mode == ArtistGroupDownloadMode.PerArtistCap && picked.Count >= cap)
                    break;
            }
            if (picked.Count > 0)
                result.Add((artistId, picked));
        }
        return result;
    }

    public (int ArtistCount, int LoadedCount) GetArtistGroupDownloadStats(IReadOnlyList<TabGroup> groups)
    {
        var seenArtists = new HashSet<string>(StringComparer.Ordinal);
        var seenArtworks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in groups)
        {
            foreach (var tab in ArtistTabs.Where(t => t.GroupId == g.Id && !string.IsNullOrWhiteSpace(t.UserId)))
            {
                if (!seenArtists.Add(tab.UserId!)) continue;
                if (_artworkCache.TryGetValue(tab.UserId!, out var cached))
                {
                    foreach (var c in cached.Cards)
                        if (!string.IsNullOrWhiteSpace(c.Id) && !c.Id.StartsWith("local-", StringComparison.Ordinal))
                            seenArtworks.Add(c.Id);
                }
            }
        }
        return (seenArtists.Count, seenArtworks.Count);
    }

    public async Task DownloadArtistTabGroupsAsync(IReadOnlyList<TabGroup> groups, ArtistGroupDownloadOptions options)
    {
        if (groups.Count == 0) return;

        foreach (var group in groups.ToList())
        {
            var artistTabs = ArtistTabs
                .Where(t => t.GroupId == group.Id && !string.IsNullOrWhiteSpace(t.UserId))
                .GroupBy(t => t.UserId!, StringComparer.Ordinal)
                .Select(grp => grp.First())
                .ToList();
            if (artistTabs.Count == 0) continue;

            string? folderName = options.IntoGroupFolder ? group.DisplayName : null;

            if (options.Mode == ArtistGroupDownloadMode.LoadedOnly)
            {
                var perArtistCards = new List<(string Name, List<ArtworkCardViewModel> Cards)>();
                foreach (var tab in artistTabs)
                {
                    if (_artworkCache.TryGetValue(tab.UserId!, out var cached) && cached.Cards.Count > 0)
                    {
                        var valid = cached.Cards.Where(c => !string.IsNullOrWhiteSpace(c.Id) && !c.Id.StartsWith("local-", StringComparison.Ordinal)).ToList();
                        if (valid.Count > 0) perArtistCards.Add((tab.Header, valid));
                    }
                }
                if (perArtistCards.Count == 0) continue;

                if (options.SingleBatchJob)
                {
                    var all = perArtistCards.SelectMany(x => x.Cards)
                        .GroupBy(c => c.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
                    await DownloadArtworkCardsAsync(all, folderName, jobName: $"Artist group \"{group.DisplayName}\" ({all.Count} loaded)");
                }
                else
                {
                    foreach (var (name, cards) in perArtistCards)
                        await DownloadArtworkCardsAsync(cards, folderName, jobName: $"{group.DisplayName} · {name} ({cards.Count} loaded)");
                }
                continue;
            }

            // AllArtworks / PerArtistCap / GlobalCap: use cached IDs when available, otherwise fetch full profile IDs
            var idLists = new List<(string ArtistId, IReadOnlyList<string> ArtworkIds)>();
            var artistNames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var tab in artistTabs)
            {
                var uid = tab.UserId!;
                artistNames[uid] = tab.Header;
                if (_artworkCache.TryGetValue(uid, out var cached) && cached.AllIds.Count > 0)
                {
                    idLists.Add((uid, cached.AllIds));
                    continue;
                }
                try
                {
                    var profile = await _pixivClient.GetUserProfileAllAsync(uid);
                    var ids = profile.AllArtworkIds().Distinct(StringComparer.Ordinal).ToList();
                    if (ids.Count > 0) idLists.Add((uid, ids));
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Failed profile fetch for artist {Artist}", tab.Header);
                }
            }

            var selectedIds = SelectArtistGroupArtworkIds(idLists, options.Mode, options.CapCount);
            if (selectedIds.Count == 0) continue;

            var fetchedByArtist = new List<(string Name, List<ArtworkCardViewModel> Cards)>();
            const int batchSize = 48;
            foreach (var (uid, ids) in selectedIds)
            {
                var name = artistNames.GetValueOrDefault(uid, uid);
                var cards = new List<ArtworkCardViewModel>(ids.Count);
                for (int i = 0; i < ids.Count; i += batchSize)
                {
                    var batch = ids.Skip(i).Take(batchSize).ToList();
                    SetStatus("Gallery_Status_LoadingMeta", name, Math.Min(i + batchSize, ids.Count), ids.Count);
                    try
                    {
                        var meta = await _pixivClient.GetArtworksMetadataAsync(uid, batch, isFirstPage: i == 0);
                        foreach (var id in batch)
                            if (meta.TryGetValue(id, out var preview))
                                cards.Add(new ArtworkCardViewModel(preview));
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWarning(ex, "Failed metadata batch for artist {Artist}", name);
                    }
                    await Task.Yield();
                }
                if (cards.Count > 0) fetchedByArtist.Add((name, cards));
            }

            if (fetchedByArtist.Count == 0) continue;

            if (options.SingleBatchJob)
            {
                var all = fetchedByArtist.SelectMany(x => x.Cards)
                    .GroupBy(c => c.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
                await DownloadArtworkCardsAsync(all, folderName, jobName: $"Artist group \"{group.DisplayName}\" ({all.Count})");
            }
            else
            {
                foreach (var (name, cards) in fetchedByArtist)
                    await DownloadArtworkCardsAsync(cards, folderName, jobName: $"{group.DisplayName} · {name} ({cards.Count})");
            }
        }
    }

    public List<TabGroup> GetMultiSelectedArtistTabGroups()
        => ArtistTabGroups.Where(g => g.IsMultiSelected).ToList();

    public void ClearArtistTabGroupMultiSelection()
    {
        foreach (var g in ArtistTabGroups)
            g.IsMultiSelected = false;
        _artistGroupSelectionAnchor = null;
    }

    public void ToggleArtistTabGroupMultiSelect(TabGroup group)
    {
        group.IsMultiSelected = !group.IsMultiSelected;
        _artistGroupSelectionAnchor = group;
    }

    public void SelectArtistTabGroupRange(TabGroup toGroup)
    {
        var ordered = ArtistTabs
            .Where(t => t.Group != null)
            .Select(t => t.Group!)
            .Distinct()
            .ToList();
        var anchor = _artistGroupSelectionAnchor ?? ordered.FirstOrDefault();
        var i1 = anchor != null ? ordered.IndexOf(anchor) : -1;
        var i2 = ordered.IndexOf(toGroup);
        if (i1 < 0 || i2 < 0)
        {
            ToggleArtistTabGroupMultiSelect(toGroup);
            return;
        }
        var lo = Math.Min(i1, i2);
        var hi = Math.Max(i1, i2);
        for (int i = lo; i <= hi; i++)
            ordered[i].IsMultiSelected = true;
    }

    public void SetArtistTabGroupsCollapsed(IReadOnlyList<TabGroup> groups, bool collapsed)
    {
        if (groups.Count == 0) return;
        foreach (var g in groups)
            g.IsCollapsed = collapsed;
        RefreshArtistTabGroupLayout();
        SaveArtistTabs();
    }

    public void UngroupArtistTabGroups(IReadOnlyList<TabGroup> groups)
    {
        foreach (var g in groups.ToList())
            UngroupArtistTabGroup(g);
        ClearArtistTabGroupMultiSelection();
    }

    public void CloseArtistTabGroups(IReadOnlyList<TabGroup> groups)
    {
        foreach (var g in groups.ToList())
            CloseArtistTabGroup(g);
        ClearArtistTabGroupMultiSelection();
    }

    public TabGroup CreateArtistTabGroupForTabs(IReadOnlyList<GalleryArtistTab> tabs, string? name = null, string? colorHex = null)
    {
        var color = colorHex ?? TabGroup.PickRandomColor(ArtistTabGroups);
        var singleName = tabs.Count == 1 ? tabs[0].Header : null;
        var group = new TabGroup
        {
            Name = TabGroup.ResolveDefaultName(ArtistTabGroups, name, singleName),
            ColorHex = color,
        };
        ArtistTabGroups.Add(group);
        AddArtistTabsToGroup(tabs, group);
        return group;
    }
    [ObservableProperty] private GalleryArtistTab? _selectedArtistTab;

    public bool ShowArtistTabs => ArtistTabs.Count > 0;
    public bool CanAddArtistTab => ArtistTabs.Count < MaxArtistTabs;
    public string AddArtistTabTip => CanAddArtistTab
        ? LocalizationService.Instance["Gallery_NewArtistTabTip"]
        : string.Format(LocalizationService.Instance["Gallery_ArtistTabLimit"], MaxArtistTabs);

    private bool _artistTabsRestored;
    // Bumped on every tab switch so an artist lookup started in the previous tab can't land in this one.
    private int _artistTabNavigation;
    private static readonly TimeSpan ReleaseHiddenTabThumbnailsAfter = TimeSpan.FromMinutes(15);
    private DispatcherTimer? _tabReleaseTimer;

    private void InitArtistTabs()
    {
        var settings = _settingsService?.Current;
        if (settings != null)
        {
            foreach (var g in settings.GalleryTabGroups)
            {
                if (!string.IsNullOrWhiteSpace(g.Id))
                    ArtistTabGroups.Add(new TabGroup { Id = g.Id, Name = g.Name, ColorHex = g.ColorHex, IsCollapsed = g.IsCollapsed });
            }
            foreach (var entry in settings.GalleryTabs.Take(MaxArtistTabs))
                ArtistTabs.Add(GalleryArtistTab.FromEntry(entry));
        }
        if (ArtistTabs.Count == 0) ArtistTabs.Add(new GalleryArtistTab { SortMode = SortMode });
        RefreshArtistTabGroupLayout();

        var index = Math.Clamp(settings?.SelectedGalleryTab ?? 0, 0, ArtistTabs.Count - 1);
        // Set the backing field so startup doesn't load the tab before followed artists are known.
#pragma warning disable MVVMTK0034
        _selectedArtistTab = ArtistTabs[index];
#pragma warning restore MVVMTK0034
        ArtistTabs[index].IsSelected = true;
        ArtistTabs.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(ShowArtistTabs));
            OnPropertyChanged(nameof(CanAddArtistTab));
            OnPropertyChanged(nameof(AddArtistTabTip));
        };
        _tabReleaseTimer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => ReleaseHiddenTabThumbnails());
        _tabReleaseTimer.Start();
    }

    /// <summary>Drops thumbnails of artists whose tab has been hidden for a while. They reload when the tab is shown.</summary>
    internal void ReleaseHiddenTabThumbnails()
    {
        var cutoff = DateTime.UtcNow - ReleaseHiddenTabThumbnailsAfter;
        HashSet<ArtworkCardViewModel>? inUse = null;
        foreach (var tab in ArtistTabs)
        {
            if (tab.IsSelected || tab.ThumbnailsReleased || tab.HiddenAt > cutoff || tab.UserId is not { } id) continue;
            if (id == SelectedArtist?.UserId || !_artworkCache.TryGetValue(id, out var cached)) continue;
            inUse ??= ViewerTabs.SelectMany(t => t.Card is { } c ? t.NavList.Append(c) : t.NavList)
                .Append(InlineViewerCard).OfType<ArtworkCardViewModel>().ToHashSet();
            foreach (var card in cached.Cards)
                if (!inUse.Contains(card)) card.Thumbnail = null;
            tab.ThumbnailsReleased = true;
        }
    }

    /// <summary>Ctrl+Tab / Ctrl+Shift+Tab: moves to the next or previous Gallery tab, wrapping around.</summary>
    public void SelectAdjacentArtistTab(int delta)
    {
        if (ArtistTabs.Count < 2) return;
        var index = SelectedArtistTab is { } current ? ArtistTabs.IndexOf(current) : 0;
        SelectedArtistTab = ArtistTabs[((index + delta) % ArtistTabs.Count + ArtistTabs.Count) % ArtistTabs.Count];
    }

    internal bool IsArtistTabOpen(string userId) => ArtistTabs.Any(t => t.UserId == userId);

    partial void OnArtistsLoadedChanged(bool value)
    {
        if (!value || _artistTabsRestored) return;
        _artistTabsRestored = true;
        var named = false;
        foreach (var tab in ArtistTabs.Where(t => t.UserId != null && string.IsNullOrWhiteSpace(t.Name)))
            if (Artists.FirstOrDefault(a => a.UserId == tab.UserId) is { } artist) { tab.Name = artist.Name; named = true; }
        foreach (var tab in ArtistTabs.Where(t => t.UserId != null && t.Avatar == null))
            if (Artists.FirstOrDefault(a => a.UserId == tab.UserId) is { } artist) BindTabAvatar(tab, artist);
        if (named) SaveArtistTabs();
        // The selected tab is always on screen, so it reopens its artist instead of showing an empty gallery.
        if (SelectedArtist == null && SelectedArtistTab is { UserId: not null } selected)
            _ = ActivateArtistTabAsync(selected);
    }

    partial void OnSelectedArtistTabChanged(GalleryArtistTab? oldValue, GalleryArtistTab? newValue)
    {
        _artistTabNavigation++;
        if (oldValue != null)
        {
            oldValue.IsSelected = false;
            oldValue.HiddenAt = DateTime.UtcNow;
            if (ArtistTabs.Contains(oldValue)) CaptureArtistTab(oldValue, includeScroll: true);
        }
        if (newValue == null) return;
        newValue.IsSelected = true;
        newValue.HiddenAt = DateTime.MaxValue;
        newValue.ThumbnailsReleased = false;
        RefreshArtistTabGroupLayout();
        _ = ActivateArtistTabAsync(newValue);
        SaveArtistTabs();
    }

    private void CaptureArtistTab(GalleryArtistTab tab, bool includeScroll)
    {
        tab.TagInclude = TagIncludeFilter;
        tab.TagExclude = TagExcludeFilter;
        tab.DateFrom = DateFrom;
        tab.DateTo = DateTo;
        tab.SortMode = SortMode;
        if (SelectedArtist?.UserId != tab.UserId) return;
        tab.Page = CurrentPage;
        if (includeScroll && ScrollAnchor.CaptureWithOffset() is (ArtworkCardViewModel top, var y))
        {
            tab.AnchorArtworkId = top.Id;
            tab.AnchorTop = y;
        }
    }

    private void SyncArtistTab(ArtistCardViewModel artist)
    {
        if (SelectedArtistTab is not { } tab) return;
        // Picking an artist who already has another tab switches to that tab instead of duplicating it.
        if (tab.UserId != artist.UserId && ArtistTabs.FirstOrDefault(t => t.UserId == artist.UserId) is { } open)
        {
            SelectedArtistTab = open;
            return;
        }
        if (tab.UserId != artist.UserId)
        {
            tab.UserId = artist.UserId;
            tab.AnchorArtworkId = null;
            tab.AnchorTop = 8;
            tab.Page = 1;
        }
        tab.Name = artist.Name;
        BindTabAvatar(tab, artist);
        SaveArtistTabs();
    }

    // Followed artists' avatars load in the background, so pick the bitmap up when it arrives.
    private static void BindTabAvatar(GalleryArtistTab tab, ArtistCardViewModel artist)
    {
        tab.Avatar = artist.Avatar;
        if (artist.Avatar != null) return;
        void OnArtistChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ArtistCardViewModel.Avatar) || artist.Avatar == null) return;
            artist.PropertyChanged -= OnArtistChanged;
            if (tab.UserId == artist.UserId) tab.Avatar = artist.Avatar;
        }
        artist.PropertyChanged += OnArtistChanged;
    }

    private async Task ActivateArtistTabAsync(GalleryArtistTab tab)
    {
        Task load;
        // One filter rebuild per switch: the tab's filters and sort apply together with its cached cards,
        // instead of re-filtering the previous artist's cards once per changed filter.
        using (DeferFilterRebuild())
        {
            TagIncludeFilter = tab.TagInclude;
            TagExcludeFilter = tab.TagExclude;
            DateFrom = tab.DateFrom;
            DateTo = tab.DateTo;
            if (SortMode != tab.SortMode) SortMode = tab.SortMode;

            if (tab.UserId is not { } userId)
            {
                SelectedArtist = null;
                VisibleArtworks.Clear();
                RebuildFilteredArtworks();
                CanLoadMore = false;
                ArtworksTotal = 0;
                return;
            }
            load = LoadArtistByIdAsync(userId);
        }

        try { await load; }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "[GalleryTabs] Failed to open artist {UserId}", tab.UserId);
            return;
        }
        if (!ReferenceEquals(SelectedArtistTab, tab)) return;

        var anchor = tab.AnchorArtworkId is { } id ? await LoadUntilArtworkAsync(id) : null;
        if (!ReferenceEquals(SelectedArtistTab, tab)) return;
        if (UsePagination)
        {
            if (anchor != null) MovePageTo(anchor);
            else CurrentPage = Math.Clamp(tab.Page, 1, Math.Max(1, TotalPages));
            UpdatePagination();
        }
        if (anchor != null) ScrollAnchor.ScrollTo(anchor, tab.AnchorTop);
        else if (FilteredArtworks.FirstOrDefault() is { } first) ScrollAnchor.ScrollTo(first);
        UpdateArtworkCountStatus();
    }

    /// <summary>
    /// Opens an artist in a new Gallery tab at the end of the strip. With <paramref name="activate"/> false the tab
    /// opens in the background and the current gallery stays on screen.
    /// </summary>
    public async Task OpenArtistInNewTabAsync(string userId, bool activate = true, string? name = null, bool allowDuplicate = false)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        var artist = Artists.FirstOrDefault(a => a.UserId == userId);
        if (string.IsNullOrWhiteSpace(name)) name = artist?.Name;
        if (!allowDuplicate && ArtistTabs.FirstOrDefault(t => t.UserId == userId) is { } open)
        {
            if (!activate)
            {
                if (!ReferenceEquals(open, SelectedArtistTab))
                    SetStatus("Gallery_ArtistTabAlreadyOpen", open.Name ?? userId);
                return;
            }
            if (!ReferenceEquals(open, SelectedArtistTab)) SelectedArtistTab = open;
            else if (SelectedArtist?.UserId != userId) await ActivateArtistTabAsync(open);
            return;
        }

        // A blank current tab takes the artist instead of leaving an empty tab behind.
        if (!allowDuplicate && SelectedArtistTab is { UserId: null } blank)
        {
            CaptureArtistTab(blank, includeScroll: false);
            blank.UserId = userId;
            blank.Name = name;
            await ActivateArtistTabAsync(blank);
            SaveArtistTabs();
            return;
        }
        if (!CanAddArtistTab)
        {
            SetStatus("Gallery_ArtistTabLimit", MaxArtistTabs);
            return;
        }
        // New tabs keep the current sort but start without the previous artist's tag and date filters.
        var tab = new GalleryArtistTab { UserId = userId, Name = name, SortMode = SortMode };
        ArtistTabs.Add(tab);
        if (activate)
        {
            SelectedArtistTab = tab;
            return;
        }
        tab.HiddenAt = DateTime.UtcNow;
        tab.ThumbnailsReleased = true;
        if (artist != null) BindTabAvatar(tab, artist);
        SaveArtistTabs();
        SetStatus("Gallery_ArtistOpenedInBackground", name ?? userId);
    }

    /// <summary>Creates a fresh artist tab instance (allowing multiple instances of the same artist)
    /// and optionally places it into <paramref name="targetGroup"/>, expanding &amp; activating it.</summary>
    public GalleryArtistTab? OpenFreshArtistTabInstance(string userId, string? name = null, TabGroup? targetGroup = null, bool activate = true)
    {
        if (string.IsNullOrWhiteSpace(userId) || !CanAddArtistTab) return null;
        var artist = Artists.FirstOrDefault(a => a.UserId == userId);
        if (string.IsNullOrWhiteSpace(name)) name = artist?.Name;

        var tab = new GalleryArtistTab { UserId = userId, Name = name, SortMode = SortMode };
        if (artist != null) BindTabAvatar(tab, artist);
        ArtistTabs.Add(tab);

        if (targetGroup != null)
        {
            if (targetGroup.IsCollapsed) targetGroup.IsCollapsed = false;
            AddArtistTabsToGroup([tab], targetGroup);
        }
        else
        {
            SaveArtistTabs();
        }

        if (activate) SelectedArtistTab = tab;
        return tab;
    }

    [RelayCommand]
    private void NewArtistTab()
    {
        if (!CanAddArtistTab) return;
        var tab = new GalleryArtistTab { SortMode = SortMode };
        ArtistTabs.Add(tab);
        SelectedArtistTab = tab;
    }

    [RelayCommand]
    public void CloseArtistTab(GalleryArtistTab? tab)
    {
        if (tab != null) CloseArtistTabs([tab], tab);
    }

    public void CloseOtherArtistTabs(GalleryArtistTab keep) =>
        CloseArtistTabs(ArtistTabs.Where(t => !ReferenceEquals(t, keep)).ToList(), keep);

    public void CloseArtistTabsToRight(GalleryArtistTab tab)
    {
        var index = ArtistTabs.IndexOf(tab);
        if (index >= 0) CloseArtistTabs(ArtistTabs.Skip(index + 1).ToList(), tab);
    }

    private void CloseArtistTabs(IReadOnlyList<GalleryArtistTab> closing, GalleryArtistTab anchor)
    {
        if (closing.Count == 0) return;
        GalleryArtistTab? next = null;
        if (SelectedArtistTab is { } selected && closing.Contains(selected))
        {
            var selectedIndex = ArtistTabs.IndexOf(selected);
            var remaining = ArtistTabs.Where(t => !closing.Contains(t)).ToList();
            var visibleRemaining = remaining.Where(t => t.IsVisibleInStrip).ToList();
            var pool = visibleRemaining.Count > 0 ? visibleRemaining : remaining;
            next = !closing.Contains(anchor) && anchor.IsVisibleInStrip ? anchor
                : pool.LastOrDefault(t => ArtistTabs.IndexOf(t) < selectedIndex) ?? pool.FirstOrDefault();
        }
        foreach (var tab in closing) ArtistTabs.Remove(tab);
        if (ArtistTabs.Count == 0)
        {
            next = new GalleryArtistTab { SortMode = SortMode };
            ArtistTabs.Add(next);
        }
        RefreshArtistTabGroupLayout();
        if (next != null) SelectedArtistTab = next;
        else SaveArtistTabs();
    }

    public TabGroup CreateArtistTabGroup(GalleryArtistTab tab, string? name = null, string? colorHex = null)
    {
        var color = colorHex ?? TabGroup.PickRandomColor(ArtistTabGroups);
        var group = new TabGroup
        {
            Name = TabGroup.ResolveDefaultName(ArtistTabGroups, name, tab.Header),
            ColorHex = color,
        };
        ArtistTabGroups.Add(group);
        tab.GroupId = group.Id;
        tab.Group = group;
        RefreshArtistTabGroupLayout();
        SaveArtistTabs();
        return group;
    }

    public void AddArtistTabToGroup(GalleryArtistTab tab, TabGroup group)
    {
        tab.GroupId = group.Id;
        tab.Group = group;
        // Move tab next to existing members of the group so Chrome-style pill wraps them contiguously.
        var lastMemberIdx = -1;
        for (int i = 0; i < ArtistTabs.Count; i++)
            if (!ReferenceEquals(ArtistTabs[i], tab) && ArtistTabs[i].GroupId == group.Id)
                lastMemberIdx = i;
        var curIdx = ArtistTabs.IndexOf(tab);
        if (lastMemberIdx >= 0 && curIdx >= 0 && curIdx != lastMemberIdx + 1)
        {
            var target = curIdx < lastMemberIdx ? lastMemberIdx : lastMemberIdx + 1;
            ArtistTabs.Move(curIdx, target);
        }
        RefreshArtistTabGroupLayout();
        SaveArtistTabs();
    }

    public void RemoveArtistTabFromGroup(GalleryArtistTab tab)
    {
        tab.GroupId = null;
        tab.Group = null;
        RefreshArtistTabGroupLayout();
        SaveArtistTabs();
    }

    public void ToggleArtistTabGroupCollapse(TabGroup group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        RefreshArtistTabGroupLayout();
        SaveArtistTabs();
    }

    public void RenameArtistTabGroup(TabGroup group, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        group.Name = newName.Trim();
        SaveArtistTabs();
    }

    public void RecolorArtistTabGroup(TabGroup group, string colorHex)
    {
        group.ColorHex = colorHex;
        foreach (var t in ArtistTabs.Where(t => ReferenceEquals(t.Group, group)))
            t.NotifyGroupBrushChanged();
        SaveArtistTabs();
    }

    public void UngroupArtistTabGroup(TabGroup group)
    {
        foreach (var t in ArtistTabs.Where(t => t.GroupId == group.Id))
        {
            t.GroupId = null;
            t.Group = null;
        }
        ArtistTabGroups.Remove(group);
        RefreshArtistTabGroupLayout();
        SaveArtistTabs();
    }

    public void CloseArtistTabGroup(TabGroup group)
    {
        var members = ArtistTabs.Where(t => t.GroupId == group.Id).ToList();
        ArtistTabGroups.Remove(group);
        if (members.Count > 0) CloseArtistTabs(members, members[0]);
        else SaveArtistTabs();
    }

    /// <summary>
    /// Reorders a single artist tab (within its group, into an expanded group, or outside groups)
    /// while skipping cleanly over any collapsed group so dragged tabs never vanish into collapsed groups.
    /// </summary>
    public void MoveArtistTab(GalleryArtistTab tab, int targetIndex, bool save = true)
    {
        var fromIndex = ArtistTabs.IndexOf(tab);
        if (fromIndex < 0 || targetIndex < 0 || targetIndex >= ArtistTabs.Count || fromIndex == targetIndex) return;

        var movingRight = targetIndex > fromIndex;
        var targetTab = ArtistTabs[targetIndex];
        if (targetTab.Group is { IsCollapsed: true } collapsedGroup && targetTab.GroupId != tab.GroupId)
        {
            if (movingRight)
            {
                while (targetIndex + 1 < ArtistTabs.Count && ArtistTabs[targetIndex + 1].GroupId == collapsedGroup.Id)
                    targetIndex++;
            }
            else
            {
                while (targetIndex - 1 >= 0 && ArtistTabs[targetIndex - 1].GroupId == collapsedGroup.Id)
                    targetIndex--;
            }
        }

        if (fromIndex == targetIndex) return;
        ArtistTabs.Move(fromIndex, targetIndex);
        SyncDraggedArtistTabGroupMembership(tab, save);
    }

    /// <summary>
    /// Chrome-style group membership update after dragging an artist tab:
    /// dropping between two members of an expanded group joins that group; dragging away from all
    /// members of a multi-tab group detaches it (single-tab groups stay intact).
    /// </summary>
    public void SyncDraggedArtistTabGroupMembership(GalleryArtistTab tab, bool save = true)
    {
        var idx = ArtistTabs.IndexOf(tab);
        if (idx < 0) return;

        var prevTab = idx > 0 ? ArtistTabs[idx - 1] : null;
        var nextTab = idx < ArtistTabs.Count - 1 ? ArtistTabs[idx + 1] : null;
        var prevGroupId = prevTab?.Group is { IsCollapsed: false } ? prevTab.GroupId : null;
        var nextGroupId = nextTab?.Group is { IsCollapsed: false } ? nextTab.GroupId : null;

        if (!string.IsNullOrEmpty(prevGroupId) && prevGroupId == nextGroupId)
        {
            tab.GroupId = prevGroupId;
        }
        else if (!string.IsNullOrEmpty(tab.GroupId)
                 && prevTab?.GroupId != tab.GroupId
                 && nextTab?.GroupId != tab.GroupId
                 && ArtistTabs.Any(t => !ReferenceEquals(t, tab) && t.GroupId == tab.GroupId))
        {
            tab.GroupId = null;
            tab.Group = null;
        }

        RefreshArtistTabGroupLayout();
        if (save) SaveArtistTabs();
    }

    /// <summary>
    /// Moves an entire artist tab group (all member tabs together as one contiguous block)
    /// to <paramref name="targetIndex"/> without splitting any other group in half.
    /// </summary>
    public void MoveArtistTabGroup(TabGroup group, int targetIndex, bool save = true)
    {
        if (targetIndex < 0 || targetIndex >= ArtistTabs.Count) return;
        var members = ArtistTabs.Where(t => t.GroupId == group.Id).ToList();
        if (members.Count == 0) return;

        var firstMemberIdx = ArtistTabs.IndexOf(members[0]);
        var lastMemberIdx = ArtistTabs.IndexOf(members[^1]);
        if (targetIndex >= firstMemberIdx && targetIndex <= lastMemberIdx) return;

        var targetTab = ArtistTabs[targetIndex];
        var movingRight = targetIndex > lastMemberIdx;
        if (!string.IsNullOrEmpty(targetTab.GroupId) && targetTab.GroupId != group.Id)
        {
            var otherGroupId = targetTab.GroupId;
            if (movingRight)
            {
                while (targetIndex + 1 < ArtistTabs.Count && ArtistTabs[targetIndex + 1].GroupId == otherGroupId)
                    targetIndex++;
            }
            else
            {
                while (targetIndex - 1 >= 0 && ArtistTabs[targetIndex - 1].GroupId == otherGroupId)
                    targetIndex--;
            }
        }

        var remaining = ArtistTabs.Where(t => t.GroupId != group.Id).ToList();
        var anchor = ArtistTabs[targetIndex];
        var insertAt = remaining.IndexOf(anchor);
        if (insertAt < 0) return;
        if (movingRight) insertAt++;

        var desired = new List<GalleryArtistTab>(ArtistTabs.Count);
        desired.AddRange(remaining.Take(insertAt));
        desired.AddRange(members);
        desired.AddRange(remaining.Skip(insertAt));

        for (int i = 0; i < desired.Count; i++)
        {
            var cur = ArtistTabs.IndexOf(desired[i]);
            if (cur >= 0 && cur != i)
                ArtistTabs.Move(cur, i);
        }

        RefreshArtistTabGroupLayout();
        if (save) SaveArtistTabs();
    }

    internal void RefreshArtistTabGroupLayout()
    {
        if (ArtistTabGroups == null || ArtistTabs == null) return;
        var byId = ArtistTabGroups.ToDictionary(g => g.Id);
        var seen = new HashSet<string>();
        var counts = new Dictionary<string, int>();
        foreach (var t in ArtistTabs)
        {
            if (t.GroupId != null && byId.TryGetValue(t.GroupId, out var g))
            {
                t.Group = g;
                counts[g.Id] = counts.TryGetValue(g.Id, out var c) ? c + 1 : 1;
            }
            else
            {
                t.GroupId = null;
                t.Group = null;
            }
        }
        // Drop empty groups
        foreach (var empty in ArtistTabGroups.Where(g => !counts.ContainsKey(g.Id)).ToList())
            ArtistTabGroups.Remove(empty);
        foreach (var g in ArtistTabGroups)
            g.MemberCount = counts.TryGetValue(g.Id, out var c) ? c : 0;

        foreach (var t in ArtistTabs)
        {
            if (t.Group is { } g)
            {
                t.IsGroupFirst = seen.Add(g.Id);
                t.IsHiddenByCollapse = g.IsCollapsed;
            }
            else
            {
                t.IsGroupFirst = false;
                t.IsHiddenByCollapse = false;
            }
        }
    }

    /// <summary>
    /// Returns already-loaded artworks cached for an artist tab (zero network calls),
    /// or null if that artist hasn't been fetched in this session yet.
    /// </summary>
    internal (IReadOnlyList<ArtworkCardViewModel> Cards, int TotalIds, bool CanMore)? GetCachedArtworksForArtist(string? userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        if (_artworkCache.TryGetValue(userId, out var cached))
            return (cached.Cards, cached.TotalIds, cached.CanMore);
        if (Pikura.Core.Services.PixivMetadataCache.TryGetArtistGallery(userId, out var diskCached)
            && diskCached is { Previews.Count: > 0 })
        {
            var cards = diskCached.Previews
                .Select(p => new ArtworkCardViewModel(p) { IsFollowed = IsArtistFollowed(p.UserId) })
                .ToList();
            _artworkCache[userId] = (cards, diskCached.AllIds.ToList(), diskCached.TotalIds, diskCached.LoadedCount, diskCached.CanMore);
            _artworkCacheOrder.Remove(userId);
            _artworkCacheOrder.Add(userId);
            return (cards, diskCached.TotalIds, diskCached.CanMore);
        }
        return null;
    }

    internal void SaveArtistTabs()
    {
        if (_settingsService == null || ArtistTabs.Count == 0) return;
        if (SelectedArtistTab is { } current) CaptureArtistTab(current, includeScroll: false);
        var entries = ArtistTabs.Select(t => t.ToEntry()).ToList();
        var groups = (ArtistTabGroups ?? []).Select(g => new TabGroupEntry
        {
            Id = g.Id, Name = g.Name, ColorHex = g.ColorHex, IsCollapsed = g.IsCollapsed
        }).ToList();
        var selected = SelectedArtistTab is { } sel ? Math.Max(0, ArtistTabs.IndexOf(sel)) : 0;
        _settingsService.Update(s =>
        {
            s.GalleryTabs = entries;
            s.GalleryTabGroups = groups;
            s.SelectedGalleryTab = selected;
        });
    }
}
