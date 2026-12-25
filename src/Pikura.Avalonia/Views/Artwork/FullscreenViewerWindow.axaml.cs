using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Data;
using Pikura.Core.Models;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.Views.Artwork;

public partial class FullscreenViewerWindow : Window
{
    private double _imgX, _imgY, _imgW, _imgH;
    private double _scale = 1.0;
    private bool _isPanning;
    private Point _panStart;
    private double _panStartX, _panStartY;
    private DateTime _pressTime;
    private readonly GalleryViewModel _gallery;

    /// <summary>When set, the authoritative navigation list — overrides whatever the gallery would
    /// otherwise supply. Used so a collage only ever navigates its own artworks.</summary>
    private readonly IReadOnlyList<ArtworkCardViewModel>? _explicitNavList;

    public FullscreenViewerWindow()
    {
        InitializeComponent();
        _gallery = null!;
    }

    /// <param name="seedBitmap">
    /// Optional already-decoded image from the calling viewer. Shown immediately so fullscreen
    /// opens to the artwork instead of a blank canvas while the pages list and full-resolution
    /// image are re-fetched. Owned by the caller — displayed, never disposed here.
    /// </param>
    /// <param name="navList">
    /// Explicit list this viewer may navigate. Pass the collage's own items when opening from a
    /// collage so arrow keys and the artwork strip stay scoped to that collage instead of wandering
    /// into the whole gallery. When null, the list is derived from the gallery as before.
    /// </param>
    public FullscreenViewerWindow(ArtworkPreview artwork, GalleryViewModel gallery, Bitmap? seedBitmap = null,
        IReadOnlyList<ArtworkCardViewModel>? navList = null)
    {
        InitializeComponent();
        _gallery = gallery;
        _explicitNavList = navList;
        AppServices.Get<SettingsService>().Changed += OnSettingsChanged;
        KeyDown += OnKeyDown;
        Canvas.PointerWheelChanged += OnWheel;
        Canvas.PointerPressed += OnPressed;
        Canvas.PointerMoved += OnMoved;
        Canvas.PointerReleased += OnReleased;
        // Belt and braces: if capture is taken away (popup opening, window losing focus) make sure
        // we don't stay stuck in panning mode.
        Canvas.PointerCaptureLost += (_, _) => _isPanning = false;
        // Auto-hide the top-edge Artworks toggle after a few seconds of cursor inactivity,
        // revealing it again on any real mouse movement.
        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hudHideTimer.Tick += OnHudHideTimerTick;
        AddHandler(PointerMovedEvent, OnWindowPointerMoved, global::Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        _hudHideTimer.Start();
        // An ugoira's size is only known once its first frame decodes (frames become Source);
        // fit then, once — later frames must not undo the user's zoom.
        UgoiraImage.PropertyChanged += (_, e) =>
        {
            if (e.Property != Image.SourceProperty || _ugoiraFitted || ContentPixelSize() is null) return;
            _ugoiraFitted = true;
            FitToCanvas();
        };
        DataContextChanged += (_, _) => UpdateEffectOverlay();
        Canvas.SizeChanged += (_, _) =>
        {
            if (EffectOverlay is not null)
            {
                EffectOverlay.Width = Canvas.Bounds.Width;
                EffectOverlay.Height = Canvas.Bounds.Height;
            }
            if (PageGridOverlay is not null)
            {
                PageGridOverlay.Width = Canvas.Bounds.Width;
                PageGridOverlay.Height = Canvas.Bounds.Height;
            }
            LayoutArtworkStrip();
            if (DataContext is ArtworkViewerViewModel cur && (cur.CurrentPageBitmap != null || cur.IsUgoira))
                FitToCanvas();
        };

        if (PageGridOverlay is not null)
        {
            PageGridOverlay.Width = Canvas.Bounds.Width;
            PageGridOverlay.Height = Canvas.Bounds.Height;
        }

        InitR18Filter();
        AttachViewModel(new ArtworkViewerViewModel(artwork, gallery, this), seedBitmap);
    }

    private ViewedHistoryR18Filter _r18Filter;
    private bool _r18ModeOn;

    private void InitR18Filter()
    {
        var settings = AppServices.Get<SettingsService>().Current;
        _r18ModeOn = settings.R18Mode != R18Mode.Off;
        _r18Filter = Enum.TryParse<ViewedHistoryR18Filter>(settings.FullscreenR18Filter, out var stored)
            ? stored
            : ViewedHistoryR18Filter.All;
        if (R18FilterCombo is null) return;
        R18FilterCombo.IsVisible = false;
        _suppressR18FilterChanged = true;
        R18FilterCombo.SelectedIndex = (int)_r18Filter;
        _suppressR18FilterChanged = false;
    }

    private bool _suppressR18FilterChanged;

    /// <summary>The filter is only offered, and only applied, when the list contains R-18 artworks.</summary>
    private bool CanFilterR18(IReadOnlyList<ArtworkCardViewModel> list)
        => _r18ModeOn && list.Any(c => c.IsR18);

    private ViewedHistoryR18Filter EffectiveR18Filter(IReadOnlyList<ArtworkCardViewModel> list)
        => _r18Filter != ViewedHistoryR18Filter.All && CanFilterR18(list) ? _r18Filter : ViewedHistoryR18Filter.All;

    private static bool MatchesR18Filter(ArtworkCardViewModel card, ViewedHistoryR18Filter filter) => filter switch
    {
        ViewedHistoryR18Filter.HideR18 => !card.IsR18,
        ViewedHistoryR18Filter.OnlyR18 => card.IsR18,
        _ => true,
    };

    private IReadOnlyList<ArtworkCardViewModel> ApplyR18Filter(IReadOnlyList<ArtworkCardViewModel> list)
    {
        var filter = EffectiveR18Filter(list);
        return filter == ViewedHistoryR18Filter.All ? list : list.Where(c => MatchesR18Filter(c, filter)).ToList();
    }

    private void UpdateR18FilterVisibility()
    {
        if (R18FilterCombo != null)
            R18FilterCombo.IsVisible = CanFilterR18(RawStripList());
    }

    private void OnR18FilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressR18FilterChanged || R18FilterCombo is null || R18FilterCombo.SelectedIndex < 0) return;
        _r18Filter = (ViewedHistoryR18Filter)R18FilterCombo.SelectedIndex;
        var stored = _r18Filter.ToString();
        var settings = AppServices.Get<SettingsService>();
        if (settings.Current.FullscreenR18Filter != stored)
            settings.Update(s => s.FullscreenR18Filter = stored);
        UpdateStripHint();
        RefreshArtworkStrip(ArtworkStrip?.IsVisible == true);
    }

    private ArtworkViewerViewModel? _attachedVm;
    private bool _ugoiraFitted;

    /// <summary>The artwork and page on screen when fullscreen closed, so the side panel can
    /// pick up where the user left off.</summary>
    public string? LastArtworkId => _attachedVm?.ArtworkId;
    public int LastPageIndex => _attachedVm?.CurrentPageIndex ?? 0;
    private System.ComponentModel.PropertyChangedEventHandler? _vmChanged;

    private void AttachViewModel(ArtworkViewerViewModel vm, Bitmap? seedBitmap = null)
    {
        // Detach from the previous artwork so its late image loads can't trigger layout here.
        if (_attachedVm != null && _vmChanged != null) _attachedVm.PropertyChanged -= _vmChanged;
        _attachedVm = vm;
        _ugoiraFitted = false;
        DataContext = vm;

        // Paint the caller's existing bitmap first so there's never an empty fullscreen window.
        // LoadFirstPageAsync upgrades it to the Original (via the Regular only when the seed is smaller).
        if (seedBitmap != null)
        {
            vm.CurrentPageBitmap = seedBitmap;
            FitToCanvasWhenReady();
        }
        _vmChanged = (_, e) =>
        {
            // A new ugoira file replaces the frames, so its size must be measured again.
            if (e.PropertyName == nameof(ArtworkViewerViewModel.UgoiraPreviewPath)) _ugoiraFitted = false;
            if (e.PropertyName == nameof(ArtworkViewerViewModel.CurrentPageBitmap) ||
                e.PropertyName == nameof(ArtworkViewerViewModel.UgoiraPreviewPath))
                Dispatcher.UIThread.Post(FitToCanvasWhenReady);
            // The multi-page strip sits above the artwork strip, so re-lay them out together.
            if (e.PropertyName == nameof(ArtworkViewerViewModel.HasMultiplePages))
                Dispatcher.UIThread.Post(LayoutArtworkStrip);
        };
        vm.PropertyChanged += _vmChanged;
        LayoutArtworkStrip();
        _ = vm.LoadFirstPageAsync(seedBitmap);
        _ = PrefetchNextArtworkAsync(vm);
    }

    /// <summary>Last arrow direction, so prefetching warms the artwork you're heading towards.</summary>
    private int _navDirection = +1;

    /// <summary>Once the artwork on screen has loaded, warms the next one (in the direction
    /// you've been arrowing) so moving onto it shows full quality straight away.</summary>
    private async Task PrefetchNextArtworkAsync(ArtworkViewerViewModel vm)
    {
        try
        {
            await vm.FirstPageLoaded;
            if (!ReferenceEquals(DataContext, vm) || _gallery?.InlineViewerCard is not { } current) return;
            var list = CurrentNavList();
            var idx = list.TakeWhile(c => c.Id != current.Id).Count();
            if (idx >= list.Count) return;
            var next = NextMatchingIndex(list, idx, _navDirection);
            if (next >= 0 && next < list.Count) await ArtworkViewerViewModel.PrefetchAsync(list[next].Artwork);
        }
        catch { /* best-effort */ }
    }

    // ── Artwork jump strip ───────────────────────────────────────────────────
    // A Canvas doesn't stretch children, so the strip's width and vertical position are driven
    // from code. The multi-page strip sits above it when both are showing.
    private const double ArtworkStripHeight = 136;   // source picker row + thumbnail row

    private void LayoutArtworkStrip()
    {
        if (ArtworkStrip is null || Canvas is null) return;
        ArtworkStrip.Width = Canvas.Bounds.Width;
        Canvas.SetBottom(ArtworkStrip, 0);
        if (PageStrip != null)
            Canvas.SetBottom(PageStrip, ArtworkStrip.IsVisible ? ArtworkStripHeight : 0);
    }

    /// <summary>The list this viewer navigates — the active tab's nav list, the externally supplied
    /// list, or the filtered gallery. Mirrors <see cref="NavigateGalleryArtwork"/> so the strip and
    /// the arrow keys always agree on what "next artwork" means.</summary>
    /// <summary>
    /// One selectable entry in the strip's "Show" dropdown — a named set of artworks. Listing each
    /// tab and collage by name makes switching between them a visible choice; the previous
    /// cycling toggle hid both the options and which one you were on.
    /// </summary>
    private sealed class StripSource
    {
        public required string Label { get; init; }
        public required IReadOnlyList<ArtworkCardViewModel> Items { get; init; }

        /// <summary>
        /// The artist's announced catalogue size, when known. Only informational — it can be 0 or
        /// stale, so it must not be the thing that decides whether more can be fetched.
        /// </summary>
        public int? TotalAvailable { get; init; }

        /// <summary>
        /// How to fetch more of this source, when its section supports paging. Null for sources
        /// that are already complete (a collage, a single submission).
        /// </summary>
        public SectionPager? Pager { get; init; }

        /// <summary>The group for the artist of the artwork on screen — the strip's fallback
        /// starting point when the open tab has no list of its own (e.g. restored at startup).</summary>
        public bool IsCurrentArtist { get; init; }

        /// <summary>Viewer tab group when this source represents a colored tab group.</summary>
        public TabGroup? Group { get; init; }

        /// <summary>Artist user ID when this source represents an artist's gallery.</summary>
        public string? ArtistUserId { get; init; }

        /// <summary>True only for the single-artwork "This submission" entry.</summary>
        public bool IsThisSubmission { get; init; }

        /// <summary>True when more of this source can still be fetched.</summary>
        public bool CanPageMore => Pager?.CanMore() == true;

        /// <summary>ComboBox renders plain objects via ToString().</summary>
        public override string ToString()
        {
            if (CanPageMore && TotalAvailable is { } total && total > Items.Count)
                return string.Format(LocalizationService.Instance["Viewer_StripCountOf"], Label, Items.Count, total);
            if (CanPageMore)
                return $"{Label}  ({Items.Count}+)";
            return $"{Label}  ({Items.Count})";
        }
    }

    /// <summary>
    /// How to page a particular section. Lets the strip's "Load more" work for any section that
    /// supports it — Gallery, Rankings, Bookmarks — instead of being hard-wired to the gallery.
    /// </summary>
    /// <param name="CanMore">Whether another page can be fetched right now.</param>
    /// <param name="LoadMore">Fetches the next page.</param>
    /// <param name="Count">Items loaded so far, used to detect that a page returned nothing.</param>
    /// <param name="Total">The section's full size when it reports one.</param>
    private sealed record SectionPager(
        Func<bool> CanMore,
        Func<Task> LoadMore,
        Func<int> Count,
        int? Total);

    /// <summary>
    /// Builds a pager for a <see cref="ViewerTab.Source"/>. Both Rankings and Bookmarks call
    /// <c>SyncViewerTabs</c> after loading, so the owning tab's NavList grows and a rebuilt
    /// dropdown picks the new artworks up automatically.
    /// </summary>
    private SectionPager? PagerFor(string? source)
    {
        var head = (source ?? string.Empty).Split(':')[0];
        try
        {
            switch (head)
            {
                case "Rankings":
                {
                    var vm = AppServices.Get<EnhancedRankingsViewModel>();
                    if (vm is null) return null;
                    return new SectionPager(
                        () => vm.CanLoadMore && !vm.IsLoading,
                        () => vm.LoadMoreCommand.ExecuteAsync(null),
                        () => vm.Items.Count,
                        vm.TotalItems > 0 ? vm.TotalItems : null);
                }
                case "Bookmarks":
                {
                    var vm = AppServices.Get<BookmarksViewModel>();
                    if (vm is null) return null;
                    return new SectionPager(
                        () => vm.CanLoadMore && !vm.IsLoading,
                        () => vm.LoadMoreCommand.ExecuteAsync(null),
                        () => vm.PublicBookmarks.Count + vm.PrivateBookmarks.Count,
                        vm.TotalCount > 0 ? vm.TotalCount : null);
                }
                case "Gallery":
                    return GalleryPager();
            }
        }
        catch { /* section unavailable — just means no paging offered */ }
        return null;
    }

    private SectionPager? GalleryPager()
    {
        if (_gallery is null) return null;
        var g = _gallery;
        return new SectionPager(
            // Only an artist's page can be paged; CanLoadMore can be left over from a previous
            // artist while the Gallery shows a feed or search, where Load more would do nothing.
            () => g.SelectedArtist != null && g.CanLoadMore,
            async () =>
            {
                // The gallery may still be fetching its own next page; wait instead of giving up.
                for (var i = 0; i < 300 && g.IsLoading; i++) await Task.Delay(100);
                await g.LoadMoreArtworksCommand.ExecuteAsync(null);
            },
            // VisibleArtworks, not FilteredArtworks — the latter is paginated to one page.
            () => _gallery.VisibleArtworks.Count,
            _gallery.ArtworksTotal > 0 ? _gallery.ArtworksTotal : null);
    }

    /// <summary>
    /// Pages one artist's works through the Gallery. When the Gallery isn't showing that artist
    /// yet — typically a tab restored at startup, which only remembers its one artwork — the
    /// first page loads the artist there, and tabs holding just that artist's artwork are pointed
    /// at the loaded gallery so their counter and arrows cover it too.
    /// </summary>
    private SectionPager? ArtistPager(string? userId)
    {
        if (_gallery is null || string.IsNullOrWhiteSpace(userId)) return null;
        var g = _gallery;
        bool OnArtist() => g.SelectedArtist?.UserId == userId;
        // Lone tabs of this artist whose artwork the Gallery already holds — after a restart the
        // cached gallery is usually there before anything is paged, so the tab just has to join it.
        List<ViewerTab> Adoptable() => g.ViewerTabs
            .Where(t => !t.IsCollage && t.NavList.Count <= 1 && t.Card is { } tc && tc.UserId == userId
                        && g.NavigableArtworks.Any(a => a.Id == tc.Id))
            .ToList();
        void Adopt() { foreach (var tab in Adoptable()) g.AdoptTabIntoGallery(tab); }
        return new SectionPager(
            () => !OnArtist() || g.CanLoadMore || Adoptable().Count > 0,
            async () =>
            {
                for (var i = 0; i < 300 && g.IsLoading; i++) await Task.Delay(100);
                // The artwork being viewed may sit deeper than the first page; load up to it so
                // it lands at its real position (e.g. 10 / 100) with the newer ones before it.
                var viewing = (g.InlineViewerCard ?? g.SelectedViewerTab?.Card) is { } c && c.UserId == userId
                    ? c.Id : null;
                if (OnArtist())
                {
                    if (Adoptable().Count > 0) { Adopt(); return; }
                    if (viewing == null || g.NavigableArtworks.Any(a => a.Id == viewing))
                        await g.LoadMoreArtworksCommand.ExecuteAsync(null);
                    else
                        await g.LoadUntilArtworkAsync(viewing);
                    Adopt();
                    return;
                }
                await g.LoadArtistByIdAsync(userId);
                if (viewing != null) await g.LoadUntilArtworkAsync(viewing);
                Adopt();
            },
            () => g.VisibleArtworks.Count(c => c.UserId == userId),
            OnArtist() && g.ArtworksTotal > 0 ? g.ArtworksTotal : null);
    }

    /// <summary>The artworks of the currently chosen source. Null until the strip is first opened,
    /// in which case navigation uses the tab-derived default.</summary>
    private IReadOnlyList<ArtworkCardViewModel>? _selectedSourceItems;

    private IReadOnlyList<ArtworkCardViewModel> CurrentNavList()
    {
        if (_gallery is null) return [];

        // Whatever the user picked in the dropdown wins, so the strip and the arrow keys always
        // agree on what "next artwork" means — except "This submission", a single artwork, which
        // would leave the arrow keys nowhere to go. A selected Tab Group (even with 1 tab) stays
        // strictly scoped to the tabs in that group.
        var selectedSource = ArtworkSourceCombo?.SelectedItem as StripSource;
        if (selectedSource is { IsThisSubmission: false } && _selectedSourceItems is { Count: > 0 })
            return _selectedSourceItems;
        if (selectedSource is null && _selectedSourceItems is { Count: > 1 })
            return _selectedSourceItems;

        // An explicitly supplied list wins — that's how a collage keeps navigation scoped to its
        // own artworks instead of leaking into the surrounding gallery.
        var tab = _gallery.SelectedViewerTab;
        if (_explicitNavList is { Count: > 0 })
        {
            // The list is a snapshot from when fullscreen opened; once loading more grows the
            // tab it came from, follow the tab so the new artworks are reachable too.
            if (tab is { IsCollage: false } && tab.NavList.Count > _explicitNavList.Count
                && tab.NavList.Any(c => c.Id == _explicitNavList[0].Id))
                return tab.NavList;
            return _explicitNavList;
        }
        if (tab?.NavList.Count > 0) return tab.NavList;
        if (_gallery.InlineViewerCardList is { } ext) return ext;
        return _gallery.NavigableArtworks;
    }

    /// <summary>What the strip shows: exactly the chosen source, even a single artwork.</summary>
    private IReadOnlyList<ArtworkCardViewModel> StripList() => ApplyR18Filter(RawStripList());

    private IReadOnlyList<ArtworkCardViewModel> RawStripList()
        => _selectedSourceItems != null ? _selectedSourceItems : CurrentNavList();

    /// <summary>How to fetch more of whatever the arrow keys are moving through.</summary>
    private SectionPager? NavPager()
    {
        var selectedSource = ArtworkSourceCombo?.SelectedItem as StripSource;
        if (selectedSource is { IsThisSubmission: false })
            return selectedSource.Pager;
        if (_selectedSourceItems is { Count: > 1 })
            return selectedSource?.Pager;
        if (_gallery.SelectedViewerTab is not { IsCollage: false } tab) return null;
        // A tab holding just one artwork (restored at startup, or opened on its own) has no list
        // to page; → at its end brings in the artist's gallery instead.
        return tab.NavList.Count <= 1 ? ArtistPager(tab.Card?.UserId) : PagerFor(tab.Source);
    }

    /// <summary>
    /// Builds the dropdown contents, in this order:
    /// <list type="number">
    /// <item>This submission — only the artwork currently open (its pages live on the page strip).</item>
    /// <item>Each collage tab, by name.</item>
    /// <item>The gallery grouped per artist, collage-only artworks excluded.</item>
    /// <item>Everything, collages included.</item>
    /// </list>
    /// </summary>
    private List<StripSource> BuildSources()
    {
        var sources = new List<StripSource>();
        if (_gallery is null) return sources;

        var active = _gallery.SelectedViewerTab;

        // 1. Just this submission. Previously "This tab" meant the tab's whole nav list, which is
        //    what made the picker confusing — opening one artwork appeared to select a hundred.
        var currentCard = _gallery.InlineViewerCard ?? active?.Card;
        if (currentCard != null)
            sources.Add(new StripSource { Label = LocalizationService.Instance["Viewer_StripThisSubmission"], Items = [currentCard], IsThisSubmission = true });

        // 1b. Viewer Tab Groups — lets you browse and download any colored tab group in fullscreen.
        foreach (var group in _gallery.ViewerTabGroups)
        {
            var groupTabs = _gallery.ViewerTabs.Where(t => t.GroupId == group.Id).ToList();
            if (groupTabs.Count == 0) continue;

            var seenInGroup = new HashSet<string>(StringComparer.Ordinal);
            var groupCards = new List<ArtworkCardViewModel>();
            foreach (var tab in groupTabs)
            {
                if (tab.IsCollage)
                {
                    foreach (var c in tab.CollageItems)
                        if (!string.IsNullOrEmpty(c.Id) && seenInGroup.Add(c.Id))
                            groupCards.Add(c);
                }
                else if (tab.Card is { } c && !string.IsNullOrEmpty(c.Id) && seenInGroup.Add(c.Id))
                {
                    groupCards.Add(c);
                }
            }
            if (groupCards.Count == 0) continue;

            var groupLabel = string.IsNullOrWhiteSpace(group.Name) ? "Group" : group.Name;
            var prefix = active?.GroupId == group.Id ? "● Group: " : "Group: ";
            sources.Add(new StripSource
            {
                Label = prefix + groupLabel,
                Items = groupCards,
                Group = group,
            });
        }

        // 1c. Gallery Artist Tab Groups — strictly the artist tabs in each Gallery group.
        foreach (var group in _gallery.ArtistTabGroups)
        {
            var memberTabs = _gallery.ArtistTabs.Where(t => t.GroupId == group.Id && !t.IsBlank && !string.IsNullOrWhiteSpace(t.UserId)).ToList();
            if (memberTabs.Count == 0) continue;

            var seenInGroup = new HashSet<string>(StringComparer.Ordinal);
            var groupCards = new List<ArtworkCardViewModel>();
            var uncachedUserIds = new List<string>();
            foreach (var artistTab in memberTabs)
            {
                if (_gallery.SelectedArtist?.UserId == artistTab.UserId)
                {
                    foreach (var c in _gallery.VisibleArtworks)
                        if (c.UserId == artistTab.UserId && !string.IsNullOrEmpty(c.Id) && seenInGroup.Add(c.Id))
                            groupCards.Add(c);
                }
                else if (_gallery.GetCachedArtworksForArtist(artistTab.UserId) is { } cached)
                {
                    foreach (var c in cached.Cards)
                        if (!string.IsNullOrEmpty(c.Id) && seenInGroup.Add(c.Id))
                            groupCards.Add(c);
                }
                else if (!string.IsNullOrWhiteSpace(artistTab.UserId))
                {
                    uncachedUserIds.Add(artistTab.UserId);
                }
            }

            SectionPager? groupPager = uncachedUserIds.Count > 0
                ? new SectionPager(
                    () => uncachedUserIds.Any(uid => _gallery.SelectedArtist?.UserId != uid && _gallery.GetCachedArtworksForArtist(uid) is null),
                    async () =>
                    {
                        var nextUid = uncachedUserIds.FirstOrDefault(uid => _gallery.SelectedArtist?.UserId != uid && _gallery.GetCachedArtworksForArtist(uid) is null);
                        if (nextUid != null) await _gallery.LoadArtistByIdAsync(nextUid);
                    },
                    () =>
                    {
                        var ids = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var artistTab in memberTabs)
                        {
                            if (_gallery.SelectedArtist?.UserId == artistTab.UserId)
                            {
                                foreach (var c in _gallery.VisibleArtworks)
                                    if (c.UserId == artistTab.UserId && !string.IsNullOrEmpty(c.Id)) ids.Add(c.Id);
                            }
                            else if (_gallery.GetCachedArtworksForArtist(artistTab.UserId) is { } cached)
                            {
                                foreach (var c in cached.Cards)
                                    if (!string.IsNullOrEmpty(c.Id)) ids.Add(c.Id);
                            }
                        }
                        return ids.Count;
                    },
                    null)
                : null;

            var groupLabel = string.IsNullOrWhiteSpace(group.Name) ? "Group" : group.Name;
            sources.Add(new StripSource
            {
                Label = $"Gallery Group: {groupLabel}",
                Items = groupCards,
                Group = group,
                Pager = groupPager,
            });
        }

        // 2. Every collage tab, individually, so you can hop straight between collages.
        foreach (var tab in _gallery.ViewerTabs.Where(t => t.IsCollage))
        {
            var items = tab.CollageItems.ToList();
            if (items.Count == 0) continue;
            var prefix = ReferenceEquals(tab, active) ? "● ⊞ " : "⊞ ";
            sources.Add(new StripSource { Label = prefix + tab.Header, Items = items });
        }

        // 3. Every other open tab, labelled by the section it came from. ViewerTab.Source records
        //    that ("Rankings", "Discover", "Pixivision", "Bookmarks", "Search"…), so a tab opened
        //    from Rankings offers the ranking list rather than being lumped into a gallery group.
        //    These lists already hold fully-loaded cards, so nothing is re-fetched.
        var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tab in _gallery.ViewerTabs.Where(t => !t.IsCollage))
        {
            if (tab.NavList.Count <= 1) continue;   // a lone card is already "This submission"
            var section = SectionLabel(tab.Source);
            var label = string.IsNullOrWhiteSpace(section) ? tab.Header : $"{section}: {tab.Header}";
            if (ReferenceEquals(tab, active)) label = "● " + label;
            if (!seenLabels.Add(label)) continue;

            var pager = PagerFor(tab.Source);
            string? tabArtistId = tab.Source.StartsWith("Gallery:", StringComparison.Ordinal)
                ? tab.Source["Gallery:".Length..]
                : null;
            sources.Add(new StripSource
            {
                Label = label,
                Items = tab.NavList.ToList(),
                Pager = pager,
                ArtistUserId = !string.IsNullOrWhiteSpace(tabArtistId) ? tabArtistId : null,
                TotalAvailable = pager?.Total is { } t && t > tab.NavList.Count ? t : null,
            });
        }

        // 4. Whatever each section is currently showing, even if no tab was opened from it.
        AddSectionSources(sources, seenLabels);

        // 5. Gallery artworks per artist, excluding collages.
        sources.AddRange(BuildArtistGroups());

        // 6. Absolutely everything, collages included. Also pageable, so "Load all" is available
        //    without having to switch to the artist's group first.
        var everything = BuildEverythingList();
        if (everything.Count > 0)
            sources.Add(new StripSource
            {
                Label = LocalizationService.Instance["Viewer_StripEverything"],
                Items = everything,
                Pager = GalleryPager(),
            });

        return sources;
    }

    /// <summary>
    /// Friendly section name for a <see cref="ViewerTab.Source"/>. Gallery sources carry an artist
    /// id suffix ("Gallery:12345"), which isn't worth showing.
    /// </summary>
    private static string SectionLabel(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return "";
        var head = source.Split(':')[0];
        return head switch
        {
            "Gallery"     => "Gallery",
            "Rankings"    => "Rankings",
            "Discover"    => "Discover",
            "Pixivision"  => "Pixivision",
            "Bookmarks"   => "Bookmarks",
            "Search"      => "Search",
            "Collection"  => "Collection",
            "Collage"     => "Collage",
            "Viewed"      => "Viewed history",
            _             => head,
        };
    }

    /// <summary>
    /// Adds whatever each section is currently displaying, so the dropdown reflects where the user
    /// has actually been browsing even when they never opened a tab from there.
    /// <para>
    /// Each section is resolved independently and guarded: these view models are optional
    /// singletons, and one not being registered yet must not take out the whole dropdown.
    /// Rankings is intentionally absent — it stores RankingCardViewModel, and converting those
    /// would mint fresh cards with no loaded thumbnails; its opened tabs are covered above.
    /// </para>
    /// </summary>
    private static void AddSectionSources(List<StripSource> sources, HashSet<string> seenLabels)
    {
        void AddSet(string label, IEnumerable<ArtworkCardViewModel>? items)
        {
            if (items is null) return;
            var list = items.Where(c => !string.IsNullOrEmpty(c.Id)).ToList();
            if (list.Count <= 1) return;
            if (!seenLabels.Add(label)) return;
            sources.Add(new StripSource { Label = label, Items = list });
        }

        static void Safely(Action action)
        {
            try { action(); } catch { /* section unavailable — skip it */ }
        }

        Safely(() =>
        {
            var vm = AppServices.Get<BookmarksViewModel>();
            AddSet("Bookmarks: Public", vm.FilteredPublic);
            AddSet("Bookmarks: Private", vm.FilteredPrivate);
            AddSet("Bookmarks: Local favorites", vm.FilteredFavorites);
        });

        Safely(() =>
        {
            var vm = AppServices.Get<DiscoverViewModel>();
            AddSet("Discover: Recommended", vm.FilteredWorks);
            AddSet("Discover: Artist works", vm.FilteredArtistWorks);
        });

        Safely(() => AddSet("Pixivision: Featured", AppServices.Get<PixivisionViewModel>().FeaturedWorks));
        Safely(() => AddSet("Search: Results", AppServices.Get<GlobalSearchViewModel>().DisplayResults));
        Safely(() => AddSet("Collection", AppServices.Get<CollectionsViewModel>().Works));
    }

    /// <summary>
    /// Gallery/tab artworks grouped by artist, deliberately excluding anything that only exists in
    /// a collage — collages get their own entries, and mixing them in here would double-count.
    /// The artist of the artwork currently open is listed first; the rest follow by size.
    /// </summary>
    private List<StripSource> BuildArtistGroups()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pool = new List<ArtworkCardViewModel>();

        void Add(ArtworkCardViewModel? card)
        {
            if (card is null || string.IsNullOrEmpty(card.Id)) return;
            if (seen.Add(card.Id)) pool.Add(card);
        }

        foreach (var tab in _gallery.ViewerTabs.Where(t => !t.IsCollage))
        {
            Add(tab.Card);
            foreach (var card in tab.NavList) Add(card);
        }

        // VisibleArtworks, not FilteredArtworks: the latter is *paginated*
        // (Skip/Take ItemsPerPage, default 50), so reading it capped every artist group at one
        // page no matter how much had actually been loaded.
        foreach (var card in _gallery.VisibleArtworks) Add(card);

        // Also pull cached artworks from all other open Gallery artist tabs (grouped or ungrouped)
        // with zero extra network calls, and track any open tabs that haven't been loaded yet.
        var openArtistTabsById = new Dictionary<string, GalleryArtistTab>(StringComparer.Ordinal);
        foreach (var artistTab in _gallery.ArtistTabs)
        {
            if (artistTab.IsBlank || string.IsNullOrWhiteSpace(artistTab.UserId)) continue;
            openArtistTabsById.TryAdd(artistTab.UserId, artistTab);
            if (_gallery.GetCachedArtworksForArtist(artistTab.UserId) is { } cached)
            {
                foreach (var card in cached.Cards) Add(card);
            }
        }

        // Group by UserId, not display name. Names can be blank, duplicated, or differ between an
        // artwork's UserName and the followed-artist record's Name — matching on them meant the
        // gallery artist often failed to line up, so "Load all" never appeared.
        static string ArtistKey(ArtworkCardViewModel c) =>
            !string.IsNullOrWhiteSpace(c.UserId) ? c.UserId
            : !string.IsNullOrWhiteSpace(c.UserName) ? c.UserName
            : "unknown";

        static string ArtistLabel(IGrouping<string, ArtworkCardViewModel> g)
        {
            var named = g.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.UserName));
            return named?.UserName ?? g.Key;
        }

        var currentArtistId = (_gallery.InlineViewerCard ?? _gallery.SelectedViewerTab?.Card) is { } cur
            ? ArtistKey(cur)
            : null;

        // The gallery pages artworks in (50 at a time), so a group only holds what's been fetched.
        // Only the artist the gallery is actually browsing can be paged further, and whether more
        // exists comes from CanLoadMore — ArtworksTotal is just for the nicer "50 of 112" label.
        var galleryArtistId = _gallery.SelectedArtist?.UserId;

        var groups = pool
            .GroupBy(ArtistKey)
            // Current artist first so the common case is right at the top, then biggest groups.
            .OrderByDescending(g => g.Key == currentArtistId)
            .ThenByDescending(g => g.Count())
            .Select(g =>
            {
                int? totalAvail = null;
                if (g.Key == galleryArtistId && _gallery.CanLoadMore && _gallery.ArtworksTotal > g.Count())
                    totalAvail = _gallery.ArtworksTotal;
                else if (_gallery.GetCachedArtworksForArtist(g.Key) is { CanMore: true } cached && cached.TotalIds > g.Count())
                    totalAvail = cached.TotalIds;

                return new StripSource
                {
                    Label = string.Format(LocalizationService.Instance["Viewer_StripArtistAll"], ArtistLabel(g)),
                    Items = g.ToList(),
                    // Any artist can be paged: one the Gallery isn't showing is loaded there first.
                    Pager = g.Any(c => c.UserId == g.Key) ? ArtistPager(g.Key) : null,
                    IsCurrentArtist = g.Key == currentArtistId,
                    ArtistUserId = g.Any(c => c.UserId == g.Key) ? g.Key : null,
                    TotalAvailable = totalAvail,
                };
            })
            .ToList();

        // Include any open Gallery artist tabs that haven't been loaded into _artworkCache yet
        // so every unique gallery across tabs & groups is discoverable and loadable from fullscreen.
        var coveredKeys = pool.Select(ArtistKey).ToHashSet(StringComparer.Ordinal);
        foreach (var (uid, tab) in openArtistTabsById)
        {
            if (coveredKeys.Contains(uid)) continue;
            groups.Add(new StripSource
            {
                Label = string.Format(LocalizationService.Instance["Viewer_StripArtistAll"], tab.Header),
                Items = [],
                Pager = ArtistPager(uid),
                IsCurrentArtist = uid == currentArtistId,
                ArtistUserId = uid,
            });
        }

        return groups;
    }

    /// <summary>
    /// The broadest scope: collage tiles, every tab's own artwork, every tab's full nav list, and
    /// finally the current gallery — so a single-artwork tab contributes the whole list it was
    /// opened from rather than just the one image it happens to be showing.
    /// </summary>
    private IReadOnlyList<ArtworkCardViewModel> BuildEverythingList()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var all = new List<ArtworkCardViewModel>();

        void Add(ArtworkCardViewModel? card)
        {
            if (card is null || string.IsNullOrEmpty(card.Id)) return;
            if (seen.Add(card.Id)) all.Add(card);
        }

        foreach (var tab in _gallery.ViewerTabs)
        {
            if (tab.IsCollage)
                foreach (var card in tab.CollageItems) Add(card);
            else
                Add(tab.Card);

            foreach (var card in tab.NavList) Add(card);
        }

        // VisibleArtworks is the full loaded set; FilteredArtworks is only the current page.
        foreach (var card in _gallery.VisibleArtworks) Add(card);

        return all;
    }

    /// <summary>
    /// The tab that actually owns <paramref name="card"/>, so clicking a strip entry can select
    /// that tab rather than retargeting whichever tab happens to be active.
    /// </summary>
    private ViewerTab? FindOwningTab(ArtworkCardViewModel card)
    {
        if (_gallery is null || string.IsNullOrEmpty(card.Id)) return null;

        // If a Viewer Tab Group is currently selected in the strip, prefer a tab in that group
        // so copied artworks stay inside the group being browsed.
        var activeGroupId = (ArtworkSourceCombo?.SelectedItem as StripSource)?.Group?.Id;
        if (!string.IsNullOrEmpty(activeGroupId))
        {
            foreach (var tab in _gallery.ViewerTabs.Where(t => t.GroupId == activeGroupId))
            {
                if (tab.IsCollage)
                {
                    if (tab.CollageItems.Any(c => c.Id == card.Id)) return tab;
                }
                else if (tab.Card?.Id == card.Id)
                {
                    return tab;
                }
            }
        }

        foreach (var tab in _gallery.ViewerTabs)
        {
            if (tab.IsCollage)
            {
                if (tab.CollageItems.Any(c => c.Id == card.Id)) return tab;
            }
            else if (tab.Card?.Id == card.Id)
            {
                return tab;
            }
        }
        return null;
    }

    private CancellationTokenSource? _stripThumbCts;

    private void OnArtworkStripToggled(object? sender, RoutedEventArgs e)
    {
        if (ArtworkStrip is null) return;
        var show = ArtworkStripToggle?.IsChecked == true;

        ArtworkStrip.Height = ArtworkStripHeight;
        ArtworkStrip.IsVisible = show;

        if (show) PopulateSourceCombo();
        RefreshArtworkStrip(show);
        LayoutArtworkStrip();
        ShowArtworksToggle();
    }

    /// <summary>
    /// Rebuilds the "Show" dropdown. Re-selects the entry the user was already on where possible,
    /// so reopening the strip (or opening it after switching tabs) doesn't silently reset the view.
    /// </summary>
    private void PopulateSourceCombo(StripSource? preferred = null)
    {
        if (ArtworkSourceCombo is null) return;

        var previous = preferred ?? ArtworkSourceCombo.SelectedItem as StripSource;
        var previousLabel = previous?.Label;
        var previousBareLabel = previousLabel?.StartsWith("● ", StringComparison.Ordinal) == true
            ? previousLabel[2..]
            : previousLabel;
        var previousGroupId = previous?.Group?.Id;
        var previousArtistId = previous?.ArtistUserId;
        var previousLabels = (ArtworkSourceCombo.ItemsSource as IEnumerable<StripSource>)?
            .Select(s => s.Label).ToHashSet() ?? [];
        var sources = DropDuplicateSources(BuildSources());

        _suppressSourceChanged = true;
        ArtworkSourceCombo.ItemsSource = sources;

        static string StripDot(string label) =>
            label.StartsWith("● ", StringComparison.Ordinal) ? label[2..] : label;

        var restored = previous is null
            ? null
            : (previousGroupId != null ? sources.FirstOrDefault(s => s.Group?.Id == previousGroupId) : null)
              ?? (previousArtistId != null ? sources.FirstOrDefault(s => s.ArtistUserId == previousArtistId) : null)
              ?? (previousLabel != null ? sources.FirstOrDefault(s => s.Label == previousLabel) : null)
              ?? (previousBareLabel != null ? sources.FirstOrDefault(s => StripDot(s.Label) == previousBareLabel) : null);
        // Loading the gallery turned the single artwork's tab into a gallery tab: follow it rather
        // than staying on the one-artwork entry (or an artist entry the tab now duplicates).
        // Never override an explicitly selected Tab Group or Artist source.
        if (previousLabel != null
            && (restored is null || (restored.Group is null && restored.ArtistUserId is null && restored.Items.Count <= 1))
            && sources.FirstOrDefault(s => s.Label.StartsWith("● ", StringComparison.Ordinal)
                                          && !previousLabels.Contains(s.Label)) is { } grown)
            restored = grown;
        // First time: start on the tab being viewed (marked ●) so the strip shows its artworks,
        // rather than "This submission" with a single thumbnail.
        ArtworkSourceCombo.SelectedItem = restored
            ?? sources.FirstOrDefault(s => s.Label.StartsWith("● ", StringComparison.Ordinal))
            ?? sources.FirstOrDefault(s => s.IsCurrentArtist)
            ?? sources.FirstOrDefault(s => !s.IsThisSubmission)
            ?? sources.FirstOrDefault();
        _suppressSourceChanged = false;

        _selectedSourceItems = (ArtworkSourceCombo.SelectedItem as StripSource)?.Items;
        UpdateStripHint();
    }

    /// <summary>Drops sources listing the same artworks as an earlier one, in any order — e.g. a restored
    /// tab that joined the artist's gallery and that artist's "(all)" entry. Groups, open artist galleries,
    /// and "Everything" are preserved so switching or paging never loses them.</summary>
    private static List<StripSource> DropDuplicateSources(List<StripSource> sources)
    {
        var everything = LocalizationService.Instance["Viewer_StripEverything"];
        var seenItemSets = new HashSet<string>();
        var seenArtistIds = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<StripSource>(sources.Count);
        foreach (var s in sources)
        {
            if (s.Group != null || s.Label == everything)
            {
                result.Add(s);
                continue;
            }
            if (!string.IsNullOrEmpty(s.ArtistUserId))
            {
                if (seenArtistIds.Add(s.ArtistUserId))
                {
                    if (s.Items.Count > 1)
                        seenItemSets.Add(string.Join(",", s.Items.Select(c => c.Id).Order(StringComparer.Ordinal)));
                    result.Add(s);
                }
                continue;
            }
            if (s.Items.Count <= 1 || seenItemSets.Add(string.Join(",", s.Items.Select(c => c.Id).Order(StringComparer.Ordinal))))
                result.Add(s);
        }
        return result;
    }

    private bool _suppressSourceChanged;
    private readonly HashSet<string> _stripSelectedIds = new(StringComparer.Ordinal);
    private string? _stripSelectionAnchorId;

    private async void OnArtworkSourceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSourceChanged) return;
        var source = ArtworkSourceCombo?.SelectedItem as StripSource;
        _selectedSourceItems = source?.Items;
        UpdateStripHint();
        RefreshArtworkStrip(ArtworkStrip?.IsVisible == true);

        // If the user picked an unvisited Artist tab whose gallery hasn't been fetched yet,
        // automatically load its first page so the strip populates immediately instead of staying empty.
        if (source is { Items.Count: 0, CanPageMore: true })
            await PageSourceAsync(maxPages: 1);
    }

    private void UpdateStripHint()
    {
        var source = ArtworkSourceCombo?.SelectedItem as StripSource;
        var count = _selectedSourceItems?.Count ?? 0;
        UpdateR18FilterVisibility();

        if (ArtworkStripHint != null)
        {
            ArtworkStripHint.Text = count == 0
                ? string.Empty
                : StripList().Count == 0
                    ? LocalizationService.Instance["Viewer_StripNoR18Match"]
                    : LocalizationService.Instance["Viewer_StripHint"];
        }

        // Offer paging whenever the selected source's section supports it.
        var canPage = source?.CanPageMore == true;

        if (LoadMoreButton != null)
        {
            LoadMoreButton.IsVisible = canPage;
            LoadMoreButton.Content = Pikura.Avalonia.Localization.LocalizationService.Instance["Collections_LoadMore"];
        }

        if (LoadAllButton != null)
        {
            LoadAllButton.IsVisible = canPage;
            if (canPage)
            {
                LoadAllButton.Content = source!.TotalAvailable is { } total
                    ? string.Format(LocalizationService.Instance["Viewer_StripLoadAllCount"], total)
                    : LocalizationService.Instance["Viewer_StripLoadAll"];
            }
        }

        if (DownloadGroupButton != null)
        {
            var group = source?.Group;
            DownloadGroupButton.IsVisible = group != null;
            if (group != null)
            {
                var label = string.IsNullOrWhiteSpace(group.Name) ? "Group" : group.Name;
                DownloadGroupButton.Content = $"Download \"{label}\"";
            }
        }

        UpdateStripDownloadButtons();
    }

    private void UpdateStripDownloadButtons()
    {
        var loaded = StripList();
        var loadedIds = loaded.Select(c => c.Id).Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);
        _stripSelectedIds.RemoveWhere(id => !loadedIds.Contains(id));

        if (DownloadSelectedButton != null)
        {
            var selectedCount = _stripSelectedIds.Count;
            DownloadSelectedButton.IsVisible = selectedCount > 0;
            if (selectedCount > 0)
                DownloadSelectedButton.Content = $"Download selected ({selectedCount})";
        }

        if (DownloadLoadedButton != null)
        {
            var source = ArtworkSourceCombo?.SelectedItem as StripSource;
            // When a Tab Group is active, Download "<Group>" already covers the whole loaded group.
            var showLoaded = loaded.Count > 0 && source?.Group == null;
            DownloadLoadedButton.IsVisible = showLoaded;
            if (showLoaded)
                DownloadLoadedButton.Content = $"Download loaded ({loaded.Count})";
        }
    }

    private async void OnDownloadSelectedClicked(object? sender, RoutedEventArgs e)
    {
        if (_gallery is null || _stripSelectedIds.Count == 0) return;
        var selected = StripList().Where(c => _stripSelectedIds.Contains(c.Id)).ToList();
        if (selected.Count == 0) return;

        var group = (ArtworkSourceCombo?.SelectedItem as StripSource)?.Group;
        var folder = group != null ? (string.IsNullOrWhiteSpace(group.Name) ? "Group" : group.Name) : null;
        ShowEdgeNoteText($"Queueing {selected.Count} selected artwork(s)…");
        var count = await _gallery.DownloadArtworkCardsAsync(selected, folderName: folder, jobName: $"Selected ({selected.Count})");
        ShowEdgeNoteText(count > 0
            ? $"Queued {count} selected artwork(s)"
            : "No downloadable artworks selected");
    }

    private async void OnDownloadLoadedClicked(object? sender, RoutedEventArgs e)
    {
        if (_gallery is null) return;
        var loaded = StripList();
        if (loaded.Count == 0) return;

        var source = ArtworkSourceCombo?.SelectedItem as StripSource;
        var folder = source?.Group != null
            ? (string.IsNullOrWhiteSpace(source.Group.Name) ? "Group" : source.Group.Name)
            : null;
        var label = source?.Label?.TrimStart('●', '⊞', ' ') ?? $"Loaded ({loaded.Count})";
        ShowEdgeNoteText($"Queueing {loaded.Count} loaded artwork(s)…");
        var count = await _gallery.DownloadArtworkCardsAsync(loaded, folderName: folder, jobName: label);
        ShowEdgeNoteText(count > 0
            ? $"Queued {count} loaded artwork(s)"
            : "No downloadable artworks loaded");
    }

    private async void OnDownloadGroupClicked(object? sender, RoutedEventArgs e)
    {
        if (_gallery is null) return;
        // Download both Viewer Tab Groups and Gallery Artist Tab Groups cleanly.
        var source = ArtworkSourceCombo?.SelectedItem as StripSource;
        var group = source?.Group;
        if (group is null) return;

        var label = string.IsNullOrWhiteSpace(group.Name) ? "Group" : group.Name;
        ShowEdgeNoteText($"Downloading group \"{label}\"…");
        var count = _gallery.ViewerTabGroups.Contains(group)
            ? await _gallery.DownloadViewerTabGroupAsync(group, intoGroupFolder: true)
            : await _gallery.DownloadArtworkCardsAsync(source!.Items, folderName: label, jobName: label);
        ShowEdgeNoteText(count > 0
            ? $"Queued {count} artwork(s) from \"{label}\""
            : $"No downloadable artworks in \"{label}\"");
    }

    private void ShowEdgeNoteText(string text)
    {
        if (EdgeNote == null || EdgeNoteText == null) return;
        EdgeNoteText.Text = text;
        EdgeNote.IsVisible = true;
        var token = ++_edgeNoteToken;
        DispatcherTimer.RunOnce(() => { if (token == _edgeNoteToken) EdgeNote.IsVisible = false; }, TimeSpan.FromSeconds(2.5));
    }

    /// <summary>
    /// Pages in the artist's remaining artworks, then rebuilds the strip so it covers the whole
    /// gallery rather than just the first page the gallery happened to have loaded.
    /// </summary>
    // async void is required here: Avalonia's Click expects EventHandler<RoutedEventArgs>.
    // PageSourceAsync swallows its own exceptions, so nothing can escape onto the UI thread.

    /// <summary>Fetches a single further page of the selected source.</summary>
    private async void OnLoadMoreClicked(object? sender, RoutedEventArgs e)
        => await PageSourceAsync(maxPages: 1);

    /// <summary>Fetches every remaining page of the selected source.</summary>
    private async void OnLoadAllClicked(object? sender, RoutedEventArgs e)
        => await PageSourceAsync(maxPages: 200);

    /// <summary>
    /// Pages the selected source one request at a time, stopping early if a page brings nothing
    /// new. Driving the loop here (rather than calling a section's own "load all") means we can
    /// detect no-progress, refresh the strip between pages so the growth is visible, and work
    /// identically for Gallery, Rankings and Bookmarks.
    /// </summary>
    private async Task PageSourceAsync(int maxPages)
    {
        var selected = ArtworkSourceCombo?.SelectedItem as StripSource;
        var pager = selected?.Pager;
        if (pager is null) return;

        if (LoadMoreButton != null) LoadMoreButton.IsEnabled = false;
        if (LoadAllButton != null) LoadAllButton.IsEnabled = false;

        try
        {
            for (var page = 0; page < maxPages && pager.CanMore(); page++)
            {
                var before = pager.Count();
                if (LoadAllButton != null) LoadAllButton.Content = string.Format(LocalizationService.Instance["Viewer_StripLoading"], before);

                await pager.LoadMore();

                // Nothing new came back — stop rather than loop forever.
                if (pager.Count() <= before) break;

                // Refresh as we go so the strip visibly fills up, keeping the paged source selected.
                PopulateSourceCombo(selected);
                RefreshArtworkStrip(ArtworkStrip?.IsVisible == true);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Paging from fullscreen strip failed: {ex}");
        }
        finally
        {
            if (LoadMoreButton != null) LoadMoreButton.IsEnabled = true;
            if (LoadAllButton != null) LoadAllButton.IsEnabled = true;
            // Final rebuild so every source — including "Everything" — reflects the new totals,
            // while staying locked on the source the user paged.
            PopulateSourceCombo(selected);
            RefreshArtworkStrip(ArtworkStrip?.IsVisible == true);
        }
    }

    /// <summary>Repopulates the strip for the current scope and starts fetching missing thumbnails.
    /// Any in-flight thumbnail run is cancelled first so switching scope doesn't stack downloads.</summary>
    private void RefreshArtworkStrip(bool show)
    {
        _stripThumbCts?.Cancel();
        _stripThumbCts?.Dispose();
        _stripThumbCts = null;

        if (!show || ArtworkStripList is null) return;

        UpdateR18FilterVisibility();
        var list = StripList();
        ArtworkStripList.ItemsSource = list;
        _stripThumbCts = new CancellationTokenSource();
        _ = LoadStripThumbnailsAsync(list, IndexOfCurrent(list), _stripThumbCts.Token);
        HighlightStripCurrent();
    }

    private int IndexOfCurrent(IReadOnlyList<ArtworkCardViewModel> list)
    {
        var id = _gallery?.InlineViewerCard?.Id;
        if (id == null) return 0;
        for (var i = 0; i < list.Count; i++)
            if (list[i].Id == id) return i;
        return 0;
    }

    /// <summary>The strip is virtualized, so its buttons are created and recycled as it scrolls —
    /// mark the current artwork whenever a button is bound to a new card.</summary>
    private void OnStripItemDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is Button b)
            b.Classes.Set("current", b.DataContext is ArtworkCardViewModel c && c.Id == _gallery?.InlineViewerCard?.Id);
    }

    /// <summary>Outlines the artwork being viewed in the strip and scrolls it into view. Posted
    /// so it runs after the strip has created its thumbnails.</summary>
    private void HighlightStripCurrent()
    {
        if (ArtworkStrip?.IsVisible != true || ArtworkStripList is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            var id = _gallery?.InlineViewerCard?.Id;
            // Realize the current artwork's button first — off-screen ones don't exist yet.
            if (ArtworkStripList.ItemsSource is IReadOnlyList<ArtworkCardViewModel> items)
                ArtworkStripList.ScrollIntoView(IndexOfCurrent(items));
            Button? current = null;
            foreach (var b in ArtworkStripList.GetVisualDescendants().OfType<Button>())
            {
                if (!b.Classes.Contains("stripItem")) continue;
                var tagId = b.Tag as string;
                var on = id != null && Equals(tagId, id);
                b.Classes.Set("current", on);
                b.Classes.Set("selected", tagId != null && _stripSelectedIds.Contains(tagId));
                if (on) current ??= b;
            }
            current?.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Fills in any strip thumbnails that aren't already decoded, so a whole-gallery list shows
    /// real images instead of empty boxes.
    /// <para>
    /// Fetched in small batches rather than all at once: a gallery list can run to hundreds of
    /// artworks, and firing every request together saturates the shared image loader — starving
    /// the full-resolution image the user is actually looking at. Cancelled when the strip is
    /// hidden or the window closes so a big list doesn't keep downloading in the background.
    /// </para>
    /// </summary>
    private static async Task LoadStripThumbnailsAsync(IReadOnlyList<ArtworkCardViewModel> list, int startIndex, CancellationToken ct)
    {
        var loader = AppServices.Get<Pikura.Core.Services.PixivImageLoader>();
        if (loader is null) return;

        const int batchSize = 8;
        // Nearest the artwork on screen first — that's the part of the strip being looked at.
        var pending = list.Select((c, i) => (c, i))
            .Where(x => x.c.Thumbnail is null)
            .OrderBy(x => Math.Abs(x.i - startIndex))
            .Select(x => x.c)
            .ToList();

        for (var i = 0; i < pending.Count; i += batchSize)
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                await Task.WhenAll(pending.Skip(i).Take(batchSize).Select(c => c.LoadThumbnailAsync(loader)));
            }
            catch
            {
                // An individual thumbnail failing just leaves that one tile blank.
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _hudHideTimer?.Stop();
        if (_gallery is not null) AppServices.Get<SettingsService>().Changed -= OnSettingsChanged;
        _stripThumbCts?.Cancel();
        _stripThumbCts?.Dispose();
        _stripThumbCts = null;
    }

    private readonly DispatcherTimer? _hudHideTimer;
    private Point? _lastHudPointerPos;

    private void OnWindowPointerMoved(object? sender, PointerEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (_lastHudPointerPos is { } prev
            && Math.Abs(pos.X - prev.X) < 1.0
            && Math.Abs(pos.Y - prev.Y) < 1.0)
            return;

        _lastHudPointerPos = pos;
        ShowArtworksToggle();
    }

    private void ShowArtworksToggle()
    {
        if (ArtworkStripToggle != null)
        {
            ArtworkStripToggle.Opacity = 1;
            ArtworkStripToggle.IsHitTestVisible = true;
        }
        if (_hudHideTimer != null)
        {
            _hudHideTimer.Stop();
            _hudHideTimer.Start();
        }
    }

    private void OnHudHideTimerTick(object? sender, EventArgs e)
    {
        if (ArtworkStripToggle == null) return;
        // Keep the button visible while hovered directly or while the artwork strip is open.
        if (ArtworkStripToggle.IsPointerOver || ArtworkStripToggle.IsChecked == true) return;
        _hudHideTimer?.Stop();
        ArtworkStripToggle.Opacity = 0;
        ArtworkStripToggle.IsHitTestVisible = false;
    }

    private void OnArtworkStripItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ArtworkCardViewModel card || string.IsNullOrEmpty(card.Id)) return;
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (!_stripSelectedIds.Remove(card.Id))
                _stripSelectedIds.Add(card.Id);
            _stripSelectionAnchorId = card.Id;
            UpdateStripDownloadButtons();
            HighlightStripCurrent();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            var list = StripList();
            var anchorId = _stripSelectionAnchorId ?? _gallery?.InlineViewerCard?.Id;
            var start = -1;
            var end = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Id == anchorId) start = i;
                if (list[i].Id == card.Id) end = i;
            }
            if (start < 0) start = end;
            if (start >= 0 && end >= 0)
            {
                if (start > end) (start, end) = (end, start);
                _stripSelectedIds.Clear();
                for (int i = start; i <= end; i++)
                    if (!string.IsNullOrEmpty(list[i].Id))
                        _stripSelectedIds.Add(list[i].Id);
                UpdateStripDownloadButtons();
                HighlightStripCurrent();
                e.Handled = true;
            }
        }
    }

    private void OnArtworkStripClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ArtworkCardViewModel card) return;
        if (_gallery is null) return;
        if (_stripSelectedIds.Count > 0)
        {
            _stripSelectedIds.Clear();
            UpdateStripDownloadButtons();
        }
        _stripSelectionAnchorId = card.Id;
        ShowCard(card, card.Thumbnail);
        // Keep the strip populated with the same scoped list after navigating.
        if (ArtworkStripList != null) ArtworkStripList.ItemsSource = StripList();
        HighlightStripCurrent();
    }

    /// <summary>Shows <paramref name="card"/> here and in the tab behind fullscreen. Shared by the
    /// strip and the arrow keys so both pick the same tab.</summary>
    private void ShowCard(ArtworkCardViewModel card, Bitmap? seed = null)
    {
        // Select the tab that owns this artwork rather than retargeting the active one. Without
        // this, clicking an artwork belonging to another tab rewrote the current tab's card — so a
        // single-artwork tab could never actually be reached from the strip.
        var owning = FindOwningTab(card);
        if (owning != null)
        {
            _gallery.SelectedViewerTab = owning;
            owning.NavigateTo(card);
            // A collage tab has to be told it's showing one item, or it springs back to the grid.
            if (owning.IsCollage) owning.IsViewingCollageItem = true;
        }
        else
        {
            // Not open in any tab (e.g. reached via the gallery-wide scope) — navigate in place.
            _gallery.SelectedViewerTab?.NavigateTo(card);
        }

        _gallery.InlineViewerCard = card;

        // Reset zoom/pan so the incoming artwork isn't shown at the previous one's transform.
        _scale = 1.0;
        _imgX = _imgY = _imgW = _imgH = 0;
        if (Image != null) { Image.Width = 0; Image.Height = 0; }

        AttachViewModel(new ArtworkViewerViewModel(card.Artwork, _gallery, this), seed);
        LayoutArtworkStrip();
        HighlightStripCurrent();
    }

    /// <summary>
    /// Opens the right-clicked artwork as its own viewer tab rather than navigating this window to
    /// it, then exits fullscreen so the new tab is visible. Left-click still navigates in place.
    /// </summary>
    private void OnStripItemContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || _gallery is null) return;
        if ((menu.PlacementTarget as Control)?.DataContext is not ArtworkCardViewModel card) return;

        menu.Items.Clear();

        var openNewTab = new MenuItem { Header = LocalizationService.Instance["Gallery_OpenInNewTab_2"] };
        openNewTab.Click += (_, _) =>
        {
            var list = StripList();
            _gallery.OpenInNewTab(card, list, list.Count, source: _gallery.SelectedViewerTab?.Source ?? "Gallery");
            _gallery.ShowPreview = true;
            Close();
        };
        menu.Items.Add(openNewTab);

        menu.Items.Add(new Separator());

        var dlThis = new MenuItem { Header = "Download this artwork" };
        dlThis.Click += async (_, _) =>
        {
            ShowEdgeNoteText("Queueing artwork download…");
            var count = await _gallery.DownloadArtworkCardsAsync([card], jobName: card.Title);
            ShowEdgeNoteText(count > 0 ? "Queued artwork download" : "Cannot download local artwork");
        };
        menu.Items.Add(dlThis);

        if (_stripSelectedIds.Count > 0)
        {
            var selectedCount = _stripSelectedIds.Count;
            var dlSelected = new MenuItem { Header = $"Download selected ({selectedCount})" };
            dlSelected.Click += (_, _) => OnDownloadSelectedClicked(this, new RoutedEventArgs());
            menu.Items.Add(dlSelected);
        }

        var loadedCount = StripList().Count;
        if (loadedCount > 1)
        {
            var dlLoaded = new MenuItem { Header = $"Download loaded ({loadedCount})" };
            dlLoaded.Click += (_, _) => OnDownloadLoadedClicked(this, new RoutedEventArgs());
            menu.Items.Add(dlLoaded);
        }

        menu.Items.Add(new Separator());

        var owningTab = FindOwningTab(card);
        ViewerTab EnsureTabForCard()
        {
            if (owningTab != null) return owningTab;
            var list = StripList();
            _gallery.OpenInNewTab(card, list, list.Count, source: _gallery.SelectedViewerTab?.Source ?? "Gallery");
            return FindOwningTab(card) ?? _gallery.SelectedViewerTab!;
        }

        var addToGroup = new MenuItem { Header = "Add to group" };
        var newGroupItem = new MenuItem { Header = "New group" };
        newGroupItem.Click += (_, _) =>
        {
            var tab = EnsureTabForCard();
            var group = _gallery.CreateViewerTabGroup(tab);
            PopulateSourceCombo();
            ShowEdgeNoteText($"Added to \"{group.DisplayName}\"");
        };
        addToGroup.Items.Add(newGroupItem);

        if (_gallery.ViewerTabGroups.Count > 0)
        {
            addToGroup.Items.Add(new Separator());
            foreach (var g in _gallery.ViewerTabGroups)
            {
                var captured = g;
                var dot = new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(5),
                    Background = captured.Brush,
                };
                var gItem = new MenuItem
                {
                    Header = string.IsNullOrWhiteSpace(captured.Name) ? "Group" : captured.Name,
                    Icon = dot,
                };
                gItem.Click += (_, _) =>
                {
                    var tab = EnsureTabForCard();
                    _gallery.AddViewerTabsToGroup([tab], captured);
                    PopulateSourceCombo();
                    ShowEdgeNoteText($"Added to \"{(string.IsNullOrWhiteSpace(captured.Name) ? "Group" : captured.Name)}\"");
                };
                addToGroup.Items.Add(gItem);
            }
        }
        menu.Items.Add(addToGroup);

        if (owningTab?.Group != null)
        {
            var removeFromGroup = new MenuItem { Header = "Remove from group" };
            removeFromGroup.Click += (_, _) =>
            {
                _gallery.RemoveViewerTabFromGroup(owningTab);
                PopulateSourceCombo();
                ShowEdgeNoteText("Removed from group");
            };
            menu.Items.Add(removeFromGroup);
        }
    }

    private void OnOpenArtworkInNewTab(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ArtworkCardViewModel card) return;
        if (_gallery is null) return;

        var list = StripList();
        _gallery.OpenInNewTab(card, list, list.Count, source: _gallery.SelectedViewerTab?.Source ?? "Gallery");
        _gallery.ShowPreview = true;
        Close();
    }

    private void FitToCanvasWhenReady()
    {
        if (Canvas == null) return;
        if (Canvas.Bounds.Width > 0 && Canvas.Bounds.Height > 0)
        {
            FitToCanvas();
            return;
        }
        // Canvas hasn't been laid out yet — retry after the next layout pass.
        void OnLayoutUpdated(object? s, EventArgs _)
        {
            Canvas.LayoutUpdated -= OnLayoutUpdated;
            FitToCanvas();
        }
        Canvas.LayoutUpdated += OnLayoutUpdated;
    }

    private void FitToCanvas()
    {
        if (Canvas == null) return;
        if (DataContext is not ArtworkViewerViewModel vm) return;

        var cw = Canvas.Bounds.Width;
        var ch = Canvas.Bounds.Height;
        if (cw <= 0 || ch <= 0) return;

        if (ContentPixelSize() is not { } size)
        {
            // Ugoira whose first frame hasn't decoded yet: fill the canvas (Stretch=Uniform keeps
            // the aspect) until the real size is known and the fit is redone.
            if (vm.IsUgoira && UgoiraImage != null)
            {
                _scale = 1.0;
                _imgX = _imgY = 0;
                _imgW = cw; _imgH = ch;
                ApplyTransform();
            }
            return;
        }

        var bw = size.Width;
        var bh = size.Height;

        var scX = cw / bw;
        var scY = ch / bh;
        _scale = Math.Min(scX, scY);
        _imgW = bw * _scale;
        _imgH = bh * _scale;
        _imgX = (cw - _imgW) / 2;
        _imgY = (ch - _imgH) / 2;

        ApplyTransform();
    }

    /// <summary>The element showing the artwork: the animated image for ugoira, else the still.</summary>
    private Image? ContentElement()
        => DataContext is ArtworkViewerViewModel { IsUgoira: true } ? UgoiraImage : Image;

    /// <summary>Pixel size of what's on screen — the current page, or the ugoira's frames once
    /// decoded. Null while nothing has loaded yet.</summary>
    private PixelSize? ContentPixelSize()
    {
        if (DataContext is not ArtworkViewerViewModel vm) return null;
        var bmp = vm.IsUgoira ? UgoiraImage?.Source as Bitmap : vm.CurrentPageBitmap;
        return bmp is { PixelSize: { Width: > 0, Height: > 0 } ps } ? ps : null;
    }

    private void ApplyTransform()
    {
        if (ContentElement() is not { } el || Canvas == null) return;

        // Size the image element to its logical display size
        el.Width = _imgW;
        el.Height = _imgH;

        // Position on canvas
        Canvas.SetLeft(el, _imgX);
        Canvas.SetTop(el, _imgY);
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        // Scrolling over the bottom artwork/page strip or any HUD overlay must never zoom the image.
        // For the horizontal strips, translate vertical mouse-wheel ticks into smooth horizontal scrolling.
        if (e.Source is Visual source)
        {
            var inCombo = false;
            var inArtworkStrip = false;
            var inPageStrip = false;
            foreach (var ancestor in source.GetSelfAndVisualAncestors())
            {
                if (ancestor is ComboBox) inCombo = true;
                if (ReferenceEquals(ancestor, ArtworkStrip)) { inArtworkStrip = true; break; }
                if (ReferenceEquals(ancestor, PageStrip)) { inPageStrip = true; break; }
                if (ReferenceEquals(ancestor, Canvas)) break;
            }

            if (inArtworkStrip)
            {
                if (!inCombo && ArtworkStripScroll != null && Math.Abs(e.Delta.Y) > 0 && Math.Abs(e.Delta.X) < 0.01)
                {
                    var max = Math.Max(0, ArtworkStripScroll.Extent.Width - ArtworkStripScroll.Viewport.Width);
                    var next = Math.Clamp(ArtworkStripScroll.Offset.X - e.Delta.Y * 72, 0, max);
                    ArtworkStripScroll.Offset = new Vector(next, ArtworkStripScroll.Offset.Y);
                    e.Handled = true;
                }
                return;
            }

            if (inPageStrip)
            {
                var sv = PageStrip?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                if (sv != null && Math.Abs(e.Delta.Y) > 0 && Math.Abs(e.Delta.X) < 0.01)
                {
                    var max = Math.Max(0, sv.Extent.Width - sv.Viewport.Width);
                    var next = Math.Clamp(sv.Offset.X - e.Delta.Y * 72, 0, max);
                    sv.Offset = new Vector(next, sv.Offset.Y);
                    e.Handled = true;
                }
                return;
            }
        }

        if (IsChromeEvent(e)) return;

        var factor = e.Delta.Y > 0 ? 1.15 : 1.0 / 1.15;
        var pos = e.GetPosition(Canvas);
        ZoomAroundPoint(factor, pos.X, pos.Y);
        e.Handled = true;
    }

    private void ZoomAroundPoint(double factor, double cx, double cy)
    {
        if (Canvas == null || ContentPixelSize() is not { } size) return;

        var newScale = _scale * factor;
        if (newScale < 0.1) newScale = 0.1;
        if (newScale > 50) newScale = 50;

        var bw = size.Width;
        var bh = size.Height;

        var oldW = bw * _scale;
        var oldH = bh * _scale;
        var newW = bw * newScale;
        var newH = bh * newScale;

        _imgX = cx - (cx - _imgX) * (newW / oldW);
        _imgY = cy - (cy - _imgY) * (newH / oldH);
        _scale = newScale;
        _imgW = newW;
        _imgH = newH;

        ApplyTransform();
    }

    /// <summary>
    /// True when a pointer press came from the viewer's own chrome — the artwork strip and its
    /// "Show" dropdown, the page strip, the all-pages overlay, any button — rather than from the
    /// image itself.
    /// <para>
    /// Panning has to ignore those. Pressing the dropdown used to start a pan, and because the
    /// release then landed on the dropdown's popup (a separate visual root the Canvas never sees)
    /// the pan never ended — so the image kept following the mouse until you clicked back on it.
    /// </para>
    /// </summary>
    private bool IsChromeEvent(PointerEventArgs e)
    {
        // A child control that already dealt with the event (button, combo box) — leave it alone.
        if (e.Handled) return true;
        if (e.Source is not Visual source) return false;

        foreach (var ancestor in source.GetSelfAndVisualAncestors())
        {
            // Reached the image or the bare canvas background: a genuine image gesture.
            if (ReferenceEquals(ancestor, Image) || ReferenceEquals(ancestor, UgoiraImage)) return false;
            if (ReferenceEquals(ancestor, Canvas)) return false;

            if (ancestor is Button or ComboBox) return true;
            if (ReferenceEquals(ancestor, ArtworkStrip) ||
                ReferenceEquals(ancestor, PageStrip) ||
                ReferenceEquals(ancestor, PageGridOverlay)) return true;
        }

        // Didn't reach the Canvas at all — the event came from a popup, so it isn't the image.
        return true;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Canvas).Properties.IsLeftButtonPressed) return;
        if (IsChromeEvent(e)) return;

        _isPanning = true;
        _pressTime = DateTime.Now;
        _panStart = e.GetPosition(Canvas);
        _panStartX = _imgX;
        _panStartY = _imgY;
        // Capture the pointer so the release always comes back here even if the cursor ends up
        // over the strip or off-window. Without it a pan could latch on indefinitely.
        e.Pointer.Capture(Canvas);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning || Canvas == null) return;
        var pos = e.GetPosition(Canvas);
        _imgX = _panStartX + (pos.X - _panStart.X);
        _imgY = _panStartY + (pos.Y - _panStart.Y);
        ApplyTransform();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isPanning) return;
        _isPanning = false;
        e.Pointer.Capture(null);

        if (WindowState == WindowState.FullScreen && DataContext is ArtworkViewerViewModel vm)
        {
            var clickDuration = DateTime.Now - _pressTime;
            if (clickDuration.TotalMilliseconds < 300)
            {
                var pos = e.GetPosition(Canvas);
                var canvasWidth = Canvas?.Bounds.Width ?? 0;
                
                if (pos.X < canvasWidth * 0.3 && vm.PrevPageCommand.CanExecute(null))
                    vm.PrevPageCommand.Execute(null);
                else if (pos.X > canvasWidth * 0.7 && vm.NextPageCommand.CanExecute(null))
                    vm.NextPageCommand.Execute(null);
            }
        }
    }

    private void OnPageStripClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.DataContext is not PageThumbnailItem item) return;
        if (DataContext is not ArtworkViewerViewModel vm) return;
        _ = vm.GoToPageAsync(item.Index);
    }

    private void OnClosePageGrid(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ArtworkViewerViewModel vm) return;
        vm.TogglePageGridCommand.Execute(null);
    }

    private void OnPageGridItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.DataContext is not PageThumbnailItem item) return;
        if (DataContext is not ArtworkViewerViewModel vm) return;
        vm.SelectPageFromGridCommand.Execute(item);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is ArtworkViewerViewModel { IsPageGridVisible: true } gridVm && e.Key == Key.Escape)
        {
            // Esc backs out of the all-pages grid first instead of leaving fullscreen.
            gridVm.IsPageGridVisible = false;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape || e.Key == Key.F11)
        {
            Close();
            e.Handled = true;
            return;
        }

        if (DataContext is not ArtworkViewerViewModel vm) return;

        var settings = AppServices.Get<Pikura.Core.Settings.SettingsService>().Current;

        // Left/Right: page navigation within the artwork first.
        // If no page turn is possible (single-page or at the edge) and gallery keyboard
        // nav is enabled, fall through to artwork-level navigation in the nav list.
        if (e.Key == Key.Left)
        {
            e.Handled = true;
            if (vm.CurrentPageIndex > 0)
                vm.PrevPageCommand.Execute(null);
            else if (settings.FullscreenKeyboardNavEnabled)
                NavigateGalleryArtwork(-1, vm);
            return;
        }

        if (e.Key == Key.Right)
        {
            e.Handled = true;
            if (vm.CurrentPageIndex < vm.PageCount - 1)
                vm.NextPageCommand.Execute(null);
            else if (settings.FullscreenKeyboardNavEnabled)
                NavigateGalleryArtwork(+1, vm);
            return;
        }
    }

    private bool _navLoadingMore;

    /// <summary>Index of the next artwork after <paramref name="idx"/> that passes the R-18 filter;
    /// <c>list.Count</c> when none is loaded going forward, -1 going backward.</summary>
    private int NextMatchingIndex(IReadOnlyList<ArtworkCardViewModel> list, int idx, int direction)
    {
        var filter = EffectiveR18Filter(list);
        var i = idx + direction;
        while (i >= 0 && i < list.Count && !MatchesR18Filter(list[i], filter)) i += direction;
        return Math.Clamp(i, -1, list.Count);
    }

    private async void NavigateGalleryArtwork(int direction, ArtworkViewerViewModel currentVm)
    {
        _navDirection = direction;
        // Single source of truth shared with the artwork strip, so an explicitly scoped list
        // (e.g. a collage's own four images) is honoured here too.
        var list = CurrentNavList();
        if (list.Count == 0 || _navLoadingMore) return;

        var currentCard = _gallery.InlineViewerCard;
        if (currentCard == null) return;
        var idx = list.TakeWhile(c => c.Id != currentCard.Id).Count();

        // Step over artworks the R-18 filter hides. If the user switched the "Show" dropdown to a
        // different artist or tab group that doesn't contain the current artwork, jump into that
        // selection (first matching work on →, last on ←) instead of getting stuck.
        var nextIdx = idx >= list.Count
            ? NextMatchingIndex(list, direction > 0 ? -1 : list.Count, direction)
            : NextMatchingIndex(list, idx, direction);
        // Past the last loaded artwork: fetch the next page, like the inline viewer does. A page can
        // be entirely filtered out, so keep going for a few pages.
        var selected = ArtworkSourceCombo?.SelectedItem as StripSource;
        for (var pages = 0; nextIdx >= list.Count && pages < 5 && NavPager() is { } pager && pager.CanMore(); pages++)
        {
            var before = list.Count;
            _navLoadingMore = true;
            try
            {
                await pager.LoadMore();
                // The chosen strip source is a snapshot; rebuild it even while the strip is hidden,
                // keeping the selected source locked.
                if (_selectedSourceItems != null) PopulateSourceCombo(selected);
                if (ArtworkStrip?.IsVisible == true) RefreshArtworkStrip(true);
                list = CurrentNavList();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Fullscreen load more failed: {ex}"); }
            finally { _navLoadingMore = false; }
            // The user may have moved on while the page loaded.
            if (!ReferenceEquals(DataContext, currentVm)) return;
            if (list.Count <= before) break;
            idx = list.TakeWhile(c => c.Id != currentCard.Id).Count();
            nextIdx = idx >= list.Count
                ? NextMatchingIndex(list, direction > 0 ? -1 : list.Count, direction)
                : NextMatchingIndex(list, idx, direction);
        }
        if (nextIdx < 0 || nextIdx >= list.Count)
        {
            ShowEdgeNote(direction > 0 ? "Viewer_NoMoreWorks" : "Viewer_FirstWorkNote");
            return;
        }

        ShowCard(list[nextIdx], list[nextIdx].Thumbnail);
    }

    private int _edgeNoteToken;

    private void ShowEdgeNote(string key)
    {
        if (EdgeNote == null || EdgeNoteText == null) return;
        EdgeNoteText.Text = Pikura.Avalonia.Localization.LocalizationService.Instance[key];
        EdgeNote.IsVisible = true;
        var token = ++_edgeNoteToken;
        DispatcherTimer.RunOnce(() => { if (token == _edgeNoteToken) EdgeNote.IsVisible = false; }, TimeSpan.FromSeconds(2));
    }

    /// <summary>Shows the pixiv effect for the artwork's effect tag, if it has one and effects are on.</summary>
    private void UpdateEffectOverlay()
    {
        var tags = (DataContext as ArtworkViewerViewModel)?.Tags;
        var glyphs = PixivEffects.GlyphsFor(tags);
        var settings = AppServices.Get<Pikura.Core.Settings.SettingsService>().Current;
        _effectSettings = (settings.ShowPixivEffects, settings.ReduceMotion);
        var on = glyphs != null && settings.ShowPixivEffects && !settings.ReduceMotion;
        if (EffectToggleBtn != null)
        {
            EffectToggleBtn.IsVisible = glyphs != null;
            EffectToggleBtn.Opacity = on ? 1 : 0.6;
            ToolTip.SetTip(EffectToggleBtn, Pikura.Avalonia.Localization.LocalizationService.F(
                "Viewer_PixivEffect", PixivEffects.EffectTag(tags) ?? ""));
        }
        if (EffectOverlay != null)
        {
            EffectOverlay.Width = Canvas.Bounds.Width;
            EffectOverlay.Height = Canvas.Bounds.Height;
            EffectOverlay.Glyphs = on ? glyphs : null;
            EffectOverlay.IsVisible = on;
        }
    }

    private (bool Show, bool ReduceMotion)? _effectSettings;

    /// <summary>Keeps the effect in step when it's toggled in a viewer or Settings.</summary>
    private void OnSettingsChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        var s = AppServices.Get<SettingsService>().Current;
        if (_effectSettings != (s.ShowPixivEffects, s.ReduceMotion)) UpdateEffectOverlay();
    });

    private void OnToggleEffect(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        AppServices.Get<Pikura.Core.Settings.SettingsService>().Update(s => s.ShowPixivEffects = !s.ShowPixivEffects);
        UpdateEffectOverlay();
    }
}
