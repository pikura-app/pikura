using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Core.Models;
using Pikura.Core.Services;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.ViewModels;

/// <summary>
/// "Pixivision" tab — browses pixivision.net's editorial article feed and lets the
/// user drill into an article to view its embedded Pixiv artworks. Scraped best-effort
/// from the public site (see <see cref="PixivisionService"/>) since there is no
/// supported public API for pixivision content. Reuses <see cref="GalleryViewModel"/>
/// for the inline viewer/Hoshi/download commands, same composition pattern as
/// GlobalSearchViewModel/ViewedHistoryViewModel.
/// </summary>
public partial class PixivisionViewModel : ViewModelBase
{
    private readonly PixivisionService _pixivision;
    private readonly PixivClient _pixivClient;
    private readonly PixivImageLoader _imageLoader;
    private readonly SettingsService _settingsService;
    private readonly PixivisionSavedArticlesService _savedArticles;
    private readonly PixivisionHistoryService _history;

    private const int MaxConcurrentWorkFetches = 4;

    private CancellationTokenSource? _articleCts;
    private CancellationTokenSource? _articlesListCts;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _loadFailed;
    [ObservableProperty] private bool _isLoadingArticle;
    [ObservableProperty] private string _statusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_LoadingPixivisionArticles"];

    // Page-based pagination is the default; autoload restores the original infinite-scroll behavior.
    [ObservableProperty] private int _articlePage = 1;
    [ObservableProperty] private bool _hasNextPage;
    [ObservableProperty] private bool _isAutoloadMode;
    [ObservableProperty] private string _pageInput = "";
    public bool HasPrevPage => ArticlePage > 1;

    /// <summary>Articles-per-page choices; 0 means pixivision's own page size.</summary>
    public static readonly int[] ArticlesPerPageValues = [0, 10, 20, 30, 50, 100];
    public string[] ArticlesPerPageOptions => ArticlesPerPageValues
        .Select(v => v == 0 ? Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_PerPageDefault"] : v.ToString())
        .ToArray();
    [ObservableProperty] private int _articlesPerPageIndex;
    private int ArticlesPerPage => ArticlesPerPageValues[Math.Clamp(ArticlesPerPageIndex, 0, ArticlesPerPageValues.Length - 1)];

    /// <summary>Changing the page size keeps the topmost visible article in view, on whichever
    /// page now contains it.</summary>
    partial void OnArticlesPerPageIndexChanged(int oldValue, int newValue)
    {
        if (newValue < 0)
        {
            // The ComboBox clears its selection while the localized options are rebuilt.
            Dispatcher.UIThread.Post(() => ArticlesPerPageIndex =
                Math.Max(0, Array.IndexOf(ArticlesPerPageValues, _settingsService.Current.PixivisionArticlesPerPage)));
            return;
        }
        var size = ArticlesPerPageValues[Math.Min(newValue, ArticlesPerPageValues.Length - 1)];
        if (_settingsService.Current.PixivisionArticlesPerPage == size) return;
        var oldSize = EffectivePageSize(_settingsService.Current.PixivisionArticlesPerPage);
        _settingsService.Update(s => s.PixivisionArticlesPerPage = size);
        if (IsFilteredByDate || IsAutoloadMode) return;
        if (oldSize <= 0) { _ = ReloadAtAsync(1, null); return; }
        var anchor = ScrollAnchor.Capture() as PixivisionArticleCardViewModel;
        var index = (ArticlePage - 1) * oldSize + Math.Max(0, anchor != null ? Articles.IndexOf(anchor) : 0);
        var newSize = EffectivePageSize(size);
        var page = newSize > 0 ? index / newSize + 1 : 1;
        _ = ReloadAtAsync(page, anchor);
    }

    private async Task ReloadAtAsync(int page, PixivisionArticleCardViewModel? anchor)
    {
        await LoadArticlesPageAsync(page, append: false);
        if (anchor != null) ScrollAnchor.ScrollTo(() => Articles.FirstOrDefault(a => a.Id == anchor.Id));
    }

    // pixivision's own page size per listing (category, tag or search), learned from full pages.
    private readonly Dictionary<string, int> _sitePageSize = new();
    private string SourceKey => ActiveTag is { } t ? $"t:{t.Id}" : ActiveQuery is { } q ? $"s:{q}" : $"c:{SelectedCategory.Slug}";
    private int EffectivePageSize(int perPage) =>
        perPage > 0 ? perPage : _sitePageSize.GetValueOrDefault(SourceKey);

    /// <summary>Fetches page <paramref name="page"/> of <see cref="ArticlesPerPage"/> articles by
    /// stitching together the pixivision pages that cover it.</summary>
    private async Task<PixivisionArticlePage> FetchListPageAsync(int page, CancellationToken ct)
    {
        var perPage = ArticlesPerPage;
        var key = SourceKey;
        if (perPage <= 0) return Learn(await FetchPageAsync(page, ct));

        var cache = new Dictionary<int, PixivisionArticlePage>();
        async Task<PixivisionArticlePage> Site(int p)
        {
            if (!cache.TryGetValue(p, out var r)) cache[p] = r = Learn(await FetchPageAsync(p, ct));
            return r;
        }
        if (!_sitePageSize.ContainsKey(key)) await Site(1);
        var siteSize = _sitePageSize.GetValueOrDefault(key);
        if (siteSize <= 0) return await Site(1);

        var start = (page - 1) * perPage;
        var first = start / siteSize + 1;
        var last = (start + perPage - 1) / siteSize + 1;
        var items = new List<PixivisionArticleSummary>();
        PixivisionArticlePage? head = null, tail = null;
        for (var p = first; p <= last; p++)
        {
            tail = await Site(p);
            head ??= tail;
            items.AddRange(tail.Items);
            if (!tail.HasNextPage) break;
        }
        var skip = start - (first - 1) * siteSize;
        return new PixivisionArticlePage
        {
            Items = items.Skip(skip).Take(perPage).ToList(),
            Page = page,
            HasNextPage = items.Count > skip + perPage || tail is { HasNextPage: true },
            Title = head?.Title,
            MonthlyRanking = head?.MonthlyRanking ?? [],
            Featured = head?.Featured ?? [],
        };

        PixivisionArticlePage Learn(PixivisionArticlePage r)
        {
            if (r.HasNextPage && r.Items.Count > 0) _sitePageSize[key] = r.Items.Count;
            return r;
        }
    }
    partial void OnArticlePageChanged(int value)
    {
        OnPropertyChanged(nameof(PageLabel));
        OnPropertyChanged(nameof(HasPrevPage));
        OnPropertyChanged(nameof(ShowSidebarPanel));
    }
    partial void OnIsAutoloadModeChanged(bool value)
    {
        OnPropertyChanged(nameof(UsePagedMode));
        _settingsService.Update(s => s.PixivisionUsePagination = !value);
    }

    /// <summary>Single-switch view of the paged/autoload choice — checked means paged, mirroring
    /// Rankings' "Pages" toggle so both sections present the same control instead of two
    /// separate mutually-exclusive buttons.</summary>
    public bool UsePagedMode
    {
        get => !IsAutoloadMode;
        set
        {
            if (value == !IsAutoloadMode) return;
            if (value) _ = SetPagedMode();
            else _ = SetAutoloadMode();
        }
    }

    /// <summary>Null = no date filter (default). Non-null restricts the list to articles
    /// published on that day. pixivision has no date-archive endpoint, so this is a best-effort
    /// client-side scan of the reverse-chronological feed, bounded by <see cref="MaxDateScanPages"/>.</summary>
    [ObservableProperty] private DateTime? _selectedDate;

    /// <summary>Quick range picker: "all", "day" (past 24h), "week", "month", "year", or "custom".
    /// Mutually exclusive with <see cref="SelectedDate"/> — mirrors ViewedHistoryViewModel's
    /// identical property, adapted to pixivision's client-side page-scan approach (no date-archive
    /// endpoint exists to query a range directly).</summary>
    [ObservableProperty] private string _quickRange = "all";
    [ObservableProperty] private DateTime? _customRangeStart;
    [ObservableProperty] private DateTime? _customRangeEnd;

    public string PageLabel => Pikura.Avalonia.Localization.LocalizationService.F("Common_PageN", ArticlePage);
    public bool IsFilteredByDate => SelectedDate.HasValue || QuickRange != "all";
    public string DateLabel => SelectedDate?.ToString("yyyy-MM-dd")
        ?? QuickRange switch
        {
            "day" => Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_PastDay"],
            "week" => Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_PastWeek"],
            "month" => Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_PastMonth"],
            "year" => Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_PastYear"],
            "custom" when CustomRangeStart.HasValue && CustomRangeEnd.HasValue
                => $"{CustomRangeStart:yyyy-MM-dd} – {CustomRangeEnd:yyyy-MM-dd}",
            _ => Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_AllDates"],
        };
    private const int MaxDateScanPages = 60;

    // ── Calendar "empty day" detection ─────────────────────────────────────
    // pixivision doesn't publish every day (some categories especially — e.g. Novel — can go
    // days/weeks between articles), so the date-picker calendar grays out days it knows have no
    // articles. Since there's no date-archive endpoint, this reuses the same reverse-chronological
    // page scan as GoToDateAsync, but accumulates progress across calls/months (the feed only
    // moves in one direction, so once we've scanned past a month's start we've necessarily seen
    // everything in it) so paging the calendar back and forth doesn't re-fetch already-seen pages.
    private readonly HashSet<DateTime> _scannedArticleDates = new();
    private int _dateScanNextPage = 1;
    private DateTime? _scanOldestDate;
    private bool _dateScanExhausted;

    /// <summary>True once we've scanned far back enough to know, definitively, whether every day
    /// in <paramref name="monthStart"/> (the 1st of that month) has an article or not.</summary>
    private bool IsMonthScanCovered(DateTime monthStart) =>
        _dateScanExhausted || (_scanOldestDate is { } d && d < monthStart);

    /// <summary>Scans additional pixivision feed pages (for the active category) until
    /// <paramref name="month"/> is fully covered, the feed is exhausted, or <see cref="MaxDateScanPages"/>
    /// is reached — whichever comes first. Safe/cheap to call repeatedly (e.g. every time the
    /// calendar's displayed month changes); already-covered months return immediately.</summary>
    public async Task EnsureMonthScannedAsync(DateTime month)
    {
        var monthStart = new DateTime(month.Year, month.Month, 1);
        if (monthStart > DateTime.Today) return; // nothing to know about future months

        while (!IsMonthScanCovered(monthStart) && !_dateScanExhausted && _dateScanNextPage <= MaxDateScanPages)
        {
            PixivisionArticlePage result;
            try { result = await FetchPageAsync(_dateScanNextPage); }
            catch { break; }

            if (result.Items.Count == 0) { _dateScanExhausted = true; break; }

            foreach (var a in result.Items)
            {
                if (a.PublishedDate is not { } d || !PassesCategoryFilter(a)) continue;
                var day = d.Date;
                _scannedArticleDates.Add(day);
                if (_scanOldestDate is null || day < _scanOldestDate) _scanOldestDate = day;
            }

            _dateScanNextPage++;
            if (!result.HasNextPage) _dateScanExhausted = true;
        }
    }

    /// <summary>Days in <paramref name="month"/> confirmed to have zero articles — empty unless
    /// <see cref="EnsureMonthScannedAsync"/> has already covered that month (never guesses).</summary>
    public IReadOnlyList<DateTime> GetEmptyDaysInMonth(DateTime month)
    {
        var monthStart = new DateTime(month.Year, month.Month, 1);
        if (!IsMonthScanCovered(monthStart)) return [];

        var empty = new List<DateTime>();
        var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
        for (var day = 1; day <= daysInMonth; day++)
        {
            var date = new DateTime(month.Year, month.Month, day);
            if (date > DateTime.Today) continue; // future days are already handled by DisplayDateEnd
            if (!_scannedArticleDates.Contains(date)) empty.Add(date);
        }
        return empty;
    }

    // The feed (and thus which days have articles) differs per category and per search/tag
    // source, so switching either invalidates all scan progress.
    partial void OnSelectedCategoryChanged(PixivisionCategory value) => ResetDateScan();

    private void ResetDateScan()
    {
        _scannedArticleDates.Clear();
        _dateScanNextPage = 1;
        _scanOldestDate = null;
        _dateScanExhausted = false;
    }

    // ── Search / tag source ────────────────────────────────────────────────
    // pixivision's own keyword search (/s/?q=) or a tag page (/t/{id}) replaces the feed as the
    // list's source. Categories can't be passed to either, so in these modes the category chips
    // filter the results client-side by each card's category.
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string? _activeQuery;
    [ObservableProperty] private PixivisionTagRef? _activeTag;
    public bool HasActiveSource => ActiveQuery != null || ActiveTag != null;
    public string ActiveSourceLabel => ActiveTag is { } t ? LocalizationService.F("Pixivision_TagChip", t.Name)
        : ActiveQuery is { } q ? LocalizationService.F("Pixivision_SearchChip", q) : "";
    partial void OnActiveQueryChanged(string? value) => OnSourceChanged();
    partial void OnActiveTagChanged(PixivisionTagRef? value) => OnSourceChanged();
    private void OnSourceChanged()
    {
        ResetDateScan();
        OnPropertyChanged(nameof(HasActiveSource));
        OnPropertyChanged(nameof(ActiveSourceLabel));
    }

    private Task<PixivisionArticlePage> FetchPageAsync(int page, CancellationToken ct = default) =>
        ActiveTag is { } tag ? _pixivision.GetTagArticlesAsync(tag.Id, page, ct)
        : ActiveQuery is { } q ? _pixivision.SearchArticlesAsync(q, page, ct)
        : _pixivision.GetArticlesAsync(SelectedCategory.Slug, page, ct);

    private bool PassesCategoryFilter(PixivisionArticleSummary a) =>
        !HasActiveSource || string.IsNullOrEmpty(SelectedCategory.Slug) || a.CategorySlug == SelectedCategory.Slug;

    private string CategoryDisplayName => LocLabelConverter.Translate("Pixivision_Cat_", SelectedCategory.Label);

    [RelayCommand]
    public Task SubmitSearchAsync()
    {
        var q = SearchText.Trim();
        if (q.Length == 0) return ClearSourceAsync();
        RecordRecentSearch(q);
        return ShowSourceAsync(q, null);
    }

    /// <summary>Clicking a tag: its tag page when the id is known, otherwise a search for its name
    /// (older saved/history entries only stored tag names).</summary>
    [RelayCommand]
    public Task OpenTagAsync(PixivisionTagRef tag)
    {
        if (tag.Id > 0) return ShowSourceAsync(null, tag);
        SearchText = tag.Name;
        return SubmitSearchAsync();
    }

    [RelayCommand]
    public Task ClearSourceAsync()
    {
        SearchText = "";
        if (!HasActiveSource) return Task.CompletedTask;
        ActiveQuery = null;
        ActiveTag = null;
        return GoToPageAsync(1);
    }

    private Task ShowSourceAsync(string? query, PixivisionTagRef? tag)
    {
        if (IsViewingArticle) BackToList();
        IsViewingSavedArticles = false;
        IsViewingHistory = false;
        if (tag != null) SearchText = "";
        ActiveTag = tag;
        ActiveQuery = query;
        SelectedCategory = PixivisionService.Categories[0];
        return GoToPageAsync(1);
    }

    // Recent search terms, most recent first — same idea as the Search tab's history dropdown.
    private const int MaxRecentSearches = 10;
    public ObservableCollection<string> RecentSearches { get; } = [];
    public bool HasRecentSearches => RecentSearches.Count > 0;

    private void RecordRecentSearch(string q)
    {
        for (var i = RecentSearches.Count - 1; i >= 0; i--)
            if (RecentSearches[i].Equals(q, StringComparison.OrdinalIgnoreCase)) RecentSearches.RemoveAt(i);
        RecentSearches.Insert(0, q);
        while (RecentSearches.Count > MaxRecentSearches) RecentSearches.RemoveAt(RecentSearches.Count - 1);
        SaveRecentSearches();
    }

    [RelayCommand]
    public Task ApplyRecentSearchAsync(string q)
    {
        SearchText = q;
        return SubmitSearchAsync();
    }

    [RelayCommand]
    public void RemoveRecentSearch(string q)
    {
        RecentSearches.Remove(q);
        SaveRecentSearches();
    }

    [RelayCommand]
    public void ClearRecentSearches()
    {
        RecentSearches.Clear();
        SaveRecentSearches();
    }

    private void SaveRecentSearches()
    {
        OnPropertyChanged(nameof(HasRecentSearches));
        _settingsService.Update(s => s.PixivisionRecentSearches = RecentSearches.ToList());
    }

    public IReadOnlyList<PixivisionCategoryGroup> CategoryGroups => PixivisionService.CategoryGroups;
    [ObservableProperty] private PixivisionCategory _selectedCategory = PixivisionService.Categories[0];

    // Article list Grid/List view toggle — mirrors Gallery.
    [ObservableProperty] private bool _isArticleGridView = true;
    [ObservableProperty] private bool _isArticleListView;
    [ObservableProperty] private int _articleCardSize = 220;
    // Hides the "Monthly Ranking" / "Featured" sidebar next to the article list.
    [ObservableProperty] private bool _showSidebarWidgets = true;

    /// <summary>
    /// Width of the "Monthly Ranking" / "Featured" sidebar. Used to be hard-coded to 230px, which
    /// left the thumbnails tiny and every title truncated. User-adjustable and persisted.
    /// </summary>
    [ObservableProperty] private double _sidebarWidth = 230;

    /// <summary>Thumbnail edge length for sidebar rows, scaled from <see cref="SidebarWidth"/> so
    /// widening the sidebar actually enlarges the images rather than just the text column.</summary>
    public double SidebarThumbSize => Math.Round(Math.Clamp(SidebarWidth * 0.26, 48, 140));

    /// <summary>Title font size for sidebar rows, nudged up as the sidebar widens.</summary>
    public double SidebarTitleFontSize => Math.Round(Math.Clamp(SidebarWidth / 20.0, 11, 16));

    partial void OnSidebarWidthChanged(double value)
    {
        OnPropertyChanged(nameof(SidebarThumbSize));
        OnPropertyChanged(nameof(SidebarTitleFontSize));
        _settingsService.Update(s => s.PixivisionSidebarWidth = value);
    }

    [ObservableProperty] private bool _isViewingArticle;
    [ObservableProperty] private long _currentArticleId;
    [ObservableProperty] private string? _articleTitle;
    [ObservableProperty] private Bitmap? _articleEyecatch;

    // "Read later" — set to the summary passed into OpenArticleAsync so ToggleSaveArticle has
    // enough (Id/Title/ThumbnailUrl/Tags) to persist without needing a second network round-trip.
    private PixivisionArticleCardViewModel? _currentArticleSummary;
    public bool IsCurrentArticleSaved => CurrentArticleId > 0 && _savedArticles.IsSaved(CurrentArticleId);
    public string SaveArticleButtonLabel => "🔖 " + LocalizationService.Instance[IsCurrentArticleSaved ? "Pixivision_SavedLabel" : "Pixivision_SaveForLaterLabel"];
    /// <summary>Saved articles matching <see cref="LocalFilterText"/>.</summary>
    public ObservableCollection<PixivisionArticleCardViewModel> SavedArticles { get; } = [];
    public bool HasSavedArticles => SavedArticles.Count > 0;
    public string SavedArticlesButtonLabel => Pikura.Avalonia.Localization.LocalizationService.F("Pixivision_SavedCount", _savedArticles.GetAll().Count);
    [ObservableProperty] private bool _isViewingSavedArticles;

    // ── Saved / History overlays ───────────────────────────────────────────
    // Both replace the article list; the feed's category, date, sidebar and pager controls
    // don't apply to them and are hidden (ShowFeedControls).
    [ObservableProperty] private bool _isViewingHistory;
    public bool IsViewingOverlay => IsViewingSavedArticles || IsViewingHistory;
    public bool ShowFeedControls => !IsViewingArticle && !IsViewingOverlay;
    partial void OnIsViewingSavedArticlesChanged(bool value) { if (value) IsViewingHistory = false; OnOverlayChanged(); }
    partial void OnIsViewingHistoryChanged(bool value) { if (value) IsViewingSavedArticles = false; OnOverlayChanged(); }
    partial void OnIsViewingArticleChanged(bool value) => OnPropertyChanged(nameof(ShowFeedControls));

    private void OnOverlayChanged()
    {
        OnPropertyChanged(nameof(IsViewingOverlay));
        OnPropertyChanged(nameof(ShowFeedControls));
        if (IsViewingHistory && _historyDirty) RefreshHistory();
        LocalFilterText = "";
        if (!IsViewingArticle) RestoreListStatus();
    }

    /// <summary>Client-side filter (title or tag) for the Saved and History lists.</summary>
    [ObservableProperty] private string _localFilterText = "";
    public bool HasLocalFilter => !string.IsNullOrWhiteSpace(LocalFilterText);
    partial void OnLocalFilterTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasLocalFilter));
        RefreshSavedArticles();
        if (IsViewingHistory) RefreshHistory(); else _historyDirty = true;
        if (IsViewingOverlay && !IsViewingArticle) RestoreListStatus();
    }

    private bool MatchesLocalFilter(string title, IEnumerable<string> tags)
    {
        var f = LocalFilterText.Trim();
        return f.Length == 0
            || title.Contains(f, StringComparison.OrdinalIgnoreCase)
            || tags.Any(t => t.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    public ObservableCollection<PixivisionHistoryGroupViewModel> HistoryGroups { get; } = [];
    public bool HasHistory => HistoryGroups.Count > 0;
    public string HistoryButtonLabel => LocalizationService.F("Pixivision_HistoryCount", _history.GetAll().Count);
    public string ClearHistoryMessage => LocalizationService.F("Pixivision_ClearHistoryMessage", _history.GetAll().Count);
    private bool _historyDirty = true;
    // Cards are reused across refreshes so opening an article doesn't re-download every thumbnail.
    private readonly Dictionary<long, PixivisionArticleCardViewModel> _historyCards = new();

    public bool HistoryPaused
    {
        get => _settingsService.Current.PixivisionHistoryPaused;
        set
        {
            if (value == HistoryPaused) return;
            _settingsService.Update(s => s.PixivisionHistoryPaused = value);
            OnPropertyChanged();
        }
    }

    private void RefreshHistory()
    {
        _historyDirty = false;
        HistoryGroups.Clear();
        var entries = _history.GetAll();
        foreach (var id in _historyCards.Keys.Except(entries.Select(e => e.Id)).ToList()) _historyCards.Remove(id);
        foreach (var day in entries.Where(e => MatchesLocalFilter(e.Title, e.Tags)).GroupBy(e => e.ViewedAt.LocalDateTime.Date))
        {
            var group = new PixivisionHistoryGroupViewModel(HistoryGroupViewModel.FormatDayLabel(day.Key));
            foreach (var entry in day)
            {
                if (!_historyCards.TryGetValue(entry.Id, out var card))
                {
                    card = new PixivisionArticleCardViewModel(entry.ToSummary());
                    _historyCards[entry.Id] = card;
                    _ = card.LoadThumbnailAsync(_imageLoader);
                }
                card.IsSaved = _savedArticles.IsSaved(entry.Id);
                group.Items.Add(card);
            }
            HistoryGroups.Add(group);
        }
        OnPropertyChanged(nameof(HasHistory));
    }

    [RelayCommand] public void ShowHistory() => IsViewingHistory = true;
    [RelayCommand] public void HideHistory() => IsViewingHistory = false;
    [RelayCommand] public void RemoveHistoryArticle(PixivisionArticleCardViewModel card) => _history.Remove(card.Id);
    [RelayCommand] public void ClearHistory() => _history.Clear();

    /// <summary>Status-bar text for whatever list is showing (Saved, History or the feed).</summary>
    private void RestoreListStatus()
    {
        if (IsViewingSavedArticles) SetStatus("Pixivision_SavedStatus", SavedArticles.Count);
        else if (IsViewingHistory) SetStatus("Pixivision_HistoryStatus", HistoryGroups.Sum(g => g.Items.Count));
        else if (Articles.Count > 0)
        {
            if (IsAutoloadMode) SetStatus("Pixivision_ArticlesLoaded", Articles.Count);
            else SetStatus("Pixivision_ArticlesPage", Articles.Count, ArticlePage);
        }
    }

    // Interview-article ("Artist's Spotlight" etc.) extras — absent (null/empty) on regular articles.
    [ObservableProperty] private PixivisionProfile? _articleProfile;
    [ObservableProperty] private Bitmap? _articleProfileAvatar;
    public bool HasArticleProfile => ArticleProfile != null;
    partial void OnArticleProfileChanged(PixivisionProfile? value) => OnPropertyChanged(nameof(HasArticleProfile));
    public ObservableCollection<PixivisionTocEntryViewModel> ArticleTableOfContents { get; } = [];
    public bool HasArticleToc => ArticleTableOfContents.Count > 0;

    // Toggle between showing embedded artworks inline (where they appear in the article's
    // reading flow) vs. in the separate "Featured Artworks" gallery at the bottom (default).
    [ObservableProperty] private bool _isInlineArtworkLayout;
    partial void OnIsInlineArtworkLayoutChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowFeaturedWorksGallery));
        OnPropertyChanged(nameof(InlineArtworkLayoutLabel));
    }
    public bool ShowFeaturedWorksGallery => HasFeaturedWorks && !IsInlineArtworkLayout;
    /// <summary>Label reflecting the toggle's current state, so it reads as a mode switch
    /// ("Inline" vs "Gallery") rather than a plain on/off checkbox.</summary>
    public string InlineArtworkLayoutLabel => Pikura.Avalonia.Localization.LocalizationService.Instance[IsInlineArtworkLayout ? "Pixivision_LayoutInline" : "Nav_Gallery"];

    [ObservableProperty] private int _cardSize = 180;
    // Featured-artwork Fixed/Natural height toggle — mirrors Gallery/Search.
    [ObservableProperty] private bool _isFixedHeight = true;
    [ObservableProperty] private bool _isNaturalHeight;
    [ObservableProperty] private bool _showInfo = true;
    [ObservableProperty] private bool _showTags = true;
    [ObservableProperty] private bool _showBadges = true;
    [ObservableProperty] private bool _showPreview;
    private readonly IDisposable _sidePanelSync;
    [ObservableProperty] private bool _isViewerExpanded;
    [ObservableProperty] private int _selectedCount;
    public string SidePanelLabel => Pikura.Avalonia.Localization.LocalizationService.Instance[ShowPreview ? "Gallery_HidePanel" : "Gallery_ShowPanel"];
    partial void OnShowPreviewChanged(bool value) => OnPropertyChanged(nameof(SidePanelLabel));

    public ObservableCollection<PixivisionArticleCardViewModel> Articles { get; } = [];

    /// <summary>Keeps the user's place when switching between Pages and autoload.</summary>
    public Pikura.Avalonia.Services.ScrollAnchor ScrollAnchor { get; } = new();

    /// <summary>Which pixivision page each listed article came from (autoload mixes pages).</summary>
    private readonly Dictionary<long, int> _articlePageById = new();

    public ObservableCollection<PixivisionParagraphViewModel> ArticleParagraphs { get; } = [];
    public ObservableCollection<ArtworkCardViewModel> FeaturedWorks { get; } = [];

    // "Newest articles tagged X" / "If you liked X, you will also love..." — pixivision's own
    // per-article related-content widgets.
    public ObservableCollection<PixivisionArticleCardViewModel> RelatedLatest { get; } = [];
    public ObservableCollection<PixivisionArticleCardViewModel> RelatedPopular { get; } = [];
    public bool HasRelatedLatest => RelatedLatest.Count > 0;
    public bool HasRelatedPopular => RelatedPopular.Count > 0;
    [ObservableProperty] private string? _relatedTagName;
    public string RelatedLatestHeading => string.IsNullOrEmpty(RelatedTagName)
        ? Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_NewestRelated"]
        : Pikura.Avalonia.Localization.LocalizationService.F("Pixivision_NewestTagged", RelatedTagName);
    public string RelatedPopularHeading => string.IsNullOrEmpty(RelatedTagName)
        ? Pikura.Avalonia.Localization.LocalizationService.Instance["Pixivision_MayAlsoLike"]
        : Pikura.Avalonia.Localization.LocalizationService.F("Pixivision_IfYouLiked", RelatedTagName);
    partial void OnRelatedTagNameChanged(string? value) { OnPropertyChanged(nameof(RelatedLatestHeading)); OnPropertyChanged(nameof(RelatedPopularHeading)); }

    // pixivision's own sidebar widgets — refreshed on category/page changes (see PopulateSidebarWidgets).
    public ObservableCollection<PixivisionArticleCardViewModel> MonthlyRanking { get; } = [];
    public ObservableCollection<PixivisionArticleCardViewModel> Featured { get; } = [];
    public bool HasMonthlyRanking => MonthlyRanking.Count > 0;
    public bool HasFeatured => Featured.Count > 0;
    public bool HasSidebarWidgets => HasMonthlyRanking || HasFeatured;
    public bool ShowSidebarPanel => ShowSidebarWidgets && HasSidebarWidgets && ArticlePage == 1;
    partial void OnShowSidebarWidgetsChanged(bool value) => OnPropertyChanged(nameof(ShowSidebarPanel));

    public bool HasArticles => Articles.Count > 0;
    public bool HasFeaturedWorks => FeaturedWorks.Count > 0;
    public bool HasSelection => SelectedCount > 0;
    public double FixedCardTotalHeight => CardSize;
    public bool ShowFixedGrid => IsFixedHeight;
    public bool ShowNaturalGrid => IsNaturalHeight;
    partial void OnIsFixedHeightChanged(bool value) { OnPropertyChanged(nameof(ShowFixedGrid)); OnPropertyChanged(nameof(ShowNaturalGrid)); }
    partial void OnIsNaturalHeightChanged(bool value) { OnPropertyChanged(nameof(ShowFixedGrid)); OnPropertyChanged(nameof(ShowNaturalGrid)); }
    partial void OnShowBadgesChanged(bool value) => _settingsService.Update(s => s.ShowBadges = value);

    partial void OnIsViewerExpandedChanged(bool value) => OnPropertyChanged(nameof(IsViewerFullScreen));
    public bool IsViewerFullScreen => IsViewerExpanded;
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

    public GalleryViewModel GalleryVm => AppServices.Get<GalleryViewModel>();
    public string ViewerSourceKey => $"Pixivision:{CurrentArticleId}";
    public SettingsService SettingsService => _settingsService;

    [RelayCommand] public void TogglePreview() => ShowPreview = !ShowPreview;
    [RelayCommand] public void SetFixedHeight() { IsFixedHeight = true; IsNaturalHeight = false; }
    [RelayCommand] public void SetNaturalHeight() { IsFixedHeight = false; IsNaturalHeight = true; }
    [RelayCommand] public void SetArticleGridView() { IsArticleGridView = true; IsArticleListView = false; }
    [RelayCommand] public void SetArticleListView() { IsArticleGridView = false; IsArticleListView = true; }
    // Autoload accumulates every scrolled-through page into one long list; switching back to
    // paged mode has to collapse that back down to a single page's worth of articles, or the
    // paged view would show a confusing mix of everything loaded so far. Reload the page the
    // user last scrolled to (not page 1) so the switch feels seamless rather than a "reset".
    // Both directions keep the user's place: Pages opens the page the topmost visible article
    // came from, and autoload loads up to the current page and scrolls to the same article,
    // instead of starting over from page 1. A date-filtered list isn't paged, so it's left as is.
    [RelayCommand]
    public async Task SetPagedMode()
    {
        var anchor = ScrollAnchor.Capture() as PixivisionArticleCardViewModel;
        IsAutoloadMode = false;
        if (IsFilteredByDate) return;
        var page = anchor != null && _articlePageById.TryGetValue(anchor.Id, out var p) ? p : Math.Max(1, ArticlePage);
        await LoadArticlesPageAsync(page, append: false);
        if (anchor != null) ScrollAnchor.ScrollTo(() => Articles.FirstOrDefault(a => a.Id == anchor.Id));
    }

    /// <summary>Furthest page autoload refills from page 1; beyond it, autoload starts at the
    /// current page instead of fetching dozens of pages.</summary>
    private const int MaxAutoloadRestorePages = 10;

    [RelayCommand]
    public async Task SetAutoloadMode()
    {
        var anchor = ScrollAnchor.Capture() as PixivisionArticleCardViewModel;
        IsAutoloadMode = true;
        if (IsFilteredByDate) return;
        var page = Math.Max(1, ArticlePage);
        await LoadArticlesPageAsync(page <= MaxAutoloadRestorePages ? 1 : page, append: false);
        while (IsAutoloadMode && ArticlePage < page && HasNextPage)
        {
            var before = ArticlePage;
            await LoadArticlesPageAsync(ArticlePage + 1, append: true);
            if (ArticlePage == before) break;
        }
        ScrollAnchor.ScrollTo(() => Articles.FirstOrDefault(a => anchor != null
            ? a.Id == anchor.Id
            : _articlePageById.TryGetValue(a.Id, out var pg) && pg == page));
    }

    public PixivisionViewModel(
        PixivisionService pixivision,
        PixivClient pixivClient,
        PixivImageLoader imageLoader,
        SettingsService settingsService,
        PixivisionSavedArticlesService savedArticles,
        PixivisionHistoryService history)
    {
        _sidePanelSync = Pikura.Avalonia.Services.SidePanelSync.Attach(this, () => ShowPreview, v => ShowPreview = v);
        _pixivision = pixivision;
        _pixivClient = pixivClient;
        _imageLoader = imageLoader;
        _settingsService = settingsService;
        _savedArticles = savedArticles;
        _history = history;
        foreach (var q in _settingsService.Current.PixivisionRecentSearches.Take(MaxRecentSearches)) RecentSearches.Add(q);
        _cardSize = _settingsService.Current.CardSize;
        _showBadges = _settingsService.Current.ShowBadges;
        _isAutoloadMode = !_settingsService.Current.PixivisionUsePagination;
        _articlesPerPageIndex = Math.Max(0, Array.IndexOf(ArticlesPerPageValues, _settingsService.Current.PixivisionArticlesPerPage));
        _sidebarWidth = Math.Clamp(_settingsService.Current.PixivisionSidebarWidth, 200, 520);

        Pikura.Avalonia.Localization.LocalizationService.Instance.PropertyChanged += (_, e) =>
        {
            // SetLanguage raises Culture and then Language — react once, or the second reload
            // cancels the first and the list blanks twice.
            if (e.PropertyName is nameof(Pikura.Avalonia.Localization.LocalizationService.Language))
            {
                foreach (var n in new[] { nameof(DateLabel), nameof(SavedArticlesButtonLabel), nameof(InlineArtworkLayoutLabel),
                                          nameof(SidePanelLabel), nameof(RelatedLatestHeading), nameof(RelatedPopularHeading), nameof(PageLabel),
                                          nameof(HistoryButtonLabel), nameof(ClearHistoryMessage), nameof(ActiveSourceLabel), nameof(SaveArticleButtonLabel),
                                          nameof(ArticlesPerPageOptions) })
                    OnPropertyChanged(n);
                if (IsViewingHistory) RefreshHistory(); else _historyDirty = true;
                // Stay on the same page, and re-fetch an open article so its text switches too.
                _ = IsFilteredByDate || IsAutoloadMode ? LoadArticlesAsync() : LoadArticlesPageAsync(Math.Max(1, ArticlePage), append: false);
                if (IsViewingArticle && _currentArticleSummary is { } open) _ = OpenArticleAsync(open);
            }
        };
        GalleryVm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GalleryViewModel.HasTabs) && !GalleryVm.HasTabs)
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

        _savedArticles.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(IsCurrentArticleSaved));
            OnPropertyChanged(nameof(SaveArticleButtonLabel));
            RefreshSavedArticles();
            RefreshCardSavedStates();
            if (IsViewingSavedArticles && !IsViewingArticle) RestoreListStatus();
        };
        _history.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(HistoryButtonLabel)); OnPropertyChanged(nameof(ClearHistoryMessage));
            if (IsViewingHistory) RefreshHistory(); else _historyDirty = true;
            if (IsViewingHistory && !IsViewingArticle) RestoreListStatus();
        };
        InitArticleTabs();
        RefreshSavedArticles();

        _ = LoadArticlesAsync();
    }

    [RelayCommand]
    public Task LoadArticlesAsync() => GoToPageAsync(1);

    [RelayCommand]
    private Task RetryLoad() => LoadArticlesPageAsync(Math.Max(1, ArticlePage), append: false);

    [RelayCommand]
    public Task GoToPageAsync(int page)
    {
        SelectedDate = null;
        QuickRange = "all";
        OnPropertyChanged(nameof(IsFilteredByDate));
        OnPropertyChanged(nameof(DateLabel));
        return LoadArticlesPageAsync(page, append: false);
    }

    [RelayCommand]
    public Task LoadMoreArticlesAsync()
    {
        if (!HasNextPage || IsLoading || IsFilteredByDate) return Task.CompletedTask;
        return LoadArticlesPageAsync(ArticlePage + 1, append: true);
    }

    private async Task LoadArticlesPageAsync(int page, bool append)
    {
        if (page < 1) return;

        // Switching modes (paged <-> autoload) mid-fetch used to let two loads mutate the shared
        // Articles collection at once — cancel any in-flight fetch first so only one is ever
        // touching it, avoiding a crash from concurrent collection mutation during layout.
        _articlesListCts?.Cancel();
        var cts = new CancellationTokenSource();
        _articlesListCts = cts;

        if (!append) { Articles.Clear(); _articlePageById.Clear(); SelectedCount = 0; }
        IsLoading = true;
        SetStatus("Pixivision_LoadingPixivisionArticles");

        LoadFailed = false;
        try
        {
            var result = await FetchListPageAsync(page, cts.Token);
            if (cts.IsCancellationRequested) return;

            ArticlePage = result.Page;
            HasNextPage = result.HasNextPage;
            foreach (var a in result.Items.Where(PassesCategoryFilter))
            {
                if (cts.IsCancellationRequested) return;
                var card = new PixivisionArticleCardViewModel(a);
                _articlePageById[card.Id] = result.Page;
                Articles.Add(card);
                _ = card.LoadThumbnailAsync(_imageLoader);
            }
            if (IsViewingOverlay) RestoreListStatus();
            else if (Articles.Count > 0) RestoreListStatus();
            else if (result.Items.Count > 0 && HasNextPage) SetStatus("Pixivision_NoCategoryOnPage", CategoryDisplayName);
            else if (result.Items.Count > 0) SetStatus("Pixivision_NoCategoryResults", CategoryDisplayName);
            else if (ActiveQuery != null) SetStatus("Pixivision_NoSearchResults", ActiveQuery);
            else SetStatus("Pixivision_CouldNotLoad");
            OnPropertyChanged(nameof(HasArticles));
            // The sidebar widgets are category-scoped on pixivision's own site, so refresh them
            // on every fresh page load (category switch, page jump) — but not on autoload's
            // incremental appends, since the widgets don't change between pages of one category.
            if (!append) PopulateSidebarWidgets(result);
            RefreshCardSavedStates();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus("Pixivision_LoadFailed", ex.Message); LoadFailed = true; }
        finally { if (!cts.IsCancellationRequested) IsLoading = false; }
    }

    private void PopulateSidebarWidgets(PixivisionArticlePage result)
    {
        if (result.MonthlyRanking.Count == 0 && result.Featured.Count == 0) return;

        MonthlyRanking.Clear();
        Featured.Clear();
        for (var i = 0; i < result.MonthlyRanking.Count; i++)
        {
            var card = new PixivisionArticleCardViewModel(result.MonthlyRanking[i]) { Rank = i + 1 };
            MonthlyRanking.Add(card);
            _ = card.LoadThumbnailAsync(_imageLoader);
        }
        foreach (var a in result.Featured)
        {
            var card = new PixivisionArticleCardViewModel(a);
            Featured.Add(card);
            _ = card.LoadThumbnailAsync(_imageLoader);
        }
        OnPropertyChanged(nameof(HasMonthlyRanking));
        OnPropertyChanged(nameof(HasFeatured));
        OnPropertyChanged(nameof(HasSidebarWidgets));
        OnPropertyChanged(nameof(ShowSidebarPanel));
    }

    [RelayCommand] public Task NextPageAsync() => HasNextPage ? GoToPageAsync(ArticlePage + 1) : Task.CompletedTask;
    [RelayCommand] public Task PrevPageAsync() => HasPrevPage ? GoToPageAsync(ArticlePage - 1) : Task.CompletedTask;

    [RelayCommand]
    public Task GoToPageInputAsync()
    {
        var input = PageInput;
        PageInput = "";
        return int.TryParse(input.Trim(), out var page) && page >= 1
            ? GoToPageAsync(page)
            : Task.CompletedTask;
    }

    [RelayCommand]
    public Task SelectCategoryAsync(PixivisionCategory category)
    {
        if (SelectedCategory == category && !IsFilteredByDate) return Task.CompletedTask;
        SelectedCategory = category;
        return GoToPageAsync(1);
    }

    /// <summary>Best-effort client-side date filter — pixivision has no date-archive endpoint,
    /// so this pages through the reverse-chronological feed collecting matches and stops early
    /// once it scans past the target date, bounded by <see cref="MaxDateScanPages"/>.</summary>
    [RelayCommand]
    public async Task GoToDateAsync(DateTime date)
    {
        var target = date.Date;
        SelectedDate = target;
        QuickRange = "all";
        OnPropertyChanged(nameof(IsFilteredByDate));
        OnPropertyChanged(nameof(DateLabel));

        Articles.Clear();
        SelectedCount = 0;
        HasNextPage = false;
        IsLoading = true;
        SetStatus("Pixivision_SearchingOnDate", target.ToString("yyyy-MM-dd"));

        try
        {
            var page = 1;
            var scannedPages = 0;
            while (page <= MaxDateScanPages)
            {
                var result = await FetchPageAsync(page);
                scannedPages++;
                if (result.Items.Count == 0) break;

                var passedTarget = false;
                foreach (var a in result.Items)
                {
                    if (!PassesCategoryFilter(a)) continue;
                    if (a.PublishedDate is not { } d) continue;
                    if (d.Date == target)
                    {
                        var card = new PixivisionArticleCardViewModel(a);
                        Articles.Add(card);
                        _ = card.LoadThumbnailAsync(_imageLoader);
                    }
                    else if (d.Date < target)
                    {
                        passedTarget = true;
                    }
                }

                if (passedTarget || !result.HasNextPage) break;
                page++;
            }

            StatusMessage = Articles.Count == 0
                ? Pikura.Avalonia.Localization.LocalizationService.F("Pixivision_NoneOnDate", target.ToString("yyyy-MM-dd"), scannedPages)
                : Pikura.Avalonia.Localization.LocalizationService.F("Pixivision_ArticlesOnDate", Articles.Count, target.ToString("yyyy-MM-dd"));
            OnPropertyChanged(nameof(HasArticles));
            RefreshCardSavedStates();
        }
        catch (Exception ex) { SetStatus("Pixivision_DateSearchFailed", ex.Message); }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    public Task GoToAllTimeAsync()
    {
        SelectedDate = null;
        QuickRange = "all";
        OnPropertyChanged(nameof(IsFilteredByDate));
        OnPropertyChanged(nameof(DateLabel));
        return GoToPageAsync(1);
    }

    /// <summary>Quick range picker: "today" (delegates to the exact-day scan), "day"/"week"/"month"/"year"
    /// (relative range), or "all".</summary>
    [RelayCommand]
    public Task SetQuickRangeAsync(string range)
    {
        if (range == "today") return GoToDateAsync(DateTime.Today);
        if (range == "all") return GoToAllTimeAsync();

        SelectedDate = null;
        QuickRange = range;
        OnPropertyChanged(nameof(IsFilteredByDate));
        OnPropertyChanged(nameof(DateLabel));

        var now = DateTime.Today;
        var start = range switch
        {
            "day" => now.AddDays(-1),
            "week" => now.AddDays(-7),
            "month" => now.AddMonths(-1),
            "year" => now.AddYears(-1),
            _ => (DateTime?)null,
        };
        return ScanRangeAsync(start, now);
    }

    /// <summary>Applies a custom "from – to" date range (inclusive, local calendar dates).</summary>
    [RelayCommand]
    public Task ApplyCustomRangeAsync()
    {
        if (CustomRangeStart is null || CustomRangeEnd is null) return Task.CompletedTask;
        if (CustomRangeStart > CustomRangeEnd) (CustomRangeStart, CustomRangeEnd) = (CustomRangeEnd, CustomRangeStart);
        SelectedDate = null;
        QuickRange = "custom";
        OnPropertyChanged(nameof(IsFilteredByDate));
        OnPropertyChanged(nameof(DateLabel));
        return ScanRangeAsync(CustomRangeStart, CustomRangeEnd);
    }

    /// <summary>Best-effort client-side date-RANGE filter — same page-scan approach as
    /// <see cref="GoToDateAsync"/>, but collects every article whose published date falls within
    /// [<paramref name="startInclusive"/>, <paramref name="endInclusive"/>] (either bound may be
    /// null = unbounded on that side) instead of matching a single day.</summary>
    private async Task ScanRangeAsync(DateTime? startInclusive, DateTime? endInclusive)
    {
        var start = startInclusive?.Date;
        var end = endInclusive?.Date;

        Articles.Clear();
        SelectedCount = 0;
        HasNextPage = false;
        IsLoading = true;
        SetStatus("Pixivision_SearchingInRange", DateLabel);

        try
        {
            var page = 1;
            var scannedPages = 0;
            while (page <= MaxDateScanPages)
            {
                var result = await FetchPageAsync(page);
                scannedPages++;
                if (result.Items.Count == 0) break;

                var passedStart = false;
                foreach (var a in result.Items)
                {
                    if (!PassesCategoryFilter(a)) continue;
                    if (a.PublishedDate is not { } d) continue;
                    var date = d.Date;
                    if ((end is null || date <= end) && (start is null || date >= start))
                    {
                        var card = new PixivisionArticleCardViewModel(a);
                        Articles.Add(card);
                        _ = card.LoadThumbnailAsync(_imageLoader);
                    }
                    else if (start is not null && date < start)
                    {
                        passedStart = true;
                    }
                }

                if (passedStart || !result.HasNextPage) break;
                page++;
            }

            StatusMessage = Articles.Count == 0
                ? Pikura.Avalonia.Localization.LocalizationService.F("Pixivision_NoneInRange", DateLabel, scannedPages)
                : Pikura.Avalonia.Localization.LocalizationService.F("Pixivision_ArticlesInRange", Articles.Count, DateLabel);
            OnPropertyChanged(nameof(HasArticles));
            RefreshCardSavedStates();
        }
        catch (Exception ex) { SetStatus("Pixivision_DateSearchFailed", ex.Message); }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    public async Task OpenArticleAsync(PixivisionArticleCardViewModel summary)
    {
        _articleCts?.Cancel();
        var cts = new CancellationTokenSource();
        _articleCts = cts;

        // Saved/History stay flagged while the article is open, so Back returns to them.
        IsViewingArticle = true;
        _currentArticleSummary = summary;
        CurrentArticleId = summary.Id;
        SyncActiveArticleTabHighlight(summary.Id);
        ArticleTitle = summary.Title;
        ArticleEyecatch = summary.Thumbnail;
        OnPropertyChanged(nameof(IsCurrentArticleSaved));
        OnPropertyChanged(nameof(SaveArticleButtonLabel));
        ArticleParagraphs.Clear();
        FeaturedWorks.Clear();
        RelatedLatest.Clear();
        RelatedPopular.Clear();
        RelatedTagName = null;
        SelectedCount = 0;
        ArticleProfile = null;
        ArticleProfileAvatar = null;
        ArticleTableOfContents.Clear();
        OnPropertyChanged(nameof(HasFeaturedWorks));
        OnPropertyChanged(nameof(ShowFeaturedWorksGallery));
        OnPropertyChanged(nameof(HasRelatedLatest));
        OnPropertyChanged(nameof(HasRelatedPopular));
        OnPropertyChanged(nameof(HasArticleToc));
        IsLoadingArticle = true;

        try
        {
            var detail = await _pixivision.GetArticleAsync(summary.Id, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (detail == null)
            {
                SetStatus("Pixivision_FailedToLoadArticle");
                return;
            }

            ArticleTitle = detail.Title;

            if (!HistoryPaused)
            {
                var viewed = summary.ToSummary();
                if (string.IsNullOrWhiteSpace(viewed.Title)) viewed.Title = detail.Title;
                if (string.IsNullOrWhiteSpace(viewed.ThumbnailUrl)) viewed.ThumbnailUrl = detail.EyecatchUrl;
                _history.Record(viewed);
            }

            ArticleProfile = detail.Profile;
            if (detail.Profile?.HasAvatar == true)
                _ = LoadProfileAvatarAsync(detail.Profile.AvatarUrl!, cts.Token);

            for (var i = 0; i < detail.TableOfContents.Count; i++)
                ArticleTableOfContents.Add(new PixivisionTocEntryViewModel(detail.TableOfContents[i], i));
            OnPropertyChanged(nameof(HasArticleToc));

            var avatarCache = new Dictionary<string, List<PixivisionParagraphViewModel>>();
            var artworkPvmByIllustId = new Dictionary<string, PixivisionParagraphViewModel>();
            foreach (var p in detail.Paragraphs)
            {
                var pvm = new PixivisionParagraphViewModel(p);
                ArticleParagraphs.Add(pvm);
                if (p.HasAvatar)
                {
                    // Interview answers typically all share the same interviewee avatar — fetch
                    // each distinct URL once and fan the bitmap out to every paragraph using it.
                    if (avatarCache.TryGetValue(p.AvatarUrl!, out var waiters))
                        waiters.Add(pvm);
                    else
                        avatarCache[p.AvatarUrl!] = [pvm];
                }
                if (p.IsArtwork && !string.IsNullOrEmpty(p.IllustId))
                    artworkPvmByIllustId[p.IllustId] = pvm;
                if (p.HasRelatedCards)
                {
                    foreach (var a in p.RelatedCards!)
                    {
                        var card = new PixivisionArticleCardViewModel(a);
                        pvm.RelatedCards.Add(card);
                        _ = card.LoadThumbnailAsync(_imageLoader);
                    }
                }
            }
            foreach (var (url, waiters) in avatarCache)
                _ = LoadAvatarAsync(url, waiters, cts.Token);
            if (!string.IsNullOrEmpty(detail.EyecatchUrl))
                _ = LoadEyecatchAsync(detail.EyecatchUrl, cts.Token);

            RelatedTagName = detail.RelatedTagName;
            foreach (var a in detail.RelatedLatest)
            {
                var card = new PixivisionArticleCardViewModel(a);
                RelatedLatest.Add(card);
                _ = card.LoadThumbnailAsync(_imageLoader);
            }
            foreach (var a in detail.RelatedPopular)
            {
                var card = new PixivisionArticleCardViewModel(a);
                RelatedPopular.Add(card);
                _ = card.LoadThumbnailAsync(_imageLoader);
            }
            OnPropertyChanged(nameof(HasRelatedLatest));
            OnPropertyChanged(nameof(HasRelatedPopular));
            RefreshCardSavedStates();

            // Each work needs its own GetArtworkDetailAsync round-trip, so with a dozen-plus
            // featured works even 4-way concurrency takes a couple of seconds — waiting for
            // Task.WhenAll before adding ANY of them made the whole gallery appear to pop in at
            // once after that full delay. Instead, flush cards into FeaturedWorks in order as
            // soon as each contiguous run finishes, so early cards appear immediately while later
            // ones are still loading.
            using var gate = new SemaphoreSlim(MaxConcurrentWorkFetches);
            var cards = new ArtworkCardViewModel?[detail.Works.Count];
            var isDone = new bool[detail.Works.Count];
            var nextToFlush = 0;

            void FlushReadyCards()
            {
                while (nextToFlush < cards.Length && isDone[nextToFlush])
                {
                    var card = cards[nextToFlush];
                    if (card != null && !_settingsService.Current.IsArtworkHidden("Pixivision", card.UserId, card.UserName, card.Title, card.Tags, card.IsAi))
                    {
                        FeaturedWorks.Add(card);
                        _ = card.LoadThumbnailAsync(_imageLoader);
                        if (artworkPvmByIllustId.TryGetValue(detail.Works[nextToFlush].IllustId, out var artworkPvm))
                            artworkPvm.Artwork = card;
                    }
                    nextToFlush++;
                }
                OnPropertyChanged(nameof(HasFeaturedWorks));
                OnPropertyChanged(nameof(ShowFeaturedWorksGallery));
                SetStatus("Pixivision_FeaturedCount", FeaturedWorks.Count);
            }

            var tasks = detail.Works.Select(async (work, i) =>
            {
                await gate.WaitAsync(cts.Token);
                try { cards[i] = await BuildCardAsync(work, cts.Token); }
                finally
                {
                    isDone[i] = true;
                    gate.Release();
                    if (!cts.IsCancellationRequested) FlushReadyCards();
                }
            });
            await Task.WhenAll(tasks);
            if (cts.IsCancellationRequested) return;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus("Pixivision_ArticleLoadFailed", ex.Message); }
        finally { if (!cts.IsCancellationRequested) IsLoadingArticle = false; }
    }

    private async Task<ArtworkCardViewModel?> BuildCardAsync(PixivisionFeaturedWork work, CancellationToken ct)
    {
        ArtworkPreview preview;
        try
        {
            var b = await _pixivClient.GetArtworkDetailAsync(work.IllustId, ct);
            preview = b != null
                ? new ArtworkPreview
                {
                    Id = b.IllustId ?? work.IllustId,
                    Title = b.IllustTitle ?? work.Title,
                    UserName = b.UserName ?? work.UserName,
                    UserId = b.UserId ?? work.UserId,
                    ThumbnailUrl = b.ThumbnailUrl ?? work.ThumbnailUrl,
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
                }
                : FallbackPreview(work);
        }
        catch { preview = FallbackPreview(work); }

        return new ArtworkCardViewModel(preview)
        {
            IsBlurred = _settingsService.Current.BlurR18Content && preview.IsR18,
            Caption = work.Caption
        };
    }

    private async Task LoadEyecatchAsync(string url, CancellationToken ct)
    {
        try
        {
            var skBitmap = await _imageLoader.FetchBitmapAsync(url, ThumbnailSize.Medium, ct);
            if (skBitmap is null || ct.IsCancellationRequested) return;
            var bmp = await Task.Run(() => (Bitmap?)BitmapInterop.SkiaToAvalonia(skBitmap), ct);
            skBitmap.Dispose();
            if (bmp is not null && !ct.IsCancellationRequested)
                await Dispatcher.UIThread.InvokeAsync(() => ArticleEyecatch = bmp);
        }
        catch { /* non-fatal */ }
    }

    private async Task LoadProfileAvatarAsync(string url, CancellationToken ct)
    {
        try
        {
            var skBitmap = await _imageLoader.FetchBitmapAsync(url, ThumbnailSize.Small, ct);
            if (skBitmap is null || ct.IsCancellationRequested) return;
            var bmp = await Task.Run(() => (Bitmap?)BitmapInterop.SkiaToAvalonia(skBitmap), ct);
            skBitmap.Dispose();
            if (bmp is not null && !ct.IsCancellationRequested)
                await Dispatcher.UIThread.InvokeAsync(() => ArticleProfileAvatar = bmp);
        }
        catch { /* non-fatal */ }
    }

    private async Task LoadAvatarAsync(string url, List<PixivisionParagraphViewModel> waiters, CancellationToken ct)
    {
        try
        {
            var skBitmap = await _imageLoader.FetchBitmapAsync(url, ThumbnailSize.Small, ct);
            if (skBitmap is null || ct.IsCancellationRequested) return;
            var bmp = await Task.Run(() => (Bitmap?)BitmapInterop.SkiaToAvalonia(skBitmap), ct);
            skBitmap.Dispose();
            if (bmp is null || ct.IsCancellationRequested) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                foreach (var w in waiters) w.Avatar = bmp;
            });
        }
        catch { /* non-fatal */ }
    }

    private static ArtworkPreview FallbackPreview(PixivisionFeaturedWork work) => new()
    {
        Id = work.IllustId,
        Title = work.Title,
        UserId = work.UserId,
        UserName = work.UserName,
        ThumbnailUrl = work.ThumbnailUrl,
        PageCount = 1
    };

    [RelayCommand]
    public void BackToList()
    {
        _articleCts?.Cancel();
        IsViewingArticle = false;
        ShowPreview = false;
        FeaturedWorks.Clear();
        ArticleParagraphs.Clear();
        RelatedLatest.Clear();
        RelatedPopular.Clear();
        ArticleProfile = null;
        ArticleProfileAvatar = null;
        ArticleTableOfContents.Clear();
        OnPropertyChanged(nameof(HasFeaturedWorks));
        OnPropertyChanged(nameof(ShowFeaturedWorksGallery));
        OnPropertyChanged(nameof(HasRelatedLatest));
        OnPropertyChanged(nameof(HasRelatedPopular));
        OnPropertyChanged(nameof(HasArticleToc));
        // The article view overwrote StatusMessage; if the list never loaded, retry rather than
        // leaving an empty page showing the last article's status.
        if (!IsViewingOverlay && Articles.Count == 0 && !IsLoading && !IsFilteredByDate) _ = LoadArticlesPageAsync(ArticlePage, append: false);
        else RestoreListStatus();
    }

    [RelayCommand]
    public void OpenArticleInBrowser()
    {
        if (CurrentArticleId <= 0) return;
        OpenArticleUrlInBrowser(CurrentArticleId);
    }

    [RelayCommand]
    public void OpenArticleCardInBrowser(PixivisionArticleCardViewModel card) => OpenArticleUrlInBrowser(card.Id);

    private void OpenArticleUrlInBrowser(long articleId)
    {
        try { Process.Start(new ProcessStartInfo($"https://www.pixivision.net/{_pixivision.Language}/a/{articleId}") { UseShellExecute = true }); }
        catch { }
    }

    /// <summary>Saves/un-saves the article currently open in detail view for reading later.</summary>
    [RelayCommand]
    public void ToggleSaveArticle()
    {
        if (_currentArticleSummary == null || CurrentArticleId <= 0) return;
        _savedArticles.Toggle(_currentArticleSummary.ToSummary());
        // _savedArticles.Changed already raises IsCurrentArticleSaved/RefreshSavedArticles, but
        // fire it here too so the button flips instantly rather than waiting on the event.
        OnPropertyChanged(nameof(IsCurrentArticleSaved));
        OnPropertyChanged(nameof(SaveArticleButtonLabel));
    }

    /// <summary>Saves/un-saves any article card — used by the card's bookmark icon and right-click
    /// context menu (article grid/list, related widgets, TOC recommendations, etc).</summary>
    [RelayCommand]
    public void ToggleSaveCard(PixivisionArticleCardViewModel card) => _savedArticles.Toggle(card.ToSummary());

    /// <summary>Un-saves an article directly from the "Saved" list (e.g. its card's context menu).</summary>
    [RelayCommand]
    public void RemoveSavedArticle(PixivisionArticleCardViewModel card) => _savedArticles.Remove(card.Id);

    /// <summary>Syncs every currently-loaded card's <see cref="PixivisionArticleCardViewModel.IsSaved"/>
    /// flag with the persisted saved list — called on load and whenever the list changes.</summary>
    private void RefreshCardSavedStates()
    {
        foreach (var card in Articles.Concat(RelatedLatest).Concat(RelatedPopular)
                     .Concat(MonthlyRanking).Concat(Featured).Concat(SavedArticles).Concat(_historyCards.Values)
                     .Concat(ArticleParagraphs.SelectMany(p => p.RelatedCards)))
        {
            card.IsSaved = _savedArticles.IsSaved(card.Id);
        }
    }

    [RelayCommand]
    public void ShowSavedArticles() => IsViewingSavedArticles = true;

    [RelayCommand]
    public void HideSavedArticles() => IsViewingSavedArticles = false;

    private void RefreshSavedArticles()
    {
        SavedArticles.Clear();
        foreach (var entry in _savedArticles.GetAll().Where(e => MatchesLocalFilter(e.Title, e.Tags)))
        {
            var card = new PixivisionArticleCardViewModel(entry.ToSummary()) { IsSaved = true };
            SavedArticles.Add(card);
            _ = card.LoadThumbnailAsync(_imageLoader);
        }
        OnPropertyChanged(nameof(HasSavedArticles));
        OnPropertyChanged(nameof(SavedArticlesButtonLabel));
    }

    public void OpenCard(ArtworkCardViewModel card)
    {
        var navList = FeaturedWorks.ToList();
        GalleryVm.OpenInViewer(card, navList, FeaturedWorks.Count, null, ViewerSourceKey);
ShowPreview = true;
        _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);
    }

    public void NotifySelectionChanged()
    {
        SelectedCount = FeaturedWorks.Count(c => c.IsSelected);
        OnPropertyChanged(nameof(CanViewSelectedAsCollage));
        ViewSelectedAsCollageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanAddSelectedAsCollage));
        AddSelectedAsCollageCommand.NotifyCanExecuteChanged();
    }

    public bool CanViewSelectedAsCollage => GalleryVm.CanCollage(SelectedCount);

    [RelayCommand(CanExecute = nameof(CanViewSelectedAsCollage))]
    private void ViewSelectedAsCollage()
    {
        var selected = FeaturedWorks.Where(c => c.IsSelected).ToList();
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
        var selected = FeaturedWorks.Where(c => c.IsSelected).ToList();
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
        var selected = FeaturedWorks.Where(c => c.IsSelected).ToList();
        var summary = await GalleryVm.AddItemsToCollageWithPickerAsync(selected);
        if (summary != null) StatusMessage = summary;
    }

    public bool CanViewSelectedInNewTabs => SelectedCount >= 1;

    [RelayCommand(CanExecute = nameof(CanViewSelectedInNewTabs))]
    private void ViewSelectedInNewTabs()
    {
        var selected = FeaturedWorks.Where(c => c.IsSelected).ToList();
        if (selected.Count == 0) return;
        foreach (var card in selected)
            GalleryVm.OpenInNewTab(card, selected, selected.Count, source: ViewerSourceKey);
ShowPreview = true;
        _settingsService.Update(s => s.ViewerBrowsePanelHidden = false);
    }

    [RelayCommand] public void SelectAll() { foreach (var c in FeaturedWorks) c.IsSelected = true; NotifySelectionChanged(); }
    [RelayCommand] public void ClearSelection() { foreach (var c in FeaturedWorks) c.IsSelected = false; SelectedCount = 0; }

    [RelayCommand]
    public Task DownloadSelectedAsync()
    {
        var previews = FeaturedWorks.Where(c => c.IsSelected).Select(c => c.Artwork).ToList();
        if (previews.Count == 0) return Task.CompletedTask;
        return GalleryVm.DownloadPreviewsAsync(previews);
    }

    [RelayCommand]
    public Task DownloadAllVisibleAsync()
    {
        var previews = FeaturedWorks.Select(c => c.Artwork).ToList();
        if (previews.Count == 0) return Task.CompletedTask;
        return GalleryVm.DownloadPreviewsAsync(previews);
    }
}

/// <summary>One entry in an interview article's "Index" table-of-contents widget.
/// <see cref="HeadingOrdinal"/> is this entry's 0-based position among the article's
/// <see cref="PixivisionParagraphKind.Heading"/> blocks, used to jump to the matching
/// section when clicked (see <see cref="PixivisionView.OnTocEntryClicked"/>).</summary>
public sealed class PixivisionTocEntryViewModel(string text, int headingOrdinal)
{
    public string Text { get; } = text;
    public int HeadingOrdinal { get; } = headingOrdinal;
}

/// <summary>Thin, bindable wrapper around <see cref="PixivisionParagraph"/> that adds an
/// async-loaded avatar bitmap for interview-article answer blocks (see
/// <see cref="PixivisionParagraphKind.Answer"/>), mirroring ArtworkCardViewModel's pattern.</summary>
public partial class PixivisionParagraphViewModel : ObservableObject
{
    private readonly PixivisionParagraph _model;

    public PixivisionParagraphViewModel(PixivisionParagraph model) => _model = model;

    public string Text => _model.Text;
    public List<PixivisionParagraphLink> Links => _model.Links;
    public bool HasText => _model.HasText;
    public bool HasLinks => _model.HasLinks;
    public bool IsHeading => _model.IsHeading;
    public bool IsQuestion => _model.IsQuestion;
    public bool IsAnswer => _model.IsAnswer;
    public bool IsArtwork => _model.IsArtwork;
    public string? IllustId => _model.IllustId;
    public bool IsPlainText => _model.Kind == PixivisionParagraphKind.Text;
    public bool HasRelatedCards => _model.HasRelatedCards;

    [ObservableProperty] private Bitmap? _avatar;
    /// <summary>Only set for <see cref="IsArtwork"/> blocks, once the referenced artwork has
    /// finished loading (see <see cref="PixivisionViewModel.OpenArticleAsync"/>).</summary>
    [ObservableProperty] private ArtworkCardViewModel? _artwork;
    /// <summary>Only populated for <see cref="IsHeading"/> blocks that embed a recommended-article
    /// card grid (see <see cref="PixivisionParagraph.RelatedCards"/>).</summary>
    public ObservableCollection<PixivisionArticleCardViewModel> RelatedCards { get; } = [];
}

/// <summary>One day of the Pixivision history ("Today", "Yesterday", …).</summary>
public sealed class PixivisionHistoryGroupViewModel(string label)
{
    public string Label { get; } = label;
    public ObservableCollection<PixivisionArticleCardViewModel> Items { get; } = [];
}

/// <summary>Thin, bindable wrapper around <see cref="PixivisionArticleSummary"/> that adds an
/// async-loaded thumbnail bitmap for the article grid, mirroring ArtworkCardViewModel's pattern.</summary>
public partial class PixivisionArticleCardViewModel : ObservableObject
{
    public long Id { get; }
    public string Title { get; }
    public string? ThumbnailUrl { get; }
    public IReadOnlyList<string> Tags { get; }
    public IReadOnlyList<PixivisionTagRef> TagRefs { get; }
    /// <summary>Clickable tag chips: tag refs when the card linked them, otherwise names with Id 0.</summary>
    public IReadOnlyList<PixivisionTagRef> TagChips { get; }
    public string? CategorySlug { get; }
    public DateTime? PublishedDate { get; }
    public string DateLabel => PublishedDate?.ToString("yyyy.MM.dd") ?? string.Empty;
    public bool HasDate => PublishedDate.HasValue;
    public bool HasTags => Tags.Count > 0;

    /// <summary>1-based rank, only set for items in the "Monthly Ranking" sidebar widget.</summary>
    public int Rank { get; init; }
    public bool HasRank => Rank > 0;

    [ObservableProperty] private Bitmap? _thumbnail;
    [ObservableProperty] private bool _isSaved;

    public PixivisionArticleCardViewModel(PixivisionArticleSummary summary)
    {
        Id = summary.Id;
        Title = summary.Title;
        ThumbnailUrl = summary.ThumbnailUrl;
        Tags = summary.Tags;
        TagRefs = summary.TagRefs;
        TagChips = TagRefs.Count > 0 ? TagRefs : Tags.Select(t => new PixivisionTagRef(0, t)).ToList();
        CategorySlug = summary.CategorySlug;
        PublishedDate = summary.PublishedDate;
    }

    public PixivisionArticleSummary ToSummary() => new()
    {
        Id = Id,
        Title = Title,
        ThumbnailUrl = ThumbnailUrl,
        Tags = Tags.ToList(),
        TagRefs = TagRefs.ToList(),
        CategorySlug = CategorySlug,
        PublishedDate = PublishedDate,
    };

    public async Task LoadThumbnailAsync(PixivImageLoader loader, CancellationToken ct = default)
    {
        if (Thumbnail is not null) return;
        if (string.IsNullOrWhiteSpace(ThumbnailUrl)) return;
        try
        {
            var skBitmap = await loader.FetchBitmapAsync(ThumbnailUrl, ThumbnailSize.Medium, ct);
            if (skBitmap is null || ct.IsCancellationRequested) return;
            var bmp = await Task.Run(() => (Bitmap?)BitmapInterop.SkiaToAvalonia(skBitmap), ct);
            skBitmap.Dispose();
            if (bmp is not null && !ct.IsCancellationRequested)
                await Dispatcher.UIThread.InvokeAsync(() => Thumbnail = bmp);
        }
        catch (OperationCanceledException) { }
        catch { /* non-fatal */ }
    }
}
