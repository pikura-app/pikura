using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;
using Pikura.Avalonia.Views.Artwork;
using Pikura.Avalonia.Views.Dialogs;
using Pikura.Core.Services;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.Views.Pixivision;

public partial class PixivisionView : UserControl
{
    private PixivisionViewModel? VM => DataContext as PixivisionViewModel;
    private double _lastSidePanelWidth = 520;

    /// <summary>The Featured/Monthly Ranking sidebar shrinks with the article area (at most 40% of
    /// it, never above the slider value), so narrowing the page — e.g. opening the side viewer —
    /// squeezes both instead of crushing the article list into one column.</summary>
    private void UpdateSidebarWidth()
    {
        if (VM is not { } vm || SidebarScroll is null || ArticlesLayoutGrid is null) return;
        var avail = ArticlesLayoutGrid.Bounds.Width;
        var target = vm.SidebarWidth;
        if (avail > 0) target = Math.Min(target, Math.Max(160, avail * 0.4));
        SidebarScroll.Width = target;
    }

    private void OnArticlesLayoutSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateSidebarWidth();

    public PixivisionView()
    {
        try
        {
            var s = AppServices.Get<SettingsService>();
            if (s.Current.BrowsePanelWidth >= 200)
                _lastSidePanelWidth = s.Current.BrowsePanelWidth;
        }
        catch { }

        InitializeComponent();

        DataContextChanged += (_, _) =>
        {
            if (VM is { } vm)
            {
                vm.PropertyChanged += (_, pe) =>
                {
                    if (pe.PropertyName == nameof(PixivisionViewModel.SidebarWidth)) UpdateSidebarWidth();
                };
                Pikura.Avalonia.Services.ScrollAnchor.Attach(this, vm.ScrollAnchor, vm.Articles);
            }
            UpdateSidebarWidth();
        };

        AttachedToVisualTree += (_, _) =>
        {
            HookShowPreview();

            try
            {
                // The tab list is global across every section (Gallery, Search, Viewed, etc.) —
                // if another section already has tabs open, surface the side panel here too so
                // switching into Pixivision doesn't hide them.
                if (VM != null && AppServices.Get<GalleryViewModel>().HasTabs)
                    VM.ShowPreview = Pikura.Avalonia.Services.SidePanelSync.IsOpen;
            }
            catch { }

            var inlineViewer = this.FindControl<Pikura.Avalonia.Views.Gallery.InlineArtworkViewer>("PixivisionInlineViewer");
            if (inlineViewer != null)
            {
                inlineViewer.ToggleBrowse += OnViewerToggleBrowse;
                inlineViewer.ExpandViewer += OnExpandViewer;
                inlineViewer.ViewerClosed += OnViewerClosed;
            }
            var overlayViewer = this.FindControl<Pikura.Avalonia.Views.Gallery.InlineArtworkViewer>("PixivisionOverlayViewer");
            if (overlayViewer != null)
            {
                overlayViewer.ToggleBrowse += OnViewerToggleBrowse;
                overlayViewer.ExpandViewer += OnExpandViewer;
                overlayViewer.ViewerClosed += OnViewerClosed;
            }

            try
            {
                var gvm = AppServices.Get<GalleryViewModel>();
                if (gvm.InlineViewerCard != null)
                {
                    if (inlineViewer != null) { inlineViewer.DataContext = null; inlineViewer.DataContext = gvm; }
                    if (overlayViewer != null) { overlayViewer.DataContext = null; overlayViewer.DataContext = gvm; }
                }
            }
            catch { }
        };
    }

    private void HookShowPreview()
    {
        if (VM is { } vm)
        {
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PixivisionViewModel.ShowPreview))
                    ApplyShowPreview(vm.ShowPreview);
                else if (e.PropertyName == nameof(PixivisionViewModel.ArticleEyecatch))
                    UpdateEyecatchHeight();
            };
            ApplyShowPreview(vm.ShowPreview);

            var border = this.FindControl<Border>("EyecatchBorder");
            if (border != null)
                border.SizeChanged += (_, _) => UpdateEyecatchHeight();
            UpdateEyecatchHeight();
        }
    }

    // Sizes the eyecatch banner from the actual bitmap's aspect ratio and the border's rendered
    // width, so UniformToFill never has to crop away much of the image (unlike a fixed height).
    private void UpdateEyecatchHeight()
    {
        var border = this.FindControl<Border>("EyecatchBorder");
        if (border == null || VM?.ArticleEyecatch is not { } bmp || bmp.PixelSize.Width <= 0) return;
        var width = border.Bounds.Width;
        if (width <= 0) return;
        var ratio = (double)bmp.PixelSize.Height / bmp.PixelSize.Width;
        border.Height = Math.Clamp(width * ratio, 160, 520);
    }

    private void ApplyShowPreview(bool show)
    {
        var grid = this.FindControl<Grid>("ContentGrid");
        if (grid == null || grid.ColumnDefinitions.Count < 3) return;
        var col = grid.ColumnDefinitions[2];
        if (show)
        {
            col.Width = new GridLength(_lastSidePanelWidth);
            col.MinWidth = 320;
        }
        else
        {
            if (col.ActualWidth > 0)
            {
                _lastSidePanelWidth = col.ActualWidth;
                SavePanelWidth();
            }
            col.MinWidth = 0;
            col.Width = new GridLength(0);
        }
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        var grid = this.FindControl<Grid>("ContentGrid");
        if (grid?.ColumnDefinitions.Count >= 3)
        {
            var w = grid.ColumnDefinitions[2].ActualWidth;
            if (w >= 200) { _lastSidePanelWidth = w; SavePanelWidth(); }
        }
    }

    private void SavePanelWidth()
    {
        try
        {
            var s = AppServices.Get<SettingsService>();
            s.Update(x => x.BrowsePanelWidth = _lastSidePanelWidth);
        }
        catch { }
    }

    private void OnViewerToggleBrowse(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (VM == null) return;
        VM.ShowPreview = !VM.ShowPreview;
        Pikura.Avalonia.Services.AppServices.Get<Pikura.Core.Settings.SettingsService>().Update(s => s.ViewerBrowsePanelHidden = !VM.ShowPreview);
    }

    private void OnExpandViewer(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (VM == null) return;
        VM.IsViewerExpanded = !VM.IsViewerExpanded;
        if (!VM.IsViewerExpanded) VM.ShowPreview = true;
    }

    private void OnViewerClosed(object? sender, RoutedEventArgs e)
    {
        if (VM != null) VM.ShowPreview = false;
    }

    private void OnCategoryTabClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control ctrl) return;
        if (ctrl.Tag is not Pikura.Core.Models.PixivisionCategory category) return;
        VM?.SelectCategoryCommand.Execute(category);
    }

    private void OnArticleScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (VM is not { IsAutoloadMode: true, HasNextPage: true, IsLoading: false, IsFilteredByDate: false }) return;
        if (sender is not ScrollViewer sv) return;
        if (sv.Extent.Height - sv.Offset.Y - sv.Viewport.Height < 300)
            _ = VM.LoadMoreArticlesAsync();
    }

    private async void OnCalendarOpened(object? sender, EventArgs e)
    {
        var cal = this.FindControl<Calendar>("DatePopupCalendar");
        if (cal == null || VM == null) return;
        cal.DisplayDateEnd = DateTime.Today;
        if (VM.SelectedDate is { } d) cal.SelectedDate = d;
        await RefreshCalendarBlackoutsAsync(cal);
    }

    private void OnCalendarDisplayDateChanged(object? sender, CalendarDateChangedEventArgs e)
    {
        if (sender is Calendar cal) _ = RefreshCalendarBlackoutsAsync(cal);
    }

    /// <summary>Grays out (blacks out) days pixivision has no articles for in the calendar's
    /// currently displayed month — see <see cref="PixivisionViewModel.EnsureMonthScannedAsync"/>.</summary>
    private async Task RefreshCalendarBlackoutsAsync(Calendar cal)
    {
        if (VM == null) return;
        var month = cal.DisplayDate;
        await VM.EnsureMonthScannedAsync(month);
        var emptyDays = VM.GetEmptyDaysInMonth(month);

        cal.BlackoutDates.Clear();
        foreach (var day in emptyDays)
        {
            // Avalonia's Calendar throws if a blackout range contains the currently selected date.
            if (cal.SelectedDate?.Date == day.Date) continue;
            try { cal.BlackoutDates.Add(new CalendarDateRange(day)); } catch { }
        }
    }

    private void OnCalendarSelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (VM == null) return;
        if (sender is not Calendar cal) return;
        if (cal.SelectedDate is not DateTime dt) return;
        _ = VM.GoToDateCommand.ExecuteAsync(dt.Date);
        global::Avalonia.Controls.Primitives.FlyoutBase
            .GetAttachedFlyout(this.FindControl<Button>("CalendarFlyoutButton")!)?.Hide();
    }

    // ── Custom date range — mirrors ViewedHistoryView's identical pattern ──────
    /// <summary>Opens the custom date-range picker as an anchored Popup near the ⏱ button —
    /// a nested Flyout-inside-a-MenuFlyout (the previous approach) is a known Avalonia timing
    /// trap: showing a second flyout synchronously while the first is still closing loses the
    /// race and silently shows nothing, even when deferred with Dispatcher.Post. The Popup here
    /// is opened deferred for the same underlying reason (this handler runs while the
    /// MenuFlyout hosting "Custom range…" is still closing).</summary>
    private void OnCustomRangeMenuClick(object? sender, RoutedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (VM == null) return;
            CustomRangePanel.SetInitialRange(VM.CustomRangeStart, VM.CustomRangeEnd);
            CustomRangePopup.IsOpen = true;
        }, DispatcherPriority.Background);
    }

    private void OnCustomRangeApplied(object? sender, EventArgs e)
    {
        if (VM == null || sender is not Dialogs.DateRangePickerPanel panel) return;
        CustomRangePopup.IsOpen = false;
        if (panel.RangeStart is null || panel.RangeEnd is null) return;
        VM.CustomRangeStart = panel.RangeStart;
        VM.CustomRangeEnd = panel.RangeEnd;
        _ = VM.ApplyCustomRangeCommand.ExecuteAsync(null);
    }

    private void OnCustomRangeCancelled(object? sender, EventArgs e) => CustomRangePopup.IsOpen = false;

    private void OnPixivisionPageInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            VM?.GoToPageInputCommand.Execute(null);
        }
    }

    private void OnParagraphLinkClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url } || string.IsNullOrWhiteSpace(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private void OnTocEntryClicked(object? sender, RoutedEventArgs e)
    {
        if (VM == null) return;
        if (sender is not Button { Tag: int ordinal }) return;

        var headings = VM.ArticleParagraphs.Where(p => p.IsHeading).ToList();
        if (ordinal < 0 || ordinal >= headings.Count) return;
        var target = headings[ordinal];

        var container = ArticleParagraphsItemsControl
            .GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(c => ReferenceEquals(c.DataContext, target));
        if (container == null) return;

        // BringIntoView() only scrolls the minimum amount needed, which lands the heading right
        // at the bottom edge of the viewport. Scroll it near the top instead, with a little
        // breathing room above it.
        const double topPadding = 20;
        var offsetInScrollViewer = container.TranslatePoint(new Point(0, 0), ArticleDetailScrollViewer) ?? default;
        var targetY = ArticleDetailScrollViewer.Offset.Y + offsetInScrollViewer.Y - topPadding;
        ArticleDetailScrollViewer.Offset = new Vector(ArticleDetailScrollViewer.Offset.X, Math.Max(0, targetY));
    }

    private void OnContextOpenArticleInNewTab(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi) return;
        PixivisionArticleCardViewModel? article = mi.DataContext as PixivisionArticleCardViewModel;
        if (article == null)
        {
            var cm = mi.Parent as ContextMenu ?? mi.GetLogicalParent<ContextMenu>();
            article = (cm?.PlacementTarget as Control)?.DataContext as PixivisionArticleCardViewModel;
        }
        if (article == null || VM == null) return;
        VM.OpenArticleInNewTab(article, activate: VM.SettingsService?.Current.AutoSwitchToNewTab ?? true);
    }

    private void OnContextOpenArticlePixivision(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi) return;
        PixivisionArticleCardViewModel? article = mi.DataContext as PixivisionArticleCardViewModel;
        if (article == null)
        {
            var cm = mi.Parent as ContextMenu ?? mi.GetLogicalParent<ContextMenu>();
            article = (cm?.PlacementTarget as Control)?.DataContext as PixivisionArticleCardViewModel;
        }
        if (article == null) return;
        VM?.OpenArticleCardInBrowserCommand.Execute(article);
    }

    private void OnContextToggleSaveArticle(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi) return;
        PixivisionArticleCardViewModel? article = mi.DataContext as PixivisionArticleCardViewModel;
        if (article == null)
        {
            var cm = mi.Parent as ContextMenu ?? mi.GetLogicalParent<ContextMenu>();
            article = (cm?.PlacementTarget as Control)?.DataContext as PixivisionArticleCardViewModel;
        }
        if (article == null) return;
        VM?.ToggleSaveCardCommand.Execute(article);
    }

    private void OnBookmarkIconClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PixivisionArticleCardViewModel article }) return;
        VM?.ToggleSaveCardCommand.Execute(article);
    }

    private void OnArticleCardClicked(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse) { _tapPtr = e.Pointer.Type; return; }

        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
        if (e.Source is Button) return;
        if (sender is not Control ctrl) return;
        if (ctrl.DataContext is not PixivisionArticleCardViewModel article) return;
        e.Handled = true;
        VM?.OpenArticleCommand.Execute(article);
    }

    private void OnArticleOpenInBrowserClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control ctrl) return;
        if (ctrl.DataContext is not PixivisionArticleCardViewModel article) return;
        VM?.OpenArticleCardInBrowserCommand.Execute(article);
    }

    private void OnCardClicked(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse) { _tapPtr = e.Pointer.Type; return; }

        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
        if (e.Handled) return;
        if (e.Source is CheckBox or Button) return;
        if (sender is not Control ctrl) return;
        if (ctrl.DataContext is not ArtworkCardViewModel card) return;
        if (VM == null) return;

        var blurEnabled = VM.SettingsService.Current.BlurR18Content;
        var shouldBlur = blurEnabled && card.IsR18;

        e.Handled = true;

        if (shouldBlur && card.IsBlurred)
            card.IsBlurred = false;
        else
            VM.OpenCard(card);
    }

    private void OnCardCheckboxClicked(object? sender, RoutedEventArgs e) => VM?.NotifySelectionChanged();

    // ── Context menu ──────────────────────────────────────────────────────────

    private static ArtworkCardViewModel? CardFrom(object? sender)
    {
        if (sender is MenuItem { DataContext: ArtworkCardViewModel card }) return card;
        if (sender is MenuItem mi)
        {
            var cm = mi.Parent as ContextMenu ?? mi.GetLogicalParent<ContextMenu>();
            if (cm?.PlacementTarget is Control ctrl)
                return ctrl.DataContext as ArtworkCardViewModel;
        }
        return null;
    }

    private void OnAddSelectedToTabGroupClicked(object? sender, RoutedEventArgs e)
    {
        if (VM == null || sender is not Control anchor) return;
        try
        {
            var galleryVm = AppServices.Get<GalleryViewModel>();
            var list = VM.FeaturedWorks.ToList();
            var selected = list.Where(c => c.IsSelected).ToList();
            if (selected.Count == 0) return;
            Pikura.Avalonia.Views.Gallery.ViewerTabGroupMenuHelper.OpenAddToTabGroupMenu(
                anchor, this, galleryVm, selected, list, "Pixivision");
        }
        catch { /* non-fatal */ }
    }

    private void OnCardContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var card = Pikura.Avalonia.Views.Gallery.ViewerTabGroupMenuHelper.ResolveCard<ArtworkCardViewModel>(menu);

        if (card != null)
        {
            foreach (var item in menu.Items)
            {
                if (item is not MenuItem mi) continue;
                if (mi.Tag as string == "UgoiraOptions")
                    mi.IsVisible = card.IllustType == 2;
            }
        }

        if (VM != null)
        {
            var works = VM.FeaturedWorks.ToList();
            var selected = works.Where(w => w.IsSelected).ToList();
            System.Collections.Generic.IReadOnlyList<ArtworkCardViewModel> targets;
            if (selected.Count > 0 && (card == null || selected.Count > 1 || selected.Any(w => w.Id == card.Id)))
                targets = selected;
            else if (card != null)
                targets = new[] { card };
            else
                return;
            Pikura.Avalonia.Views.Gallery.ViewerTabGroupMenuHelper.InjectAddToTabGroupMenu(
                menu, this, VM.GalleryVm, targets, works, VM.ViewerSourceKey,
                afterAdd: () => VM.ShowPreview = true);
        }
    }

    private void OnContextPreview(object? sender, RoutedEventArgs e) => OnContextOpenSidePanel(sender, e);

    private void OnContextToggleSelection(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is { } card)
        {
            card.IsSelected = !card.IsSelected;
            VM?.NotifySelectionChanged();
        }
    }

    private void OnContextDownloadAll(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is { } card) _ = VM?.GalleryVm.DownloadSingleAsync(card);
    }

    private void OnContextDownloadThisPage(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is { } card) _ = VM?.GalleryVm.DownloadSinglePageAsync(card, 0);
    }

    private void OnContextOpenSidePanel(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is { } card) VM?.OpenCard(card);
    }

    private void OnContextOpenFullScreen(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card || VM == null) return;
        VM.OpenCard(card);
        VM.IsViewerExpanded = true;
    }

    private void OnContextOpenInNewTab(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card || VM == null) return;
        VM.GalleryVm.OpenInNewTab(card, VM.FeaturedWorks.ToList(), VM.FeaturedWorks.Count, null, VM.ViewerSourceKey);
        VM.ShowPreview = true;
    }

    private async void OnContextOpenPopup(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card || VM == null) return;
        var window = TopLevel.GetTopLevel(this) as Window;
        if (window == null) return;
        var viewer = new ArtworkViewerWindow(card.Artwork, VM.GalleryVm);
        await viewer.ShowDialog(window);
    }

    private void OnContextOpenPixiv(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        try { Process.Start(new ProcessStartInfo($"https://www.pixiv.net/artworks/{card.Id}") { UseShellExecute = true }); }
        catch { }
    }

    private void OnContextOpenArtistGalleryNewTab(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is { } item) ArtistGalleryLinks.OpenInNewTab(this, item.UserId, item.UserName);
    }

    private void OnContextOpenArtistGallery(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        try
        {
            var mainWindow = TopLevel.GetTopLevel(this) as Pikura.Avalonia.Views.MainWindow;
            mainWindow?.LoadGalleryView();
            var galleryVm = AppServices.Get<GalleryViewModel>();
            _ = galleryVm.LoadArtistByIdCommand.ExecuteAsync(card.UserId);
        }
        catch { }
    }

    private void OnContextToggleFavorite(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        var favs = AppServices.Get<LocalFavoritesService>();
        favs.Toggle(card.Artwork);
        card.IsLocalFavorite = favs.IsFavorite(card.Id);
    }

    private void OnContextUgoiraOptions(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        var window = TopLevel.GetTopLevel(this) as Window;
        if (window == null) return;

        _ = Task.Run(async () =>
        {
            try
            {
                var editable = new EditableArtwork
                {
                    ArtworkId = card.Id,
                    Title = card.Title,
                    UserName = card.UserName,
                    PageCount = card.PageCount,
                    IllustType = 2
                };

                var editor = new ImageEditorWindow(
                    AppServices.Get<ImageResizeService>(),
                    new List<EditableArtwork> { editable },
                    initialArtworkIndex: 0,
                    initialPageIndex: 0);

                await Dispatcher.UIThread.InvokeAsync(async () => await editor.ShowDialog(window));
            }
            catch (Exception ex)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (VM != null) VM.StatusMessage = string.Format(LocalizationService.Instance["Common_Status_UgoiraFailed"], ex.Message);
                });
            }
        });
    }

    private void OnContextCopyId(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        CopyTextToClipboard(card.Id);
    }

    private void OnContextCopyArtistId(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        if (string.IsNullOrWhiteSpace(card.UserId)) return;
        CopyTextToClipboard(card.UserId);
        if (VM != null) VM.StatusMessage = string.Format(LocalizationService.Instance["Common_Status_CopiedArtistId"], card.UserId, card.UserName);
    }

    private void OnContextCopyImage(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        var bmp = card.Thumbnail;
        if (bmp == null) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        _ = clipboard.SetBitmapAsync(bmp);
    }

    private async void OnContextUseAsBackground(object? sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not { } card) return;
        if (string.IsNullOrWhiteSpace(card.ThumbnailUrl)) return;
        try
        {
            await AppServices.Get<BackgroundOverlayService>()
                .UseAsBackgroundFromCardAsync(card, window: TopLevel.GetTopLevel(this) as Window);
        }
        catch { /* non-fatal */ }
    }

    private void CopyTextToClipboard(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        var dt = new DataTransfer();
        dt.Add(DataTransferItem.CreateText(text));
        _ = clipboard.SetDataAsync(dt);
    }

    private async void OnDownloadPresetClicked(object? sender, RoutedEventArgs e)
    {
        var vm = VM;
        if (vm == null) return;

        var picked = vm.FeaturedWorks.Where(c => c.IsSelected).ToList();
        if (picked.Count == 0 && vm.GalleryVm.InlineViewerCard != null)
            picked = [vm.GalleryVm.InlineViewerCard];

        if (picked.Count == 0)
        {
            vm.StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Pikura_NoArtworkSelectedOrOpenClick"];
            return;
        }

        var dialogService = AppServices.Get<DialogService>();
        var firstArtwork = picked[0].Artwork;
        var additionalArtworks = picked.Skip(1).Select(c => c.Artwork).ToList();

        var preset = await dialogService.ShowDownloadPresetDialogAsync(firstArtwork, additionalArtworks);
        if (preset != null)
        {
            foreach (var card in picked)
                await vm.GalleryVm.DownloadWithPresetAsync(card, preset);
            vm.StatusMessage = string.Format(LocalizationService.Instance["Common_Status_QueuedPreset"], picked.Count, preset.Name);
        }
    }

    // Last non-mouse pointer type — distinguishes a touch tap from a scroll swipe.
    private PointerType _tapPtr = PointerType.Mouse;
    /// <summary>Touch/pen tap (finger lifted without scrolling): same action as the card click.</summary>
    private void OnArticleCardClickedTapped(object? sender, TappedEventArgs e)
    {
        if (_tapPtr == PointerType.Mouse) return; // mouse already handled via PointerPressed
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) != null) return; // tag/✕/🔖 buttons
        if (sender is not Control c || c.DataContext is not PixivisionArticleCardViewModel article) return;
        VM?.OpenArticleCommand.Execute(article);
    }

    // ── Tags, Saved/History ─────────────────────────────────────────────────
    private void OnTagClicked(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Control { Tag: Pikura.Core.Models.PixivisionTagRef tag }) _ = VM?.OpenTagCommand.ExecuteAsync(tag);
    }

    private void OnRemoveFromListClicked(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (VM == null || sender is not Control { DataContext: PixivisionArticleCardViewModel card }) return;
        if (VM.IsViewingHistory) VM.RemoveHistoryArticleCommand.Execute(card);
        else VM.RemoveSavedArticleCommand.Execute(card);
    }

    private void OnLeaveOverlayClicked(object? sender, RoutedEventArgs e)
    {
        if (VM == null) return;
        VM.IsViewingSavedArticles = false;
        VM.IsViewingHistory = false;
    }

    private void OnCancelClearHistoryClicked(object? sender, RoutedEventArgs e) => ClearHistoryButton.Flyout?.Hide();

    private void OnConfirmClearHistoryClicked(object? sender, RoutedEventArgs e)
    {
        ClearHistoryButton.Flyout?.Hide();
        VM?.ClearHistoryCommand.Execute(null);
    }

    // ── Search box + recent searches dropdown (same behaviour as the Search tab) ──
    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        RecentSearchesPopup.IsOpen = false;
        _ = VM?.SubmitSearchCommand.ExecuteAsync(null);
    }

    private void OnSearchBoxGotFocus(object? sender, RoutedEventArgs e)
    {
        if (VM is { HasRecentSearches: true }) RecentSearchesPopup.IsOpen = true;
    }

    // A click outside that lands on a non-focusable area never moves focus away from the TextBox,
    // so GotFocus wouldn't fire again — reopen on every press too.
    private void OnSearchBoxPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (VM is { HasRecentSearches: true } && !RecentSearchesPopup.IsOpen) RecentSearchesPopup.IsOpen = true;
    }

    private void OnSearchBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        // Deferred so a click on a recent-search row runs before the popup closes.
        Dispatcher.UIThread.Post(() =>
        {
            if (!PixivisionSearchBox.IsFocused) RecentSearchesPopup.IsOpen = false;
        }, DispatcherPriority.Background);
    }

    private void OnRecentSearchClicked(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        if ((sender as Control)?.DataContext is not string q) return;
        RecentSearchesPopup.IsOpen = false;
        _ = VM?.ApplyRecentSearchCommand.ExecuteAsync(q);
    }

    /// <summary>Touch/pen tap (finger lifted without scrolling): same action as the card click.</summary>
    private void OnCardClickedTapped(object? sender, TappedEventArgs e)
    {
        if (_tapPtr == PointerType.Mouse) return; // mouse already handled via PointerPressed
        if (sender is not Control c || c.DataContext is not ArtworkCardViewModel card) return;
        var blur = VM?.SettingsService?.Current.BlurR18Content == true && card.IsR18 && card.IsBlurred; if (blur) card.IsBlurred = false; else VM?.OpenCard(card);
    }

    private void OnArticleTabPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: PixivisionArticleTab tab } border || VM is not { } vm) return;
        var props = e.GetCurrentPoint(border).Properties;
        e.Handled = true;
        if (props.IsMiddleButtonPressed) { vm.CloseArticleTab(tab); return; }
        if (props.IsLeftButtonPressed) { vm.SelectArticleTab(tab); return; }
        if (!props.IsRightButtonPressed) return;

        var loc = LocalizationService.Instance;
        var menu = new ContextMenu();

        var groupMenu = new MenuItem { Header = "Add tab to group" };
        var newGroup = new MenuItem { Header = "New group" };
        newGroup.Click += (_, _) => vm.CreateArticleTabGroup(tab);
        groupMenu.Items.Add(newGroup);
        if (vm.ArticleTabGroups.Count > 0)
        {
            groupMenu.Items.Add(new Separator());
            foreach (var g in vm.ArticleTabGroups)
            {
                var grp = g;
                var mi = new MenuItem { Header = grp.Name };
                mi.Icon = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = grp.Brush };
                mi.Click += (_, _) => vm.AddArticleTabToGroup(tab, grp);
                groupMenu.Items.Add(mi);
            }
        }
        menu.Items.Add(groupMenu);
        if (tab.HasGroup)
        {
            var removeGrp = new MenuItem { Header = "Remove from group" };
            removeGrp.Click += (_, _) => vm.RemoveArticleTabFromGroup(tab);
            menu.Items.Add(removeGrp);
        }
        menu.Items.Add(new Separator());

        var close = new MenuItem { Header = loc["Viewer_CloseThisTab"] };
        close.Click += (_, _) => vm.CloseArticleTab(tab);
        menu.Items.Add(close);
        if (vm.OpenArticleTabs.Count > 1)
        {
            var others = new MenuItem { Header = loc["Viewer_CloseOtherTabs"] };
            others.Click += (_, _) => vm.CloseOtherArticleTabs(tab);
            menu.Items.Add(others);
        }
        menu.Open(border);
    }

    private void OnArticleTabCloseClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: PixivisionArticleTab tab }) VM?.CloseArticleTab(tab);
    }

    private void OnArticleGroupPillPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: PixivisionArticleTab { Group: { } group } } pill || VM is not { } vm) return;
        var props = e.GetCurrentPoint(pill).Properties;
        e.Handled = true;
        if (props.IsLeftButtonPressed)
        {
            vm.ToggleArticleTabGroupCollapse(group);
            return;
        }
        if (!props.IsRightButtonPressed) return;

        var menu = new ContextMenu();
        var toggle = new MenuItem { Header = group.IsCollapsed ? "Expand group" : "Collapse group" };
        toggle.Click += (_, _) => vm.ToggleArticleTabGroupCollapse(group);
        menu.Items.Add(toggle);

        var rename = new MenuItem { Header = "Rename group..." };
        rename.Click += async (_, _) =>
        {
            var top = TopLevel.GetTopLevel(this) as Window;
            if (top == null) return;
            var name = await Views.Gallery.GalleryView.ShowGroupRenameDialogAsync(top, group.Name);
            if (!string.IsNullOrWhiteSpace(name)) vm.RenameArticleTabGroup(group, name);
        };
        menu.Items.Add(rename);

        var colorMenu = new MenuItem { Header = "Color" };
        foreach (var (cName, hex) in TabGroup.Palette)
        {
            var cHex = hex;
            var ci = new MenuItem { Header = cName };
            ci.Icon = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = global::Avalonia.Media.Brush.Parse(cHex) };
            ci.Click += (_, _) => vm.RecolorArticleTabGroup(group, cHex);
            colorMenu.Items.Add(ci);
        }
        menu.Items.Add(colorMenu);

        menu.Items.Add(new Separator());
        var ungroup = new MenuItem { Header = "Ungroup" };
        ungroup.Click += (_, _) => vm.UngroupArticleTabGroup(group);
        menu.Items.Add(ungroup);

        var closeGrp = new MenuItem { Header = "Close group" };
        closeGrp.Click += (_, _) => vm.CloseArticleTabGroup(group);
        menu.Items.Add(closeGrp);

        menu.Open(pill);
    }
}
