using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Core.Services;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.ViewModels;

public partial class EnhancedRankingsViewModel : ViewModelBase
{
    private readonly PixivClient _pixivClient;
    private readonly PixivImageLoader _imageLoader;
    private readonly Pikura.Core.Settings.SettingsService _settingsService;
    private readonly LocalFavoritesService _favoritesService;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _loadFailed;
    [ObservableProperty] private string _statusMessage = "Loading daily rankings…";
    [ObservableProperty] private string _selectedMode = "daily";
    [ObservableProperty] private string _selectedContent = "all";
    [ObservableProperty] private bool _canLoadMore;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _totalItems;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _showR18;
    [ObservableProperty] private string _rankingDate = "";
    [ObservableProperty] private string? _prevDate;
    [ObservableProperty] private string? _nextDate;
    [ObservableProperty] private string _dateInput = "";

    // View options — mirrors GalleryViewModel
    [ObservableProperty] private int _cardSize = 180;
    [ObservableProperty] private bool _isFixedHeight = true;
    [ObservableProperty] private bool _isNaturalHeight;
    [ObservableProperty] private bool _isGridView = true;
    [ObservableProperty] private bool _isListView;
    [ObservableProperty] private bool _showInfo = true;
    [ObservableProperty] private bool _showTags = true;
    [ObservableProperty] private bool _showBadges = true;
    [ObservableProperty] private bool _showPreview;
    private readonly IDisposable _sidePanelSync;
    [ObservableProperty] private bool _showNovelReader;
    [ObservableProperty] private bool _novelReaderExpanded;
    public NovelReaderHostViewModel NovelReaders { get; }

    [ObservableProperty] private bool _isViewerExpanded;
    partial void OnIsViewerExpandedChanged(bool value) { OnPropertyChanged(nameof(IsViewerFullScreen)); }
    public bool IsViewerFullScreen => IsViewerExpanded;
    public double FixedCardTotalHeight => CardSize;
    public bool HasSelection => SelectedCount > 0;

    // Grid view mode combined with height mode (for ScrollViewer visibility)
    public bool ShowFixedGrid => IsFixedHeight && IsGridView;
    public bool ShowNaturalGrid => IsNaturalHeight && IsGridView;

    public bool IsFavorite(string id) => _favoritesService.IsFavorite(id);
    [RelayCommand]
    public void ToggleFavorite(RankingCardViewModel card)
    {
        if (card.IsNovel) return; // no local-favorites support for novels
        if (_favoritesService.IsFavorite(card.Id))
            _favoritesService.Remove(card.Id);
        else
            _favoritesService.Add(card.ToPreview());
    }
    public GalleryViewModel GalleryVm => Pikura.Avalonia.Services.AppServices.Get<GalleryViewModel>();
    public string ViewerSourceKey => $"Rankings:{SelectedMode}:{SelectedContent}:{RankingDate}:{ShowR18}:{TagFilter}:{UsePagination}:{GalleryCurrentPage}";

    // Public accessor for settings service (used by view for blur checking)
    public Pikura.Core.Settings.SettingsService SettingsService => _settingsService;

    // R-18 button visibility - hide when R-18 is disabled globally
    public bool ShowR18Buttons => _settingsService.Current.R18Mode != Pikura.Core.Settings.R18Mode.Off;
    // Effective R-18 toggle - respects global setting
    public bool IsR18Enabled => _settingsService.Current.R18Mode != Pikura.Core.Settings.R18Mode.Off;
    // AI button visible when R-18 is Off, or when in Show mode but toggle is OFF
    public bool ShowAiButton => !_settingsService.Current.FilterAiGenerated
        && (_settingsService.Current.R18Mode == Pikura.Core.Settings.R18Mode.Off
        || (_settingsService.Current.R18Mode == Pikura.Core.Settings.R18Mode.Show && !ShowR18));

    // Content-type specific mode visibility
    public bool ShowOverallModes => SelectedContent == "all";
    public bool ShowIllustModes => SelectedContent == "illust";
    public bool ShowUgoiraModes => SelectedContent == "ugoira";
    public bool ShowMangaModes => SelectedContent == "manga";
    public bool ShowNovelModes => SelectedContent == "novel";
    // pixiv has no R-18 Monthly, Rookie or Original novel ranking.
    public bool ShowNovelSafeOnlyModes => !WantsR18Novels;
    private bool WantsR18Novels => _settingsService.Current.R18Mode switch
    {
        R18Mode.Off => false,
        R18Mode.Only => true,
        _ => ShowR18,
    };

    /// <summary>Fills the Novels tab from the local Saved / History lists instead of a pixiv ranking.</summary>
    private void LoadNovelLibrary()
    {
        var lib = Pikura.Avalonia.Services.AppServices.Get<NovelLibraryService>();
        var entries = SelectedMode switch { "novel_saved" => lib.Saved, "novel_favorites" => lib.Favorites, _ => lib.History };
        var globalR18Off = _settingsService.Current.R18Mode == Pikura.Core.Settings.R18Mode.Off;
        var rank = 0;
        foreach (var e in entries)
        {
            if (globalR18Off && e.XRestrict > 0) continue;
            var card = new RankingCardViewModel(new Pikura.Core.Models.NovelRankingEntry
            {
                NovelId = long.TryParse(e.Id, out var id) ? id : 0,
                Title = e.Title,
                UserName = e.Author,
                ThumbnailUrl = e.CoverUrl,
                Rank = ++rank,
                XRestrict = e.XRestrict,
                Tags = e.Tags ?? [],
            });
            card.IsBlurred = _settingsService.Current.BlurR18Content && card.IsR18;
            card.PropertyChanged += OnCardPropertyChanged;
            Items.Add(card);
            _ = card.LoadThumbnailAsync(_imageLoader);
        }
        TotalItems = Items.Count;
        CanLoadMore = false;
        UpdateFilteredItems();
        StatusMessage = Items.Count > 0 ? $"{Items.Count:N0}" : Pikura.Avalonia.Localization.LocalizationService.Instance["Novel_LibraryEmpty"];
    }

    private string NovelMode(string mode)
    {
        var r18 = WantsR18Novels;
        if (mode is "weekly_ai" or "weekly_r18_ai") return r18 ? "weekly_r18_ai" : "weekly_ai";
        var safe = mode.Replace("_r18", "");
        if (safe is not ("daily" or "weekly" or "monthly" or "rookie" or "weekly_original" or "male" or "female"))
            safe = "daily";
        if (!r18) return safe;
        return safe is "daily" or "weekly" or "male" or "female" ? safe + "_r18" : "daily_r18";
    }

    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _loadMoreCts;

    public ObservableCollection<RankingCardViewModel> Items { get; } = [];
    public ObservableCollection<RankingCardViewModel> FilteredItems { get; } = [];

    /// <summary>Keeps the user's place when switching between Pages and autoload.</summary>
    public Pikura.Avalonia.Services.ScrollAnchor ScrollAnchor { get; } = new();


    // Tag filter (set when user clicks a tag chip)
    [ObservableProperty] private string _tagFilter = string.Empty;
    partial void OnTagFilterChanged(string value) => UpdateFilteredItems();

    // Pagination properties
    [ObservableProperty] private bool _usePagination;
    [ObservableProperty] private int _itemsPerPage = 50;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private bool _canGoPrevious;
    [ObservableProperty] private bool _canGoNext;
    [ObservableProperty] private int _galleryCurrentPage = 1;
    [ObservableProperty] private string _pageInput = "";

    public int[] ItemsPerPageOptions { get; } = { 10, 20, 50, 100 };

    public string FormattedDate
    {
        get
        {
            var d = RankingDate;
            if (!string.IsNullOrEmpty(d) && d.Length == 8 && d.All(char.IsDigit))
                return $"{d[..4]}-{d[4..6]}-{d[6..8]}";
            return "";
        }
    }

    private static string? NormalizeDate(object? raw)
    {
        var s = raw?.ToString();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.Length == 8 && s.All(char.IsDigit)) return s;
        return null;
    }

    public EnhancedRankingsViewModel(PixivClient pixivClient, PixivImageLoader imageLoader, Pikura.Core.Settings.SettingsService settingsService, LocalFavoritesService favoritesService)
    {
        _sidePanelSync = Pikura.Avalonia.Services.SidePanelSync.Attach(this, () => ShowPreview, v => ShowPreview = v);
        NovelReaders = new NovelReaderHostViewModel(pixivClient, imageLoader, settingsService);
        NovelReaders.CloseRequested += (_, _) =>
        {
            ShowNovelReader = false;
            NovelReaderExpanded = false;
            ShowPreview = GalleryVm.HasTabs && Pikura.Avalonia.Services.SidePanelSync.IsOpen;
        };
        NovelReaders.ExpandRequested += (_, _) => NovelReaderExpanded = !NovelReaderExpanded;
        _pixivClient = pixivClient;
        _imageLoader = imageLoader;
        _settingsService = settingsService;
        _favoritesService = favoritesService;

        // Restore persisted settings
        var s = _settingsService.Current;
        _usePagination = s.RankingsUsePagination;
        _itemsPerPage = s.RankingsItemsPerPage;
        _showR18 = s.RankingsShowR18;

        // Restore view options — CardSize is shared across all tabs (synced via s.CardSize)
        _cardSize = s.CardSize;
        _isGridView = s.RankingsViewMode == "Grid";
        _isListView = s.RankingsViewMode == "List";
        _isFixedHeight = s.RankingsCardHeightMode == "Fixed";
        _isNaturalHeight = s.RankingsCardHeightMode == "Natural";
        _showInfo = s.RankingsShowInfo;
        _showTags = s.RankingsShowTags;
        _showBadges = s.ShowBadges;

        // Listen for global settings changes (excluded tags, R18Mode, blur) — not Rankings-specific ones
        _settingsService.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(ShowR18Buttons));
            OnPropertyChanged(nameof(IsR18Enabled));
            OnPropertyChanged(nameof(ShowAiButton));
            // Sync shared CardSize from settings (updated by other tabs)
            var shared = _settingsService.Current.CardSize;
            if (CardSize != shared) CardSize = shared;
            // Only reload for global filter changes; Rankings-specific toggles handle their own reload
            UpdateFilteredItems();
        };

        // Force initial property notifications to ensure UI reflects current settings
        OnPropertyChanged(nameof(ShowR18Buttons));
        OnPropertyChanged(nameof(IsR18Enabled));
        OnPropertyChanged(nameof(ShowAiButton));

        // When all viewer tabs are closed (global state), also collapse the side panel here.
        GalleryVm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GalleryViewModel.HasTabs) && !GalleryVm.HasTabs && !ShowNovelReader)
            { ShowPreview = false; IsViewerExpanded = false; }
            if (e.PropertyName is nameof(GalleryViewModel.IsCollageMode)
                               or nameof(GalleryViewModel.HasStoredCollage)
                               or nameof(GalleryViewModel.CollageItems)
                               or nameof(GalleryViewModel.CanViewSelectedAsCollage))
            {
                OnPropertyChanged(nameof(CanViewSelectedAsCollage));
                ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(CanAddSelectedAsCollage));
                AddSelectedAsCollageCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(CanChooseCollageTarget));
                AddSelectedAsCollagePickCommand.NotifyCanExecuteChanged();
            }
        };

        // Auto-load daily/overall on startup
        _ = ReloadAsync();
    }

    partial void OnRankingDateChanged(string value)
    {
        // Only echo a clean YYYY-MM-DD into the input — never raw garbage like 'False'
        DateInput = FormattedDate;
        OnPropertyChanged(nameof(FormattedDate));
    }

    [RelayCommand]
    private void SetAllAgesFeed() => ShowR18 = false;

    [RelayCommand]
    private void SetR18Feed() => ShowR18 = true;

    partial void OnShowR18Changed(bool value)
    {
        // Save the R-18 toggle state
        _settingsService.Update(s => s.RankingsShowR18 = value);
        
        // If currently in AI mode and R-18 is turned on, switch back to daily
        if (value && SelectedMode == "daily_ai")
        {
            SelectedMode = "daily";
        }
        
        // Notify that AI button visibility may have changed
        OnPropertyChanged(nameof(ShowNovelSafeOnlyModes));
        OnPropertyChanged(nameof(ShowAiButton));
        // Reload to apply R-18 filtering and update FilteredItems
        GalleryCurrentPage = 1;
        _ = ReloadAsync();
    }

    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanAddSelectedAsCollage));
        AddSelectedAsCollageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanChooseCollageTarget));
        AddSelectedAsCollagePickCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanViewSelectedInNewTabs));
        ViewSelectedInNewTabsCommand.NotifyCanExecuteChanged();
    }

    partial void OnCardSizeChanged(int value)
    {
        OnPropertyChanged(nameof(FixedCardTotalHeight));
        if (_settingsService.Current.CardSize != value)
            _settingsService.Update(s => s.CardSize = value);
    }

    partial void OnIsFixedHeightChanged(bool value)
    {
        if (value) _settingsService.Update(s => s.RankingsCardHeightMode = "Fixed");
        OnPropertyChanged(nameof(ShowFixedGrid));
        OnPropertyChanged(nameof(ShowNaturalGrid));
    }

    partial void OnIsNaturalHeightChanged(bool value)
    {
        if (value) _settingsService.Update(s => s.RankingsCardHeightMode = "Natural");
        OnPropertyChanged(nameof(ShowFixedGrid));
        OnPropertyChanged(nameof(ShowNaturalGrid));
    }

    partial void OnIsGridViewChanged(bool value)
    {
        if (value) _settingsService.Update(s => s.RankingsViewMode = "Grid");
        OnPropertyChanged(nameof(ShowFixedGrid));
        OnPropertyChanged(nameof(ShowNaturalGrid));
    }

    partial void OnIsListViewChanged(bool value)
    {
        if (value) _settingsService.Update(s => s.RankingsViewMode = "List");
        OnPropertyChanged(nameof(ShowFixedGrid));
        OnPropertyChanged(nameof(ShowNaturalGrid));
    }

    partial void OnShowInfoChanged(bool value) => _settingsService.Update(s => s.RankingsShowInfo = value);
    partial void OnShowTagsChanged(bool value) => _settingsService.Update(s => s.RankingsShowTags = value);
    partial void OnShowBadgesChanged(bool value) => _settingsService.Update(s => s.ShowBadges = value);

    partial void OnSelectedContentChanged(string value)
    {
        // Notify mode visibility properties when content type changes
        OnPropertyChanged(nameof(ShowOverallModes));
        OnPropertyChanged(nameof(ShowIllustModes));
        OnPropertyChanged(nameof(ShowUgoiraModes));
        OnPropertyChanged(nameof(ShowMangaModes));
        OnPropertyChanged(nameof(ShowNovelModes));
        if (value != "novel") { ShowNovelReader = false; NovelReaderExpanded = false; if (SelectedMode.StartsWith("novel_", StringComparison.Ordinal)) SelectedMode = "daily"; }
    }

    [RelayCommand] public void SetFixedHeight()  { IsFixedHeight = true;  IsNaturalHeight = false; }
    [RelayCommand] public void SetNaturalHeight() { IsFixedHeight = false; IsNaturalHeight = true; }
    [RelayCommand] public void SetGridView()  { IsGridView = true;  IsListView = false; }
    [RelayCommand] public void SetListView()  { IsGridView = false; IsListView = true; }

    [RelayCommand]
    public async Task GoToLatestAsync()
    {
        RankingDate = "";
        DateInput = "";
        await ReloadAsync();
    }

    [RelayCommand]
    public async Task GoToDateInputAsync()
    {
        var input = DateInput.Trim().Replace("-", "").Replace("/", "");
        if (input.Length == 8 && input.All(char.IsDigit))
        {
            RankingDate = input;
            await ReloadAsync();
        }
    }

    [RelayCommand]
    public async Task SelectModeAsync(string mode)
    {
        if (SelectedMode == mode && Items.Count > 0) return;
        SelectedMode = mode;
        // Preserve the currently displayed date across mode changes
        await ReloadAsync();
    }

    [RelayCommand]
    public async Task SelectContentAsync(string content)
    {
        if (SelectedContent == content && Items.Count > 0) return;
        SelectedContent = content;
        // Preserve the currently displayed date across content changes
        await ReloadAsync();
    }

    [RelayCommand]
    public async Task GoToPrevDateAsync()
    {
        if (PrevDate is null) return;
        RankingDate = PrevDate;
        await ReloadAsync();
    }

    [RelayCommand]
    public async Task GoToNextDateAsync()
    {
        if (NextDate is null) return;
        RankingDate = NextDate;
        await ReloadAsync();
    }

    [RelayCommand]
    public async Task ReloadAsync()
    {
        _loadMoreCts?.Cancel(); // abort any in-flight load-more
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        foreach (var c in Items) c.PropertyChanged -= OnCardPropertyChanged;
        Items.Clear();
        SelectedCount = 0;
        CurrentPage = 1;
        CanLoadMore = false;
        IsLoading = true;
        LoadFailed = false;
        SetStatus("Rankings_Status_LoadingMode", SelectedMode);

        // Determine effective mode based on R-18 toggle and selected mode
        var effectiveMode = SelectedMode;
        var r18Mode = _settingsService.Current.R18Mode;

        // Global R-18 Only mode: always fetch R-18 content, toggle controls visibility
        if (r18Mode == R18Mode.Only && !effectiveMode.Contains("_r18") && effectiveMode is "daily" or "weekly" or "monthly" or "rookie" or "original" or "male" or "female")
            effectiveMode += "_r18";

        // If ShowR18 is ON and we're in a safe mode, switch to R-18 variant
        // Note: daily_ai does NOT have an R-18 variant in the API
        else if (ShowR18 && !effectiveMode.Contains("_r18") && effectiveMode is "daily" or "weekly" or "monthly" or "rookie" or "original" or "male" or "female")
            effectiveMode += "_r18";

        // If ShowR18 is OFF and we're NOT in Only mode, switch to safe variant
        if (!ShowR18 && r18Mode != R18Mode.Only && effectiveMode.Contains("_r18"))
            effectiveMode = effectiveMode.Replace("_r18", "");

        // Global R-18 Off always forces safe mode regardless of toggle
        if (r18Mode == R18Mode.Off && effectiveMode.Contains("_r18"))
            effectiveMode = effectiveMode.Replace("_r18", "");

        try
        {
            var dateParam = string.IsNullOrEmpty(RankingDate) ? null : RankingDate;
            var globalR18Off = _settingsService.Current.R18Mode == Pikura.Core.Settings.R18Mode.Off;
            var isR18Source = effectiveMode.Contains("_r18");

            if (SelectedContent == "novel" && SelectedMode.StartsWith("novel_", StringComparison.Ordinal))
            {
                LoadNovelLibrary();
                return;
            }
            if (SelectedContent == "novel")
            {
                effectiveMode = NovelMode(effectiveMode);
                isR18Source = effectiveMode.Contains("_r18");
                var novelResp = await _pixivClient.GetNovelRankingsAsync(effectiveMode, dateParam, 1, ct);
                if (novelResp.Contents.Count == 0)
                {
                    SetStatus("Rankings_NoResultsCheckYourSessionOr");
                    return;
                }

                TotalItems = novelResp.Next is not null
                    ? Math.Max(novelResp.RankTotal, novelResp.Contents.Count * 5)
                    : novelResp.RankTotal;
                RankingDate = novelResp.Date is { Length: 8 } nd && nd.All(char.IsDigit) ? nd : "";
                PrevDate = NormalizeDate(novelResp.PrevDate);
                NextDate = NormalizeDate(novelResp.NextDate);

                foreach (var entry in novelResp.Contents)
                {
                    if (ct.IsCancellationRequested) break;
                    if (globalR18Off && entry.Tags.Any(t => t.Contains("R-18", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (_settingsService.Current.IsArtworkHidden("Rankings", entry.UserId.ToString(), entry.UserName, entry.Title, entry.Tags, entry.IsAi))
                        continue;

                    // Blur must key off the card's own IsR18 (isR18Source / R-18 tag), not the raw
                    // ContentType.Sexual flag — that's a mild content-warning, not an age rating,
                    // so plenty of R-18 rankings entries (e.g. R-18G violence/grotesque) have it
                    // false and would otherwise slip through unblurred while others get blurred.
                    var card = new RankingCardViewModel(entry, isR18Source) { IsAi = entry.IsAi || SelectedMode.EndsWith("_ai", StringComparison.Ordinal) };
                    card.IsBlurred = _settingsService.Current.BlurR18Content && card.IsR18;
                    card.PropertyChanged += OnCardPropertyChanged;
                    Items.Add(card);
                    _ = card.LoadThumbnailAsync(_imageLoader);
                }

                CanLoadMore = novelResp.Next is not null;
                CurrentPage = 2;
                UpdateFilteredItems();
                StatusMessage = Items.Count > 0
                    ? $"#{Items[0].Rank}–#{Items[^1].Rank} of {TotalItems:N0}  ·  {effectiveMode}  ·  {RankingDate}"
                    : "No results after filtering.";
                return;
            }

            var resp = await _pixivClient.GetRankingAsync(effectiveMode, SelectedContent, 1, ct, dateParam);
            if (resp is null || resp.Contents.Count == 0)
            {
                SetStatus("Rankings_NoResultsCheckYourSessionOr");
                return;
            }

            // Pixiv's rank_total only reflects the first page count (e.g. 100).
            // If more pages exist, estimate the true total from pages already seen × page size.
            // We refine this as each subsequent page is loaded.
            TotalItems = resp.Next is not null
                ? Math.Max(resp.RankTotal, resp.Contents.Count * 5) // max 5 pages = 500 entries
                : resp.RankTotal;
            RankingDate = resp.Date is { Length: 8 } d && d.All(char.IsDigit) ? d : "";
            PrevDate = NormalizeDate(resp.PrevDate);
            NextDate = NormalizeDate(resp.NextDate);

            foreach (var entry in resp.Contents)
            {
                if (ct.IsCancellationRequested) break;

                // Skip R-18 items if globally disabled
                if (globalR18Off && entry.Tags.Any(t => t.Contains("R-18", StringComparison.OrdinalIgnoreCase)))
                    continue;

                // Skip items matching the unified blocklist for Rankings
                if (_settingsService.Current.IsArtworkHidden("Rankings", entry.UserId.ToString(), entry.UserName, entry.Title, entry.Tags, entry.IsAi))
                    continue;

                var card = new RankingCardViewModel(entry, isR18Source) { IsAi = entry.IsAi || SelectedMode.EndsWith("_ai", StringComparison.Ordinal) };
                card.IsBlurred = _settingsService.Current.BlurR18Content && card.IsR18;
                card.PropertyChanged += OnCardPropertyChanged;
                Items.Add(card);
                _ = card.LoadThumbnailAsync(_imageLoader); // no ct — thumbnail should survive load-more
            }

            CanLoadMore = resp.Next is not null;
            CurrentPage = 2;

            // Sync to FilteredItems for pagination display
            UpdateFilteredItems();

            SetStatus("Rankings_Status_Range", Items[0].Rank, Items[^1].Rank, TotalItems, effectiveMode, RankingDate);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus("Rankings_LoadFailed", ex.Message); LoadFailed = true; }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (!CanLoadMore || IsLoading) return;
        // Use a separate CTS so ReloadAsync's _cts is never disposed by this method
        _loadMoreCts?.Cancel();
        _loadMoreCts?.Dispose();
        _loadMoreCts = new CancellationTokenSource();
        var ct = _loadMoreCts.Token;

        IsLoading = true;

        // Determine effective mode based on R-18 toggle and selected mode (same logic as ReloadAsync)
        // Note: daily_ai does NOT have an R-18 variant in the API
        var effectiveMode = SelectedMode;
        var r18Mode = _settingsService.Current.R18Mode;

        // Global R-18 Only mode: always fetch R-18 content
        if (r18Mode == R18Mode.Only && !effectiveMode.Contains("_r18") && effectiveMode is "daily" or "weekly" or "monthly" or "rookie" or "original" or "male" or "female")
            effectiveMode += "_r18";
        else if (ShowR18 && !effectiveMode.Contains("_r18") && effectiveMode is "daily" or "weekly" or "monthly" or "rookie" or "original" or "male" or "female")
            effectiveMode += "_r18";

        // If ShowR18 is OFF and we're NOT in Only mode, switch to safe variant
        if (!ShowR18 && r18Mode != R18Mode.Only && effectiveMode.Contains("_r18"))
            effectiveMode = effectiveMode.Replace("_r18", "");

        // Global R-18 Off always forces safe mode regardless of toggle
        if (r18Mode == R18Mode.Off && effectiveMode.Contains("_r18"))
            effectiveMode = effectiveMode.Replace("_r18", "");

        var isR18Source = effectiveMode.Contains("_r18");

        try
        {
            if (SelectedContent == "novel" && SelectedMode.StartsWith("novel_", StringComparison.Ordinal))
            {
                CanLoadMore = false;
                return;
            }
            if (SelectedContent == "novel")
            {
                effectiveMode = NovelMode(effectiveMode);
                isR18Source = effectiveMode.Contains("_r18");
                var novelResp = await _pixivClient.GetNovelRankingsAsync(effectiveMode, null, CurrentPage, ct);

                foreach (var entry in novelResp.Contents)
                {
                    if (ct.IsCancellationRequested) break;
                    if (_settingsService.Current.IsArtworkHidden("Rankings", entry.UserId.ToString(), entry.UserName, entry.Title, entry.Tags, entry.IsAi))
                        continue;
                    var card = new RankingCardViewModel(entry, isR18Source) { IsAi = entry.IsAi || SelectedMode.EndsWith("_ai", StringComparison.Ordinal) };
                    card.IsBlurred = _settingsService.Current.BlurR18Content && card.IsR18;
                    card.PropertyChanged += OnCardPropertyChanged;
                    Items.Add(card);
                    _ = card.LoadThumbnailAsync(_imageLoader);
                }

                CanLoadMore = novelResp.Next is not null;
                CurrentPage++;
                if (!CanLoadMore) TotalItems = Items.Count;

                // Novels have no inline viewer/download pipeline — skip GalleryVm sync entirely.
                UpdateFilteredItems();
                StatusMessage = Items.Count > 0
                    ? $"#{Items[0].Rank}–#{Items[^1].Rank} of {TotalItems:N0}  ·  {effectiveMode}  ·  {RankingDate}"
                    : "No results.";
                return;
            }

            var resp = await _pixivClient.GetRankingAsync(effectiveMode, SelectedContent, CurrentPage, ct);
            if (resp is null) return;

            foreach (var entry in resp.Contents)
            {
                if (ct.IsCancellationRequested) break;
                if (_settingsService.Current.IsArtworkHidden("Rankings", entry.UserId.ToString(), entry.UserName, entry.Title, entry.Tags, entry.IsAi))
                    continue;
                var card = new RankingCardViewModel(entry, isR18Source) { IsAi = entry.IsAi || SelectedMode.EndsWith("_ai", StringComparison.Ordinal) };
                card.IsBlurred = _settingsService.Current.BlurR18Content && card.IsR18;
                card.PropertyChanged += OnCardPropertyChanged;
                Items.Add(card);
                _ = card.LoadThumbnailAsync(_imageLoader); // no ct — thumbnail should survive navigation
            }

            CanLoadMore = resp.Next is not null;
            CurrentPage++;

            // Refine TotalItems: once no more pages, use exact loaded count
            if (!CanLoadMore)
                TotalItems = Items.Count;

            // Sync to FilteredItems for pagination display
            UpdateFilteredItems();
            var viewerCards = FilteredItems
                .Where(c => !c.IsNovel)
                .Select(c => new ArtworkCardViewModel(c.ToPreview()) { ViewerPosition = c.Rank })
                .ToList();
            GalleryVm.SyncViewerTabs(ViewerSourceKey, viewerCards, UsePagination ? viewerCards.Count : TotalItems);

            SetStatus("Rankings_Status_Range", Items[0].Rank, Items[^1].Rank, TotalItems, effectiveMode, RankingDate);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus("Rankings_LoadFailed", ex.Message); }
        finally { IsLoading = false; }
    }

    private void OnCardPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RankingCardViewModel.IsSelected))
        {
            SelectedCount = Items.Count(c => c.IsSelected);
            OnPropertyChanged(nameof(CanViewSelectedAsCollage));
            ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanAddSelectedAsCollage));
            AddSelectedAsCollageCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanViewSelectedInNewTabs));
            ViewSelectedInNewTabsCommand.NotifyCanExecuteChanged();
        }
    }

    public void NotifySelectionChanged()
    {
        SelectedCount = Items.Count(c => c.IsSelected);
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanAddSelectedAsCollage));
        AddSelectedAsCollageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanChooseCollageTarget));
        AddSelectedAsCollagePickCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanViewSelectedInNewTabs));
        ViewSelectedInNewTabsCommand.NotifyCanExecuteChanged();
    }

    public bool CanViewSelectedAsCollage => GalleryVm.CanCollage(SelectedCount);

    [RelayCommand(CanExecute = nameof(CanViewSelectedAsCollage))]
    private void ViewSelectedAsCollage()
    {
        var selected = Items.Where(c => c.IsSelected && !c.IsNovel)
                            .Select(c => new ArtworkCardViewModel(c.ToPreview()))
                            .ToList();
        if (selected.Count == 0) return;
        GalleryVm.ShowCollage(selected.Take(GalleryViewModel.MaxCollageItems), openGalleryPanel: false);
        ShowPreview = true;
    }

    /// <summary>Only requires that a collage exists — not that one is selected, and not that it has
    /// room. Keeping this permissive keeps the SplitButton's "Choose collage…" flyout reachable.</summary>
    public bool CanAddSelectedAsCollage => SelectedCount > 0 && GalleryVm.HasStoredCollage;

    [RelayCommand(CanExecute = nameof(CanAddSelectedAsCollage))]
    private void AddSelectedAsCollage()
    {
        var selected = Items.Where(c => c.IsSelected && !c.IsNovel)
                            .Select(c => new ArtworkCardViewModel(c.ToPreview()))
                            .ToList();
        if (selected.Count == 0) return;
        StatusMessage = GalleryVm.AddToPrimaryCollage(selected);
    }

    /// <summary>The picker can always be opened for a non-empty selection — it can create a collage
    /// from scratch, so no existing collage is required.</summary>
    public bool CanChooseCollageTarget => SelectedCount > 0;

    /// <summary>"Choose collage…" — pick one or more collages to add the checked artworks to.</summary>
    [RelayCommand(CanExecute = nameof(CanChooseCollageTarget))]
    private async Task AddSelectedAsCollagePickAsync()
    {
        var selected = Items.Where(c => c.IsSelected && !c.IsNovel)
                            .Select(c => new ArtworkCardViewModel(c.ToPreview()))
                            .ToList();
        var summary = await GalleryVm.AddItemsToCollageWithPickerAsync(selected);
        if (summary != null) StatusMessage = summary;
    }

    public bool CanViewSelectedInNewTabs => SelectedCount >= 1;

    [RelayCommand(CanExecute = nameof(CanViewSelectedInNewTabs))]
    private void ViewSelectedInNewTabs()
    {
        var selected = Items.Where(c => c.IsSelected && !c.IsNovel)
                            .Select(c => new ArtworkCardViewModel(c.ToPreview()))
                            .ToList();
        if (selected.Count == 0) return;
        foreach (var card in selected)
            GalleryVm.OpenInNewTab(card, selected, selected.Count, source: ViewerSourceKey);
ShowPreview = true;
        _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);
    }

    [RelayCommand]
    public void SelectAll() { foreach (var c in Items) c.IsSelected = true; NotifySelectionChanged(); }

    [RelayCommand]
    public void ClearSelection() { foreach (var c in Items) c.IsSelected = false; SelectedCount = 0; }

    [RelayCommand]
    public Task DownloadSelectedAsync()
    {
        // Ticked novels download through the Download novels menu instead.
        var previews = Items.Where(c => c.IsSelected && !c.IsNovel).Select(c => c.ToPreview()).ToList();
        if (previews.Count == 0)
        {
            if (Items.Any(c => c.IsSelected && c.IsNovel))
                SetStatus("Rankings_NovelsCanTBeDownloadedFrom");
            return Task.CompletedTask;
        }
        return GalleryVm.DownloadPreviewsAsync(previews);
    }

    public NovelBatchDownloadViewModel NovelDownload { get; } = new();
    [ObservableProperty] private string? _novelDownloadStatus;

    [RelayCommand] private Task DownloadSelectedNovelsAsync() => QueueNovelsAsync(Items.Where(c => c.IsSelected && c.IsNovel));
    [RelayCommand] private Task DownloadVisibleNovelsAsync() => QueueNovelsAsync(FilteredItems.Where(c => c.IsNovel));

    private async Task QueueNovelsAsync(System.Collections.Generic.IEnumerable<RankingCardViewModel> cards)
    {
        var items = cards.Select(c => new NovelDownloadItem(c.Id, c.Title, c.UserName, c.UserId, c.ThumbnailUrl)).ToList();
        if (items.Count == 0) { NovelDownloadStatus = Pikura.Avalonia.Localization.LocalizationService.Instance["Novel_BatchNoneSelected"]; return; }
        try { NovelDownloadStatus = Pikura.Avalonia.Localization.LocalizationService.F("Novel_BatchQueued", await NovelDownload.QueueAsync(items)); }
        catch (Exception ex) { NovelDownloadStatus = ex.Message; }
    }

    [RelayCommand]
    public Task DownloadVisibleAsync()
    {
        var previews = FilteredItems.Where(c => !c.IsNovel).Select(c => c.ToPreview()).ToList();
        if (previews.Count == 0) return Task.CompletedTask;
        return GalleryVm.DownloadPreviewsAsync(previews);
    }

    [RelayCommand]
    public async Task DownloadWithPresetAsync()
    {
        var previews = Items.Where(c => c.IsSelected && !c.IsNovel).Select(c => c.ToPreview()).ToList();
        if (previews.Count == 0)
        {
            SetStatus("Rankings_NoArtworksSelected");
            return;
        }

        // Get first artwork for preview
        var first = previews[0];
        var dialogService = Pikura.Avalonia.Services.AppServices.Get<DialogService>();
        var preset = await dialogService.ShowDownloadPresetDialogAsync(first);
        if (preset != null)
        {
            // Use GalleryVm's method to download with preset
            await GalleryVm.DownloadWithPresetAsync(previews, preset);
        }
    }

    // Pagination commands
    [RelayCommand] private void TogglePagination() => UsePagination = !UsePagination;

    [RelayCommand]
    private void FirstPage()
    {
        if (GalleryCurrentPage > 1)
        {
            GalleryCurrentPage = 1;
            UpdateFilteredItems();
        }
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (GalleryCurrentPage > 1)
        {
            GalleryCurrentPage--;
            UpdateFilteredItems();
        }
    }

    [RelayCommand]
    private async Task NextPage()
    {
        if (GalleryCurrentPage < TotalPages)
        {
            var nextPage = GalleryCurrentPage + 1;
            var neededItemCount = nextPage * ItemsPerPage;
            while (Items.Count < neededItemCount && CanLoadMore)
            {
                await LoadMoreAsync();
            }
            GalleryCurrentPage = nextPage;
            UpdateFilteredItems();
        }
    }

    [RelayCommand]
    private async Task LastPage()
    {
        if (GalleryCurrentPage < TotalPages)
        {
            // Load all remaining data to reach the last page
            while (Items.Count < TotalItems && CanLoadMore)
            {
                await LoadMoreAsync();
            }
            GalleryCurrentPage = TotalPages;
            UpdateFilteredItems();
        }
    }

    [RelayCommand]
    private async Task GoToPageAsync(int page)
    {
        if (page >= 1 && page <= TotalPages)
        {
            // Check if we need to load more data for this page
            var neededItemCount = page * ItemsPerPage;
            while (Items.Count < neededItemCount && CanLoadMore)
            {
                await LoadMoreAsync();
            }
            GalleryCurrentPage = page;
            UpdateFilteredItems();
        }
    }

    [RelayCommand]
    private async Task GoToPageInputAsync()
    {
        if (int.TryParse(PageInput.Trim(), out var page))
            await GoToPageAsync(Math.Clamp(page, 1, Math.Max(1, TotalPages)));
        PageInput = "";
    }

    partial void OnGalleryCurrentPageChanged(int value)
    {
        // Validate page bounds and update pagination when user enters a page number
        if (UsePagination)
        {
            var clampedValue = Math.Clamp(value, 1, Math.Max(1, TotalPages));
            if (clampedValue != value)
            {
                GalleryCurrentPage = clampedValue; // Fix out-of-bounds
                return; // OnPropertyChanged will trigger again
            }
            // Load more data if needed for this page
            var neededItemCount = value * ItemsPerPage;
            if (Items.Count < neededItemCount && CanLoadMore)
            {
                _ = LoadDataForPageAsync(value);
            }
            else
            {
                UpdateFilteredItems();
            }
        }
    }

    private async Task LoadDataForPageAsync(int targetPage)
    {
        var neededItemCount = targetPage * ItemsPerPage;
        while (Items.Count < neededItemCount && CanLoadMore)
        {
            await LoadMoreAsync();
        }
        UpdateFilteredItems();
    }

    partial void OnUsePaginationChanged(bool value)
    {
        // Keep the user's place: Pages opens on the rank range holding the topmost visible card
        // (not whatever page was last open before autoload scrolled on), and autoload shows the
        // full list scrolled to that card instead of the top.
        var anchor = ScrollAnchor.Capture() as RankingCardViewModel;
        _settingsService.Update(s => s.RankingsUsePagination = value);
        if (value) MovePageTo(anchor);
        UpdateFilteredItems();
        ScrollAnchor.ScrollTo(anchor);
    }

    partial void OnItemsPerPageChanged(int value)
    {
        _settingsService.Update(s => s.RankingsItemsPerPage = value);
        if (UsePagination)
        {
            var anchor = ScrollAnchor.Capture() as RankingCardViewModel;
            MovePageTo(anchor);
            UpdateFilteredItems();
            ScrollAnchor.ScrollTo(anchor);
        }
    }

    /// <summary>Sets <see cref="GalleryCurrentPage"/> to the rank range containing
    /// <paramref name="card"/> (page 1 when there's no card).</summary>
    private void MovePageTo(RankingCardViewModel? card)
    {
        var perPage = Math.Max(1, ItemsPerPage);
        TotalPages = Math.Max(1, (int)Math.Ceiling(Math.Max(TotalItems, Items.Count) / (double)perPage));
        var rank = card == null ? 0 : card.Rank > 0 ? card.Rank : Items.IndexOf(card) + 1;
        GalleryCurrentPage = rank <= 0 ? 1 : (rank - 1) / perPage + 1;
    }

    /// <summary>
    /// Updates FilteredItems based on R-18 filter and pagination settings.
    /// </summary>
    /// <summary>
    /// Pushes an updated Liked/Bookmarked/Local-favorite flag onto every currently-loaded card
    /// with a matching artwork ID — called by the artwork viewer right after a Like/Bookmark/
    /// Favorite action succeeds, mirroring GalleryViewModel.SyncArtworkFlags.
    /// </summary>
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
        foreach (var c in Items)
        {
            if (c.Id != id) continue;
            if (isLiked.HasValue) c.IsLiked = isLiked.Value;
            if (isPixivBookmarked.HasValue) c.IsPixivBookmarked = isPixivBookmarked.Value;
            if (isLocalFavorite.HasValue) c.IsLocalFavorite = isLocalFavorite.Value;
        }
    }

    /// <summary>Re-checks Liked/Bookmarked/Local-favorite status for every currently-loaded
    /// card against the authoritative sources — see GalleryViewModel's equivalent for the full
    /// rationale. Call this whenever navigating to Rankings.</summary>
    public void RefreshLikedBookmarkedFavoriteFlags()
    {
        Pikura.Core.Settings.SettingsService settings;
        LocalFavoritesService favorites;
        Pikura.Avalonia.ViewModels.BookmarksViewModel? bookmarksVm = null;
        try { settings = AppServices.Get<Pikura.Core.Settings.SettingsService>(); } catch { return; }
        try { favorites = AppServices.Get<LocalFavoritesService>(); } catch { return; }
        try { bookmarksVm = AppServices.Get<Pikura.Avalonia.ViewModels.BookmarksViewModel>(); } catch { /* not initialized yet */ }

        foreach (var c in Items)
        {
            if (string.IsNullOrEmpty(c.Id)) continue;
            c.IsLiked = settings.Current.PixivLikedArtworkIds.Contains(c.Id);
            c.IsLocalFavorite = favorites.IsFavorite(c.Id);
            if (bookmarksVm != null) c.IsPixivBookmarked = bookmarksVm.IsKnownBookmarked(c.Id, out _);
        }
    }

    public void UpdateFilteredItems()
    {
        // Filter based on R-18 settings
        var src = Items.AsEnumerable();

        // Tag filter
        if (!string.IsNullOrEmpty(TagFilter))
            src = src.Where(a => a.TopTags.Any(t => t.Contains(TagFilter, StringComparison.OrdinalIgnoreCase)));

        // R-18 filter logic based on global R18Mode and view toggle
        var r18Mode = _settingsService.Current.R18Mode;
        var r18Type = _settingsService.Current.R18Type;

        // Blocklist filter
        src = src.Where(a => !_settingsService.Current.IsArtworkHidden("Rankings", a.UserId, a.UserName, a.Title, a.Tags, a.IsAi));
        if (_settingsService.Current.FilterAiGenerated && SelectedMode.EndsWith("_ai", StringComparison.Ordinal))
            src = Enumerable.Empty<RankingCardViewModel>();

        if (r18Mode == R18Mode.Only)
        {
            // Only mode: Show nothing if toggle off, show only R-18 if toggle on
            if (!ShowR18)
            {
                src = src.Where(_ => false); // Show nothing when toggle is off
            }
            else
            {
                // Filter by R18Type: Both, R18 only, or R18G only
                src = r18Type switch
                {
                    R18TypeFilter.Both => src.Where(a => a.IsR18),
                    R18TypeFilter.R18 => src.Where(a => a.IsR18 && !a.IsR18G),
                    R18TypeFilter.R18G => src.Where(a => a.IsR18G),
                    _ => src.Where(a => a.IsR18)
                };
            }
        }
        // R18Mode.Off / ShowR18=false: no extra filtering needed here — ReloadAsync already
        // picked the safe (non "_r18") API mode for the fetch, so Items never contains true
        // R-18 content in the first place. Re-filtering here by IsR18 (which is derived from
        // pixiv's "sexual" content-warning flag, not its actual age rating) was incorrectly
        // hiding legitimate all-ages art that merely carries a mild content-warning tag —
        // e.g. today's real #1 daily illustration ranking on pixiv.net itself.
        // R18Mode.Show allows all content, no additional filtering needed either way.

        // Apply pagination if enabled
        if (UsePagination)
        {
            // Paginate by original RANK range (page 1 = ranks 1..ItemsPerPage, page 2 = the next
            // block, etc.) instead of by position in the post-filter list. Slicing post-filter
            // meant page boundaries shifted every time R-18/tag filters changed or autoload
            // loaded more data — "page 1" could start at rank #2 instead of #1, and toggling
            // modes made it jump around. Rank ranges stay fixed regardless of filtering.
            var totalForPages = Math.Max(TotalItems, Items.Count);
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalForPages / (double)ItemsPerPage));
            GalleryCurrentPage = Math.Clamp(GalleryCurrentPage, 1, TotalPages);
            CanGoPrevious = GalleryCurrentPage > 1;
            CanGoNext = GalleryCurrentPage < TotalPages;

            var rangeStart = (GalleryCurrentPage - 1) * ItemsPerPage + 1;
            var rangeEnd = GalleryCurrentPage * ItemsPerPage;
            src = src.Where(a => a.Rank >= rangeStart && a.Rank <= rangeEnd);
        }
        else
        {
            TotalPages = 1;
            CanGoPrevious = false;
            CanGoNext = false;
        }

        FilteredItems.Clear();
        foreach (var a in src.OrderBy(x => x.Rank)) FilteredItems.Add(a);
    }
}
