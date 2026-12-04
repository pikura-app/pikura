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
    private string? _userId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    private string? _name;

    [ObservableProperty] private bool _isSelected;

    public string Header => !string.IsNullOrWhiteSpace(Name) ? Name!
        : UserId ?? LocalizationService.Instance["Gallery_NewArtistTab"];

    public string TagInclude { get; set; } = string.Empty;
    public string TagExclude { get; set; } = string.Empty;
    public DateTime? DateFrom { get; set; }
    public DateTime? DateTo { get; set; }
    public ArtworkSortMode SortMode { get; set; } = ArtworkSortMode.Default;
    public int Page { get; set; } = 1;
    public string? AnchorArtworkId { get; set; }

    public static GalleryArtistTab FromEntry(GalleryTabEntry e) => new()
    {
        UserId = string.IsNullOrWhiteSpace(e.UserId) ? null : e.UserId,
        Name = e.Name,
        TagInclude = e.TagInclude ?? string.Empty,
        TagExclude = e.TagExclude ?? string.Empty,
        DateFrom = e.DateFrom,
        DateTo = e.DateTo,
        SortMode = Enum.TryParse<ArtworkSortMode>(e.SortMode, out var m) ? m : ArtworkSortMode.Default,
        Page = Math.Max(1, e.Page),
        AnchorArtworkId = e.AnchorArtworkId,
    };

    public GalleryTabEntry ToEntry() => new()
    {
        UserId = UserId,
        Name = Name,
        TagInclude = TagInclude,
        TagExclude = TagExclude,
        DateFrom = DateFrom,
        DateTo = DateTo,
        SortMode = SortMode.ToString(),
        Page = Page,
        AnchorArtworkId = AnchorArtworkId,
    };
}

public partial class GalleryViewModel
{
    public const int MaxArtistTabs = 10;

    public ObservableCollection<GalleryArtistTab> ArtistTabs { get; } = [];
    [ObservableProperty] private GalleryArtistTab? _selectedArtistTab;

    /// <summary>The strip only appears once a second tab is open.</summary>
    public bool ShowArtistTabs => ArtistTabs.Count > 1;
    public bool CanAddArtistTab => ArtistTabs.Count < MaxArtistTabs;
    public string AddArtistTabTip => CanAddArtistTab
        ? LocalizationService.Instance["Gallery_NewArtistTabTip"]
        : string.Format(LocalizationService.Instance["Gallery_ArtistTabLimit"], MaxArtistTabs);

    private bool _artistTabsRestored;

    private void InitArtistTabs()
    {
        var settings = _settingsService?.Current;
        if (settings != null)
            foreach (var entry in settings.GalleryTabs.Take(MaxArtistTabs))
                ArtistTabs.Add(GalleryArtistTab.FromEntry(entry));
        if (ArtistTabs.Count == 0) ArtistTabs.Add(new GalleryArtistTab());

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
    }

    internal bool IsArtistTabOpen(string userId) => ArtistTabs.Any(t => t.UserId == userId);

    partial void OnArtistsLoadedChanged(bool value)
    {
        if (!value || _artistTabsRestored) return;
        _artistTabsRestored = true;
        var named = false;
        foreach (var tab in ArtistTabs.Where(t => t.UserId != null && string.IsNullOrWhiteSpace(t.Name)))
            if (Artists.FirstOrDefault(a => a.UserId == tab.UserId) is { } artist) { tab.Name = artist.Name; named = true; }
        if (named) SaveArtistTabs();
        // Reopen the last tab only when tabs are in use, so single-gallery startup is unchanged.
        if (ShowArtistTabs && SelectedArtist == null && SelectedArtistTab is { UserId: not null } selected)
            _ = ActivateArtistTabAsync(selected);
    }

    partial void OnSelectedArtistTabChanged(GalleryArtistTab? oldValue, GalleryArtistTab? newValue)
    {
        if (oldValue != null)
        {
            oldValue.IsSelected = false;
            if (ArtistTabs.Contains(oldValue)) CaptureArtistTab(oldValue, includeScroll: true);
        }
        if (newValue == null) return;
        newValue.IsSelected = true;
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
        if (includeScroll && ScrollAnchor.Capture() is ArtworkCardViewModel top)
            tab.AnchorArtworkId = top.Id;
    }

    private void SyncArtistTab(ArtistCardViewModel artist)
    {
        if (SelectedArtistTab is not { } tab) return;
        if (tab.UserId != artist.UserId)
        {
            tab.UserId = artist.UserId;
            tab.AnchorArtworkId = null;
            tab.Page = 1;
        }
        tab.Name = artist.Name;
        SaveArtistTabs();
    }

    private async Task ActivateArtistTabAsync(GalleryArtistTab tab)
    {
        using (DeferFilterRebuild())
        {
            TagIncludeFilter = tab.TagInclude;
            TagExcludeFilter = tab.TagExclude;
            DateFrom = tab.DateFrom;
            DateTo = tab.DateTo;
        }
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

        try { await LoadArtistByIdAsync(userId); }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "[GalleryTabs] Failed to open artist {UserId}", userId);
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
        if ((anchor ?? FilteredArtworks.FirstOrDefault()) is { } target)
            ScrollAnchor.ScrollTo(target);
    }

    /// <summary>Opens an artist in a new Gallery tab, or switches to the tab already showing them.</summary>
    public async Task OpenArtistInNewTabAsync(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        if (ArtistTabs.FirstOrDefault(t => t.UserId == userId) is { } open)
        {
            if (!ReferenceEquals(open, SelectedArtistTab)) SelectedArtistTab = open;
            else if (SelectedArtist?.UserId != userId) await ActivateArtistTabAsync(open);
            return;
        }

        var name = Artists.FirstOrDefault(a => a.UserId == userId)?.Name;
        // A blank current tab takes the artist instead of leaving an empty tab behind.
        if (SelectedArtistTab is { UserId: null } blank)
        {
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
        var tab = new GalleryArtistTab { UserId = userId, Name = name };
        ArtistTabs.Insert(InsertIndex(), tab);
        SelectedArtistTab = tab;
    }

    [RelayCommand]
    private void NewArtistTab()
    {
        if (!CanAddArtistTab) return;
        var tab = new GalleryArtistTab();
        ArtistTabs.Insert(InsertIndex(), tab);
        SelectedArtistTab = tab;
    }

    private int InsertIndex() =>
        SelectedArtistTab is { } current && ArtistTabs.IndexOf(current) is >= 0 and var i ? i + 1 : ArtistTabs.Count;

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
            next = !closing.Contains(anchor) ? anchor
                : remaining.LastOrDefault(t => ArtistTabs.IndexOf(t) < selectedIndex) ?? remaining.FirstOrDefault();
        }
        foreach (var tab in closing) ArtistTabs.Remove(tab);
        if (ArtistTabs.Count == 0)
        {
            next = new GalleryArtistTab();
            ArtistTabs.Add(next);
        }
        if (next != null) SelectedArtistTab = next;
        else SaveArtistTabs();
    }

    private void SaveArtistTabs()
    {
        if (_settingsService == null || ArtistTabs.Count == 0) return;
        if (SelectedArtistTab is { } current) CaptureArtistTab(current, includeScroll: false);
        var entries = ArtistTabs.Select(t => t.ToEntry()).ToList();
        var selected = SelectedArtistTab is { } sel ? Math.Max(0, ArtistTabs.IndexOf(sel)) : 0;
        _settingsService.Update(s =>
        {
            s.GalleryTabs = entries;
            s.SelectedGalleryTab = selected;
        });
    }
}
