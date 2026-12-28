using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Pikura.Core.Data;
using Pikura.Core.Models;
using Pikura.Core.Services;
using Pikura.Core.Settings;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using SkiaSharp;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System;
using System.Linq;
using System.Collections.Generic;

namespace Pikura.Avalonia.ViewModels;

public enum GalleryViewMode { Grid, List }
public enum ArtworkSortMode { Default, TitleAsc, TitleDesc, NewestFirst, OldestFirst, PagesDesc }
public enum CardHeightMode { Fixed, Natural }
public enum GallerySearchScope { CurrentArtist, AllFollowedArtists }

public sealed record PageStripItem(int Index, int Number);

public partial class ViewerTab : ObservableObject
{
    [ObservableProperty] private ArtworkCardViewModel? _card;
    [ObservableProperty] private string _header;

    /// <summary>The ordered list this tab navigates through (artist gallery, ranking page, etc.).</summary>
    public List<ArtworkCardViewModel> NavList { get; init; } = [];

    /// <summary>True total from the source (e.g. artist's full catalogue count), may exceed NavList.Count.</summary>
    public int TotalCount { get; set; }

    /// <summary>Optional callback to load more cards into NavList when navigating past the loaded edge.</summary>
    public Func<Task<IReadOnlyList<ArtworkCardViewModel>>>? LoadMoreAsync { get; set; }

    /// <summary>Which section opened this tab ("Gallery", "Discover", "Rankings", etc.). Informational only — tabs are global across all sections.</summary>
    public string Source { get; set; } = "Gallery";

    /// <summary>Absolute path of the local library file this tab was opened from (Library source only).</summary>
    public string? LocalPath { get; set; }

    /// <summary>The library row id this tab was opened from (Library source only; 0 = none).</summary>
    public long LibraryFileId { get; set; }

    /// <summary>True if this is the special collage tab (no single card, displays a grid).</summary>
    public bool IsCollage { get; set; }

    /// <summary>The artworks displayed in this tab when <see cref="IsCollage"/> is true.</summary>
    public ObservableCollection<ArtworkCardViewModel> CollageItems { get; } = [];

    /// <summary>
    /// When true, the user has clicked an individual image in the collage and is viewing it
    /// like a normal tab. The collage grid is hidden and the regular image viewer is shown.
    /// </summary>
    [ObservableProperty] private bool _isViewingCollageItem;

    /// <summary>Cached decoded bitmap for this tab's current artwork page, so switching
    /// back to a previously-viewed tab restores the image instantly without re-decoding.</summary>
    public Bitmap? CachedBitmap { get; set; }

    /// <summary>The page index the cached bitmap corresponds to.</summary>
    public int CachedPageIndex { get; set; }

    /// <summary>The Original (full-res) image URL that <see cref="CachedBitmap"/> corresponds
    /// to, so restoring this tab can resume the upgrade instead of getting stuck on a
    /// lower-quality Regular image, and so a stale in-flight load can't be mistaken for
    /// this tab's current artwork.</summary>
    public string? CachedOriginalUrl { get; set; }

    /// <summary>True once <see cref="CachedBitmap"/> is the full-res Original image rather
    /// than the faster-loading Regular preview.</summary>
    public bool CachedFullResLoaded { get; set; }

    /// <summary>The embedded reader when this tab shows a pixiv novel instead of an artwork.</summary>
    public NovelReaderViewModel? Novel { get; init; }
    public string? NovelId { get; init; }
    public bool IsNovel => Novel != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroup))]
    [NotifyPropertyChangedFor(nameof(GroupBrush))]
    private TabGroup? _group;

    [ObservableProperty] private bool _isGroupFirst;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisibleInStrip))]
    private bool _isHiddenByCollapse;

    [ObservableProperty] private bool _isMultiSelected;

    public string? GroupId { get; set; }
    public bool HasGroup => Group != null;
    public global::Avalonia.Media.IBrush? GroupBrush => Group?.Brush;
    public bool IsVisibleInStrip => !IsHiddenByCollapse;
    internal void NotifyGroupBrushChanged() => OnPropertyChanged(nameof(GroupBrush));

    public ViewerTab(ArtworkCardViewModel? card, IReadOnlyList<ArtworkCardViewModel>? navList = null,
        int totalCount = 0, Func<Task<IReadOnlyList<ArtworkCardViewModel>>>? loadMoreAsync = null,
        string source = "Gallery", string? header = null, bool isCollage = false)
    {
        _card = card;
        _header = header ?? (card is { Title.Length: > 0 }
            ? (card.Title.Length > 24 ? card.Title[..24] + "…" : card.Title)
            : "Untitled");
        IsCollage = isCollage;
        NavList = navList != null ? new List<ArtworkCardViewModel>(navList) : [];
        TotalCount = totalCount > 0 ? totalCount : NavList.Count;
        LoadMoreAsync = loadMoreAsync;
        Source = source;
    }

    /// <summary>Move to a different card in this tab's nav list and update the header.</summary>
    public void NavigateTo(ArtworkCardViewModel card)
    {
        // Clear cached bitmap when navigating within the same tab to a different artwork —
        // the old bitmap is no longer relevant and would waste memory.
        if (Card?.Id != card.Id)
        {
            CachedBitmap = null;
            CachedOriginalUrl = null;
            CachedFullResLoaded = false;
        }
        Card = card;
        Header = card.Title.Length > 24 ? card.Title[..24] + "…" : card.Title;
    }
}

/// <summary>The user's choice from the "add to collage" picker: which existing collage tabs to
/// append to, and whether to also spin up a brand-new collage for the same artworks.</summary>
public sealed record CollagePickerResult(List<ViewerTab> Targets, bool CreateNew, string? NewName);

/// <summary>One checkable row in the "add to collage" picker — wraps a collage <see cref="ViewerTab"/>
/// with the display bits the dialog needs (name, capacity, a few sample thumbnails).</summary>
public sealed partial class CollageTargetViewModel : ObservableObject
{
    public required ViewerTab Tab { get; init; }

    public string Name => Tab.Header;
    public int Count => Tab.CollageItems.Count;
    public string CountText => $"{Count} / {GalleryViewModel.MaxCollageItems}";

    /// <summary>True when the collage is already at the item cap and can't accept more.</summary>
    public bool IsFull => Count >= GalleryViewModel.MaxCollageItems;

    [ObservableProperty] private bool _isSelected;

    /// <summary>Up to 4 already-decoded thumbnails for the row's 2x2 preview. Purely decorative —
    /// collage items load their thumbnails when added, so nothing is fetched here.</summary>
    public List<Bitmap> Thumbnails => Tab.CollageItems
        .Where(c => c.Thumbnail != null)
        .Take(4)
        .Select(c => c.Thumbnail!)
        .ToList();
}

public partial class GalleryViewModel : ViewModelBase
{
    private readonly PixivClient _pixivClient;
    private readonly PixivImageLoader _imageLoader;
    private readonly PixivDownloadService _downloader;
    private readonly SettingsService _settingsService;
    private readonly NavigationService _navigationService;
    private readonly DialogService _dialogService;
    private readonly DownloadJobRepository _jobRepository;
    private readonly DownloadCoordinator _coordinator;
    private readonly AccountService? _accountService;
    private readonly Pikura.Core.Services.DeviceCapabilityService _deviceCapability;
    private readonly Pikura.Core.Services.FollowedArtistsIndexService? _indexService;
    private readonly Pikura.Core.Data.ViewedHistoryRepository? _historyRepository;

    private int _loadingArtistsGuard;
    private bool _suppressArtistChanged;
    private List<string> _currentArtistAllIds = [];
    private int _currentArtistLoadedCount;
    private CancellationTokenSource? _artworkLoadCts;
    private List<ArtworkCardViewModel>? _searchBackup;
    private ArtistCardViewModel? _searchPreviousArtist;
    private bool _searchWasRecentFeedActive;
    private Task _artistLoadTask = Task.CompletedTask;
    // Cache: artistUserId -> loaded card list (avoids re-fetching on back navigation).
    // Bounded to _artworkCacheCapacity most-recently-used artists — each entry holds up to
    // 96 decoded thumbnail Bitmaps, so leaving this unbounded let memory grow without limit
    // as a session visited more and more artists (e.g. browsing through Discover/Search).
    // _artworkCacheOrder tracks MRU order for eviction; evicted entries have their bitmaps
    // disposed immediately rather than waiting on the GC to reclaim native Skia memory.
    private readonly Dictionary<string, (List<ArtworkCardViewModel> Cards, List<string> AllIds, int TotalIds, int LoadedCount, bool CanMore)> _artworkCache = [];
    private readonly List<string> _artworkCacheOrder = [];
    private const int ArtworkCacheCapacity = 15;
    // In-flight artwork-ID-list fetches started eagerly by LoadArtistByIdAsync so
    // LoadArtistArtworksAsync can reuse them instead of re-issuing the same request —
    // this lets the artist-profile fetch and the artwork-ID-list fetch run in parallel
    // instead of one blocking the other, shaving a full network round trip off the
    // time-to-first-card when opening an artist's gallery from Discover/Search/etc.
    private readonly Dictionary<string, Task<UserProfileAll>> _profilePrefetch = [];
    private const int PageSize = 48;
    private const int InitialPages = 2; // load 96 works immediately

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isLoadingArtists;
    [ObservableProperty] private string? _artistsLoadError;
    [ObservableProperty] private bool _isBulkDownloading;
    [ObservableProperty] private string _statusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Editor_Ready"];
    
    // Download queue system
    // _bulkClaims tracks slots claimed by ANY in-flight bulk operation
    // (including the metadata-fetch phase before DownloadCoreAsync starts),
    // so concurrency is enforced atomically at click time.
    private int _bulkClaims;
    [ObservableProperty] private bool _isDownloadInProgress;
    [ObservableProperty] private int _queuedDownloadCount;
    public bool HasQueuedDownloads => QueuedDownloadCount > 0;
    partial void OnQueuedDownloadCountChanged(int value) => OnPropertyChanged(nameof(HasQueuedDownloads));

    /// <summary>
    /// Atomically attempts to claim a concurrent-job slot.
    /// Returns true and increments the claim count if a slot was available;
    /// false otherwise.
    /// </summary>
    private bool TryClaimBulkSlot()
    {
        var max = MaxConcurrentBulkJobs;
        while (true)
        {
            var current = Volatile.Read(ref _bulkClaims);
            if (current >= max) return false;
            if (Interlocked.CompareExchange(ref _bulkClaims, current + 1, current) == current)
            {
                if (!IsBulkDownloading) IsBulkDownloading = true;
                return true;
            }
        }
    }

    /// <summary>Releases a slot previously claimed by <see cref="TryClaimBulkSlot"/>.</summary>
    private void ReleaseBulkSlot()
    {
        var remaining = Interlocked.Decrement(ref _bulkClaims);
        if (remaining <= 0)
        {
            _bulkClaims = 0; // clamp
            IsBulkDownloading = false;
        }
        // Pump queue to fill freed slot
        if (_queueEntries.Count > 0)
        {
            PumpQueue();
        }
    }

    // Backwards-compat shims for DownloadPagesAsync (single-artwork page downloads).
    // These don't enforce slot limits — single-page downloads are quick.
    private void BeginBulkDownload()
    {
        Interlocked.Increment(ref _bulkClaims);
        if (!IsBulkDownloading) IsBulkDownloading = true;
    }

    private void EndBulkDownload() => ReleaseBulkSlot();

    private int MaxConcurrentBulkJobs
    {
        get
        {
            var n = _settingsService?.Current?.MaxConcurrentJobs ?? 1;
            return n <= 0 ? 1 : n;
        }
    }
    [ObservableProperty] private bool _showR18;
    private string _r18Filter = "safe";
    private bool _syncingR18;

    public string R18Filter
    {
        get => _r18Filter;
        set
        {
            var normalized = value?.ToLowerInvariant() switch
            {
                "all" => "all",
                "only" => "only",
                _ => "safe"
            };
            if (_r18Filter == normalized) return;
            _r18Filter = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsR18FilterSafe));
            OnPropertyChanged(nameof(IsR18FilterAll));
            OnPropertyChanged(nameof(IsR18FilterOnly));
            _settingsService.Update(s =>
            {
                s.GalleryR18Filter = normalized;
                s.GalleryShowR18 = normalized != "safe";
            });
            if (!_syncingR18)
            {
                _syncingR18 = true;
                try { ShowR18 = normalized != "safe"; }
                finally { _syncingR18 = false; }
            }
            if (SelectedArtist != null)
                _artworkCache.Remove(SelectedArtist.UserId);
            RebuildFilteredArtworks();
        }
    }

    public bool IsR18FilterSafe => _r18Filter == "safe";
    public bool IsR18FilterAll => _r18Filter == "all";
    public bool IsR18FilterOnly => _r18Filter == "only";

    [RelayCommand]
    private void SetR18Filter(string? mode)
    {
        if (!string.IsNullOrWhiteSpace(mode))
            R18Filter = mode;
    }
    [ObservableProperty] private ArtistCardViewModel? _selectedArtist;
    [ObservableProperty] private int _selectedCount;
    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanAddSelectedToCollage));
        AddSelectedToCollageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanViewSelectedInNewTabs));
        ViewSelectedInNewTabsCommand.NotifyCanExecuteChanged();
    }
    [ObservableProperty] private bool _canLoadMore;
    [ObservableProperty] private int _artworksTotal;
    [ObservableProperty] private string _artistFilter = string.Empty;
    [ObservableProperty] private GalleryViewMode _viewMode = GalleryViewMode.Grid;
    [ObservableProperty] private int _cardSize = 180;
    [ObservableProperty] private int _artistsTotal;
    [ObservableProperty] private bool _artistsLoaded;
    [ObservableProperty] private int _queuedArtistCount;
    [ObservableProperty] private ArtworkCardViewModel? _inlineViewerCard;
    [ObservableProperty] private ArtworkSortMode _sortMode = ArtworkSortMode.Default;
    [ObservableProperty] private CardHeightMode _cardHeightMode = CardHeightMode.Fixed;
    [ObservableProperty] private bool _isFixedHeight = true;
    [ObservableProperty] private bool _isNaturalHeight;
    [ObservableProperty] private string _tagIncludeFilter = string.Empty;
    [ObservableProperty] private string _tagExcludeFilter = string.Empty;
    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;
    [ObservableProperty] private string _idSearchQuery = string.Empty;
    [ObservableProperty] private bool _isIdSearchMode;
    [ObservableProperty] private GallerySearchScope _searchScope = GallerySearchScope.CurrentArtist;
    [ObservableProperty] private int _searchScopeIndex;
    [ObservableProperty] private bool _isSearchActive;

    partial void OnSearchScopeChanged(GallerySearchScope value) => SearchScopeIndex = (int)value;
    partial void OnSearchScopeIndexChanged(int value) => SearchScope = (GallerySearchScope)value;
    [ObservableProperty] private bool _showFilters;
    [ObservableProperty] private bool _showTags = true;
    [ObservableProperty] private bool _showInfo = true;
    [ObservableProperty] private bool _showBadges = true;
    [ObservableProperty] private bool _isRecentFeedActive;
    [ObservableProperty] private bool _showPreview;
    private readonly IDisposable _sidePanelSync;

    // ── Collage mode — dedicated "Collage" tabs in the global tab list. Multiple collages
    // can be open at once; each tab owns its own item list and instance state.
    public const int MaxCollageItems = 100;

    private bool _restoringTabs;

    private void OnCollageItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (!_restoringTabs) SaveViewerTabsState();
        OnPropertyChanged(nameof(CollageItems));
        OnPropertyChanged(nameof(HasStoredCollage));
        OnPropertyChanged(nameof(CanReturnToCollage));
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
        NotifyCollageTargetsChanged();
        ReturnToCollageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Create a brand-new collage tab, wire its change events, and add it to the tab strip.
    /// Uses <paramref name="preferredHeader"/> when provided (e.g. a collection's title), or
    /// auto-numbers (Collage, Collage 2, Collage 3…) when omitted or when a tab with the same name
    /// already exists.</summary>
    private ViewerTab CreateCollageTab(string? preferredHeader = null)
    {
        var existing = new HashSet<string>(ViewerTabs.Where(t => t.IsCollage).Select(t => t.Header), StringComparer.OrdinalIgnoreCase);
        var baseName = string.IsNullOrWhiteSpace(preferredHeader) ? "Collage" : preferredHeader.Trim();
        var number = 1;
        while (existing.Contains(GetCollageHeader(baseName, number))) number++;
        var header = GetCollageHeader(baseName, number);
        var tab = new ViewerTab(null, [], 0, null, header, header: header, isCollage: true);
        tab.CollageItems.CollectionChanged += OnCollageItemsChanged;
        ViewerTabs.Add(tab);
        return tab;
    }

    internal static string GetCollageHeader(string baseName, int number) => number == 1 ? baseName : $"{baseName} {number}";

    /// <summary>True when the currently selected tab is the collage tab.</summary>
    public bool IsCollageMode => SelectedViewerTab is { IsCollage: true };

    /// <summary>The collage items for the active collage tab (null when no collage is selected).</summary>
    public ObservableCollection<ArtworkCardViewModel>? CollageItems => SelectedViewerTab is { IsCollage: true } ? SelectedViewerTab.CollageItems : null;

    /// <summary>Page thumbnails/numbers for the currently open multi-page artwork.</summary>
    public ObservableCollection<PageThumbnailItem> InlinePageList { get; } = new();

    /// <summary>Column width for the inline collage grid. Controlled by Ctrl + wheel.</summary>
    [ObservableProperty] private double _collageGridColumnWidth = 200;

    [ObservableProperty] private bool _isInlinePageGridVisible;

    [RelayCommand] private void ToggleInlinePageGrid() => IsInlinePageGridVisible = !IsInlinePageGridVisible;

    /// <summary>True when there is an existing collage tab (whether currently selected or not).</summary>
    public bool HasStoredCollage => ViewerTabs.Any(t => t.IsCollage);

    /// <summary>Every open collage tab, in tab-strip order.</summary>
    public IReadOnlyList<ViewerTab> CollageTabs => ViewerTabs.Where(t => t.IsCollage).ToList();

    /// <summary>The most recently created collage tab (collage tabs are appended, so this is the
    /// last one in tab order).</summary>
    public ViewerTab? MostRecentCollageTab => ViewerTabs.LastOrDefault(t => t.IsCollage);

    /// <summary>Where a plain "Add to Collage" click sends artworks: the collage the user is
    /// currently looking at, or — when a normal artwork tab is selected — the newest collage.
    /// This is what lets the button work outside collage mode instead of being hidden.</summary>
    public ViewerTab? PrimaryCollageTarget =>
        SelectedViewerTab is { IsCollage: true } selected ? selected : MostRecentCollageTab;

    /// <summary>Re-raises everything that depends on which collages exist / how full they are.
    /// Called whenever the tab list, the selected tab, or a collage's contents change.</summary>
    private void NotifyCollageTargetsChanged()
    {
        OnPropertyChanged(nameof(CollageTabs));
        OnPropertyChanged(nameof(MostRecentCollageTab));
        OnPropertyChanged(nameof(PrimaryCollageTarget));
        OnPropertyChanged(nameof(CanAddSelectedToCollage));
        AddSelectedToCollageCommand.NotifyCanExecuteChanged();
        AddSelectedToCollagePickCommand.NotifyCanExecuteChanged();
    }

    /// <summary>True when a collage tab's grid is currently visible (collage mode, not viewing an item).</summary>
    public bool IsCollageGridVisible => SelectedViewerTab is { IsCollage: true } and not { IsViewingCollageItem: true };

    /// <summary>True when the user is viewing a single image inside a collage tab.</summary>
    public bool IsViewingCollageImage => SelectedViewerTab is { IsCollage: true, IsViewingCollageItem: true };

    /// <summary>
    /// The "Return to Collage" button should only appear when the user is currently viewing a
    /// single image inside a collage tab. It should never appear on a normal tab, even if that
    /// tab happens to show an image whose id is also in a collage, because those are separate
    /// instances and the user did not open the image from the collage.
    /// </summary>
    public bool CanReturnToCollage => IsViewingCollageImage;

    /// <summary>Create a new collage tab and fill it with the given items.</summary>
    public void ShowCollage(IEnumerable<ArtworkCardViewModel> items, string? title = null, bool openGalleryPanel = true)
    {
        var tab = CreateCollageTab(title);
        tab.CollageItems.Clear();
        AddToCollage(items, tab, activate: false);
        ActivateCollage(tab, openGalleryPanel);
        Pikura.Avalonia.Services.AppServices.RecordFeatureActivity(Pikura.Core.Services.ActivityKind.Collage, tab.Header);
    }

    /// <summary>Collage a cross-tab selection: append to the active collage tab when one is
    /// selected, otherwise start a new collage tab.</summary>
    public void AddSelectedToCollage(IEnumerable<ArtworkCardViewModel> selected)
    {
        var list = selected.ToList();
        if (list.Count == 0) return;
        if (SelectedViewerTab is { IsCollage: true })
            AddToCollage(list);
        else
            ShowCollage(list.Take(MaxCollageItems));
    }

    /// <summary>Show a rename dialog for the given tab and update its header.</summary>
    [RelayCommand]
    public async Task RenameTabAsync(ViewerTab? tab)
    {
        if (tab == null) return;
        var current = tab.Header;
        var result = await _dialogService.ShowInputDialogAsync(Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_RenameTab"], Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_EnterANewNameForThis"], current);
        if (string.IsNullOrWhiteSpace(result)) return;
        tab.Header = result.Trim();
        if (tab == SelectedViewerTab)
            OnPropertyChanged(nameof(SelectedViewerTab));
    }

    internal static string SanitizeCollageFolderName(string? rawName)
    {
        var trimmed = rawName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return "Collage";
        var invalid = Path.GetInvalidFileNameChars();
        var safeName = string.Concat(trimmed.Select(c => invalid.Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(safeName) ? "Collage" : safeName;
    }

    [RelayCommand]
    public async Task DownloadCollageAsync()
    {
        if (CollageItems is not { Count: > 0 } items) return;

        var baseRoot = _accountService?.GetEffectiveDownloadRoot() ?? _settingsService.Current.DownloadRoot;
        var safeName = SanitizeCollageFolderName(SelectedViewerTab?.Header);

        string folder;
        int suffix = 0;
        do
        {
            var suffixText = suffix == 0 ? "" : $"_{suffix}";
            folder = Path.Combine(baseRoot, $"{safeName}{suffixText}");
            suffix++;
        } while (Directory.Exists(folder));
        Directory.CreateDirectory(folder);

        var acctOverride = BuildAccountSettingsOverride() ?? new SettingsOverride();
        acctOverride.UseGlobalSettings = false;
        acctOverride.DownloadRoot = folder;

        var folderName = Path.GetFileName(folder);
        SetStatus("Gallery_Status_DlCollage", items.Count, folderName);
        await DownloadCoreAsync(items.ToList(), acctOverride, jobName: folderName);
    }

    /// <summary>Add items to the given collage tab. If no tab is supplied, append to the
    /// currently selected collage tab, or create a new collage tab if none is selected.
    /// Returns how many items were actually added (duplicates and overflow past
    /// <see cref="MaxCollageItems"/> are skipped).
    /// <para><paramref name="activate"/> defaults to true, matching the long-standing behaviour of
    /// jumping to the collage. Pass false when adding to several collages at once, so the add
    /// doesn't yank the user away from whatever they were looking at.</para></summary>
    public int AddToCollage(IEnumerable<ArtworkCardViewModel> items, ViewerTab? tab = null, bool activate = true)
    {
        tab ??= SelectedViewerTab is { IsCollage: true } selected ? selected : CreateCollageTab();
        var existing = tab.CollageItems.Select(c => c.Id).ToHashSet();
        var added = 0;
        foreach (var item in items)
        {
            if (tab.CollageItems.Count >= MaxCollageItems) break;
            if (existing.Add(item.Id))
            {
                tab.CollageItems.Add(item);
                added++;
                if (item.Thumbnail is null)
                    _ = item.LoadThumbnailAsync(_imageLoader);
            }
        }
        if (activate) ActivateCollage(tab);
        return added;
    }

    /// <summary>
    /// Brings <paramref name="tab"/> to the front and makes sure its <i>grid</i> is what's on
    /// screen, so newly added artworks are actually visible.
    /// <para>
    /// Two things used to go wrong here. Switching was guarded by "is the current tab not a
    /// collage?", so adding to Collage 2 while looking at Collage 1 silently left you on
    /// Collage 1. And if the target collage was last left showing a single opened item, selecting
    /// it displayed that one image instead of the grid — so the add looked like it did nothing.
    /// </para>
    /// </summary>
    public void ActivateCollage(ViewerTab tab, bool openGalleryPanel = true)
    {
        if (!ReferenceEquals(SelectedViewerTab, tab))
            SelectedViewerTab = tab;

        if (tab.IsViewingCollageItem)
        {
            tab.IsViewingCollageItem = false;
            tab.Card = null;
            tab.CachedBitmap = null;
            tab.CachedOriginalUrl = null;
            tab.CachedFullResLoaded = false;
            InlineViewerCard = null;
            InlineViewerCardList = null;
        }

        if (openGalleryPanel)
        {
            ShowPreview = true;
            _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);
        }

        // Raise explicitly: when the tab was already selected, assigning it above is a no-op and
        // OnSelectedViewerTabChanged never fires, leaving the grid-visibility flags stale.
        OnPropertyChanged(nameof(IsCollageMode));
        OnPropertyChanged(nameof(IsViewingCollageImage));
        OnPropertyChanged(nameof(IsCollageGridVisible));
        OnPropertyChanged(nameof(CollageItems));
        OnPropertyChanged(nameof(CanReturnToCollage));
        ReturnToCollageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Remove an item from the active collage tab, closing the tab if it becomes empty.</summary>
    public void RemoveFromCollage(ArtworkCardViewModel? card)
    {
        if (card == null) return;
        if (SelectedViewerTab is not { IsCollage: true } collage) return;
        if (collage.IsViewingCollageItem && collage.Card?.Id == card.Id)
            ReturnToCollage();
        collage.CollageItems.Remove(card);
        if (collage.CollageItems.Count == 0)
            CloseViewerTab(collage);
    }

    /// <summary>Close the collage tab.</summary>
    public void CloseCollage()
    {
        if (SelectedViewerTab is { IsCollage: true } collage)
            CloseViewerTab(collage);
        else if (ViewerTabs.FirstOrDefault(t => t.IsCollage) is { } c)
            CloseViewerTab(c);
    }

    /// <summary>Replace a single multi-page artwork in a collage with one tile per page.</summary>
    [RelayCommand]
    private async Task ExpandCollageItemAsync(ArtworkCardViewModel? card)
    {
        if (card == null || card.PageCount <= 1) return;
        if (SelectedViewerTab is not { IsCollage: true } collage) return;

        var idx = collage.CollageItems.IndexOf(card);
        if (idx < 0) return;

        try
        {
            SetStatus("Gallery_Status_LoadingPages", card.Title);
            var pages = await _pixivClient.GetArtworkPagesAsync(card.Id);
            if (pages.Count <= 1) { SetStatus("Gallery_Status_OnePage", card.Title); return; }

            // Remove the consolidated tile first, then insert one card per page at the same spot.
            collage.CollageItems.RemoveAt(idx);
            int inserted = 0;
            foreach (var page in pages)
            {
                if (collage.CollageItems.Count >= MaxCollageItems) break;
                var i = inserted;
                var pageUrl = page.Urls.Small ?? page.Urls.Regular ?? page.Urls.Original ?? page.Urls.ThumbMini;
                var pagePreview = card.Artwork with
                {
                    ThumbnailUrl = pageUrl,
                    PageIndex = i,
                };
                var pageCard = new ArtworkCardViewModel(pagePreview)
                {
                    IsLiked = card.IsLiked,
                    IsLocalFavorite = card.IsLocalFavorite,
                    IsPixivBookmarked = card.IsPixivBookmarked,
                    IsPixivPrivateBookmark = card.IsPixivPrivateBookmark,
                    IsBlurred = card.IsBlurred,
                    IsFollowed = card.IsFollowed,
                };
                collage.CollageItems.Insert(idx + inserted, pageCard);
                inserted++;
                _ = pageCard.LoadThumbnailAsync(_imageLoader);
            }
            SetStatus("Gallery_Status_Expanded", card.Title, inserted);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "ExpandCollageItem {Id} failed", card.Id);
            SetStatus("Gallery_Status_ExpandFailed", card.Title, ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanReturnToCollage))]
    private void ReturnToCollage()
    {
        if (SelectedViewerTab is not { IsCollage: true, IsViewingCollageItem: true } collage) return;
        collage.IsViewingCollageItem = false;
        collage.Card = null;
        collage.CachedBitmap = null;
        collage.CachedOriginalUrl = null;
        collage.CachedFullResLoaded = false;
        collage.Header = Pikura.Avalonia.Localization.LocalizationService.Instance["Search_Collage"];
        InlineViewerCard = null;
        InlineViewerCardList = null;
        OnPropertyChanged(nameof(IsViewingCollageImage));
        OnPropertyChanged(nameof(IsCollageGridVisible));
        OnPropertyChanged(nameof(CanReturnToCollage));
        ReturnToCollageCommand.NotifyCanExecuteChanged();
    }

    [ObservableProperty] private double _browsePanelWidth = 350;
    [ObservableProperty] private bool _showSearchInfo;

    // Pagination properties
    [ObservableProperty] private bool _usePagination;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _itemsPerPage = 50;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private bool _canGoPrevious;
    [ObservableProperty] private bool _canGoNext;
    [ObservableProperty] private string _searchInfoText = string.Empty;
    [ObservableProperty] private bool _showSidebar = true;

    [RelayCommand] private void ToggleFilters() => ShowFilters = !ShowFilters;
    [RelayCommand] private void TogglePreview() => ShowPreview = !ShowPreview;
    [RelayCommand] private void ToggleSidebar() => ShowSidebar = !ShowSidebar;

    public bool IsGridView => ViewMode == GalleryViewMode.Grid;
    public bool IsListView => ViewMode == GalleryViewMode.List;
    /// <summary>True when the global viewer has any open tabs or an active card.</summary>
    public bool IsInlineViewerOpen => InlineViewerCard != null || ViewerTabs.Count > 0;
    /// <summary>True when the global tab list has any tabs.</summary>
    public bool HasTabs => ViewerTabs.Count > 0;
    public bool HasMultipleTabs => ViewerTabs.Count > 1;
    public bool HasArtworks => FilteredArtworks.Count > 0;
    /// <summary>Incremented whenever the active tab's NavList is synced after loading more artworks.</summary>
    private int _navListVersion;
    public int NavListVersion => _navListVersion;

    // R-18 button visibility - hide when R-18 is disabled
    public bool ShowR18Buttons => _settingsService.Current.R18Mode != R18Mode.Off;

    /// <summary>Access to settings service for code-behind (e.g., blur checking).</summary>
    public SettingsService SettingsService => _settingsService;
    /// <summary>Total fixed card height: image only, info is an overlay.</summary>
    public double FixedCardTotalHeight => CardSize;
    [ObservableProperty] private bool _isViewerExpanded;
    partial void OnIsViewerExpandedChanged(bool value) { OnPropertyChanged(nameof(IsViewerFullScreen)); OnPropertyChanged(nameof(ShowGridLayer)); }
    public bool IsViewerFullScreen => IsViewerExpanded;
    public bool ShowGridLayer => !IsViewerExpanded;

    /// <summary>Tracks which section last opened the inline viewer so other sections don't show stale tabs.</summary>
    public string ViewerSource { get; private set; } = string.Empty;

    private string CurrentGalleryViewerSource => SelectedArtist == null
        ? "Gallery"
        : $"Gallery:{SelectedArtist.UserId}:{R18Filter}:{TagIncludeFilter}:{TagExcludeFilter}:{DateFrom:O}:{DateTo:O}:{SortMode}";

    /// <summary>The single global tab collection — every section shows the same tabs.</summary>
    public ObservableCollection<ViewerTab> ViewerTabs { get; } = [];
    [ObservableProperty] private ViewerTab? _selectedViewerTab;

    private void OnViewerTabsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (!_restoringTabs)
        {
            RefreshViewerTabGroupLayout();
            SaveViewerTabsState();
        }
        OnPropertyChanged(nameof(IsInlineViewerOpen));
        OnPropertyChanged(nameof(HasTabs));
        OnPropertyChanged(nameof(HasMultipleTabs));
        OnPropertyChanged(nameof(HasStoredCollage));
        OnPropertyChanged(nameof(CanReturnToCollage));
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
        NotifyCollageTargetsChanged();
        ReturnToCollageCommand.NotifyCanExecuteChanged();
        if (!GalleryVm_HasTabs()) { IsViewerExpanded = false; }
    }
    private bool GalleryVm_HasTabs() => ViewerTabs.Count > 0;

    public ObservableCollection<ArtistCardViewModel> Artists { get; } = [];
    public ObservableCollection<ArtistCardViewModel> FilteredArtists { get; } = [];
    public ObservableCollection<ArtworkCardViewModel> VisibleArtworks { get; } = [];
    public ObservableCollection<ArtworkCardViewModel> FilteredArtworks { get; } = [];

    /// <summary>Keeps the user's place when switching between Pages and autoload.</summary>
    public Pikura.Avalonia.Services.ScrollAnchor ScrollAnchor { get; } = new();


    private List<ArtworkCardViewModel> _navigableArtworks = [];
    /// <summary>Every loaded artwork that passes the filters, in sort order. Unlike
    /// <see cref="FilteredArtworks"/> it isn't cut to the current page, so viewer navigation and
    /// the fullscreen strip cover everything loaded, not just the page on screen.</summary>
    public IReadOnlyList<ArtworkCardViewModel> NavigableArtworks => _navigableArtworks;

    // While > 0, VisibleArtworks changes don't rebuild FilteredArtworks; the outermost
    // scope rebuilds once. Adding N cards one by one otherwise rebuilt the list N times.
    private int _filterRebuildDeferral;
    private bool _filterRebuildPending;

    private FilterRebuildScope DeferFilterRebuild()
    {
        _filterRebuildDeferral++;
        return new FilterRebuildScope(this);
    }

    private readonly struct FilterRebuildScope(GalleryViewModel owner) : IDisposable
    {
        public void Dispose()
        {
            if (--owner._filterRebuildDeferral > 0 || !owner._filterRebuildPending) return;
            owner._filterRebuildPending = false;
            owner.RebuildFilteredArtworks();
        }
    }

    private void OnVisibleArtworksChanged()
    {
        if (_filterRebuildDeferral > 0) { _filterRebuildPending = true; return; }
        RebuildFilteredArtworks();
    }

    private void AddArtworkCard(ArtworkCardViewModel vm, string? currentArtistId = null)
    {
        var artistId = currentArtistId ?? SelectedArtist?.UserId;
        vm.IsCurrentArtist = artistId != null && artistId == vm.UserId;
        VisibleArtworks.Add(vm);
    }
    
    partial void OnIsBulkDownloadingChanged(bool value)
    {
        // When a slot frees, kick the queue
        if (!value && _queueEntries.Count > 0)
        {
            PumpQueue();
        }
    }

    // Download queue management
    // Each queued entry pairs the actual download lambda with an optional
    // placeholder DownloadJob (status=Queued) registered in the coordinator so
    // it is visible in History → Active while waiting.
    private readonly Queue<(Func<Task> Task, Guid? PlaceholderJobId)> _queueEntries = new();
    private readonly object _queueLock = new();

    /// <summary>
    /// Pulls entries from the queue and runs each in its own claimed slot.
    /// Safe to call repeatedly; only spawns runners for available slots.
    /// </summary>
    private void PumpQueue()
    {
        while (true)
        {
            // Peek before claiming — avoid claim/release churn when queue is empty
            lock (_queueLock)
            {
                if (_queueEntries.Count == 0) return;
            }
            if (!TryClaimBulkSlot()) return;

            (Func<Task> Task, Guid? PlaceholderJobId) entry;
            lock (_queueLock)
            {
                if (_queueEntries.Count == 0)
                {
                    ReleaseBulkSlot(); // unused claim, give it back
                    return;
                }
                entry = _queueEntries.Dequeue();
                QueuedDownloadCount = _queueEntries.Count;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    if (entry.PlaceholderJobId is { } pid)
                    {
                        try
                        {
                            // Mark Cancelled first so the History UI removes it
                            // from Active without requiring a manual refresh.
                            var jobs = await _coordinator.GetJobsAsync();
                            var ph = jobs.FirstOrDefault(x => x.Id == pid);
                            if (ph != null)
                            {
                                ph.Status = JobStatus.Cancelled;
                                ph.CompletedAt = DateTime.UtcNow;
                                _coordinator.NotifyJobSaved(ph);
                            }
                            await _coordinator.DeleteJobAsync(pid);
                        }
                        catch (Exception ex)
                        {
                            Logger.LogWarning(ex, "Failed to delete placeholder {Id}", pid);
                        }
                    }
                    await entry.Task();
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Queued download failed");
                    SetStatus("Gallery_Status_QueuedDlFailed", ex.Message);
                }
                finally
                {
                    ReleaseBulkSlot();
                }
            });
        }
    }

    private Task ProcessQueueAsync()
    {
        PumpQueue();
        return Task.CompletedTask;
    }

    private async Task QueueDownloadAsync(Func<Task> downloadTask, string description, IReadOnlyList<ArtworkCardViewModel>? previewCards = null)
    {
        // Snapshot the target list synchronously (cheap, just object construction),
        // then create the placeholder job WITHOUT blocking the UI thread.
        List<DownloadTarget>? targets = null;
        if (previewCards != null && previewCards.Count > 0)
        {
            targets = previewCards.Select(c => new DownloadTarget
            {
                TargetId = c.Id,
                Name = c.Title,
                ThumbnailUrl = c.ThumbnailUrl,
                UserName = c.UserName,
                UserId = c.UserId,
                Type = TargetType.Artwork,
                Status = TargetStatus.Pending
            }).ToList();
        }

        // Enqueue first so the queued entry exists even if placeholder creation is slow.
        Guid? placeholderId = null;
        lock (_queueLock)
        {
            _queueEntries.Enqueue((downloadTask, placeholderId));
            QueuedDownloadCount = _queueEntries.Count;
        }
        SetStatus("Gallery_Status_QueuedWaiting", description, QueuedDownloadCount);
        Logger.LogInformation("[Queue] Enqueued: {Desc}. Queue size: {Count}", description, QueuedDownloadCount);

        // Create the History placeholder asynchronously (DB write off the UI thread).
        if (targets != null)
        {
            var acctOverride = BuildAccountSettingsOverride();
            try
            {
                var job = await Task.Run(() => _coordinator.CreateJobAsync(
                    DownloadJobType.ImageId, $"(Queued) {description}", targets,
                    settingsOverride: acctOverride,
                    startImmediately: false));
                placeholderId = job.Id;
                // Attach the placeholder id to the queued entry (it may already be
                // dequeued/running; if so, this is a harmless no-op).
                lock (_queueLock)
                {
                    var items = _queueEntries.ToArray();
                    var idx = Array.FindIndex(items, e => ReferenceEquals(e.Task, downloadTask));
                    if (idx >= 0)
                    {
                        items[idx] = (downloadTask, job.Id);
                        _queueEntries.Clear();
                        foreach (var it in items) _queueEntries.Enqueue(it);
                    }
                    else
                    {
                        // Already dequeued — delete the now-orphan placeholder.
                        _ = Task.Run(async () => { try { await _coordinator.DeleteJobAsync(job.Id); } catch { } });
                        job = null!;
                    }
                }
                if (job != null) _coordinator.NotifyJobSaved(job);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Could not create placeholder queue job");
            }
        }

        PumpQueue();
    }

    /// <summary>
    /// Adds multiple artwork cards in a batch to reduce UI thread pressure.
    /// </summary>
    private void AddArtworkCardsBatch(IEnumerable<ArtworkCardViewModel> vms, string? currentArtistId = null)
    {
        var artistId = currentArtistId ?? SelectedArtist?.UserId;
        var batch = new List<ArtworkCardViewModel>();

        foreach (var vm in vms)
        {
            vm.IsCurrentArtist = artistId != null && artistId == vm.UserId;
            batch.Add(vm);
        }

        using (DeferFilterRebuild())
        {
            foreach (var vm in batch)
                VisibleArtworks.Add(vm);
        }
    }

    public GalleryViewModel(
        PixivClient pixivClient,
        PixivImageLoader imageLoader,
        PixivDownloadService downloader,
        SettingsService settingsService,
        NavigationService navigationService,
        DialogService dialogService,
        DownloadJobRepository jobRepository,
        DownloadCoordinator coordinator,
        AccountService? accountService = null,
        Pikura.Core.Services.DeviceCapabilityService? deviceCapability = null,
        Pikura.Core.Services.FollowedArtistsIndexService? indexService = null,
        Pikura.Core.Data.ViewedHistoryRepository? historyRepository = null,
        ILogger<GalleryViewModel>? logger = null) : base((ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
    {
        _sidePanelSync = Pikura.Avalonia.Services.SidePanelSync.Attach(this, () => ShowPreview, v => ShowPreview = v);
        _pixivClient = pixivClient;
        _imageLoader = imageLoader;
        _downloader = downloader;
        _settingsService = settingsService;
        _navigationService = navigationService;
        _dialogService = dialogService;
        _jobRepository = jobRepository;
        _coordinator = coordinator;
        _accountService = accountService;
        _deviceCapability = deviceCapability ?? new Pikura.Core.Services.DeviceCapabilityService();
        _indexService = indexService;
        _historyRepository = historyRepository;

        // Restore persisted gallery UI state
        var s = settingsService.Current;
        _viewMode = s.GalleryViewMode == "List" ? GalleryViewMode.List : GalleryViewMode.Grid;
        _cardHeightMode = s.CardHeightMode == "Natural" ? CardHeightMode.Natural : CardHeightMode.Fixed;
        _isFixedHeight = _cardHeightMode == CardHeightMode.Fixed;
        _usePagination = s.GalleryUsePagination;
        _itemsPerPage = s.GalleryItemsPerPage;
        _isNaturalHeight = _cardHeightMode == CardHeightMode.Natural;
        _cardSize = s.CardSize;
        _sortMode = (ArtworkSortMode)Math.Clamp(s.SortModeIndex, 0, 5);
        _showTags = s.ShowTags;
        _showInfo = s.ShowInfo;
        _showBadges = s.ShowBadges;
        _showPreview = s.ShowPreview;
        _isCondensedToolbar = s.CondensedGalleryToolbar;
        _browsePanelWidth = s.BrowsePanelWidth >= 200 ? s.BrowsePanelWidth : 350;
        _r18Filter = s.GalleryR18Filter?.ToLowerInvariant() switch
        {
            "all" => "all",
            "only" => "only",
            "safe" => "safe",
            _ => s.GalleryShowR18 ? "all" : "safe"
        };
        _showR18 = _r18Filter != "safe";

        // Clean up stale active jobs from a previous session.
        // On a fresh app launch, nothing is actually running, so any job left in
        // Queued/Pending/Running status from before is dead state we should clear.
        _ = Task.Run(async () =>
        {
            try
            {
                var jobs = await _coordinator.GetJobsAsync();
                foreach (var j in jobs)
                {
                    // Placeholder queue jobs: delete outright
                    if (j.Name != null && j.Name.StartsWith("(Queued) ")
                        && j.Status == JobStatus.Pending)
                    {
                        try { await _coordinator.DeleteJobAsync(j.Id); } catch { }
                        continue;
                    }
                    // Real jobs left in active state from a prior session — mark
                    // as Cancelled so the user can see what was interrupted but
                    // they no longer occupy concurrency slots.
                    if (j.Status is JobStatus.Pending or JobStatus.Running)
                    {
                        try
                        {
                            j.Status = JobStatus.Cancelled;
                            j.CompletedAt = DateTime.UtcNow;
                            j.ErrorMessage ??= "Interrupted by app restart";
                            await _jobRepository.SaveJobAsync(j);
                            _coordinator.NotifyJobSaved(j);
                        }
                        catch (Exception ex)
                        {
                            Logger.LogWarning(ex, "Failed to clean stale job {Id}", j.Id);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Failed to clean orphan jobs");
            }
        });

        // Only load on first construction - singleton means this only fires once
        _ = LoadFollowedArtistsAsync();
        VisibleArtworks.CollectionChanged += (_, __) => OnVisibleArtworksChanged();
        FilteredArtworks.CollectionChanged += (_, __) =>
        {
            OnPropertyChanged(nameof(HasArtworks));
            UpdateArtworkCountStatus();
        };
        ViewerTabs.CollectionChanged += OnViewerTabsChanged;

        // Keep queued artist count in sync for Copy All button label
        QuickClipboardService.ClipboardChanged += () =>
        {
            QueuedArtistCount = QuickClipboardService.QueuedArtistCount;
        };

        // Rebuild filters when settings change (excluded tags, R18Mode, blur setting)
        _settingsService.Changed += (_, _) =>
        {
            // Only re-filter when a filter-relevant setting changed — this event fires on every
            // settings write, and rebuilding the whole gallery each time made tab switches slow.
            var s = _settingsService.Current;
            var sig = (s.R18Mode, s.R18Type, s.BlurR18Content, s.FilterAiGenerated, BlocklistSignature(s));
            if (sig != _filterSignature)
            {
                _filterSignature = sig;
                Dispatcher.UIThread.Post(() =>
                {
                    OnPropertyChanged(nameof(ShowR18Buttons));
                    // Apply blur setting to existing R-18 cards
                    ApplyBlurSetting(_settingsService.Current.BlurR18Content);
                    RebuildFilteredArtworks();
                });
            }
            // Sync shared CardSize and toolbar layout from settings
            var shared = _settingsService.Current.CardSize;
            if (CardSize != shared) CardSize = shared;
            var condensed = _settingsService.Current.CondensedGalleryToolbar;
            if (IsCondensedToolbar != condensed)
            {
                if (Dispatcher.UIThread.CheckAccess()) IsCondensedToolbar = condensed;
                else Dispatcher.UIThread.Post(() => IsCondensedToolbar = condensed);
            }
        };
        InitArtistTabs();
    }

    private (R18Mode, R18TypeFilter, bool, bool, int)? _filterSignature;

    private static int BlocklistSignature(AppSettings s)
    {
        var h = new HashCode();
        foreach (var e in s.BlocklistEntries) { h.Add(e.Type); h.Add(e.Value); h.Add(e.Scope); }
        return h.ToHashCode();
    }

    partial void OnViewModeChanged(GalleryViewMode value)
    {
        OnPropertyChanged(nameof(IsGridView));
        OnPropertyChanged(nameof(IsListView));
        _settingsService.Update(s => s.GalleryViewMode = value == GalleryViewMode.List ? "List" : "Grid");
    }

    partial void OnShowTagsChanged(bool value)
        => _settingsService.Update(s => s.ShowTags = value);

    partial void OnShowInfoChanged(bool value)
        => _settingsService.Update(s => s.ShowInfo = value);

    [ObservableProperty] private bool _isCondensedToolbar;
    public bool IsExpandedToolbar => !IsCondensedToolbar;

    partial void OnIsCondensedToolbarChanged(bool value)
    {
        OnPropertyChanged(nameof(IsExpandedToolbar));
        if (_settingsService.Current.CondensedGalleryToolbar != value)
            _settingsService.Update(s => s.CondensedGalleryToolbar = value);
    }

    partial void OnShowBadgesChanged(bool value)
        => _settingsService.Update(s => s.ShowBadges = value);

    partial void OnInlineViewerCardChanged(ArtworkCardViewModel? value)
    {
        OnPropertyChanged(nameof(IsInlineViewerOpen));
        // Library files without a pixiv id ("local-…") aren't pixiv views, so they stay out of History.
        if (value != null && value.HasPixivId && _historyRepository != null && !_settingsService.ActiveIncognitoEnabled)
        {
            var entry = new Pikura.Core.Data.ViewedHistoryEntry
            {
                ArtworkId = value.Id,
                Title = value.Title,
                UserId = value.UserId,
                UserName = value.UserName,
                // Library cards have no pixiv thumbnail URL — their local file serves as the thumbnail.
                ThumbnailUrl = string.IsNullOrEmpty(value.ThumbnailUrl) ? value.LocalPath : value.ThumbnailUrl,
                IllustType = value.IllustType,
                XRestrict = value.IsR18G ? 2 : value.IsR18 ? 1 : 0,
                PageCount = value.PageCount,
                Tags = value.Tags,
                AiType = value.Artwork.AiType > 0 ? value.Artwork.AiType : null,
                ViewedAt = DateTime.UtcNow,
            };
            _ = _historyRepository.RecordViewAsync(entry);
        }
    }

    public bool IsLibraryTab => SelectedViewerTab?.Source == "Library";

    partial void OnSelectedViewerTabChanged(ViewerTab? value)
    {
        if (!_restoringTabs)
        {
            RefreshViewerTabGroupLayout();
            SaveViewerTabsState();
        }
        OnPropertyChanged(nameof(IsLibraryTab));
        OnPropertyChanged(nameof(SelectedNovel));
        OnPropertyChanged(nameof(IsNovelTabSelected));
        InlineViewerCard = value?.Card;
        // Keep InlineViewerCardList in sync so the counter works for non-tab viewers too
        InlineViewerCardList = value?.NavList.Count > 0 ? value.NavList : null;
        OnPropertyChanged(nameof(IsCollageMode));
        OnPropertyChanged(nameof(IsViewingCollageImage));
        OnPropertyChanged(nameof(IsCollageGridVisible));
        OnPropertyChanged(nameof(CollageItems));
        OnPropertyChanged(nameof(HasStoredCollage));
        OnPropertyChanged(nameof(CanReturnToCollage));
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
        NotifyCollageTargetsChanged();
        ReturnToCollageCommand.NotifyCanExecuteChanged();
    }

    partial void OnShowPreviewChanged(bool value)
    {
        _settingsService.Update(s => s.ShowPreview = value);
    }

    /// <summary>When true (during splitter drag), property changes won't persist to disk.</summary>
    public bool IsResizingPanel { get; set; }

    partial void OnBrowsePanelWidthChanged(double value)
    {
        if (IsResizingPanel) return;
        _settingsService.Update(s => s.BrowsePanelWidth = value);
    }

    partial void OnShowR18Changed(bool value)
    {
        if (_syncingR18) return;
        _syncingR18 = true;
        try
        {
            R18Filter = value ? "all" : "safe";
        }
        finally { _syncingR18 = false; }
    }

    partial void OnCardHeightModeChanged(CardHeightMode value)
    {
        IsFixedHeight = value == CardHeightMode.Fixed;
        IsNaturalHeight = value == CardHeightMode.Natural;
        SetFixedHeightCommand.NotifyCanExecuteChanged();
        SetNaturalHeightCommand.NotifyCanExecuteChanged();
        _settingsService.Update(s => s.CardHeightMode = value == CardHeightMode.Natural ? "Natural" : "Fixed");
    }

    partial void OnCardSizeChanged(int value)
    {
        OnPropertyChanged(nameof(FixedCardTotalHeight));
        _settingsService.Update(s => s.CardSize = value);
    }

    partial void OnArtistFilterChanged(string value) => RebuildFilteredArtists();

    partial void OnSortModeChanged(ArtworkSortMode value)
    {
        RebuildFilteredArtworks();
        _settingsService.Update(s => s.SortModeIndex = (int)value);
    }
    partial void OnTagIncludeFilterChanged(string value) => RebuildFilteredArtworks();
    partial void OnTagExcludeFilterChanged(string value) => RebuildFilteredArtworks();
    partial void OnDateFromChanged(DateTime? value) => RebuildFilteredArtworks();
    partial void OnDateToChanged(DateTime? value) => RebuildFilteredArtworks();

    private void RebuildFilteredArtists()
    {
        OnPropertyChanged(nameof(HasArtists));
        var q = ArtistFilter.Trim();
        var saved = SelectedArtist;

        _suppressArtistChanged = true;
        try
        {
            // Incremental diff instead of Clear()+re-Add() — this is called once per incoming
            // page batch while ~1600 followed artists paginate in (17+ times per load), and a
            // blunt Clear() briefly empties the sidebar ListBox on every single call, causing
            // a visible flicker/scroll-reset each time instead of just growing smoothly.
            List<ArtistCardViewModel> desired = string.IsNullOrEmpty(q)
                ? Artists.ToList()
                : Artists.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                      || a.UserId.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            SyncArtistCollection(FilteredArtists, desired);

            // Restore selection without re-triggering artwork load
            if (saved != null && FilteredArtists.Contains(saved))
                SelectedArtist = saved;
        }
        finally
        {
            _suppressArtistChanged = false;
        }
    }

    /// <summary>Updates <paramref name="dst"/> in place to match <paramref name="desired"/>
    /// (same items, same order) without ever fully clearing it — see the identical helper in
    /// BookmarksViewModel for the full rationale.</summary>
    private static void SyncArtistCollection(ObservableCollection<ArtistCardViewModel> dst, List<ArtistCardViewModel> desired)
    {
        var desiredSet = new HashSet<ArtistCardViewModel>(desired);
        for (int i = dst.Count - 1; i >= 0; i--)
            if (!desiredSet.Contains(dst[i])) dst.RemoveAt(i);

        for (int i = 0; i < desired.Count; i++)
        {
            if (i < dst.Count && ReferenceEquals(dst[i], desired[i])) continue;
            var existingIndex = dst.IndexOf(desired[i]);
            if (existingIndex >= 0) dst.Move(existingIndex, i);
            else dst.Insert(i, desired[i]);
        }
    }

    public void RebuildFilteredArtworks()
    {
        if (_filterRebuildDeferral > 0) { _filterRebuildPending = true; return; }
        var inc = TagIncludeFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var exc = TagExcludeFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IEnumerable<ArtworkCardViewModel> src = VisibleArtworks;

        // 3-way R-18 filter logic (Safe | All | R-18 Only) respecting global R18Mode & R18TypeFilter
        var r18Mode = _settingsService.Current.R18Mode;
        var r18Type = _settingsService.Current.R18Type;

        if (r18Mode == R18Mode.Off || _r18Filter == "safe")
        {
            src = src.Where(a => !a.IsR18);
        }
        else if (_r18Filter == "only" || r18Mode == R18Mode.Only)
        {
            src = r18Type switch
            {
                R18TypeFilter.Both => src.Where(a => a.IsR18),
                R18TypeFilter.R18 => src.Where(a => a.IsR18 && !a.IsR18G),
                R18TypeFilter.R18G => src.Where(a => a.IsR18G),
                _ => src.Where(a => a.IsR18)
            };
        }
        // _r18Filter == "all" with R18Mode.Show shows both safe and R-18 artworks.
        
        // AI-generated content filtering
        if (_settingsService.Current.FilterAiGenerated)
        {
            src = src.Where(a => !a.IsAi);
        }
        
        if (inc.Length > 0)
            src = src.Where(a => inc.All(t => a.Tags.Any(tag => tag.Contains(t, StringComparison.OrdinalIgnoreCase))));
        // Local exclude filter
        if (exc.Length > 0)
            src = src.Where(a => !exc.Any(t => a.Tags.Any(tag => tag.Contains(t, StringComparison.OrdinalIgnoreCase))));
        // Unified blocklist filter for the Gallery tab
        src = src.Where(a => !_settingsService.Current.IsArtworkHidden("Gallery", a.UserId, a.UserName, a.Title, a.Tags, a.IsAi));
        if (DateFrom.HasValue)
            src = src.Where(a => a.DateCreated >= DateFrom.Value);
        if (DateTo.HasValue)
            src = src.Where(a => a.DateCreated <= DateTo.Value.AddDays(1));
        src = SortMode switch
        {
            ArtworkSortMode.TitleAsc      => src.OrderBy(a => a.Title),
            ArtworkSortMode.TitleDesc     => src.OrderByDescending(a => a.Title),
            ArtworkSortMode.NewestFirst   => src.OrderByDescending(a => a.DateCreated),
            ArtworkSortMode.OldestFirst   => src.OrderBy(a => a.DateCreated),
            ArtworkSortMode.PagesDesc     => src.OrderByDescending(a => a.PageCount),
            _                             => src,
        };

        _navigableArtworks = src.ToList();
        src = _navigableArtworks;

        // Apply pagination if enabled
        if (UsePagination)
        {
            var totalItems = _navigableArtworks.Count;
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)ItemsPerPage));
            CurrentPage = Math.Clamp(CurrentPage, 1, TotalPages);
            CanGoPrevious = CurrentPage > 1;
            CanGoNext = CurrentPage < TotalPages;

            src = src.Skip((CurrentPage - 1) * ItemsPerPage).Take(ItemsPerPage);
        }

        FilteredArtworks.Clear();
        foreach (var a in src) FilteredArtworks.Add(a);
        foreach (var a in FilteredArtworks)
            if (a.Thumbnail is null && !a.IsThumbnailLoading)
                _ = a.LoadThumbnailAsync(_imageLoader);
    }

    [RelayCommand] private void SetFixedHeight() => CardHeightMode = CardHeightMode.Fixed;
    [RelayCommand] private void SetNaturalHeight() => CardHeightMode = CardHeightMode.Natural;

    [RelayCommand]
    public async Task SearchByTagAsync(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;

        // Cancel any in-progress artist/tag load, then take ownership of the CTS
        // so that a concurrent LoadArtistArtworksAsync can't cancel our search request.
        _artworkLoadCts?.Cancel();
        _artworkLoadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _artworkLoadCts = cts;

        // Search is restricted to followed artists via the local index — the
        // dedicated "Search" tab (GlobalSearchViewModel) covers global Pixiv search.
        SetStatus("Gallery_SearchingFollowed", tag);
        IsLoading = true;
        IsRecentFeedActive = false;

        try
        {
            if (_indexService is null)
            {
                SetStatus("Gallery_SearchIndexUnavailable");
                return;
            }

            // Remember what the user was viewing so clearing the search bar can restore it.
            BackupSearchState();

            var incTags = TagIncludeFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var excTags = TagExcludeFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var (rows, total) = await _indexService.SearchAsync(tag, incTags, excTags, 0, 96, cts.Token);

            // Clear current view
            VisibleArtworks.Clear();
            SelectedArtist = null; // No specific artist for tag search
            _currentArtistAllIds = [];
            _currentArtistLoadedCount = 0;
            CanLoadMore = false;
            ArtworksTotal = total;

            if (rows.Count == 0)
            {
                ShowSearchInfo = true;
                SearchInfoText = Pikura.Avalonia.Localization.LocalizationService.F("Gallery_TagFollowedResults", tag, 0);
                SetStatus("Gallery_NoFollowedResults", tag);
                IsSearchActive = true;
                return;
            }

            // Prepare batch of artwork cards
            var batch = new List<ArtworkCardViewModel>();
            foreach (var row in rows)
            {
                if (_settingsService.Current.R18Mode == R18Mode.Off && row.XRestrict >= 1) continue;
                var preview = IndexedArtworkToPreview(row);
                batch.Add(new ArtworkCardViewModel(preview)
                {
                    IsFollowed = true, // index only contains followed artists
                    IsBlurred = _settingsService.Current.BlurR18Content && row.XRestrict >= 1
                });
            }

            // Add batch to UI
            AddArtworkCardsBatch(batch);

            // Show info bar with search context
            ShowSearchInfo = true;
            SearchInfoText = Pikura.Avalonia.Localization.LocalizationService.F("Gallery_TagFollowedResults", tag, VisibleArtworks.Count);
            IsSearchActive = true;

            SetStatus("Gallery_FoundFollowedResults", VisibleArtworks.Count, tag);
        }
        catch (Exception ex)
        {
            StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_SearchFailed"] + ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static ArtworkPreview IndexedArtworkToPreview(Pikura.Core.Data.IndexedArtwork row) => new()
    {
        Id = row.ArtworkId,
        Title = row.Title,
        UserId = row.ArtistUserId,
        UserName = row.ArtistUserName,
        ThumbnailUrl = row.ThumbnailUrl,
        IllustType = row.IllustType,
        XRestrict = row.XRestrict,
        AiType = row.AiType,
        PageCount = row.PageCount,
        Width = row.Width,
        Height = row.Height,
        Tags = row.Tags,
        CreateDate = row.CreateDate,
    };

    [RelayCommand]
    private async Task SearchByIdAsync()
    {
        var raw = IdSearchQuery.Trim();

        // Clearing the search bar returns the user to the gallery they were viewing.
        if (string.IsNullOrEmpty(raw))
        {
            await ClearSearchAndReturnAsync();
            return;
        }

        SetStatus("Gallery_SearchingFor", raw);
        IsLoading = true;

        try
        {
            // u: prefix = artist ID
            if (raw.StartsWith("u:", StringComparison.OrdinalIgnoreCase))
            {
                var userId = raw[2..].Trim();
                await LoadArtistByIdAsync(userId);
            }
            // a: prefix = artist name search
            else if (raw.StartsWith("a:", StringComparison.OrdinalIgnoreCase))
            {
                var artistName = raw[2..].Trim();
                await SearchArtistByNameAsync(artistName);
            }
            // all digits = artwork ID
            else if (raw.All(char.IsDigit))
            {
                await LoadArtworkByIdAsync(raw);
            }
            // otherwise = tag/title search
            else
            {
                if (SearchScope == GallerySearchScope.CurrentArtist)
                    await SearchCurrentArtistAsync(raw);
                else
                    await SearchByTagAsync(raw);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_SearchFailed"] + ex.Message;
        }
        finally { IsLoading = false; }
    }

    /// <summary>Remembers the current artwork list and context so a later clear can restore it.</summary>
    private void BackupSearchState()
    {
        if (_searchBackup != null) return;
        _searchBackup = VisibleArtworks.ToList();
        _searchPreviousArtist = SelectedArtist;
        _searchWasRecentFeedActive = IsRecentFeedActive;
    }

    /// <summary>Performs a local keyword search over the currently displayed artworks.</summary>
    private async Task SearchCurrentArtistAsync(string query)
    {
        IsRecentFeedActive = false;
        CanLoadMore = false;
        BackupSearchState();

        var q = query;
        var filtered = _searchBackup!.Where(a =>
            a.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            a.UserName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            a.Tags.Any(tag => tag.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();

        VisibleArtworks.Clear();
        AddArtworkCardsBatch(filtered);

        ShowSearchInfo = true;
        SearchInfoText = Pikura.Avalonia.Localization.LocalizationService.F("Gallery_QueryInArtist", query, VisibleArtworks.Count);
        IsSearchActive = true;
        SetStatus("Gallery_FoundInArtist", VisibleArtworks.Count, query);

        await Task.CompletedTask;
    }

    /// <summary>Clears an active search and restores the previous gallery view.</summary>
    [RelayCommand]
    private async Task ClearSearchAndReturnAsync()
    {
        if (_searchBackup != null)
        {
            VisibleArtworks.Clear();
            AddArtworkCardsBatch(_searchBackup);
            _searchBackup = null;
        }
        else if (SelectedArtist != null)
        {
            await LoadArtistArtworksAsync(SelectedArtist);
        }
        else if (IsRecentFeedActive)
        {
            await LoadRecentWorksAsync();
        }
        else
        {
            VisibleArtworks.Clear();
        }

        // Restore the artist that was active before the search.
        if (_searchPreviousArtist != null)
        {
            _suppressArtistChanged = true;
            try { SelectedArtist = _searchPreviousArtist; }
            finally { _suppressArtistChanged = false; }
        }

        IsRecentFeedActive = _searchWasRecentFeedActive;
        IsSearchActive = false;
        ShowSearchInfo = false;
        IdSearchQuery = string.Empty;
        SetStatus("Gallery_SearchCleared");
    }

    public async Task SearchArtistByNameAsync(string artistName)
    {
        SetStatus("Gallery_Status_SearchingArtist", artistName);

        try
        {
            var users = await _pixivClient.SearchArtistsAsync(artistName, ct: _artworkLoadCts?.Token ?? CancellationToken.None);

            if (users is null || users.Count == 0)
            {
                SetStatus("Gallery_Status_NoArtists", artistName);
                return;
            }

            // Just select the first result as a transient artist (don't add to followed list)
            var firstUser = users[0];
            var existing = Artists.FirstOrDefault(a => a.UserId == firstUser.UserId);
            if (existing != null)
            {
                SelectedArtist = existing;
            }
            else
            {
                var transient = new ArtistCardViewModel(new FollowedArtist
                {
                    UserId = firstUser.UserId,
                    UserName = firstUser.UserName,
                    ProfileImageUrl = firstUser.ProfileImageUrl,
                    Following = false
                });
                SelectedArtist = transient;
                ShowSearchInfo = true;
                SearchInfoText = Pikura.Avalonia.Localization.LocalizationService.F("Gallery_ViewingNotFollowed", transient.Name, users.Count, artistName);
            }

            SetStatus("Gallery_Status_ArtistsFound", users.Count, artistName);
        }
        catch (Exception ex)
        {
            SetStatus("Gallery_Status_ArtistSearchFailed", ex.Message);
        }
    }

    [RelayCommand]
    public async Task LoadArtistByIdAsync(string userId)
    {
        IsIdSearchMode = false;
        IsRecentFeedActive = false;
        // Kick off the artwork-ID-list fetch immediately, in parallel with whatever else
        // this method does before the gallery load actually starts (checking the followed
        // list, and — for unfollowed artists — fetching the artist profile below). Without
        // this, those steps ran strictly before LoadArtistArtworksAsync's own fetch of the
        // same data, adding a full extra network round trip to the time-to-first-card.
        // Cached artists (in memory or on disk) reopen without a network request.
        if (!_artworkCache.ContainsKey(userId)
            && !_profilePrefetch.ContainsKey(userId)
            && !Pikura.Core.Services.PixivMetadataCache.TryGetArtistGallery(userId, out _))
        {
            _profilePrefetch[userId] = _pixivClient.GetUserProfileAllAsync(userId);
        }
        var navigation = _artistTabNavigation;

        // First, check if already in followed artists list — if so, just select
        var existing = Artists.FirstOrDefault(a => a.UserId == userId);
        if (existing != null)
        {
            // An artist-list search that hides them would leave nothing to scroll to.
            if (!FilteredArtists.Contains(existing) && !string.IsNullOrEmpty(ArtistFilter))
                ArtistFilter = string.Empty;
            if (SelectedArtist?.UserId != existing.UserId)
                SelectedArtist = existing;
            else
                _artistLoadTask = LoadArtistArtworksAsync(existing);
            RevealArtistRequested?.Invoke();
            await _artistLoadTask;
            return;
        }

        // Not in followed list: if we have a fresh on-disk gallery snapshot for this artist,
        // construct the transient artist directly without firing GetArtistAsync on reboot.
        if (Pikura.Core.Services.PixivMetadataCache.TryGetArtistGallery(userId, out var cachedTransient)
            && cachedTransient is { Previews.Count: > 0 })
        {
            var cachedName = cachedTransient.Previews.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.UserName))?.UserName ?? userId;
            var cachedArtist = new ArtistCardViewModel(new FollowedArtist
            {
                UserId = userId,
                UserName = cachedName,
                Following = false
            });
            ShowSearchInfo = true;
            SearchInfoText = Pikura.Avalonia.Localization.LocalizationService.F("Gallery_ViewingTransient", cachedArtist.Name);
            SelectedArtist = cachedArtist;
            await _artistLoadTask;
            return;
        }

        // Not in followed list: load as transient artist (don't add to Artists list)
        var info = await _pixivClient.GetArtistAsync(userId);
        // The user switched Gallery tabs while this artist was looking up; don't load them into the new tab.
        if (navigation != _artistTabNavigation) return;
        if (info == null) { SetStatus("Gallery_Status_ArtistNotFound", userId); return; }
        var transient = new ArtistCardViewModel(new FollowedArtist
        {
            UserId = info.UserId,
            UserName = info.Name,
            ProfileImageUrl = info.ImageUrl,
            Following = info.IsFollowed
        });
        // Setting SelectedArtist triggers OnSelectedArtistChanged which loads artworks
        // (which in turn updates StatusMessage to "Name — X / Y works" when complete).
        _ = transient.LoadAvatarAsync(_imageLoader);
        ShowSearchInfo = true;
        SearchInfoText = Pikura.Avalonia.Localization.LocalizationService.F("Gallery_ViewingTransient", transient.Name);
        SelectedArtist = transient;
        await _artistLoadTask;
    }

    [RelayCommand]
    public async Task LoadArtworkByIdAsync(string artworkId)
    {
        var card = await BuildCardForArtworkAsync(artworkId);
        if (card == null) return;

        OpenInlineViewer(card);
        // This command is the entry point for "show this specific artwork" requests that can
        // originate from anywhere (Hoshi chat's "Open" button, an AI-recommended result, etc.),
        // including tabs other than Gallery — those callers first switch MainContentControl to
        // the Gallery view, then call this. But GalleryView's side viewer visibility is gated by
        // ShowPreview, which was never flipped on here, so the artwork loaded into
        // InlineViewerCard with nothing on screen to display it if the panel wasn't already
        // open (e.g. arriving fresh from Discover/Bookmarks/Rankings).
ShowPreview = true;
        _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);
        SetStatus("Gallery_ViewingArtwork", artworkId);
    }

    /// <summary>
    /// Fetches an artwork by ID and opens it in a new viewer tab. Used by Hoshi chat
    /// quick actions so each artwork opens in its own tab rather than replacing the
    /// current one.
    /// </summary>
    public async Task OpenArtworkByIdInNewTabAsync(string artworkId)
    {
        var card = await BuildCardForArtworkAsync(artworkId);
        if (card == null) return;

        var list = new List<ArtworkCardViewModel> { card };
        OpenInNewTab(card, list, list.Count, null, "Hoshi");
ShowPreview = true;
        _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);
        SetStatus("Gallery_OpenedInNewTab", artworkId);
    }

    private async Task<ArtworkCardViewModel?> BuildCardForArtworkAsync(string artworkId)
    {
        var b = await _pixivClient.GetArtworkDetailAsync(artworkId);
        if (b == null) { SetStatus("Gallery_ArtworkNotFound", artworkId); return null; }
        var preview = new ArtworkPreview
        {
            Id = b.IllustId ?? artworkId,
            Title = b.IllustTitle ?? artworkId,
            UserName = b.UserName ?? string.Empty,
            UserId = b.UserId ?? string.Empty,
            ThumbnailUrl = b.ThumbnailUrl,
            PageCount = b.PageCount > 0 ? b.PageCount : 1,
            IllustType = b.IllustType,
            XRestrict = b.XRestrict,
            AiType = b.AiType,
            Width = b.Width,
            Height = b.Height,
            BookmarkCount = b.BookmarkCount,
            LikeCount = b.LikeCount,
            ViewCount = b.ViewCount,
            Tags = b.Tags?.Tags?.Select(t => t.Tag ?? string.Empty).ToList() ?? []
        };
        var vm = new ArtworkCardViewModel(preview) { IsFollowed = IsArtistFollowed(preview.UserId) };
        _ = vm.LoadThumbnailAsync(_imageLoader);
        return vm;
    }

    /// <summary>
    /// Applies or removes blur from all R-18 cards based on the BlurR18Content setting.
    /// Called when the setting changes.
    /// </summary>
    public void ApplyBlurSetting(bool shouldBlur)
    {
        foreach (var card in VisibleArtworks)
        {
            if (card.IsR18)
            {
                card.IsBlurred = shouldBlur;
            }
        }
    }

    partial void OnUsePaginationChanged(bool value)
    {
        // Keep the user's place: Pages opens on the page holding the topmost visible card, and
        // autoload shows the full list scrolled to it — instead of jumping back to the top.
        var anchor = ScrollAnchor.Capture() as ArtworkCardViewModel;
        _settingsService.Update(s => s.GalleryUsePagination = value);
        if (value) MovePageTo(anchor);
        UpdatePagination();
        ScrollAnchor.ScrollTo(anchor);
    }

    partial void OnItemsPerPageChanged(int value)
    {
        _settingsService.Update(s => s.GalleryItemsPerPage = value);
        if (UsePagination)
        {
            // Stay on the page that holds the card that was at the top.
            var anchor = ScrollAnchor.Capture() as ArtworkCardViewModel;
            MovePageTo(anchor);
            UpdatePagination();
            ScrollAnchor.ScrollTo(anchor);
        }
    }

    /// <summary>Sets <see cref="CurrentPage"/> to the page containing <paramref name="card"/>
    /// (page 1 when it isn't in the list).</summary>
    private void MovePageTo(ArtworkCardViewModel? card)
    {
        var perPage = Math.Max(1, ItemsPerPage);
        TotalPages = Math.Max(1, (int)Math.Ceiling(_navigableArtworks.Count / (double)perPage));
        var index = card == null ? -1 : _navigableArtworks.IndexOf(card);
        CurrentPage = index < 0 ? 1 : index / perPage + 1;
    }

    /// <summary>Asks the view to scroll the artist list to <see cref="SelectedArtist"/>.</summary>
    public event Action? RevealArtistRequested;

    /// <summary>Loads up to 10 more pages of the current artist's gallery until <paramref name="artworkId"/>
    /// is in it, so it sits at its real position with every newer artwork before it. Null when it
    /// can't be reached or a filter hides it.</summary>
    public async Task<ArtworkCardViewModel?> LoadUntilArtworkAsync(string? artworkId)
    {
        if (string.IsNullOrEmpty(artworkId) || SelectedArtist is not { } artist) return null;
        var ct = _artworkLoadCts?.Token ?? CancellationToken.None;
        ArtworkCardViewModel? card;
        for (var loads = 0; (card = _navigableArtworks.FirstOrDefault(c => c.Id == artworkId)) == null; loads++)
        {
            // Loaded but hidden by a filter: more pages won't make it visible.
            if (VisibleArtworks.Any(c => c.Id == artworkId)) return null;
            if (loads >= 10 || !CanLoadMore || ct.IsCancellationRequested
                || !ReferenceEquals(SelectedArtist, artist)
                || !await TryLoadMoreArtworksAsync(artist, ct))
                return null;
            UpdateCache(artist);
            SyncViewerTabNavList();
        }
        return card;
    }

    /// <summary>Brings <paramref name="artworkId"/> into view in the current artist's gallery — turning
    /// to its page, or loading up to 10 more pages until it appears — and briefly outlines it.</summary>
    public async Task RevealArtworkAsync(string? artworkId)
    {
        if (await LoadUntilArtworkAsync(artworkId) is not { } card) return;
        // Lone tabs showing this artwork now navigate the artist's gallery, so their counter shows the
        // artwork's real position (e.g. 12 / 49) instead of 1 / 1. Tabs with their own list (Rankings,
        // Search, Bookmarks…) keep it.
        foreach (var tab in ViewerTabs.Where(t => !t.IsCollage && t.NavList.Count <= 1 && t.Card?.Id == artworkId).ToList())
            AdoptTabIntoGallery(tab);
        if (UsePagination)
        {
            MovePageTo(card);
            UpdatePagination();
        }
        ScrollAnchor.ScrollTo(card);
        card.IsRevealed = true;
        await Task.Delay(TimeSpan.FromSeconds(4));
        card.IsRevealed = false;
    }

    [RelayCommand] private void SetGridView() => ViewMode = GalleryViewMode.Grid;
    [RelayCommand] private void SetListView() => ViewMode = GalleryViewMode.List;

    // Pagination commands
    [RelayCommand] private void TogglePagination() => UsePagination = !UsePagination;

    [RelayCommand]
    private void FirstPage()
    {
        if (CurrentPage > 1)
        {
            CurrentPage = 1;
            UpdatePagination();
        }
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (CurrentPage > 1)
        {
            CurrentPage--;
            UpdatePagination();
        }
    }

    [RelayCommand]
    private void NextPage()
    {
        if (CurrentPage < TotalPages)
        {
            CurrentPage++;
            UpdatePagination();
        }
    }

    [RelayCommand]
    private void LastPage()
    {
        if (CurrentPage < TotalPages)
        {
            CurrentPage = TotalPages;
            UpdatePagination();
        }
    }

    [RelayCommand]
    private void GoToPage(int page)
    {
        if (page >= 1 && page <= TotalPages)
        {
            CurrentPage = page;
            UpdatePagination();
        }
    }

    [RelayCommand]
    private void SetItemsPerPage(int count)
    {
        ItemsPerPage = count; // OnItemsPerPageChanged keeps the current position
    }

    partial void OnCurrentPageChanged(int value)
    {
        // Validate page bounds and update pagination when user enters a page number
        if (UsePagination)
        {
            var clampedValue = Math.Clamp(value, 1, Math.Max(1, TotalPages));
            if (clampedValue != value)
            {
                CurrentPage = clampedValue; // Fix out-of-bounds
                return; // OnPropertyChanged will trigger again
            }
            UpdatePagination();
        }
    }

    private void UpdatePagination()
    {
        if (!UsePagination)
        {
            // Show all artworks when pagination is off
            RebuildFilteredArtworks();
            return;
        }

        // Calculate total pages
        var totalItems = VisibleArtworks.Count;
        TotalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)ItemsPerPage));

        // Ensure current page is valid
        CurrentPage = Math.Clamp(CurrentPage, 1, TotalPages);

        // Update navigation buttons
        CanGoPrevious = CurrentPage > 1;
        CanGoNext = CurrentPage < TotalPages;

        RebuildFilteredArtworks();
    }

    // Items per page options
    public int[] ItemsPerPageOptions { get; } = { 10, 20, 50, 100 };

    /// <summary>
    /// Loads followed artists from Pixiv. Only adds new artists not already in the list.
    /// </summary>
    [RelayCommand]
    private async Task LoadFollowedArtistsAsync()
    {
        if (Interlocked.Exchange(ref _loadingArtistsGuard, 1) == 1) return;

        var isInitialLoad = Artists.Count == 0;
        if (isInitialLoad) LoadFollowedArtistsCache();
        IsLoadingArtists = true;
        ArtistsLoadError = null;
        if (isInitialLoad)
            SetStatus("Gallery_LoadingFollowedArtists_2");

        try
        {
            if (string.IsNullOrWhiteSpace(_settingsService.Current.UserId))
            {
                if (isInitialLoad) SetStatus("Gallery_ValidatingSession");
                await _pixivClient.ValidateSessionAsync();
            }

            var userId = _settingsService.Current.UserId;
            if (string.IsNullOrWhiteSpace(userId))
            {
                SetStatus("Gallery_SignInToSeeFollowedArtists");
                return;
            }

            if (isInitialLoad) ArtistsLoaded = false;
            const int limit = 96; // Larger page size to reduce API calls
            var seenLock = new object();
            // Seed 'seen' inside the lock so the initial read of Artists is
            // consistent with the locked writes done by parallel page tasks.
            var seen = new HashSet<string>();
            lock (seenLock)
            {
                foreach (var a in Artists)
                    seen.Add(a.UserId);
            }
            var realTotal = 0;

            // Step 1: Fetch first page of public AND private in parallel to get totals
            var firstPagesTask = Task.WhenAll(
                _pixivClient.GetFollowedArtistsAsync(userId, 0, limit, hidden: false),
                _pixivClient.GetFollowedArtistsAsync(userId, 0, limit, hidden: true));
            var firstPages = await firstPagesTask;

            // Add first page results immediately so UI shows something
            foreach (var page in firstPages)
            {
                if (page?.Users == null) continue;
                Logger.LogInformation("[FollowedArtists] First page: Total={Total} Users={Count} hidden={Hidden}",
                    page.Total, page.Users.Count, page == firstPages[1]);
                if (page.Total > 0) realTotal += page.Total;
                var batch = page.Users
                    .Where(u => { lock (seenLock) return seen.Add(u.UserId); })
                    .Select(u => new ArtistCardViewModel(u))
                    .ToList();
                if (batch.Count > 0)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        foreach (var vm in batch)
                        {
                            Artists.Add(vm);
                            _ = vm.LoadAvatarAsync(_imageLoader);
                        }
                        ArtistsTotal = Artists.Count;
                        RebuildFilteredArtists();
                    });
                }
            }
            Logger.LogInformation("[FollowedArtists] After first pages: realTotal={RealTotal} seen={Seen}", realTotal, seen.Count);

            // Step 2: Fetch remaining pages in the background so startup isn't gated on all pages.
            ArtistsLoaded = true;
            if (!IsLoading)
                SetStatus("Gallery_FollowedArtistsLoadingMore", Artists.Count);
            RebuildFilteredArtists();

            _ = Task.Run(async () =>
            {
                try
                {
                    await FetchRemainingFollowedPagesAsync(userId, firstPages, limit, seen, seenLock);

                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        ArtistsTotal = Artists.Count;
                        Logger.LogInformation("[FollowedArtists] Load complete: Artists.Count={Count} PixivTotalEstimate={Estimated}", Artists.Count, realTotal);
                        if (!IsLoading)
                            SetStatus("Gallery_FollowedArtistsCount", Artists.Count);
                        RebuildFilteredArtists();
                        SaveFollowedArtistsCache();
                    });
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "Failed to load remaining followed artists");
                }
            });
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load followed artists");
            if (Artists.Count == 0) ArtistsLoadError = ex.Message;
            StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_FailedToLoadFollowedArtists"] + ex.Message;
        }
        finally
        {
            IsLoadingArtists = false;
            Interlocked.Exchange(ref _loadingArtistsGuard, 0);
        }
    }

    /// <summary>
    /// Clears all per-account state and reloads followed artists for the newly active account.
    /// Call this after SwitchTo() or after a new login.
    /// </summary>
    public async Task SwitchAccountAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _artworkCache.Clear();
            _artworkCacheOrder.Clear();
            Pikura.Core.Services.PixivMetadataCache.ClearArtistGalleries();
            _currentArtistAllIds.Clear();
            _currentArtistLoadedCount = 0;
            SelectedArtist = null;
            VisibleArtworks.Clear();
            FilteredArtworks.Clear();
            ViewerTabs.Clear();
            InlineViewerCard = null;
        });

        // Reset Discover and Bookmarks so they reload for the new account
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var discover = AppServices.Get<DiscoverViewModel>();
                discover.RecommendedWorks.Clear();
                discover.RecommendedUsers.Clear();
                discover.FilteredWorks.Clear();

                var bookmarks = AppServices.Get<BookmarksViewModel>();
                bookmarks.PublicBookmarks.Clear();
                bookmarks.PrivateBookmarks.Clear();
                bookmarks.FilteredPublic.Clear();
                bookmarks.FilteredPrivate.Clear();
                bookmarks.ReloadLocalFavoritesPublic();
            });
        }
        catch { /* non-fatal */ }

        await RefreshFollowedArtistsAsync();
    }

    /// <summary>
    /// Refreshes the followed artists list by clearing local cache and fetching fresh data from Pixiv.
    /// </summary>
    [RelayCommand]
    private async Task RefreshFollowedArtistsAsync()
    {
        if (Interlocked.Exchange(ref _loadingArtistsGuard, 1) == 1) return;

        IsLoadingArtists = true;
        ArtistsLoadError = null;
        SetStatus("Gallery_RefreshingFollowedArtists");

        // Preserve the currently-selected artist so clearing the list (which
        // resets the bound ListBox selection to null) doesn't drop it — otherwise
        // a refresh while viewing a gallery makes Download All report
        // "select an artist first".
        var prevSelected = SelectedArtist;
        var prevSelectedId = prevSelected?.UserId;

        try
        {
            if (string.IsNullOrWhiteSpace(_settingsService.Current.UserId))
            {
                SetStatus("Gallery_ValidatingSession");
                await _pixivClient.ValidateSessionAsync();
            }

            // NOTE: keep the existing list during refresh — clearing + refilling
            // flickered empty and dropped scroll position. The final reconcile pass
            // adds new, removes unfollowed, and updates changed entries in place.

            var userId = _settingsService.Current.UserId;
            if (string.IsNullOrWhiteSpace(userId))
            {
                SetStatus("Gallery_SignInToSeeFollowedArtists");
                return;
            }
            
            var seen = new HashSet<string>();
            var seenLock = new object();
            lock (seenLock)
            {
                // Start from the CURRENT list so refresh batches only add artists
                // that aren't already shown (add/remove handled by the reconcile).
                foreach (var a in Artists) seen.Add(a.UserId);
            }
            var fetchedIds = new HashSet<string>();
            const int limit = 96;
            var realTotal = 0;

            // Parallel: load first page of public + private to get totals
            var firstPages = await Task.WhenAll(
                _pixivClient.GetFollowedArtistsAsync(userId, 0, limit, hidden: false),
                _pixivClient.GetFollowedArtistsAsync(userId, 0, limit, hidden: true));

            foreach (var page in firstPages)
            {
                if (page?.Users == null) continue;
                if (page.Total > 0) realTotal += page.Total;
                foreach (var u in page.Users) fetchedIds?.Add(u.UserId);
                var batch = page.Users
                    .Where(u => { lock (seenLock) return seen.Add(u.UserId); })
                    .Select(u => new ArtistCardViewModel(u))
                    .ToList();
                if (batch.Count > 0)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        foreach (var vm in batch)
                        {
                            Artists.Add(vm);
                            _ = vm.LoadAvatarAsync(_imageLoader);
                        }
                        RebuildFilteredArtists();
                    });
                }
            }

            // Load remaining pages (uses the same paginate-or-discover helper as initial load).
            await FetchRemainingFollowedPagesAsync(userId, firstPages, limit, seen, seenLock, fetchedIds);

            // Reconcile in place: drop unfollowed, update changed names/avatars.
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                for (var i = Artists.Count - 1; i >= 0; i--)
                    if (!fetchedIds!.Contains(Artists[i].UserId)) Artists.RemoveAt(i);
                ArtistsTotal = Artists.Count;
            });
            SaveFollowedArtistsCache();

            ArtistsTotal = Artists.Count;
            ArtistsLoaded = true;
            if (!IsLoading)
                SetStatus("Gallery_FollowedArtistsRefreshed", Artists.Count);
            RebuildFilteredArtists();

            // Restore the previously-selected artist (matched by id to the freshly
            // created instance, falling back to the original for transient artists)
            // without re-triggering a gallery reload — the gallery is already showing it.
            if (prevSelectedId != null)
            {
                var restore = Artists.FirstOrDefault(a => a.UserId == prevSelectedId) ?? prevSelected;
                if (restore != null && !ReferenceEquals(restore, SelectedArtist))
                {
                    _suppressArtistChanged = true;
                    try { SelectedArtist = restore; }
                    finally { _suppressArtistChanged = false; }
                    foreach (var card in VisibleArtworks)
                        card.IsCurrentArtist = card.UserId == restore.UserId;
                }
            }
        }
        catch (Exception ex)
        {
            if (Artists.Count == 0) ArtistsLoadError = ex.Message;
            Logger.LogError(ex, "Failed to refresh followed artists");
            StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_FailedToRefresh"] + ex.Message;
        }
        finally
        {
            IsLoadingArtists = false;
            Interlocked.Exchange(ref _loadingArtistsGuard, 0);
        }
    }

    private static string FollowedArtistsCachePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "Pikura", "followed-artists.json");

    private sealed class FollowedArtistCacheEntry
    {
        public string UserId { get; set; } = "";
        public string UserName { get; set; } = "";
        public string? ProfileImageUrl { get; set; }
    }

    /// <summary>Seed Artists from the last-known list so the page opens instantly;
    /// the network refresh then merges new/unfollowed/changed entries in place.</summary>
    private void LoadFollowedArtistsCache()
    {
        try
        {
            var path = FollowedArtistsCachePath;
            if (!File.Exists(path)) return;
            var json = File.ReadAllText(path);
            var entries = System.Text.Json.JsonSerializer.Deserialize<List<FollowedArtistCacheEntry>>(json);
            if (entries is not { Count: > 0 }) return;
            foreach (var e in entries)
            {
                if (Artists.Any(a => a.UserId == e.UserId)) continue;
                var vm = new ArtistCardViewModel(new FollowedArtist
                {
                    UserId = e.UserId,
                    UserName = e.UserName,
                    ProfileImageUrl = e.ProfileImageUrl,
                    Following = true,
                });
                Artists.Add(vm);
                _ = vm.LoadAvatarAsync(_imageLoader);
            }
            ArtistsTotal = Artists.Count;
            RebuildFilteredArtists();
        }
        catch (Exception ex) { Logger.LogWarning(ex, "Failed to load followed-artists cache"); }
    }

    private void SaveFollowedArtistsCache()
    {
        try
        {
            var entries = Artists
                .Select(a => new FollowedArtistCacheEntry
                {
                    UserId = a.UserId,
                    UserName = a.Name,
                    ProfileImageUrl = a.ProfileImageUrl,
                }).ToList();
            var dir = Path.GetDirectoryName(FollowedArtistsCachePath)!;
            Directory.CreateDirectory(dir);
            var tmp = FollowedArtistsCachePath + ".tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(entries));
            File.Move(tmp, FollowedArtistsCachePath, overwrite: true);
        }
        catch (Exception ex) { Logger.LogWarning(ex, "Failed to save followed-artists cache"); }
    }

    /// <summary>
    /// Fetches pages 2..N of the followed-artists list (one branch per public/private)
    /// and streams each batch onto <see cref="Artists"/> as it arrives.
    ///
    /// Two pagination strategies:
    /// <list type="bullet">
    ///   <item><b>Total known</b> (<c>first.Total &gt; 0</c>) — issue all remaining
    ///   pages in parallel, capped at a safety bound of 5000.</item>
    ///   <item><b>Total missing/zero</b> — fall back to sequential discovery,
    ///   walking <c>offset += limit</c> until a short or empty page arrives.
    ///   This guards against the regression in issue #18 where Pixiv occasionally
    ///   omits <c>total</c> for the <c>/following</c> endpoint, which used to
    ///   cap us at exactly the first page (e.g. 48 of 225 loaded).</item>
    /// </list>
    /// </summary>
    private async Task FetchRemainingFollowedPagesAsync(
        string userId,
        FollowingResponseBody[] firstPages,
        int limit,
        HashSet<string> seen,
        object seenLock,
        HashSet<string>? fetchedIds = null)
    {
        async Task AddBatchAsync(IReadOnlyList<FollowedArtist> users)
        {
            var batch = users
                .Where(u =>
                {
                    fetchedIds?.Add(u.UserId);
                    lock (seenLock) return seen.Add(u.UserId);
                })
                .Select(u => new ArtistCardViewModel(u))
                .ToList();
            if (batch.Count == 0) return;
            
            // Batch add to UI to reduce thread switches
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                // Add all items first, then rebuild filter once
                foreach (var vm in batch)
                {
                    Artists.Add(vm);
                }
                ArtistsTotal = Artists.Count;
                RebuildFilteredArtists();
                
                // Start avatar loading after UI update
                foreach (var vm in batch)
                {
                    _ = vm.LoadAvatarAsync(_imageLoader);
                }
            });
        }

        var tasks = new List<Task>();
        // Shared across both the public and hidden branches below — throttles how many page
        // requests run at once, scaled to the machine's capability instead of firing every
        // page unconditionally (previously up to ~50 concurrent requests for a large follow list).
        using var pageGate = new SemaphoreSlim(_deviceCapability.MaxParallelPageFetches, _deviceCapability.MaxParallelPageFetches);
        for (int idx = 0; idx < firstPages.Length; idx++)
        {
            var first = firstPages[idx];
            var hidden = idx == 1;
            Logger.LogInformation("[FollowedArtists] FetchRemaining: hidden={Hidden} first.Total={Total} first.Users.Count={Count} limit={Limit}",
                hidden, first?.Total ?? -1, first?.Users?.Count ?? -1, limit);
            // A short first page (or no page at all) means we already have everything —
            // but only when Total confirms it. If Total says there are more users than
            // what the first page returned, we must still paginate (the API can return
            // a slightly-short first page even when more pages exist, e.g. 47 of 232).
            if (first?.Users == null || first.Users.Count == 0)
            {
                Logger.LogInformation("[FollowedArtists] Skipping remaining pages for hidden={Hidden} (empty first page)", hidden);
                continue;
            }
            if (first.Users.Count < limit && (first.Total <= 0 || first.Total <= first.Users.Count))
            {
                Logger.LogInformation("[FollowedArtists] Skipping remaining pages for hidden={Hidden} (short/empty first page)", hidden);
                continue;
            }

            {
                var hiddenCapture = hidden;
                if (first.Total > 0)
                {
                    // Total is known — issue all remaining pages in parallel for maximum speed.
                    // The shared 'seen' set handles any duplicates from list drift.
                    var totalBound = Math.Min(first.Total, 5000);
                    var offsets = Enumerable.Range(1, (int)Math.Ceiling((totalBound - limit) / (double)limit) + 1)
                        .Select(i => i * limit)
                        .Where(o => o < totalBound + limit)
                        .ToList();
                    Logger.LogInformation("[FollowedArtists] Parallel fetch hidden={Hidden}: {PageCount} pages for total={Total} (max {MaxParallel} at once)",
                        hiddenCapture, offsets.Count, totalBound, _deviceCapability.MaxParallelPageFetches);
                    tasks.Add(Task.WhenAll(offsets.Select(offset => Task.Run(async () =>
                    {
                        await pageGate.WaitAsync();
                        try
                        {
                            // Retry once on transient failure (e.g. rate-limit) so a single
                            // flaky request doesn't silently drop a whole page of artists.
                            FollowingResponseBody? page = null;
                            for (int attempt = 0; attempt < 2; attempt++)
                            {
                                try
                                {
                                    page = await _pixivClient.GetFollowedArtistsAsync(userId, offset, limit, hiddenCapture);
                                    break;
                                }
                                catch (Exception ex) when (attempt == 0)
                                {
                                    Logger.LogWarning(ex, "Followed-artists fetch failed at offset {Off} (retrying)", offset);
                                    await Task.Delay(500);
                                }
                            }
                            if (page?.Users?.Count > 0)
                                await AddBatchAsync(page.Users);
                        }
                        catch (Exception ex)
                        {
                            Logger.LogWarning(ex, "Followed-artists fetch failed at offset {Off} (giving up)", offset);
                        }
                        finally
                        {
                            pageGate.Release();
                        }
                    }))));
                }
                else
                {
                    // Total unknown — sequential discovery walk until empty page.
                    tasks.Add(Task.Run(async () =>
                    {
                        int offset = limit;
                        int consecutiveEmpty = 0;
                        while (offset < 5000)
                        {
                            FollowingResponseBody? page;
                            try { page = await _pixivClient.GetFollowedArtistsAsync(userId, offset, limit, hiddenCapture); }
                            catch (Exception ex) { Logger.LogWarning(ex, "Followed-artists fetch failed at offset {Off}", offset); break; }
                            if (page?.Users == null || page.Users.Count == 0)
                            {
                                if (++consecutiveEmpty >= 2) break;
                            }
                            else
                            {
                                consecutiveEmpty = 0;
                                await AddBatchAsync(page.Users);
                            }
                            offset += limit;
                        }
                    }));
                }
            }
        }

        if (tasks.Count > 0)
            await Task.WhenAll(tasks);
    }

    /// <summary>
    /// Opens the Discover page to show recommended users to follow.
    /// </summary>
    [RelayCommand]
    private async Task DiscoverArtistsAsync()
    {
        // Navigate to Discover page and select the Users tab
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.DiscoverViewModel>();
            vm.SelectedTabIndex = 1; // Users tab
            await vm.LoadRecommendedUsersAsync();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to open Discover page");
            SetStatus("Gallery_DiscoverFeatureComingSoon");
        }
    }

    [RelayCommand]
    private async Task LoadRecentWorksAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        IsRecentFeedActive = true;
        SelectedArtist = null;
        VisibleArtworks.Clear();
        SetStatus("Gallery_LoadingRecentWorksFromFollowedArtists");
        try
        {
            var allIds = new List<ArtworkPreview>();
            for (int p = 1; p <= 3; p++)
            {
                // Always fetch all content and filter client-side (API only supports mode=all or mode=r18)
                var feed = await _pixivClient.GetNewWorksFromFollowedAsync(p, r18Only: false);
                if (feed.Thumbnails.Illusts.Count == 0) break;
                allIds.AddRange(feed.Thumbnails.Illusts);
            }
            using var deferRebuild = DeferFilterRebuild();
            foreach (var preview in allIds)
            {
                if (_settingsService.Current.R18Mode == R18Mode.Off && preview.IsR18) continue;
                var vm = new ArtworkCardViewModel(preview)
                {
                    IsFollowed = IsArtistFollowed(preview.UserId),
                    IsBlurred = _settingsService.Current.BlurR18Content && preview.IsR18
                };
                AddArtworkCard(vm);
            }
            SetStatus("Gallery_RecentWorksLoaded", VisibleArtworks.Count);
        }
        catch (Exception ex)
        {
            StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_FailedToLoadRecentWorks"] + ex.Message;
        }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    private async Task LoadMoreArtworksAsync()
    {
        if (SelectedArtist == null || !CanLoadMore) return;
        var ct = _artworkLoadCts?.Token ?? CancellationToken.None;
        if (!await TryLoadMoreArtworksAsync(SelectedArtist, ct)) return;
        UpdateCache(SelectedArtist);
        SyncViewerTabNavList();
    }

    /// <summary>When a scroll-triggered page last failed, scrolling doesn't retry until this time —
    /// otherwise every scroll event re-sent the request straight into Pixiv's rate limit.</summary>
    private DateTime _autoLoadRetryAfter;

    /// <summary>Appends the next page of the artist's artworks. These loads run from scroll events
    /// and buttons with nobody awaiting them, so a failure (e.g. Pixiv's HTTP 429 rate limit) is
    /// reported in the status bar here instead of escaping as an unobserved task exception.</summary>
    private async Task<bool> TryLoadMoreArtworksAsync(ArtistCardViewModel artist, CancellationToken ct)
    {
        // One page at a time: concurrent loads would read the same _currentArtistLoadedCount
        // offset, fetch the same batch, and advance the offset twice, skipping a page.
        try { await _pageLoadLock.WaitAsync(ct); }
        catch (OperationCanceledException) { return false; }
        try
        {
            if (SelectedArtist?.UserId != artist.UserId) return false;
            await LoadArtworkPageAsync(artist, append: true, ct);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            var rateLimited = ex is System.Net.Http.HttpRequestException
                { StatusCode: System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable };
            _autoLoadRetryAfter = DateTime.UtcNow.AddSeconds(rateLimited ? 30 : 5);
            Logger.LogWarning(ex, "Failed to load more artworks for {Artist}", artist.Name);
            if (SelectedArtist?.UserId == artist.UserId)
                StatusMessage = rateLimited
                    ? Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_LoadMoreRateLimited"]
                    : Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_FailedToLoadArtworks"] + ex.Message;
            return false;
        }
        finally { _pageLoadLock.Release(); }
    }

    private readonly SemaphoreSlim _pageLoadLock = new(1, 1);

    [RelayCommand]
    private async Task LoadAllArtworksAsync()
    {
        if (SelectedArtist == null || _currentArtistAllIds.Count == 0) return;
        var ct = _artworkLoadCts?.Token ?? CancellationToken.None;
        while (CanLoadMore && !ct.IsCancellationRequested)
        {
            if (IsLoading) { await Task.Delay(100); continue; }
            if (!await TryLoadMoreArtworksAsync(SelectedArtist, ct)) break;
        }
        UpdateCache(SelectedArtist);
        SyncViewerTabNavList();
    }

    private int _autoLoadGuard;
    /// <summary>Called by the view's scroll handler when user approaches the bottom.</summary>
    public async Task TriggerAutoLoadAsync()
    {
        if (SelectedArtist == null || !CanLoadMore || IsLoading || IsBulkDownloading) return;
        if (DateTime.UtcNow < _autoLoadRetryAfter) return;
        // A page is already loading (e.g. for RevealArtworkAsync); scrolling shouldn't queue another.
        if (_pageLoadLock.CurrentCount == 0) return;
        // Prevent re-entrance: scroll events can fire faster than the network load completes,
        // and concurrent LoadArtworkPageAsync calls would read the same _currentArtistLoadedCount
        // offset, double-incrementing it and stalling load-more prematurely.
        if (Interlocked.CompareExchange(ref _autoLoadGuard, 1, 0) != 0) return;
        try
        {
            var ct = _artworkLoadCts?.Token ?? CancellationToken.None;
            if (!await TryLoadMoreArtworksAsync(SelectedArtist, ct)) return;
            UpdateCache(SelectedArtist);
            SyncViewerTabNavList();
        }
        finally { _autoLoadGuard = 0; }
    }

    /// <summary>
    /// Pushes an updated Liked/Bookmarked/Local-favorite flag onto every currently-loaded card
    /// with a matching artwork ID — called by the artwork viewer right after a Like/Bookmark/
    /// Favorite action succeeds, so a card already on screen in this Gallery view (e.g. the same
    /// artist's gallery, or a "recent works" feed) reflects it immediately without needing a
    /// reload. Only non-null parameters are applied.
    /// </summary>
    /// <summary>
    /// Re-checks Liked/Bookmarked/Local-favorite status for every currently-loaded card against
    /// the authoritative sources (settings, local favorites, Bookmarks cache). The live push in
    /// SyncArtworkFlags only reaches a card if it's already loaded into VisibleArtworks at the
    /// moment the action happens — if you like/bookmark something while it isn't loaded here yet
    /// (e.g. you're looking at it from Bookmarks/Local Favorites instead), an already-realized
    /// card sitting in this view never gets that update on its own. Call this whenever navigating
    /// back to the Gallery so it's always correct, not just "correct if you got lucky with load
    /// order".
    /// </summary>
    public void RefreshLikedBookmarkedFavoriteFlags()
    {
        SettingsService settings;
        Pikura.Core.Services.LocalFavoritesService favorites;
        BookmarksViewModel? bookmarksVm = null;
        try { settings = AppServices.Get<SettingsService>(); } catch { return; }
        try { favorites = AppServices.Get<Pikura.Core.Services.LocalFavoritesService>(); } catch { return; }
        try { bookmarksVm = AppServices.Get<BookmarksViewModel>(); } catch { /* not initialized yet */ }

        Logger.LogInformation("[RefreshFlags/Gallery] VisibleArtworks.Count={Count} ids={Ids}",
            VisibleArtworks.Count, string.Join(",", VisibleArtworks.Select(a => a.Id).Take(50)));
        foreach (var c in VisibleArtworks)
        {
            if (string.IsNullOrEmpty(c.Id)) continue;
            c.IsLiked = settings.Current.PixivLikedArtworkIds.Contains(c.Id);
            c.IsLocalFavorite = favorites.IsFavorite(c.Id);
            if (bookmarksVm != null)
            {
                c.IsPixivBookmarked = bookmarksVm.IsKnownBookmarked(c.Id, out var isPrivate);
                c.IsPixivPrivateBookmark = isPrivate;
            }
        }
    }

    public void SyncArtworkFlags(
        string? id,
        bool? isLiked = null,
        bool? isPixivBookmarked = null,
        bool? isPixivPrivateBookmark = null,
        string? pixivBookmarkId = null,
        bool bookmarkIdProvided = false,
        bool? isLocalFavorite = null)
    {
        if (string.IsNullOrEmpty(id)) return;
        foreach (var c in VisibleArtworks)
        {
            if (c.Id != id) continue;
            if (isLiked.HasValue) c.IsLiked = isLiked.Value;
            if (isPixivBookmarked.HasValue) c.IsPixivBookmarked = isPixivBookmarked.Value;
            if (isPixivPrivateBookmark.HasValue) c.IsPixivPrivateBookmark = isPixivPrivateBookmark.Value;
            if (bookmarkIdProvided) c.PixivBookmarkId = pixivBookmarkId;
            if (isLocalFavorite.HasValue) c.IsLocalFavorite = isLocalFavorite.Value;
        }
    }

    // ─── Follow / unfollow ──────────────────────────────────────────────

    /// <summary>True when the given user id is in our followed-artists list.</summary>
    public bool IsArtistFollowed(string? userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return false;
        return Artists.Any(a => a.UserId == userId);
    }

    /// <summary>Updates the local followed-artists list and all visible cards after a follow/unfollow.</summary>
    public void SetArtistFollowed(string userId, string userName, bool followed)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;

        var existing = Artists.FirstOrDefault(a => a.UserId == userId);
        if (followed)
        {
            if (existing == null)
            {
                var artist = new ArtistCardViewModel(new FollowedArtist
                {
                    UserId = userId,
                    UserName = userName,
                    ProfileImageUrl = null,
                    Following = true
                });
                // Insert at the top — Pixiv's own followed-list sorts most-recently-followed
                // first, and a full refresh would put it there too. Adding at the end made
                // new follows invisible until the list was scrolled or manually refreshed.
                Artists.Insert(0, artist);
                // We don't have an avatar URL yet (the follow action only gives us id/name),
                // so fetch the artist's profile in the background to populate it — otherwise
                // the avatar stayed blank until a full refresh re-fetched the followed list.
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var info = await _pixivClient.GetArtistAsync(userId);
                        if (info?.ImageUrl is not { Length: > 0 } url) return;
                        artist.ProfileImageUrl = url;
                        await artist.LoadAvatarAsync(_imageLoader);
                    }
                    catch { /* non-fatal */ }
                });
            }
            else
            {
                existing.IsFollowed = true;
            }
        }
        else
        {
            if (existing != null)
                Artists.Remove(existing);
        }

        foreach (var card in VisibleArtworks)
            if (card.UserId == userId)
                card.IsFollowed = followed;

        ArtistsTotal = Artists.Count;
        RebuildFilteredArtists();
    }

    private void UpdateCache(ArtistCardViewModel artist)
    {
        _artworkCache[artist.UserId] = (
            VisibleArtworks.ToList(),
            _currentArtistAllIds.ToList(),
            ArtworksTotal,
            _currentArtistLoadedCount,
            CanLoadMore);

        // Persist lightweight metadata snapshot to disk so rebooting Pikura restores
        // open Artist tabs instantly without re-hitting Pixiv (zero startup 429s).
        if (VisibleArtworks.Count > 0)
        {
            Pikura.Core.Services.PixivMetadataCache.SetArtistGallery(
                artist.UserId,
                new Pikura.Core.Services.PixivMetadataCache.CachedArtistGallery(
                    _currentArtistAllIds.ToList(),
                    VisibleArtworks.Select(c => c.Artwork).ToList(),
                    ArtworksTotal,
                    _currentArtistLoadedCount,
                    CanLoadMore,
                    DateTimeOffset.UtcNow));
        }

        // Refresh MRU order and evict least-recently-used entries beyond capacity. We don't
        // dispose the evicted cards' Bitmaps here — a pinned viewer tab can still be holding
        // a reference to one of them — just drop the cache's own reference so the GC can
        // reclaim them once nothing else needs them.
        _artworkCacheOrder.Remove(artist.UserId);
        _artworkCacheOrder.Add(artist.UserId);
        while (_artworkCacheOrder.Count > ArtworkCacheCapacity)
        {
            // Artists open in a Gallery tab stay cached so switching tabs is instant.
            var evictId = _artworkCacheOrder.FirstOrDefault(id => !IsArtistTabOpen(id));
            if (evictId == null) break;
            _artworkCacheOrder.Remove(evictId);
            _artworkCache.Remove(evictId);
        }
    }

    /// <summary>
    /// After loading more artworks, sync the active viewer tab's NavList and TotalCount
    /// so the "X / Y" counter and prev/next navigation reflect the new cards.
    /// </summary>
    /// <summary>
    /// Points a tab at the gallery the user is now browsing — used when a tab restored at startup
    /// (which only remembers its one artwork) gets its artist loaded from fullscreen. The tab's
    /// list, counter and load-more then cover the artist's works. Left alone when the tab's
    /// artwork isn't among the loaded, filtered works, so its position stays valid.
    /// </summary>
    public void AdoptTabIntoGallery(ViewerTab tab)
    {
        if (SelectedArtist == null || tab.IsCollage || tab.Card is not { } card) return;
        if (!_navigableArtworks.Any(c => c.Id == card.Id)) return;
        tab.Source = CurrentGalleryViewerSource;
        tab.NavList.Clear();
        foreach (var c in _navigableArtworks) tab.NavList.Add(c);
        tab.TotalCount = Math.Max(ArtworksTotal, tab.NavList.Count);
        tab.LoadMoreAsync = CanLoadMore
            ? async () =>
            {
                if (!CanLoadMore) return [];
                await LoadMoreArtworksCommand.ExecuteAsync(null);
                return _navigableArtworks.ToList();
            }
            : null;
        _navListVersion++;
        OnPropertyChanged(nameof(NavListVersion));
        MergeDuplicateTabs(tab);
    }

    /// <summary>Once a tab joins the artist's gallery, other tabs on the same artwork — a lone restored
    /// tab, or a Gallery tab opened for it meanwhile — are the same thing twice; keep one.</summary>
    private void MergeDuplicateTabs(ViewerTab tab)
    {
        if (tab.Card is not { } card) return;
        var same = ViewerTabs.Where(t => !t.IsCollage && t.Card?.Id == card.Id
                                         && (ReferenceEquals(t, tab) || t.Source == tab.Source || t.NavList.Count <= 1))
                             .ToList();
        if (same.Count < 2) return;
        var keep = same.Contains(SelectedViewerTab!) ? SelectedViewerTab! : tab;
        if (!ReferenceEquals(keep, tab))
        {
            keep.Source = tab.Source;
            keep.NavList.Clear();
            foreach (var c in tab.NavList) keep.NavList.Add(c);
            keep.TotalCount = tab.TotalCount;
            keep.LoadMoreAsync = tab.LoadMoreAsync;
        }
        // Removed directly: CloseViewerTab would move the selection off the tab being kept.
        foreach (var t in same.Where(t => !ReferenceEquals(t, keep))) ViewerTabs.Remove(t);
        if (!ReferenceEquals(SelectedViewerTab, keep) && SelectedViewerTab is null) SelectedViewerTab = keep;
    }

    private void SyncViewerTabNavList()
    {
        if (SelectedArtist == null) return;
        var current = _navigableArtworks.ToList();
        SyncViewerTabs(CurrentGalleryViewerSource, current, ArtworksTotal);
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var a in VisibleArtworks) a.IsSelected = false;
        SelectedCount = 0;
    }

    /// <summary>Whether the given number of selected artworks can be collaged.
    /// Any non-empty selection can start a new collage tab. When a collage tab is already
    /// selected, items can still be appended until it reaches <see cref="MaxCollageItems"/>.</summary>
    public bool CanCollage(int selectedCount)
    {
        if (selectedCount == 0) return false;
        if (SelectedViewerTab is not { IsCollage: true } tab) return true;
        return tab.CollageItems.Count < MaxCollageItems;
    }

    public bool CanViewSelectedAsCollage => CanCollage(SelectedCount);

    /// <summary>"View as Collage" for the currently-checked artworks. Always opens them into a
    /// brand-new collage tab so the user can keep multiple collages open at once.</summary>
    [RelayCommand(CanExecute = nameof(CanViewSelectedAsCollage))]
    private void ViewSelectedAsCollage()
    {
        var selected = VisibleArtworks.Where(a => a.IsSelected).ToList();
        if (selected.Count == 0) return;
        ShowCollage(selected.Take(MaxCollageItems));
    }

    /// <summary>True when the selected artworks can be sent to a collage. Deliberately only checks
    /// that a collage exists — not that it has room, and not that a collage tab is selected. Being
    /// permissive keeps the SplitButton (and therefore its "Choose collage…" flyout) enabled even
    /// when the primary target happens to be full, which is exactly when the user needs the picker.</summary>
    public bool CanAddSelectedToCollage => SelectedCount > 0 && HasStoredCollage;

    /// <summary>Append the checked artworks to the primary collage target — the collage being
    /// viewed, or the newest collage when a normal artwork tab is selected.</summary>
    [RelayCommand(CanExecute = nameof(CanAddSelectedToCollage))]
    private void AddSelectedToCollage()
    {
        var selected = VisibleArtworks.Where(a => a.IsSelected).ToList();
        if (selected.Count == 0) return;
        StatusMessage = AddToPrimaryCollage(selected);
    }

    /// <summary>Append items to <see cref="PrimaryCollageTarget"/>, returning a status summary.
    /// Reports rather than silently no-ops when the target collage is already full.</summary>
    public string AddToPrimaryCollage(IReadOnlyList<ArtworkCardViewModel> items)
    {
        if (items.Count == 0) return "Nothing selected.";
        var target = PrimaryCollageTarget;
        if (target == null) return "No collage is open.";
        if (target.CollageItems.Count >= MaxCollageItems)
            return $"\"{target.Header}\" is full ({MaxCollageItems} items). Use \"Choose collage…\" to pick another.";

        var added = AddToCollage(items, target);
        return DescribeCollageAdd(target, added, items.Count);
    }

    /// <summary>Shared wording for "added N artworks to X". A short add can mean the collage hit the
    /// item cap or that some artworks were already in it, so distinguish the two rather than
    /// guessing — the reason changes what the user should do next.</summary>
    private static string DescribeCollageAdd(ViewerTab target, int added, int requested)
    {
        var name = target.Header;
        var isFull = target.CollageItems.Count >= MaxCollageItems;

        if (added == 0)
            return isFull
                ? $"\"{name}\" is full ({MaxCollageItems} items) — nothing added."
                : $"Nothing new to add to \"{name}\" — those artworks are already in it.";

        if (added < requested)
            return isFull
                ? $"Added {added} of {requested} artwork(s) to \"{name}\" — it hit the {MaxCollageItems} item limit."
                : $"Added {added} of {requested} artwork(s) to \"{name}\" — the rest were already in it.";

        return $"Added {added} artwork(s) to \"{name}\".";
    }

    /// <summary>Shows the collage picker and appends <paramref name="items"/> to every collage the
    /// user checked, plus a brand-new collage when requested. Never changes the selected tab, so
    /// the user stays where they are. Returns a status summary, or null when cancelled.</summary>
    public async Task<string?> AddItemsToCollageWithPickerAsync(IReadOnlyList<ArtworkCardViewModel> items, string? defaultNewName = null)
    {
        if (items.Count == 0) return null;

        var result = await _dialogService.ShowCollagePickerAsync(CollageTabs, items.Count, PrimaryCollageTarget);
        if (result == null) return null;

        var targets = new List<ViewerTab>(result.Targets);
        if (result.CreateNew)
        {
            var preferred = !string.IsNullOrWhiteSpace(result.NewName) ? result.NewName.Trim() : defaultNewName;
            var fresh = CreateCollageTab(preferred);
            targets.Add(fresh);
        }

        if (targets.Count == 0) return null;

        var results = targets
            .Select(target => (Target: target, Added: AddToCollage(items, target, activate: false)))
            .ToList();

        // Deliberately picking one collage and then seeing nothing change reads as a no-op, so
        // jump to it. With several targets there's no single right destination — stay put and let
        // the status message report where everything landed.
        if (targets.Count == 1)
            ActivateCollage(targets[0]);
        else
ShowPreview = true;
            _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);

        NotifyCollageTargetsChanged();

        if (results.Count == 1)
            return DescribeCollageAdd(results[0].Target, results[0].Added, items.Count);

        var parts = results.Select(r => r.Added < items.Count
            ? $"\"{r.Target.Header}\" ({r.Added} of {items.Count})"
            : $"\"{r.Target.Header}\"");
        return $"Added {items.Count} artwork(s) to {string.Join(", ", parts)}.";
    }

    /// <summary>"Choose collage…" — opens the picker for the checked artworks in this gallery.</summary>
    [RelayCommand(CanExecute = nameof(CanChooseCollageTarget))]
    private async Task AddSelectedToCollagePickAsync()
    {
        var selected = VisibleArtworks.Where(a => a.IsSelected).ToList();
        var summary = await AddItemsToCollageWithPickerAsync(selected);
        if (summary != null) StatusMessage = summary;
    }

    /// <summary>The picker can always be opened for a non-empty selection — it can create a
    /// collage from scratch, so no existing collage is required.</summary>
    public bool CanChooseCollageTarget => SelectedCount > 0;

    public bool CanViewSelectedInNewTabs => SelectedCount >= 1;

    /// <summary>Open every selected artwork in its own new viewer tab.</summary>
    [RelayCommand(CanExecute = nameof(CanViewSelectedInNewTabs))]
    private void ViewSelectedInNewTabs()
    {
        var selected = VisibleArtworks.Where(a => a.IsSelected).ToList();
        if (selected.Count == 0) return;
        foreach (var card in selected)
            OpenInNewTab(card, selected, selected.Count, source: CurrentGalleryViewerSource);
ShowPreview = true;
        _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var a in VisibleArtworks) a.IsSelected = true;
        SelectedCount = VisibleArtworks.Count;
    }

    /// <summary>
    /// Flushes the accumulated artist ID queue to the system clipboard.
    /// Each time you click an artist ID it is added to the queue; pressing this copies them all at once.
    /// </summary>
    [RelayCommand]
    private void CopyAllArtistIds()
    {
        var flushed = QuickClipboardService.FlushArtistIds();
        if (flushed == null)
        {
            SetStatus("Gallery_NoArtistIDsQueuedClickIndividual");
            return;
        }

        var count = flushed.Split(',').Length;
        // Raise event so the view can write to the system clipboard
        CopyToClipboardRequested?.Invoke(flushed);
        SetStatus("Gallery_CopiedQueuedArtistIds", count);
    }

    /// <summary>Raised when the ViewModel wants to write text to the system clipboard.</summary>
    public event Action<string>? CopyToClipboardRequested;

    public void NotifySelectionChanged()
    {
        SelectedCount = VisibleArtworks.Count(a => a.IsSelected);
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Optional navigation list for the inline viewer. When non-null, the viewer
    /// uses this list (instead of <see cref="FilteredArtworks"/>) for prev/next
    /// navigation. Cleared automatically on <see cref="CloseInlineViewer"/>.
    /// </summary>
    public IReadOnlyList<ArtworkCardViewModel>? InlineViewerCardList { get; set; }

    public void OpenInlineViewer(ArtworkCardViewModel card)
    {
        // Plain click: replace the active tab rather than stacking new ones
        OpenInViewer(card);
    }

    /// <summary>
    /// Open a card via a plain click. Replaces the currently selected tab in-place
    /// (or opens the first tab if none exist). Use <see cref="OpenInNewTab"/> only
    /// for the explicit "Open in new tab" context-menu action.
    /// </summary>
    public void OpenInViewer(ArtworkCardViewModel card, IReadOnlyList<ArtworkCardViewModel>? navList = null,
        int totalCount = 0, Func<Task<IReadOnlyList<ArtworkCardViewModel>>>? loadMoreAsync = null,
        string source = "Gallery", string? localPath = null, long libraryFileId = 0)
    {
        if (source == "Gallery" && SelectedArtist != null)
            source = CurrentGalleryViewerSource;
        var list = navList ?? _navigableArtworks.ToList();
        // Total is the actual count of navigable items (not the artist's announced catalogue size)
        int total = totalCount > 0
            ? totalCount
            : navList == null && source.StartsWith("Gallery:", StringComparison.Ordinal) && ArtworksTotal > list.Count
                ? ArtworksTotal
                : list.Count;
        Func<Task<IReadOnlyList<ArtworkCardViewModel>>>? loadMore = loadMoreAsync;
        if (loadMore == null && navList == null && CanLoadMore)
        {
            var artist = SelectedArtist;
            loadMore = async () =>
            {
                if (artist == null || !CanLoadMore) return [];
                await LoadMoreArtworksCommand.ExecuteAsync(null);
                return _navigableArtworks.ToList();
            };
        }

        // Plain click: replace the current image tab in-place, but never overwrite the collage tab.
        ViewerSource = source;
        if (SelectedViewerTab is { IsCollage: false, IsNovel: false } active)
        {
            active.NavList.Clear();
            foreach (var c in list) active.NavList.Add(c);
            active.TotalCount = total;          // refresh counter to match new nav list
            active.LoadMoreAsync = loadMore;    // refresh load-more callback for new context
            active.Source = source;
            active.LocalPath = localPath;
            active.LibraryFileId = libraryFileId;
            // The tab is reused in place, so SelectedViewerTab doesn't change — refresh the flag
            // or a Library tab reused by another section keeps showing Library-only buttons.
            OnPropertyChanged(nameof(IsLibraryTab));
            active.NavigateTo(card);
            InlineViewerCard = card;
        }
        else if (SelectedViewerTab is { IsCollage: true } collage
            && (source == "Collage" || ReferenceEquals(navList, SelectedViewerTab.CollageItems)))
        {
            // The user clicked a tile in the collage grid. Stay inside the collage tab,
            // show the selected image, and use the collage items as the navigation list
            // so the left/right arrows move through the collage.
            collage.NavList.Clear();
            foreach (var c in list) collage.NavList.Add(c);
            collage.TotalCount = list.Count;
            collage.LoadMoreAsync = null;
            collage.Source = source;
            collage.IsViewingCollageItem = true;
            collage.NavigateTo(card);
            InlineViewerCard = card;
            InlineViewerCardList = list;
            OnPropertyChanged(nameof(IsViewingCollageImage));
            OnPropertyChanged(nameof(IsCollageGridVisible));
            OnPropertyChanged(nameof(CanReturnToCollage));
            ReturnToCollageCommand.NotifyCanExecuteChanged();
        }
        else
        {
            var tab = new ViewerTab(card, list, total, loadMore, source) { LocalPath = localPath, LibraryFileId = libraryFileId };
            ViewerTabs.Add(tab);
            SelectedViewerTab = tab;
            InlineViewerCard = card;
        }
    }

    /// <summary>Returns true if any open tab was opened from the given source section.</summary>
    public bool HasTabsFromSource(string source) => ViewerTabs.Any(t => t.Source == source);

    public void SyncViewerTabs(string source, IReadOnlyList<ArtworkCardViewModel> cards, int totalCount = 0)
    {
        foreach (var tab in ViewerTabs.Where(t => t.Source == source))
        {
            var existingIds = new HashSet<string>(tab.NavList.Select(c => c.Id));
            foreach (var card in cards)
                if (existingIds.Add(card.Id)) tab.NavList.Add(card);
            tab.TotalCount = Math.Max(tab.TotalCount, Math.Max(totalCount, tab.NavList.Count));
        }
        _navListVersion++;
        OnPropertyChanged(nameof(NavListVersion));
    }

    public void OpenInNewTab(ArtworkCardViewModel card, IReadOnlyList<ArtworkCardViewModel>? navList = null,
        int totalCount = 0, Func<Task<IReadOnlyList<ArtworkCardViewModel>>>? loadMoreAsync = null,
        string source = "Gallery")
    {
        if (source == "Gallery" && SelectedArtist != null)
            source = CurrentGalleryViewerSource;
        ViewerSource = source;
        // Snapshot filtered artworks so navigating to another artist doesn't mutate this tab's list
        var list = navList ?? _navigableArtworks.ToList();

        // Total is the actual count of navigable items (not the artist's announced catalogue size)
        int total = totalCount > 0
            ? totalCount
            : navList == null && source.StartsWith("Gallery:", StringComparison.Ordinal) && ArtworksTotal > list.Count
                ? ArtworksTotal
                : list.Count;
        Func<Task<IReadOnlyList<ArtworkCardViewModel>>>? loadMore = loadMoreAsync;
        if (loadMore == null && navList == null && CanLoadMore)
        {
            // Capture current artist so the callback is stable
            var artist = SelectedArtist;
            loadMore = async () =>
            {
                if (artist == null || !CanLoadMore) return [];
                await LoadMoreArtworksCommand.ExecuteAsync(null);
                return _navigableArtworks.ToList();
            };
        }

        // "Open in new tab" always creates a new global tab. If the collage is currently visible,
        // keep it visible and add the image tab in the background; the user can switch to it when ready.
        var tab = new ViewerTab(card, list, total, loadMore, source);
        ViewerTabs.Add(tab);
        if (SelectedViewerTab?.IsCollage != true)
        {
            SelectedViewerTab = tab;
            InlineViewerCard = card;
        }
    }

    public NovelReaderViewModel? SelectedNovel => SelectedViewerTab?.Novel;
    public bool IsNovelTabSelected => SelectedViewerTab?.IsNovel == true;

    /// <summary>Raised when a novel tab asks for fullscreen; the visible viewer opens the reader window.</summary>
    public event EventHandler<string>? NovelFullscreenRequested;

    /// <summary>Opens a pixiv novel as a global viewer tab (or selects its existing tab).</summary>
    public void OpenNovelInNewTab(string novelId, string? title = null, string source = "Novels")
    {
        if (ViewerTabs.FirstOrDefault(t => t.NovelId == novelId) is { } existing)
        {
            SelectedViewerTab = existing;
            ShowPreview = true;
            return;
        }
        var reader = new NovelReaderViewModel(AppServices.Get<PixivClient>(), AppServices.Get<PixivImageLoader>(), _settingsService);
        var header = string.IsNullOrWhiteSpace(title) ? "Novel" : title;
        var tab = new ViewerTab(null, [], 0, null, source, header: header.Length > 24 ? header[..24] + "…" : header)
        {
            Novel = reader,
            NovelId = novelId,
        };
        reader.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(NovelReaderViewModel.Title) or nameof(NovelReaderViewModel.Novel) && reader.Title.Length > 0)
            {
                tab.Header = reader.Title.Length > 24 ? reader.Title[..24] + "…" : reader.Title;
                if (!_restoringTabs) SaveViewerTabsState();
            }
        };
        reader.CloseRequested += (_, _) => CloseViewerTab(tab);
        reader.ExpandRequested += (_, _) => IsViewerExpanded = !IsViewerExpanded;
        reader.FullscreenRequested += (_, _) => NovelFullscreenRequested?.Invoke(this, novelId);
        ViewerTabs.Add(tab);
        SelectedViewerTab = tab;
        if (!_restoringTabs) ShowPreview = true;
        _ = reader.LoadAsync(novelId);
    }

    public void RequestNovelFullscreen(string novelId) => NovelFullscreenRequested?.Invoke(this, novelId);

    [RelayCommand]
    public void CloseViewerTab(ViewerTab? tab)
    {
        if (tab == null) return;
        var idx = ViewerTabs.IndexOf(tab);
        ViewerTabs.Remove(tab);
        if (ViewerTabs.Count == 0)
        {
            SelectedViewerTab = null;
            InlineViewerCard = null;
            InlineViewerCardList = null;
            ShowPreview = false; // Close side panel when last tab closes
        }
        else if (ReferenceEquals(SelectedViewerTab, tab))
        {
            // Prefer the nearest visible (non-collapsed) neighbor; park as null if all remaining tabs are collapsed.
            ViewerTab? next = null;
            for (int i = Math.Min(idx - 1, ViewerTabs.Count - 1); i >= 0; i--)
                if (ViewerTabs[i].IsVisibleInStrip) { next = ViewerTabs[i]; break; }
            if (next == null)
            {
                for (int i = Math.Max(0, idx); i < ViewerTabs.Count; i++)
                    if (ViewerTabs[i].IsVisibleInStrip) { next = ViewerTabs[i]; break; }
            }
            SelectedViewerTab = next;
        }
    }

    public void CloseOtherViewerTabs(ViewerTab tab)
    {
        if (!ViewerTabs.Contains(tab)) return;
        foreach (var t in ViewerTabs.Where(t => !ReferenceEquals(t, tab)).ToList()) ViewerTabs.Remove(t);
        SelectedViewerTab = tab;
    }

    public void CloseViewerTabsToRight(ViewerTab tab)
    {
        var idx = ViewerTabs.IndexOf(tab);
        if (idx < 0) return;
        var selectedClosed = SelectedViewerTab is { } sel && ViewerTabs.IndexOf(sel) > idx;
        while (ViewerTabs.Count > idx + 1) ViewerTabs.RemoveAt(ViewerTabs.Count - 1);
        if (selectedClosed) SelectedViewerTab = tab;
    }

    [RelayCommand]
    public void CloseInlineViewer()
    {
        ViewerTabs.Clear();
        SelectedViewerTab = null;
        InlineViewerCard = null;
        InlineViewerCardList = null;
    }

    /// <summary>
    /// Snapshots the currently open viewer tabs (artwork IDs + collage contents) into settings
    /// so they can be reopened next launch. Called on app shutdown.
    /// </summary>
    public void SaveViewerTabsState()
    {
        try
        {
            var entries = new List<Pikura.Core.Settings.PersistedViewerTab>();
            foreach (var tab in ViewerTabs)
            {
                var groupId = tab.Group?.Id ?? tab.GroupId;
                if (tab.NovelId is { } novelId)
                {
                    entries.Add(new Pikura.Core.Settings.PersistedViewerTab { Source = tab.Source, Header = tab.Header, NovelId = novelId, GroupId = groupId });
                }
                else if (tab.IsCollage)
                {
                    if (tab.CollageItems.Count == 0) continue;
                    entries.Add(new Pikura.Core.Settings.PersistedViewerTab
                    {
                        IsCollage = true,
                        Source = tab.Source,
                        Header = tab.Header,
                        GroupId = groupId,
                        CollageArtworkIds = tab.CollageItems.Select(c => c.Id).ToList(),
                        CachedCollagePreviews = tab.CollageItems.Select(c => c.Artwork).ToList()
                    });
                }
                else if (tab.Card != null)
                {
                    entries.Add(new Pikura.Core.Settings.PersistedViewerTab
                    {
                        IsCollage = false,
                        Source = tab.Source,
                        Header = tab.Header,
                        GroupId = groupId,
                        ArtworkId = tab.Card.Id,
                        CachedPreview = tab.Card.LocalPath == null ? tab.Card.Artwork : null,
                        LocalPath = tab.Card.LocalPath,
                        LibraryFileId = tab.Card.LibraryFileId,
                    });
                }
            }

            var groups = (ViewerTabGroups ?? []).Select(g => new Pikura.Core.Settings.TabGroupEntry
            {
                Id = g.Id,
                Name = g.Name,
                ColorHex = g.ColorHex,
                IsCollapsed = g.IsCollapsed,
            }).ToList();

            var selectedIndex = SelectedViewerTab != null ? ViewerTabs.IndexOf(SelectedViewerTab) : -1;
            _settingsService.Update(s =>
            {
                s.PersistedViewerTabs = entries;
                s.ViewerTabGroups = groups;
                s.PersistedSelectedTabIndex = selectedIndex;
            });
        }
        catch { /* non-fatal — worst case tabs just don't restore next launch */ }
    }

    private ArtworkCardViewModel BuildCardFromPreview(ArtworkPreview preview, bool loadThumbnailIfUncached = false)
    {
        var vm = new ArtworkCardViewModel(preview) { IsFollowed = IsArtistFollowed(preview.UserId) };
        if (loadThumbnailIfUncached || (!string.IsNullOrEmpty(preview.ThumbnailUrl) && _imageLoader.IsCached(preview.ThumbnailUrl)))
            _ = vm.LoadThumbnailAsync(_imageLoader);
        return vm;
    }

    private static ArtworkPreview DetailToPreview(ArtworkDetailBody b, string fallbackId) => new()
    {
        Id = b.IllustId ?? fallbackId,
        Title = b.IllustTitle ?? fallbackId,
        UserName = b.UserName ?? string.Empty,
        UserId = b.UserId ?? string.Empty,
        ThumbnailUrl = b.ThumbnailUrl,
        PageCount = b.PageCount > 0 ? b.PageCount : 1,
        IllustType = b.IllustType,
        XRestrict = b.XRestrict,
        AiType = b.AiType,
        Width = b.Width,
        Height = b.Height,
        BookmarkCount = b.BookmarkCount,
        LikeCount = b.LikeCount,
        ViewCount = b.ViewCount,
        Tags = b.Tags?.Tags?.Select(t => t.Tag ?? string.Empty).ToList() ?? []
    };

    /// <summary>
    /// Reopens the viewer tabs that were open when the app last closed.
    /// Restores from persisted <see cref="Pikura.Core.Settings.PersistedViewerTab.CachedPreview"/>
    /// and <see cref="Pikura.Core.Services.PixivMetadataCache"/> first (zero Pixiv API calls,
    /// eliminating startup 429s), and only gently fetches genuinely uncached legacy entries.
    /// </summary>
    public async Task RestoreViewerTabsAsync()
    {
        try
        {
            var settings = _settingsService.Current;
            if (!settings.RestoreViewerTabsOnStartup) return;

            var entries = settings.PersistedViewerTabs;
            if (entries == null || entries.Count == 0) return;

            // Deduplicate any legacy uncached IDs so duplicate tabs across groups never hit Pixiv twice.
            var fetchedPreviews = new Dictionary<string, ArtworkPreview>(StringComparer.Ordinal);
            async Task<ArtworkPreview?> ResolveUncachedPreviewAsync(string artworkId, string? fallbackTitle)
            {
                if (fetchedPreviews.TryGetValue(artworkId, out var seen)) return seen;
                if (Pikura.Core.Services.PixivMetadataCache.TryGetArtworkDetail(artworkId, out var cachedDetail) && cachedDetail != null)
                {
                    var preview = DetailToPreview(cachedDetail, artworkId);
                    fetchedPreviews[artworkId] = preview;
                    return preview;
                }
                try
                {
                    var detail = await _pixivClient.GetArtworkDetailAsync(artworkId);
                    if (detail != null)
                    {
                        var preview = DetailToPreview(detail, artworkId);
                        fetchedPreviews[artworkId] = preview;
                        return preview;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Deferred restore fetch failed for artwork {Id}; keeping placeholder tab", artworkId);
                }
                // Never drop a user's tab on 429/offline — keep a lightweight placeholder that loads when clicked.
                return new ArtworkPreview
                {
                    Id = artworkId,
                    Title = string.IsNullOrWhiteSpace(fallbackTitle) ? artworkId : fallbackTitle,
                    PageCount = 1,
                };
            }

            var results = new List<(Pikura.Core.Settings.PersistedViewerTab Entry, List<ArtworkCardViewModel>? Cards)>(entries.Count);
            var networkFetches = 0;

            foreach (var entry in entries)
            {
                try
                {
                    if (!string.IsNullOrEmpty(entry.NovelId))
                    {
                        results.Add((entry, null));
                        continue;
                    }
                    if (entry.IsCollage)
                    {
                        if (entry.CachedCollagePreviews is { Count: > 0 })
                        {
                            var cachedCards = entry.CachedCollagePreviews
                                .Select(p => BuildCardFromPreview(p, loadThumbnailIfUncached: false))
                                .ToList();
                            results.Add((entry, cachedCards));
                            continue;
                        }
                        if (entry.CollageArtworkIds is not { Count: > 0 })
                        {
                            results.Add((entry, null));
                            continue;
                        }
                        var cards = new List<ArtworkCardViewModel>();
                        foreach (var id in entry.CollageArtworkIds)
                        {
                            var wasLocal = fetchedPreviews.ContainsKey(id) || Pikura.Core.Services.PixivMetadataCache.TryGetArtworkDetail(id, out _);
                            if (!wasLocal && networkFetches > 0)
                                await Task.Delay(250);
                            var preview = await ResolveUncachedPreviewAsync(id, null);
                            if (!wasLocal) networkFetches++;
                            if (preview != null) cards.Add(BuildCardFromPreview(preview, loadThumbnailIfUncached: false));
                        }
                        results.Add((entry, cards.Count > 0 ? cards : null));
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(entry.ArtworkId))
                        {
                            results.Add((entry, null));
                            continue;
                        }
                        // Library tabs reopen straight from disk — no pixiv request, works for "local-…" files too.
                        if (!string.IsNullOrEmpty(entry.LocalPath))
                        {
                            if (!System.IO.File.Exists(entry.LocalPath))
                            {
                                results.Add((entry, null));
                                continue;
                            }
                            var local = new ArtworkCardViewModel(new ArtworkPreview
                            {
                                Id = entry.ArtworkId,
                                Title = entry.Header ?? System.IO.Path.GetFileName(entry.LocalPath),
                                PageCount = 1,
                            })
                            { LocalPath = entry.LocalPath, LibraryFileId = entry.LibraryFileId };
                            results.Add((entry, new List<ArtworkCardViewModel> { local }));
                            continue;
                        }
                        if (entry.ArtworkId.StartsWith("local-", StringComparison.Ordinal))
                        {
                            results.Add((entry, null));
                            continue;
                        }

                        // Fast path: restore directly from persisted preview — 0 Pixiv API requests!
                        if (entry.CachedPreview != null && !string.IsNullOrEmpty(entry.CachedPreview.Id))
                        {
                            results.Add((entry, new List<ArtworkCardViewModel> { BuildCardFromPreview(entry.CachedPreview, loadThumbnailIfUncached: false) }));
                            continue;
                        }

                        var wasCached = fetchedPreviews.ContainsKey(entry.ArtworkId) || Pikura.Core.Services.PixivMetadataCache.TryGetArtworkDetail(entry.ArtworkId, out _);
                        if (!wasCached && networkFetches > 0)
                            await Task.Delay(250);
                        var preview = await ResolveUncachedPreviewAsync(entry.ArtworkId, entry.Header);
                        if (!wasCached) networkFetches++;
                        results.Add((entry, preview != null ? new List<ArtworkCardViewModel> { BuildCardFromPreview(preview, loadThumbnailIfUncached: false) } : null));
                    }
                }
                catch { results.Add((entry, null)); }
            }

            _restoringTabs = true;
            try
            {
                // Tab creation mutates ObservableCollection bindings — must run on the UI thread.
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    ViewerTabGroups.Clear();
                    foreach (var g in _settingsService.Current.ViewerTabGroups)
                    {
                        if (!string.IsNullOrWhiteSpace(g.Id))
                            ViewerTabGroups.Add(new TabGroup { Id = g.Id, Name = g.Name, ColorHex = g.ColorHex, IsCollapsed = g.IsCollapsed });
                    }

                    foreach (var (entry, cards) in results)
                    {
                        ViewerTab? created = null;
                        if (!string.IsNullOrEmpty(entry.NovelId))
                        {
                            OpenNovelInNewTab(entry.NovelId, entry.Header, entry.Source ?? "Novels");
                            created = ViewerTabs.Count > 0 ? ViewerTabs[^1] : null;
                        }
                        else if (cards is { Count: > 0 })
                        {
                            if (entry.IsCollage)
                            {
                                var collageTab = CreateCollageTab(entry.Header);
                                AddToCollage(cards, collageTab, activate: false);
                                created = collageTab;
                            }
                            else
                            {
                                OpenInNewTab(cards[0], cards, cards.Count, null, entry.Source ?? "Gallery");
                                if (ViewerTabs.Count > 0)
                                {
                                    created = ViewerTabs[^1];
                                    if (!string.IsNullOrWhiteSpace(entry.Header))
                                        created.Header = entry.Header;
                                    if (cards[0].LocalPath != null)
                                    {
                                        created.LocalPath = cards[0].LocalPath;
                                        created.LibraryFileId = cards[0].LibraryFileId;
                                    }
                                }
                            }
                        }

                        if (created != null && !string.IsNullOrWhiteSpace(entry.GroupId))
                            created.GroupId = entry.GroupId;
                    }

                    var selIdx = _settingsService.Current.PersistedSelectedTabIndex;
                    if (selIdx >= 0 && selIdx < ViewerTabs.Count)
                        SelectedViewerTab = ViewerTabs[selIdx];

                    RefreshViewerTabGroupLayout();

                    // Non-user-initiated reveal: honor the saved hidden state.
                    if (ViewerTabs.Count > 0)
                        ShowPreview = !_settingsService.Current.ViewerBrowsePanelHidden;
                });
            }
            finally { _restoringTabs = false; }
            SaveViewerTabsState(); // persist the restored set
        }
        catch (Exception ex) { Logger.LogWarning(ex, "Viewer tab restore failed"); }
    }

    public Task DownloadSingleAsync(ArtworkCardViewModel card)
        => DownloadCoreAsync([card]);

    public Task DownloadSinglePageAsync(ArtworkCardViewModel card, int pageIndex)
        => DownloadPagesAsync(card, new[] { pageIndex });

    public async Task DownloadPagesAsync(ArtworkCardViewModel card, IReadOnlyCollection<int> pageIndexes)
    {
        BeginBulkDownload();
        var pageLabel = pageIndexes.Count == 1
            ? $"p{pageIndexes.First() + 1}"
            : $"{pageIndexes.Count} pages";
        var job = new DownloadJob
        {
            Name = $"{card.Title} ({pageLabel})",
            Type = DownloadJobType.ImageId,
            Status = JobStatus.Running,
            StartedAt = DateTime.UtcNow,
            Targets = [new DownloadTarget { TargetId = card.Id, Name = card.Title, ThumbnailUrl = card.ThumbnailUrl, UserName = card.UserName, UserId = card.UserId, Type = TargetType.Artwork, Status = TargetStatus.Running }]
        };
        try
        {
            var files = await _downloader.DownloadArtworkPagesAsync(card.Artwork, pageIndexes);
            job.Status = JobStatus.Completed;
            job.CompletedAt = DateTime.UtcNow;
            job.OutputFolder = files.Count > 0 ? Path.GetDirectoryName(files[0]) : null;
            job.Targets[0].Status = TargetStatus.Completed;
            job.Targets[0].DownloadedItems = files.Count;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Download pages failed for {Id}", card.Id);
            job.Status = JobStatus.Failed;
            job.CompletedAt = DateTime.UtcNow;
            job.ErrorMessage = ex.Message;
            job.Targets[0].Status = TargetStatus.Failed;
            job.Targets[0].ErrorMessage = ex.Message;
        }
        finally
        {
            EndBulkDownload();
            _ = Task.Run(async () => { await _jobRepository.SaveJobAsync(job); _coordinator.NotifyJobSaved(job); });
        }
    }

    partial void OnSelectedArtistChanged(ArtistCardViewModel? value)
    {
        if (_suppressArtistChanged) return;
        if (value != null) SyncArtistTab(value);

        // Selecting a different artist drops any active search so the new gallery loads cleanly.
        _searchBackup = null;
        _searchPreviousArtist = null;
        _searchWasRecentFeedActive = false;
        IsSearchActive = false;
        ShowSearchInfo = false;

        // Debug: Log when SelectedArtist changes
        System.Diagnostics.Debug.WriteLine($"SelectedArtist changed to: {value?.Name ?? "null"}");

        // Sync IsCurrentArtist on all visible cards
        var selectedId = value?.UserId;
        foreach (var card in VisibleArtworks)
            card.IsCurrentArtist = selectedId != null && card.UserId == selectedId;

        if (value != null)
        {
            IsRecentFeedActive = false;
            _artistLoadTask = LoadArtistArtworksAsync(value);
        }
    }

    /// <summary>
    /// Update the status message to reflect the current artwork counts.
    /// Shows filtered count when filters are reducing visibility.
    /// Format: "Artist — N shown (M loaded / T total)" when filtered, else "Artist — M / T works".
    /// </summary>
    private void UpdateArtworkCountStatus()
    {
        if (SelectedArtist == null) return;
        // Don't override status during non-artist views
        if (IsRecentFeedActive || IsIdSearchMode) return;

        var artist = SelectedArtist;
        var loaded = VisibleArtworks.Count;
        var filtered = FilteredArtworks.Count;
        var total = ArtworksTotal;

        if (filtered < loaded)
        {
            // Filters are hiding some loaded artworks
            SetStatus("Gallery_ArtistShown", artist.Name, filtered, loaded, total);
        }
        else
        {
            SetStatus("Gallery_ArtistWorks", artist.Name, loaded, total);
        }
    }

    private async Task LoadArtistArtworksAsync(ArtistCardViewModel artist)
    {
        // Cancel any in-progress load for a previous artist
        _artworkLoadCts?.Cancel();
        _artworkLoadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _artworkLoadCts = cts;
        var ct = cts.Token;

        // Restore from memory cache instantly — no spinner, no network call
        if (_artworkCache.TryGetValue(artist.UserId, out var cached))
        {
            using (DeferFilterRebuild())
            {
                VisibleArtworks.Clear();
                foreach (var c in cached.Cards) AddArtworkCard(c, artist.UserId);
            }
            _currentArtistAllIds = cached.AllIds;   // full list so Load More works
            _currentArtistLoadedCount = cached.LoadedCount;
            ArtworksTotal = cached.TotalIds;
            CanLoadMore = cached.CanMore;
            IsLoading = false; // ensure spinner clears even if a prior load was in-flight
            UpdateArtworkCountStatus();
            // Cached cards may have been constructed (or last touched) before a Like/Bookmark/
            // Favorite happened elsewhere in the app — re-check them now that they're actually
            // the visible list, rather than relying on a live push having reached them.
            RefreshLikedBookmarkedFavoriteFlags();
            return;
        }

        // Restore from on-disk metadata cache across restarts — zero Pixiv API calls,
        // thumbnails served straight from PixivImageLoader's 14-day disk cache.
        if (Pikura.Core.Services.PixivMetadataCache.TryGetArtistGallery(artist.UserId, out var diskCached)
            && diskCached is { Previews.Count: > 0 })
        {
            var restoredCards = diskCached.Previews
                .Select(p => new ArtworkCardViewModel(p) { IsFollowed = IsArtistFollowed(p.UserId) })
                .ToList();
            using (DeferFilterRebuild())
            {
                VisibleArtworks.Clear();
                foreach (var c in restoredCards) AddArtworkCard(c, artist.UserId);
            }
            _currentArtistAllIds = diskCached.AllIds.ToList();
            _currentArtistLoadedCount = diskCached.LoadedCount;
            ArtworksTotal = diskCached.TotalIds;
            CanLoadMore = diskCached.CanMore;
            _artworkCache[artist.UserId] = (restoredCards, _currentArtistAllIds.ToList(), ArtworksTotal, _currentArtistLoadedCount, CanLoadMore);
            _artworkCacheOrder.Remove(artist.UserId);
            _artworkCacheOrder.Add(artist.UserId);
            IsLoading = false;
            UpdateArtworkCountStatus();
            RefreshLikedBookmarkedFavoriteFlags();
            return;
        }

        IsLoading = true;
        VisibleArtworks.Clear();
        _currentArtistAllIds = [];
        _currentArtistLoadedCount = 0;
        CanLoadMore = false;
        ArtworksTotal = 0;
        SetStatus("Gallery_LoadingArtist", artist.Name);

        try
        {
            Task<UserProfileAll> profileTask;
            if (_profilePrefetch.TryGetValue(artist.UserId, out var pending))
            {
                _profilePrefetch.Remove(artist.UserId);
                profileTask = pending;
            }
            else
            {
                profileTask = _pixivClient.GetUserProfileAllAsync(artist.UserId);
            }
            var profile = await profileTask;
            ct.ThrowIfCancellationRequested();

            // Deduplicate: Pixiv API can return the same ID in multiple buckets (illusts + manga)
            _currentArtistAllIds = profile.AllArtworkIds().Distinct().ToList();
            ArtworksTotal = _currentArtistAllIds.Count;

            if (_currentArtistAllIds.Count == 0)
            {
                SetStatus("Gallery_ArtistNoArtworks", artist.Name);
                return;
            }

            // Render the first page immediately so the user sees cards without waiting
            // for the second page's API call. Drop IsLoading the moment page 1 is on
            // screen — perceived load time matches Rankings now.
            await LoadArtworkPageAsync(artist, append: false, ct);
            ct.ThrowIfCancellationRequested();
            IsLoading = false;
            UpdateArtworkCountStatus();
            // Correct the Liked/Bookmarked/Favorite badges as soon as page 1 is visible —
            // previously this only ran after page 2 finished too, so cards visibly sat with no
            // badges for the full ~1-2s of both network round-trips before flipping correct.
            RefreshLikedBookmarkedFavoriteFlags();

            // Continue loading page 2 in the background. The cache is updated only
            // after both pages finish so that revisits restore the full 96-card view.
            if (CanLoadMore)
            {
                await _pageLoadLock.WaitAsync(ct);
                try { await LoadArtworkPageAsync(artist, append: true, ct); }
                finally { _pageLoadLock.Release(); }
                ct.ThrowIfCancellationRequested();
                RefreshLikedBookmarkedFavoriteFlags();
            }

            if (!ct.IsCancellationRequested)
                UpdateCache(artist);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load artworks for {Artist}", artist.Name);
            StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_FailedToLoadArtworks"] + ex.Message;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                if (SelectedArtist?.UserId == artist.UserId
                    && StatusMessage.StartsWith(Pikura.Avalonia.Localization.LocalizationService.Instance["Gallery_Loading"], StringComparison.Ordinal))
                    UpdateArtworkCountStatus();
            }
        }
    }

    private async Task LoadArtworkPageAsync(ArtistCardViewModel artist, bool append, CancellationToken ct = default)
    {
        if (!append)
        {
            VisibleArtworks.Clear();
            _currentArtistLoadedCount = 0;
        }

        var batch = _currentArtistAllIds
            .Skip(_currentArtistLoadedCount)
            .Take(PageSize)
            .ToList();

        if (batch.Count == 0) { CanLoadMore = false; return; }

        var works = await _pixivClient.GetArtworksMetadataAsync(artist.UserId, batch, _currentArtistLoadedCount == 0);
        ct.ThrowIfCancellationRequested();

        var existingIds = VisibleArtworks.Select(v => v.Id).ToHashSet();
        var artistFollowed = IsArtistFollowed(artist.UserId);
        using (DeferFilterRebuild())
        foreach (var id in batch)
        {
            if (!works.TryGetValue(id, out var artwork)) continue;
            if (!existingIds.Add(id)) continue;  // skip duplicates
            var vm = new ArtworkCardViewModel(artwork)
            {
                IsFollowed = artistFollowed,
                IsBlurred = _settingsService.Current.BlurR18Content && artwork.IsR18
            };
            AddArtworkCard(vm, artist.UserId);
        }
        _currentArtistLoadedCount += batch.Count;
        CanLoadMore = _currentArtistLoadedCount < _currentArtistAllIds.Count;
        UpdateArtworkCountStatus();
    }

    // ── Download commands ──────────────────────────────────────────────────

    [RelayCommand]
    public async Task DownloadSelectedAsync()
    {
        var picked = VisibleArtworks.Where(a => a.IsSelected).ToList();
        if (picked.Count == 0)
        {
            SetStatus("Gallery_NoArtworksSelected");
            return;
        }

        Func<Task> downloadTask = () => DownloadCoreAsync(picked);

        if (_queueEntries.Count > 0 || !TryClaimBulkSlot())
        {
            await QueueDownloadAsync(downloadTask, $"Download selected ({picked.Count} artworks)", picked);
        }
        else
        {
            try { await downloadTask(); }
            finally { ReleaseBulkSlot(); }
        }
    }

    [RelayCommand]
    public async Task DownloadVisibleAsync()
    {
        var snapshot = GetDownloadLoadedSnapshot();
        if (snapshot.Count == 0) { SetStatus("Gallery_NoArtworksLoaded"); return; }

        Func<Task> downloadTask = () => DownloadCoreAsync(snapshot);

        if (_queueEntries.Count > 0 || !TryClaimBulkSlot())
        {
            await QueueDownloadAsync(downloadTask, $"Download loaded ({snapshot.Count} artworks)", snapshot);
        }
        else
        {
            try { await downloadTask(); }
            finally { ReleaseBulkSlot(); }
        }
    }

    internal List<ArtworkCardViewModel> GetDownloadLoadedSnapshot() => _navigableArtworks.ToList();

    [RelayCommand]
    public async Task DownloadAllAsync()
    {
        if (SelectedArtist == null)
        {
            SetStatus("Gallery_SelectAnArtistFirst");
            return;
        }

        // Snapshot artist + id list so queued execution uses correct values
        var artistSnapshot = SelectedArtist;
        var artistName = artistSnapshot.Name;
        var artistUserId = artistSnapshot.UserId;

        // If IDs not yet populated (e.g. just navigated from Rankings), wait a bit
        if (_currentArtistAllIds.Count == 0)
        {
            SetStatus("Gallery_Status_WaitingList", artistName);
            var waitStart = DateTime.UtcNow;
            while (_currentArtistAllIds.Count == 0 && (DateTime.UtcNow - waitStart).TotalSeconds < 15)
            {
                await Task.Delay(200);
                if (SelectedArtist?.UserId != artistUserId)
                {
                    SetStatus("Gallery_ArtistChangedDownloadCancelled");
                    return;
                }
            }
            if (_currentArtistAllIds.Count == 0)
            {
                SetStatus("Gallery_Status_NoList", artistName);
                return;
            }
        }

        var allIdsSnapshot = _currentArtistAllIds.ToList();

        Func<Task> downloadTask = async () =>
        {
            // Self-contained: fetch metadata for the snapshotted IDs directly so
            // we don't share state with VisibleArtworks (which may be showing a
            // different artist by the time this queued task runs).
            var cards = new List<ArtworkCardViewModel>();
            const int batchSize = 48;
            for (int i = 0; i < allIdsSnapshot.Count; i += batchSize)
            {
                var batch = allIdsSnapshot.Skip(i).Take(batchSize).ToList();
                SetStatus("Gallery_Status_LoadingMeta", artistName, Math.Min(i + batchSize, allIdsSnapshot.Count), allIdsSnapshot.Count);
                try
                {
                    var metadata = await _pixivClient.GetArtworksMetadataAsync(artistUserId, batch, isFirstPage: i == 0);
                    foreach (var id in batch)
                    {
                        if (metadata.TryGetValue(id, out var preview))
                            cards.Add(new ArtworkCardViewModel(preview));
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Failed metadata batch for {Artist}", artistName);
                }
                await Task.Yield();
            }

            if (cards.Count == 0)
            {
                SetStatus("Gallery_Status_NoArtworks", artistName);
                return;
            }

            SetStatus("Gallery_Status_DlFrom", cards.Count, artistName);
            await DownloadCoreAsync(cards);
        };

        // Try to claim a slot; if all taken (or queue non-empty), enqueue for fairness
        if (_queueEntries.Count > 0 || !TryClaimBulkSlot())
        {
            await QueueDownloadAsync(downloadTask, $"Download all from {artistName}", VisibleArtworks.ToList());
        }
        else
        {
            try { await downloadTask(); }
            finally { ReleaseBulkSlot(); }
        }
    }

    private bool CanDownload()
    {
        return SelectedArtist != null;
    }

    [RelayCommand]
    public async Task DownloadWithPresetAsync()
    {
        var picked = VisibleArtworks.Where(a => a.IsSelected).ToList();
        if (picked.Count == 0)
        {
            // If no selection, use all visible artworks
            picked = VisibleArtworks.ToList();
        }

        if (picked.Count == 0)
        {
            SetStatus("Gallery_NoArtworksToDownload");
            return;
        }

        // Show preset window with the first artwork as preview
        var dialogService = _dialogService;
        var firstArtwork = picked.First().Artwork;

        var preset = await dialogService.ShowDownloadPresetDialogAsync(firstArtwork);
        if (preset != null)
        {
            await DownloadWithPresetCoreAsync(picked, preset);
        }
    }

    public async Task DownloadWithPresetAsync(ArtworkCardViewModel card, ImageEditPreset preset)
        => await DownloadWithPresetCoreAsync([card], preset);

    public async Task DownloadWithPresetAsync(IReadOnlyList<ArtworkPreview> previews, ImageEditPreset preset)
    {
        if (previews.Count == 0) return;
        var cards = previews.Select(p =>
            VisibleArtworks.FirstOrDefault(c => c.Id == p.Id) ?? new ArtworkCardViewModel(p)).ToList();
        await DownloadWithPresetCoreAsync(cards, preset);
    }

    private async Task DownloadWithPresetCoreAsync(IReadOnlyList<ArtworkCardViewModel> cards, ImageEditPreset preset)
    {
        if (cards.Count == 0) return;

        var acctOverride = BuildAccountSettingsOverride();

        // Add the preset to the settings override
        // CRITICAL: must set UseGlobalSettings=false so the downloader honors our overrides
        if (acctOverride == null)
        {
            acctOverride = new SettingsOverride
            {
                UseGlobalSettings = false,
                MaxConcurrentDownloads = _settingsService.Current.MaxConcurrentDownloads,
                ImagePreset = preset
            };
        }
        else
        {
            acctOverride.UseGlobalSettings = false;
            acctOverride.ImagePreset = preset;
        }

        if (!string.IsNullOrEmpty(preset?.CustomOutputFolder))
        {
            acctOverride.CustomOutputFolder = preset.CustomOutputFolder;
        }

        // ── Re-download confirmation ──────────────────────────────────────────
        var approved = new List<ArtworkCardViewModel>(cards.Count);
        var ownerWindow = _dialogService.OwnerWindow;
        bool? bulkDecision = null;

        // Suppress redownload warnings whenever a download preset is supplied. The
        // user picked a preset from the dialog (Discover / Rankings / Bookmarks /
        // Gallery) so they've already opted in to (re)processing the artwork.
        var skipAllWarnings = preset != null;
        
        // Determine what type of file to check for based on save mode:
        // - SaveAsNew = true → checking for processed files (_processed suffix)
        // - SaveAsNew = false (Overwrite) → checking for unprocessed files (original)
        var fileTypeFilter = preset?.SaveAsNew == true ? "processed" : "unprocessed";

        foreach (var card in cards)
        {
            // Skip file check entirely if AlsoDownloadUnprocessed is enabled
            if (!skipAllWarnings && _downloader.HasExistingFiles(card.Id, acctOverride, fileTypeFilter))
            {
                if (bulkDecision == false) { continue; } // No-to-all: skip
                if (bulkDecision == true)  { approved.Add(card); continue; } // Yes-to-all: approve

                // Show dialog if we have a window, otherwise auto-approve (user already clicked download)
                var choice = ownerWindow != null
                    ? await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(
                        () => RedownloadConfirmDialog.ShowAsync(ownerWindow, card.Title, card.Thumbnail))
                    : RedownloadChoice.Yes; // No UI available, default to Yes

                if (choice == RedownloadChoice.NoToAll)  { bulkDecision = false; continue; }
                if (choice == RedownloadChoice.No)       { continue; }
                if (choice == RedownloadChoice.YesToAll) { bulkDecision = true; }
                approved.Add(card); // Yes or YesToAll
            }
            else
            {
                approved.Add(card);
            }
        }

        // Apply artwork-level selection filter from the preset dialog while preserving
        // original indices so per-page preset overrides line up correctly.
        var artworkFilter = preset?.DownloadAllArtworks == false && preset?.SelectedArtworkIndices is { Count: > 0 }
            ? approved.Select((c, i) => (card: c, originalIdx: i))
                .Where(x => preset.SelectedArtworkIndices.Contains(x.originalIdx))
                .ToList()
            : approved.Select((c, i) => (card: c, originalIdx: i)).ToList();

        if (artworkFilter.Count == 0) { SetStatus("Gallery_NoArtworksSelectedForDownload"); return; }

        var total = artworkFilter.Count;
        var done = 0;
        var failed = 0;
        var maxConcurrent = Math.Max(1, acctOverride.MaxConcurrentDownloads ?? _settingsService.Current.MaxConcurrentDownloads);
        using var gate = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        string? outputFolder = null;

        var targets = artworkFilter.Select(x => new DownloadTarget
        {
            TargetId = x.card.Id, Name = x.card.Title, ThumbnailUrl = x.card.ThumbnailUrl, UserName = x.card.UserName, UserId = x.card.UserId, Type = TargetType.Artwork, Status = TargetStatus.Pending
        }).ToList();

        var artistPrefix = SelectedArtist != null ? $"{SelectedArtist.Name}: " : "";
        var jobName = artworkFilter.Count == 1 ? $"{artistPrefix}{artworkFilter[0].card.Title}" : $"{artistPrefix}{artworkFilter.Count} artworks (with preset)";
        var activeJob = await _coordinator.CreateJobAsync(
            DownloadJobType.ImageId, jobName, targets,
            settingsOverride: acctOverride, startImmediately: false,
            initialStatusOverride: JobStatus.Running);

        using var cts = new System.Threading.CancellationTokenSource();
        _coordinator.RegisterExternalJob(activeJob.Id, cts);
        await _coordinator.NotifyJobRunningAsync(activeJob);
        await Task.Delay(50);

        var ct = cts.Token;
        var tasks = artworkFilter.Select(async (x, idx) =>
        {
            var card = x.card;
            var originalIdx = x.originalIdx;
            await gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                card.IsDownloading = true;
                targets[idx].Status = TargetStatus.Running;
                var localDone = done;
                _coordinator.ReportJobProgress(activeJob.Id, new JobProgress(
                    activeJob.Id, JobStatus.Running, localDone, total,
                    total > 0 ? localDone * 100.0 / total : 0,
                    card.Title, $"Downloading {card.Title}…",
                    CurrentArtworkId: card.Id,
                    CurrentThumbnailUrl: card.ThumbnailUrl));
                var progress = new Progress<DownloadProgress>(p =>
                {
                    var pct = p.TotalBytes > 0 ? (int)(100 * p.BytesSoFar / p.TotalBytes.Value) : 0;
                    SetStatus("Gallery_Status_DlProgress", p.ArtworkId, p.PageIndex + 1, p.TotalPages, pct, done, total);
                    _coordinator.ReportJobProgress(activeJob.Id, new JobProgress(
                        activeJob.Id, JobStatus.Running, done, total,
                        total > 0 ? done * 100.0 / total : 0,
                        card.Title, null,
                        CurrentArtworkId: p.ArtworkId,
                        CurrentThumbnailUrl: card.ThumbnailUrl,
                        CurrentPageIndex: p.PageIndex,
                        CurrentPageTotal: p.TotalPages,
                        CurrentBytesSoFar: p.BytesSoFar,
                        CurrentTotalBytes: p.TotalBytes));
                });
                var files = await _downloader.DownloadArtworkAsync(card.Artwork, progress, ct, overrideSettings: acctOverride, batchArtworkIndex: originalIdx);
                Interlocked.Increment(ref done);
                targets[idx].Status = TargetStatus.Completed;
                targets[idx].DownloadedItems = files.Count;
                if (outputFolder == null && files.Count > 0)
                    outputFolder = Path.GetDirectoryName(files[0]);
                // Persist completion immediately so a later pause/cancel/crash lets
                // resume skip this artwork instead of re-fetching its metadata.
                _ = _jobRepository.UpdateTargetStatusAsync(targets[idx].Id, TargetStatus.Completed, 1, files.Count);
            }
            catch (OperationCanceledException)
            {
                targets[idx].Status = TargetStatus.Cancelled;
                card.IsDownloading = false;
                throw;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                targets[idx].Status = TargetStatus.Failed;
                targets[idx].ErrorMessage = ex.Message;
                _ = _jobRepository.UpdateTargetStatusAsync(targets[idx].Id, TargetStatus.Failed, errorMessage: ex.Message);
                Logger.LogError(ex, "Download failed for {Id}", card.Id);
            }
            finally
            {
                card.IsDownloading = false;
                gate.Release();
            }
        }).ToList();

        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }

        var currentStatus = (await _coordinator.GetJobsAsync()).FirstOrDefault(j => j.Id == activeJob.Id)?.Status;
        if (currentStatus == JobStatus.Paused) { SetStatus("Gallery_DownloadPaused"); _coordinator.UnregisterExternalJob(activeJob.Id); return; }

        StatusMessage = failed == 0 ? $"Downloaded {done}/{total} artworks with preset." : $"Done: {done} ok, {failed} failed.";
        activeJob.Status      = ct.IsCancellationRequested ? JobStatus.Cancelled : failed == 0 ? JobStatus.Completed : JobStatus.Failed;
        activeJob.CompletedAt = DateTime.UtcNow;
        activeJob.OutputFolder = outputFolder;
        _coordinator.UnregisterExternalJob(activeJob.Id);
        _ = Task.Run(async () => { await _jobRepository.SaveJobAsync(activeJob); _coordinator.NotifyJobSaved(activeJob); });
    }

    public async Task DownloadArtworkAsync(ArtworkPreview artwork)
    {
        var card = VisibleArtworks.FirstOrDefault(c => c.Id == artwork.Id)
                   ?? new ArtworkCardViewModel(artwork);
        await DownloadCoreAsync([card]);
    }

    public Task DownloadPreviewsAsync(IReadOnlyList<ArtworkPreview> previews)
    {
        if (previews.Count == 0) return Task.CompletedTask;
        var cards = previews.Select(p =>
            VisibleArtworks.FirstOrDefault(c => c.Id == p.Id) ?? new ArtworkCardViewModel(p)).ToList();
        return DownloadCoreAsync(cards);
    }

    public async Task DownloadArtworkRangeAsync(IReadOnlyList<int> oneBasedPositions)
    {
        if (SelectedArtist == null || _currentArtistAllIds.Count == 0 || oneBasedPositions.Count == 0) return;

        var selectedIds = oneBasedPositions
            .Where(i => i >= 1 && i <= _currentArtistAllIds.Count)
            .Select(i => _currentArtistAllIds[i - 1])
            .Distinct().ToList();

        SetStatus("Gallery_Status_FetchMeta", selectedIds.Count);
        var works = await _pixivClient.GetArtworksMetadataAsync(SelectedArtist.UserId, selectedIds, false);
        var cards = works.Values.Select(p => new ArtworkCardViewModel(p)).ToList();
        await DownloadCoreAsync(cards);
    }

    private SettingsOverride? BuildAccountSettingsOverride()
    {
        var acct = _accountService?.ActiveProfile;
        if (acct?.Settings is not { UseAccountSettings: true } s) return null;
        return new SettingsOverride
        {
            UseGlobalSettings = false,
            DownloadRoot           = string.IsNullOrWhiteSpace(s.DownloadRoot)      ? null : s.DownloadRoot,
            FolderTemplate         = string.IsNullOrWhiteSpace(s.FolderTemplate)    ? null : s.FolderTemplate,
            FilenameTemplate       = string.IsNullOrWhiteSpace(s.FilenameTemplate)  ? null : s.FilenameTemplate,
            MaxConcurrentDownloads = s.MaxConcurrentDownloads,
            FilterAiGenerated      = s.FilterAiGenerated,
            SkipR18                = s.SkipR18,
            SkipR18G               = s.SkipR18G,
            SeparateR18Folder      = s.SeparateR18Folder,
            AllowRedownload        = s.AllowRedownload,
        };
    }

    private async Task DownloadCoreAsync(IReadOnlyList<ArtworkCardViewModel> cards, SettingsOverride? settingsOverride = null, string? jobName = null)
    {
        if (cards.Count == 0) return;

        var acctOverride = settingsOverride ?? BuildAccountSettingsOverride();

        // Existing-file handling is governed universally by the Overwrite behavior
        // setting (Skip / Overwrite / Backup) inside PixivDownloadService — no
        // per-card disk scan or confirmation dialog here (that froze the UI on
        // large jobs and bypassed the configured behavior).
        var approved = cards.ToList();
        if (approved.Count == 0) { SetStatus("Gallery_AllArtworksSkipped"); return; }

        var total = approved.Count;
        var done = 0;
        var failed = 0;
        var maxConcurrent = Math.Max(1, acctOverride?.MaxConcurrentDownloads ?? _settingsService.Current.MaxConcurrentDownloads);
        using var gate = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        string? outputFolder = null;

        var targets = approved.Select(c => new DownloadTarget
        {
            TargetId = c.Id, Name = c.Title, ThumbnailUrl = c.ThumbnailUrl, UserName = c.UserName, UserId = c.UserId, Type = TargetType.Artwork, Status = TargetStatus.Pending
        }).ToList();

        if (string.IsNullOrWhiteSpace(jobName))
        {
            var artistPrefix = SelectedArtist != null ? $"{SelectedArtist.Name}: " : "";
            jobName = approved.Count == 1 ? $"{artistPrefix}{approved[0].Title}" : $"{artistPrefix}{approved.Count} artworks";
        }
        var activeJob = await _coordinator.CreateJobAsync(
            DownloadJobType.ImageId, jobName, targets,
            settingsOverride: acctOverride, startImmediately: false,
            initialStatusOverride: JobStatus.Running);

        // Register a semaphore-based executor so pause/cancel tokens flow through.
        using var cts = new System.Threading.CancellationTokenSource();
        _coordinator.RegisterExternalJob(activeJob.Id, cts);

        await _coordinator.NotifyJobRunningAsync(activeJob);
        await Task.Delay(50);

        var ct = cts.Token;
        var tasks = approved.Select(async (card, idx) =>
        {
            await gate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                card.IsDownloading = true;
                targets[idx].Status = TargetStatus.Running;
                var localDone = done;
                _coordinator.ReportJobProgress(activeJob.Id, new JobProgress(
                    activeJob.Id, JobStatus.Running, localDone, total,
                    total > 0 ? localDone * 100.0 / total : 0,
                    card.Title, $"Downloading {card.Title}…",
                    CurrentArtworkId: card.Id,
                    CurrentThumbnailUrl: card.ThumbnailUrl));
                var progress = new Progress<DownloadProgress>(p =>
                {
                    var pct = p.TotalBytes > 0 ? (int)(100 * p.BytesSoFar / p.TotalBytes.Value) : 0;
                    SetStatus("Gallery_Status_DlProgress", p.ArtworkId, p.PageIndex + 1, p.TotalPages, pct, done, total);
                    _coordinator.ReportJobProgress(activeJob.Id, new JobProgress(
                        activeJob.Id, JobStatus.Running, done, total,
                        total > 0 ? done * 100.0 / total : 0,
                        card.Title, null,
                        CurrentArtworkId: p.ArtworkId,
                        CurrentThumbnailUrl: card.ThumbnailUrl,
                        CurrentPageIndex: p.PageIndex,
                        CurrentPageTotal: p.TotalPages,
                        CurrentBytesSoFar: p.BytesSoFar,
                        CurrentTotalBytes: p.TotalBytes));
                });
                var files = await _downloader.DownloadArtworkAsync(card.Artwork, progress, ct, overrideSettings: acctOverride, batchArtworkIndex: idx);
                Interlocked.Increment(ref done);
                targets[idx].Status = TargetStatus.Completed;
                targets[idx].DownloadedItems = files.Count;
                if (outputFolder == null && files.Count > 0)
                    outputFolder = Path.GetDirectoryName(files[0]);
                // Persist completion immediately so a later pause/cancel/crash lets
                // resume skip this artwork instead of re-fetching its metadata.
                _ = _jobRepository.UpdateTargetStatusAsync(targets[idx].Id, TargetStatus.Completed, 1, files.Count);
            }
            catch (OperationCanceledException)
            {
                targets[idx].Status = TargetStatus.Cancelled;
                card.IsDownloading = false;
                throw;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                targets[idx].Status = TargetStatus.Failed;
                targets[idx].ErrorMessage = ex.Message;
                _ = _jobRepository.UpdateTargetStatusAsync(targets[idx].Id, TargetStatus.Failed, errorMessage: ex.Message);
                Logger.LogError(ex, "Download failed for {Id}", card.Id);
            }
            finally
            {
                card.IsDownloading = false;
                gate.Release();
            }
        }).ToList();

        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }

        // Check if paused — coordinator already updated DB status via PauseJobAsync
        var currentStatus = (await _coordinator.GetJobsAsync()).FirstOrDefault(j => j.Id == activeJob.Id)?.Status;
        if (currentStatus == JobStatus.Paused)
        {
            SetStatus("Gallery_DownloadPaused");
            _coordinator.UnregisterExternalJob(activeJob.Id);
            return;
        }

        StatusMessage = failed == 0
            ? $"Downloaded {done}/{total} artworks."
            : $"Done: {done} ok, {failed} failed.";

        activeJob.Status      = ct.IsCancellationRequested && currentStatus != JobStatus.Paused
            ? JobStatus.Cancelled
            : failed == 0 ? JobStatus.Completed : JobStatus.Failed;
        activeJob.CompletedAt = DateTime.UtcNow;
        activeJob.OutputFolder = outputFolder;
        _coordinator.UnregisterExternalJob(activeJob.Id);
        _ = Task.Run(async () => { await _jobRepository.SaveJobAsync(activeJob); _coordinator.NotifyJobSaved(activeJob); });
    }

    /// <summary>
    /// Queues selected artworks for download with an image edit preset.
    /// Fetches original URLs and enqueues each page for processing.
    /// </summary>
    public async Task QueueDownloadWithPresetAsync(List<ArtworkCardViewModel> cards, ImageEditPreset preset)
    {
        if (cards.Count == 0) return;

        foreach (var card in cards)
        {
            try
            {
                // Fetch artwork pages to get original URLs
                var pages = await _pixivClient.GetArtworkPagesAsync(card.Id);

                for (int i = 0; i < pages.Count; i++)
                {
                    var page = pages[i];
                    var target = new DownloadTarget(
                        card.Id,
                        card.Title,
                        card.UserName,
                        card.UserId,
                        page.Urls.Original,
                        i,
                        pages.Count);

                    _coordinator.QueueDownloadWithPreset(target, preset);
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to queue preset download for artwork {ArtworkId}", card.Id);
            }
        }

        SetStatus("Gallery_Status_QueuedDlPreset", cards.Count, preset.Name);
    }

    public bool HasArtists => Artists.Count > 0;
    partial void OnIsLoadingArtistsChanged(bool value) => OnPropertyChanged(nameof(HasArtists));
}

public partial class ArtistCardViewModel : ObservableObject, ILanguageAware
{
    void ILanguageAware.OnLanguageChanged() => LanguageRefresh.RaiseComputedStrings(this, OnPropertyChanged);
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isFollowed;
    [ObservableProperty] private Bitmap? _avatar;

    public string UserId { get; }
    public string Name { get; }
    public string? ProfileImageUrl { get; set; }
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[0].ToString().ToUpperInvariant();

    public ArtistCardViewModel(FollowedArtist artist)
    {
        LocalizationService.Instance.Register(this);
        UserId = artist.UserId;
        Name = artist.UserName;
        ProfileImageUrl = artist.ProfileImageUrl;
        IsFollowed = artist.Following;
    }

    public async Task LoadAvatarAsync(PixivImageLoader loader)
    {
        if (string.IsNullOrWhiteSpace(ProfileImageUrl)) return;
        try
        {
            var bytes = await loader.FetchBytesAsync(ProfileImageUrl);
            if (bytes is null) return;
            // Decode on background thread to avoid UI-thread jank on large lists
            var bmp = await Task.Run(() =>
            {
                using var ms = new MemoryStream(bytes);
                return new Bitmap(ms);
            });
            await Dispatcher.UIThread.InvokeAsync(() => Avatar = bmp);
        }
        catch { /* non-fatal */ }
    }
}

public partial class ArtworkCardViewModel : ObservableObject, ILanguageAware
{
    void ILanguageAware.OnLanguageChanged() => LanguageRefresh.RaiseComputedStrings(this, OnPropertyChanged);
    private readonly object _thumbnailLoadLock = new();
    private Task? _thumbnailLoadTask;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private Bitmap? _thumbnail;
    [ObservableProperty] private bool _isFollowed;
    [ObservableProperty] private bool _isCurrentArtist;
    /// <summary>Briefly outlines the card after "Open artist gallery" jumps to it.</summary>
    [ObservableProperty] private bool _isRevealed;
    [ObservableProperty] private bool _isLocalFavorite;
    [ObservableProperty] private bool _isPixivBookmarked;
    [ObservableProperty] private bool _isPixivPrivateBookmark;
    [ObservableProperty] private string? _pixivBookmarkId;
    /// <summary>True when this artwork's ID is in <c>SettingsService.PixivLikedArtworkIds</c> —
    /// drives the heart badge shown on the thumbnail.</summary>
    [ObservableProperty] private bool _isLiked;

    /// <summary>
    /// When true, the thumbnail is blurred (for R-18 content when blur setting is enabled).
    /// Single click toggles this off, double click opens viewer.
    /// </summary>
    [ObservableProperty] private bool _isBlurred;

    public ArtworkPreview Artwork { get; }
    public string Id { get; }
    // Settable + observable so the viewer can fill them in from the artwork detail when the card
    // was built from partial data (e.g. Library files that only know their pixiv id).
    private string _title = "", _userName = "", _userId = "";
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    public string UserName { get => _userName; set => SetProperty(ref _userName, value); }
    public string UserId { get => _userId; set => SetProperty(ref _userId, value); }
    /// <summary>Local file shown instead of pixiv's pages (Library cards only).</summary>
    public string? LocalPath { get; set; }
    /// <summary>Library row id for Library cards (0 otherwise).</summary>
    public long LibraryFileId { get; set; }
    /// <summary>True when the card refers to a real pixiv artwork (Library-only files use "local-{id}").</summary>
    public bool HasPixivId => !string.IsNullOrEmpty(Id) && Id.All(char.IsAsciiDigit);
    public string? ThumbnailUrl { get; private set; }
    internal bool IsThumbnailLoading
    {
        get
        {
            lock (_thumbnailLoadLock)
                return _thumbnailLoadTask is { IsCompleted: false };
        }
    }

    /// <summary>Recompute the high-quality thumbnail URL from a raw artwork URL (used by bookmark backfill).</summary>
    public void RefreshThumbnailUrl(string? artworkThumbnailUrl)
        => ThumbnailUrl = GetHighQualityThumbnailUrl(artworkThumbnailUrl, PageCount);

    /// <summary>Optional caption shown under the card. Only set by Pixivision, where pixivision's
    /// own editorial caption for an embedded artwork gets attached here.</summary>
    public string? Caption { get; set; }
    public bool HasCaption => !string.IsNullOrWhiteSpace(Caption);
    /// <summary>Optional "viewed at" label shown under the card. Only set by the Viewed tab.</summary>
    public string? ViewedAtLabel { get; set; }
    public bool HasViewedAt => !string.IsNullOrWhiteSpace(ViewedAtLabel);
    public string TypeLabel => Pikura.Avalonia.Localization.LocalizationService.Instance[IllustType switch
    {
        0 => "Common_TypeIllust",
        1 => "Common_TypeManga",
        2 => "Common_TypeUgoira",
        _ => "Common_TypeOther",
    }];
    public int PageCount { get; }
    public int PageIndex { get; }
    public int IllustType { get; }
    public bool IsMultiPage => PageCount > 1;
    public string PageCountText => Artwork.PageLabel;
    [ObservableProperty] private double _aspectRatio;
    partial void OnAspectRatioChanged(double value) => OnPropertyChanged(nameof(ClampedAspectRatio));
    /// <summary>Aspect ratio used for natural-height layout. Lightly clamped (0.25 - 5.0)
    /// to guard against degenerate/zero values while preserving the full image proportions.</summary>
    public double ClampedAspectRatio => Math.Min(Math.Max(AspectRatio, 0.25), 5.0);
    public bool IsR18 { get; }
    public bool IsR18G { get; }
    private bool _isAiFlag;
    /// <summary>Settable so History can mark older views once pixiv's AI flag is looked up.</summary>
    public bool IsAi { get => _isAiFlag; set => SetProperty(ref _isAiFlag, value); }
    public List<string> Tags { get; }
    public IReadOnlyList<string> TopTags => Tags.Count > 3 ? Tags.GetRange(0, 3) : Tags;
    public DateTime DateCreated { get; }
    public bool HasDate => DateCreated != DateTime.MinValue;
    public string DateLabel => HasDate ? DateCreated.ToString("MMM d, yyyy") : string.Empty;
    public int BookmarkCount { get; }
    public int LikeCount { get; }
    public int ViewCount { get; }
    public int? ViewerPosition { get; set; }
    /// <summary>Height for natural mode: CardSize * AspectRatio.</summary>
    public double NaturalHeight(double width) => width * AspectRatio;

    public ArtworkCardViewModel(ArtworkPreview artwork)
    {
        LocalizationService.Instance.Register(this);
        Artwork = artwork;
        Id = artwork.Id;
        Title = artwork.Title;
        UserName = artwork.UserName;
        UserId = artwork.UserId;
        ThumbnailUrl = GetHighQualityThumbnailUrl(artwork.ThumbnailUrl, artwork.PageCount);
        PageCount = artwork.PageCount;
        PageIndex = artwork.PageIndex;
        IllustType = artwork.IllustType;
        _aspectRatio = artwork.AspectRatio;
        IsR18 = artwork.IsR18;
        IsR18G = artwork.IsR18G;
        IsAi = artwork.IsAiGenerated;
        Tags = artwork.Tags?.ToList() ?? [];
        DateCreated = artwork.CreateDate?.DateTime ?? DateTime.MinValue;
        BookmarkCount = artwork.BookmarkCount ?? 0;
        LikeCount = artwork.LikeCount ?? 0;
        ViewCount = artwork.ViewCount ?? 0;
        // Centralized here (rather than at every call site) so the Liked heart badge shows up
        // consistently everywhere a card is built — Gallery, Discover, Rankings, Pixivision,
        // Search, Viewed History, Hoshi, etc. — without having to touch each of those call
        // sites individually. This is just a local list lookup, not a network call, so it's
        // cheap to do unconditionally.
        try { _isLiked = AppServices.Get<SettingsService>().Current.PixivLikedArtworkIds.Contains(Id); }
        catch { /* AppServices not initialized yet, e.g. design-time */ }
        // Same reasoning as IsLiked above — local favorites are a purely local, in-memory
        // JSON-backed lookup (no network call), so it's cheap to check unconditionally here
        // and get the yellow star badge showing correctly everywhere without touching every
        // place a card gets constructed.
        try { _isLocalFavorite = AppServices.Get<Pikura.Core.Services.LocalFavoritesService>().IsFavorite(Id); }
        catch { /* AppServices not initialized yet, e.g. design-time */ }
        // Bookmark status genuinely can't be cheaply centralized the same way (it's not stored
        // locally, only known via a live Pixiv check) — but once the Public/Private bookmark
        // tabs have been loaded at least once this session (or a bookmark add/remove has
        // happened), BookmarksViewModel keeps a fast lookup cache of known-bookmarked IDs that
        // any newly-constructed card can piggyback on for free.
        try
        {
            _isPixivBookmarked = AppServices.Get<BookmarksViewModel>().IsKnownBookmarked(Id, out var isPrivate);
            _isPixivPrivateBookmark = isPrivate;
        }
        catch { /* AppServices/BookmarksViewModel not initialized yet, e.g. design-time */ }
    }

    /// <summary>
    /// Upgrades a Pixiv thumbnail URL to master1200 (aspect-ratio preserving).
    /// Strips any "/c/{W}x{H}_..." size prefix so we get the raw master1200 file
    /// from /img-master/, which is at most 1200px on the long edge AND preserves
    /// the original aspect ratio — matches what RankingCardViewModel uses.
    /// For multi-page works, ensures the URL points at page 0 so the thumbnail exists.
    /// </summary>
    private static string? GetHighQualityThumbnailUrl(string? url, int pageCount = 1)
    {
        if (string.IsNullOrEmpty(url)) return url;

        // Pixiv serves the same artwork from several path prefixes:
        //   /custom-thumb/img/...   <id>_p0_custom1200.jpg   (square social-share crop)
        //   /img-master/img/...     <id>_p0_master1200.jpg   (aspect-preserved, max 1200)
        //   /c/{W}x{H}_.../img-master/...                    (server-side resize/crop)
        // We want the img-master master1200 variant while keeping the /c/ resize
        // directive so PixivImageLoader can later swap it to the requested size.
        var upgraded = url;
        if (upgraded.Contains("/custom-thumb/"))
        {
            upgraded = upgraded.Replace("/custom-thumb/", "/img-master/")
                               .Replace("_custom1200", "_master1200");
        }
        upgraded = upgraded.Replace("_square1200", "_master1200");

        // Multi-page listings sometimes omit the _p0 token (e.g. id_master1200.jpg).
        // Pixiv only serves the first page under that name, so insert _p0 for multi-page works.
        if (pageCount > 1 && !System.Text.RegularExpressions.Regex.IsMatch(upgraded, @"_p\d+_"))
        {
            upgraded = upgraded.Replace("_master1200", "_p0_master1200")
                               .Replace("_square1200", "_p0_square1200")
                               .Replace("_custom1200", "_p0_custom1200");
        }

        return upgraded;
    }

    public Task LoadThumbnailAsync(PixivImageLoader loader, ThumbnailSize size = ThumbnailSize.Medium, CancellationToken ct = default)
    {
        lock (_thumbnailLoadLock)
        {
            if (Thumbnail is not null) return Task.CompletedTask;
            if (_thumbnailLoadTask is { IsCompleted: false } inFlight) return inFlight;
            return _thumbnailLoadTask = LoadThumbnailCoreAsync(loader, size, ct);
        }
    }

    private async Task LoadThumbnailCoreAsync(PixivImageLoader loader, ThumbnailSize size, CancellationToken ct)
    {
        // Once a thumbnail has been decoded, keep it so the same card doesn't flicker/reload
        // when it appears in different views (gallery, fullscreen collage, side panel, etc.).
        if (Thumbnail is not null) return;

        var preferred = ThumbnailUrl;
        var fallback = Artwork.ThumbnailUrl;
        if (string.IsNullOrWhiteSpace(preferred) && string.IsNullOrWhiteSpace(fallback)) return;
        try
        {
            // Default to Medium (_master1200, ≤540px long edge, preserves aspect ratio)
            // so natural-height cards match the real image proportions and fixed-height
            // cards still get a high-quality center-crop. Small (_square1200, 250×250)
            // is reserved for callers that explicitly want the tiny square crop.
            var effectiveSize = size;

            SKBitmap? skBitmap = null;

            // Try the high-quality URL first at the requested size.
            if (!string.IsNullOrWhiteSpace(preferred))
                skBitmap = await loader.FetchBitmapAsync(preferred, effectiveSize, ct);

            // If that fails, try the original artwork thumbnail URL at Small. Pixiv's listing
            // URLs are often already a valid 250×250 crop, so this avoids expensive 1200px+
            // fetches and the 404s that guessing the original file extension can produce.
            if (skBitmap is null && !string.IsNullOrWhiteSpace(fallback)
                && !string.Equals(preferred, fallback, StringComparison.OrdinalIgnoreCase))
                skBitmap = await loader.FetchBitmapAsync(fallback, ThumbnailSize.Small, ct);

            if (skBitmap is null || ct.IsCancellationRequested) return;

            // Fast SKBitmap → Avalonia Bitmap conversion via direct pixel copy
            // (avoids PNG encode/decode roundtrip — ~10× faster for thumbnails).
            // BitmapInterop is background-safe — only the property assignment
            // below needs the UI thread (same pattern as UpgradeThumbnailAsync).
            var bmp = await Task.Run(() =>
                (Bitmap?)Pikura.Avalonia.Services.BitmapInterop.SkiaToAvalonia(skBitmap), ct);

            skBitmap.Dispose(); // Dispose the copy we received

            if (bmp is not null && !ct.IsCancellationRequested)
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    Thumbnail = bmp;
                    // Sync AspectRatio to the loaded bitmap so the natural-height card box
                    // matches the drawn thumbnail. Only update when the difference is large
                    // enough to be visible — avoids cascading MasonryPanel re-measures for
                    // sub-pixel changes as cards load in parallel.
                    if (effectiveSize != ThumbnailSize.Small
                        && bmp.PixelSize.Width > 0 && bmp.PixelSize.Height > 0)
                    {
                        var ratio = (double)bmp.PixelSize.Height / bmp.PixelSize.Width;
                        if (ratio > 0 && Math.Abs(ratio - AspectRatio) > 0.05)
                            AspectRatio = ratio;
                    }
                });
        }
        catch (OperationCanceledException) { /* superseded by artist change */ }
        catch { /* non-fatal network/decode error */ }
    }

    /// <summary>True once the thumbnail has been loaded at the requested size (or larger).</summary>
    public bool IsThumbnailUpgraded(ThumbnailSize size)
    {
        if (Thumbnail is null) return false;
        var edge = Math.Max(Thumbnail.PixelSize.Width, Thumbnail.PixelSize.Height);
        return size switch
        {
            ThumbnailSize.Small => edge >= 200,
            ThumbnailSize.Medium => edge >= 500,
            ThumbnailSize.Large => edge >= 900,
            ThumbnailSize.Original => true,
            _ => true
        };
    }

    /// <summary>Downloads and displays a higher-quality thumbnail even if one is already loaded.</summary>
    public async Task UpgradeThumbnailAsync(PixivImageLoader loader, ThumbnailSize size = ThumbnailSize.Large, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ThumbnailUrl) || IsThumbnailUpgraded(size)) return;
        try
        {
            var skBitmap = await loader.FetchBitmapAsync(ThumbnailUrl, size, ct);
            if (skBitmap is null || ct.IsCancellationRequested) return;

            var bmp = await Task.Run(() =>
                (Bitmap?)Pikura.Avalonia.Services.BitmapInterop.SkiaToAvalonia(skBitmap), ct);
            skBitmap.Dispose();

            if (bmp is not null && !ct.IsCancellationRequested)
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    Thumbnail = bmp;
                    if (size != ThumbnailSize.Small
                        && bmp.PixelSize.Width > 0 && bmp.PixelSize.Height > 0)
                    {
                        var ratio = (double)bmp.PixelSize.Height / bmp.PixelSize.Width;
                        if (ratio > 0 && Math.Abs(ratio - AspectRatio) > 0.05)
                            AspectRatio = ratio;
                    }
                });
        }
        catch { /* non-fatal */ }
    }
}
