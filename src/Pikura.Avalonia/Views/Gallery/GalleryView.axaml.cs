using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;
using Pikura.Avalonia.Views.Artwork;
using Pikura.Avalonia.Views.Dialogs;
using Pikura.Core.Services;
using Pikura.Core.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pikura.Avalonia.Views.Gallery;

public partial class GalleryView : UserControl
{
    private bool _scrollHooked;

    public GalleryView()
    {
        InitializeComponent();
        LayoutUpdated += OnLayoutUpdated;
        SizeChanged += (_, _) => UpdateResponsiveSidePanel();
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnUnloaded;
        // Any scroll, click or key in the artist list cancels pending programmatic centering.
        ArtistList.AddHandler(PointerWheelChangedEvent, (_, _) => _artistScrollGen++, RoutingStrategies.Tunnel, true);
        ArtistList.AddHandler(PointerPressedEvent, (_, _) => _artistScrollGen++, RoutingStrategies.Tunnel, true);
        ArtistList.AddHandler(KeyDownEvent, (_, _) => _artistScrollGen++, RoutingStrategies.Tunnel, true);
        // On the window, because Ctrl+Tab often arrives while focus is outside the Gallery.
        AttachedToVisualTree += (_, _) =>
        {
            _keyTopLevel = TopLevel.GetTopLevel(this);
            _keyTopLevel?.AddHandler(KeyDownEvent, OnGalleryTabKeyDown, RoutingStrategies.Tunnel);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _keyTopLevel?.RemoveHandler(KeyDownEvent, OnGalleryTabKeyDown);
            _keyTopLevel = null;
        };

        // Wire ToggleBrowse + Expand + Close events from both viewers
        GallerySideViewer.ToggleBrowse += OnToggleBrowse;
        GallerySideViewer.ExpandViewer += OnExpandViewer;
        GallerySideViewer.ViewerClosed += OnViewerClosed;
        GallerySideViewer.RequestFullscreen += OnRequestFullscreen;
        GalleryFullViewer.ToggleBrowse  += OnToggleBrowse;
        GalleryFullViewer.ExpandViewer  += OnExpandViewer;
        GalleryFullViewer.ViewerClosed  += OnViewerClosed;
        GalleryFullViewer.RequestFullscreen += OnRequestFullscreen;
    }

    /// <summary>Browse/panel button → toggle side-panel visibility only.</summary>
    private void OnToggleBrowse(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        e.Handled = true;
        if (VM != null)
        {
            VM.ShowPreview = !VM.ShowPreview;
            Pikura.Avalonia.Services.AppServices.Get<Pikura.Core.Settings.SettingsService>().Update(s => s.ViewerBrowsePanelHidden = !VM.ShowPreview);
        }
    }

    /// <summary>Expand button → toggle full-screen overlay. Collage mode (IsCollageMode/
    /// CollageItems on the shared GalleryViewModel) is bound directly in XAML, so it's already
    /// reflected on whichever viewer instance becomes visible — no manual sync needed here.</summary>
    private void OnExpandViewer(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        e.Handled = true;
        if (VM == null) return;
        VM.IsViewerExpanded = !VM.IsViewerExpanded;
        if (!VM.IsViewerExpanded) VM.ShowPreview = true;
    }

    /// <summary>"Fullscreen" while in Collage mode — unconditionally goes full-screen (never
    /// toggles off), unlike OnExpandViewer.</summary>
    private void OnRequestFullscreen(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        e.Handled = true;
        if (VM == null) return;
        VM.IsViewerExpanded = true;
    }

    private void OnViewerClosed(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        e.Handled = true;
        if (VM == null) return;
        VM.ShowPreview = false;
        VM.IsViewerExpanded = false;
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e) { }

    private GalleryViewModel? VM => DataContext as GalleryViewModel;

    private GalleryViewModel? _wiredVm;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_wiredVm != null)
        {
            _wiredVm.CopyToClipboardRequested -= OnCopyToClipboardRequested;
            _wiredVm.RevealArtistRequested -= CenterSelectedArtist;
        }

        if (VM is { } vm)
        {
            vm.PropertyChanged += OnVmPropertyChanged;
            vm.CopyToClipboardRequested += OnCopyToClipboardRequested;
            vm.RevealArtistRequested += CenterSelectedArtist;
            Pikura.Avalonia.Services.ScrollAnchor.Attach(this, vm.ScrollAnchor, vm.FilteredArtworks);
            _wiredVm = vm;
            CenterSelectedArtist();
        }
    }

    private void OnCopyToClipboardRequested(string text)
    {
        CopyToClipboard(text);
    }

    private int _artistScrollGen;

    private void CenterSelectedArtist() => ScrollSelectedArtistIntoView(center: true);

    /// <summary>Brings the selected artist into view in the artist list; with <paramref name="center"/>
    /// (programmatic navigation) it's centered, otherwise an artist already in view is left alone.
    /// Retried a few times because the Gallery is often still being swapped in (page transition,
    /// first layout) when this runs. A newer request or any user input in the list cancels it.</summary>
    private void ScrollSelectedArtistIntoView(bool center)
    {
        var gen = ++_artistScrollGen;
        void Attempt(int attempt)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (gen != _artistScrollGen) return;
                if (VM?.SelectedArtist is not { } artist || ArtistList?.Items.Contains(artist) != true) return;
                if (ArtistList.IsEffectivelyVisible && ArtistList.Bounds.Height > 0
                    && ArtistList.FindDescendantOfType<ScrollViewer>() is { } sv)
                {
                    var c = ArtistList.ContainerFromItem(artist);
                    var inView = c?.TranslatePoint(default, sv) is { } top
                                 && top.Y >= 0 && top.Y + c.Bounds.Height <= sv.Viewport.Height;
                    if (inView && !center) return;
                    if (!inView)
                    {
                        ArtistList.ScrollIntoView(artist);
                        c = ArtistList.ContainerFromItem(artist);
                    }
                    if (center && c?.TranslatePoint(default, sv) is { } p)
                    {
                        var y = sv.Offset.Y + p.Y - (sv.Viewport.Height - c.Bounds.Height) / 2;
                        sv.Offset = new global::Avalonia.Vector(sv.Offset.X, Math.Max(0, y));
                    }
                }
                if (attempt < 4)
                    DispatcherTimer.RunOnce(() => Attempt(attempt + 1), TimeSpan.FromMilliseconds(150 * (attempt + 1)));
            }, global::Avalonia.Threading.DispatcherPriority.Background);
        }
        Attempt(0);
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GalleryViewModel.ShowPreview))
            Dispatcher.UIThread.Post(UpdateResponsiveSidePanel, DispatcherPriority.Background);
        if (e.PropertyName == nameof(GalleryViewModel.SelectedArtist))
            ScrollSelectedArtistIntoView(center: false);
        if (e.PropertyName == nameof(GalleryViewModel.SelectedArtistTab))
            Dispatcher.UIThread.Post(BringSelectedArtistTabIntoView, DispatcherPriority.Background);
        if (e.PropertyName == nameof(GalleryViewModel.IsFixedHeight)
            || e.PropertyName == nameof(GalleryViewModel.IsNaturalHeight)
            || e.PropertyName == nameof(GalleryViewModel.CardHeightMode))
        {
            Dispatcher.UIThread.Post(InvalidateArtworksPanel, global::Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    private void InvalidateArtworksPanel()
    {
        // The MasonryPanel lives inside an ItemsPanelTemplate; walk the visual tree to find it
        var panel = FindMasonryPanel(this);
        if (panel == null) return;
        // Invalidate each wrapper Panel AND its children (Fixed/Natural Border) so
        // the IsVisible change is reflected before MasonryPanel re-measures.
        foreach (var child in panel.Children)
        {
            if (child is global::Avalonia.Controls.Panel wrapperPanel)
                foreach (var sub in wrapperPanel.Children)
                    sub.InvalidateMeasure();
            child.InvalidateMeasure();
        }
        panel.InvalidateMeasure();
    }

    private static MasonryPanel? FindMasonryPanel(global::Avalonia.Visual root)
    {
        if (root is MasonryPanel mp) return mp;
        foreach (var v in global::Avalonia.VisualTree.VisualExtensions.GetVisualChildren(root))
        {
            var found = FindMasonryPanel(v);
            if (found != null) return found;
        }
        return null;
    }

    private bool _isDraggingSplitter;
    private double _dragStartX;
    private double _dragStartPanelWidth;

    private void OnSplitterPointerPressed(object? sender, global::Avalonia.Input.PointerPressedEventArgs e)
    {
        if (sender is not global::Avalonia.Controls.Border splitter || VM == null) return;
        var pt = e.GetPosition(this);
        _isDraggingSplitter = true;
        _dragStartX = pt.X;
        _dragStartPanelWidth = VM.BrowsePanelWidth;
        VM.IsResizingPanel = true;
        e.Pointer.Capture(splitter);
        e.Handled = true;
    }

    private void OnSplitterPointerMoved(object? sender, global::Avalonia.Input.PointerEventArgs e)
    {
        if (!_isDraggingSplitter || VM == null) return;
        var contentGrid = this.FindControl<Grid>("ContentGrid");
        if (contentGrid == null) return;
        var available = contentGrid.Bounds.Width;
        if (available <= 0) return;

        var pt = e.GetPosition(this);
        var dx = pt.X - _dragStartX;
        // Dragging left (dx < 0) grows the panel
        var newWidth = _dragStartPanelWidth - dx;
        var maxWidth = available - 300;
        if (newWidth < 300) newWidth = 300;
        if (newWidth > maxWidth) newWidth = maxWidth;
        VM.BrowsePanelWidth = newWidth;
    }

    private void OnSplitterPointerReleased(object? sender, global::Avalonia.Input.PointerReleasedEventArgs e)
    {
        if (!_isDraggingSplitter || VM == null) return;
        _isDraggingSplitter = false;
        e.Pointer.Capture(null);
        // Re-enable persistence then nudge the value to trigger one save
        VM.IsResizingPanel = false;
        var w = VM.BrowsePanelWidth;
        VM.BrowsePanelWidth = w + 0.001;  // force change notification
        VM.BrowsePanelWidth = w;          // restore exact value (and persist)
    }

    private bool _narrowFullViewerMode;

    private void UpdateResponsiveSidePanel()
    {
        if (VM is not { } vm0) return;
        var contentGrid = this.FindControl<Grid>("ContentGrid");
        if (contentGrid == null || contentGrid.ColumnDefinitions.Count < 3) return;
        var available = contentGrid.Bounds.Width;
        if (available <= 0) return;

        var splitter = this.FindControl<Border>("GallerySplitter");
        var panelHost = this.FindControl<Border>("GallerySidePanelHost");
        var panelBox = this.FindControl<Border>("GallerySidePanelBox");

        // When the pane is too narrow to show both a >=280px grid and >=300px side panel,
        // give the open viewer full pane width instead of clipping it to an unusable sliver.
        var wantNarrow = vm0.ShowPreview && available < 620;
        if (wantNarrow)
        {
            if (!_narrowFullViewerMode)
            {
                _narrowFullViewerMode = true;
                contentGrid.ColumnDefinitions[0].MinWidth = 0;
                contentGrid.ColumnDefinitions[0].Width = new GridLength(0);
                contentGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
                if (splitter != null) splitter.IsVisible = false;
                if (panelHost != null) panelHost.Margin = new Thickness(0);
                if (panelBox != null)
                {
                    panelBox.MinWidth = 0;
                    panelBox.Width = double.NaN;
                }
            }
            return;
        }

        if (_narrowFullViewerMode)
        {
            _narrowFullViewerMode = false;
            contentGrid.ColumnDefinitions[0].MinWidth = 280;
            contentGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            contentGrid.ColumnDefinitions[2].Width = GridLength.Auto;
            if (splitter != null) splitter.IsVisible = vm0.ShowPreview;
            if (panelHost != null) panelHost.Margin = new Thickness(6, 0, 0, 0);
            if (panelBox != null)
            {
                panelBox.MinWidth = 300;
                panelBox.ClearValue(global::Avalonia.Layout.Layoutable.WidthProperty);
            }
        }
        else if (splitter != null && splitter.IsVisible != vm0.ShowPreview)
        {
            splitter.IsVisible = vm0.ShowPreview;
        }

        // Clamp persisted BrowsePanelWidth to current container width so it can't overflow
        if (available >= 620)
        {
            var maxAllowed = available - 300;
            if (vm0.BrowsePanelWidth > maxAllowed)
                vm0.BrowsePanelWidth = Math.Max(300, maxAllowed);
        }
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        UpdateResponsiveSidePanel();

        if (_scrollHooked) return;
        var gs = this.FindControl<ScrollViewer>("GridScroll");
        var ls = this.FindControl<ScrollViewer>("ListScroll");
        if (gs == null && ls == null) return;
        _scrollHooked = true;
        HookScrollViewer(gs);
        HookScrollViewer(ls);
        // Restore sort combo selection from persisted VM state
        if (VM is { } vm)
        {
            if (this.FindControl<ComboBox>("SortCombo") is { } combo) combo.SelectedIndex = (int)vm.SortMode;
            if (this.FindControl<ComboBox>("SortComboCondensed") is { } combo2) combo2.SelectedIndex = (int)vm.SortMode;
        }
        LayoutUpdated -= OnLayoutUpdated;
    }

    private void HookScrollViewer(ScrollViewer? sv)
    {
        if (sv == null) return;
        sv.ScrollChanged += OnScrollChanged;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        var nearBottom = sv.Offset.Y + sv.Viewport.Height >= sv.Extent.Height - 400;
        if (nearBottom && VM is { } vm)
            _ = vm.TriggerAutoLoadAsync();
    }

    // Left-click → open inline viewer inside the gallery
    // If card is blurred (R-18 + blur setting), single click unblurs, double click opens viewer
    private void OnArtworkCardClicked(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse) { _tapPtr = e.Pointer.Type; return; }

        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
        if (sender is not Control ctrl) return;
        if (ctrl.DataContext is not ArtworkCardViewModel card) return;
        if (e.Handled) return; // Already handled by inner element (e.g., tag chip)
        if (e.Source is CheckBox || e.Source is Button) return;
        // Check if the source is a tag chip border by checking DataContext is string
        if (e.Source is Border srcBorder && srcBorder.DataContext is string) return;
        if (e.Source is TextBlock tb && tb.Parent is Border bp && bp.DataContext is string) return;

        // Check if blur is enabled and card is R-18
        var blurEnabled = VM?.SettingsService.Current.BlurR18Content ?? false;
        var shouldBlur = blurEnabled && card.IsR18;

        e.Handled = true;

        if (shouldBlur && card.IsBlurred)
        {
            // Single click on blurred card: unblur it
            card.IsBlurred = false;
        }
        else
        {
            // Single click: ensure side panel is open, then open the card as a tab in the viewer
            if (VM != null && !VM.ShowPreview) VM.ShowPreview = true;
            VM?.OpenInlineViewer(card);
        }
    }

    private void OnTagChipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
            OnTagClicked(tag);
        e.Handled = true;
    }

    private void OnTagChipPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
        if (sender is Border b && b.DataContext is string tag)
        {
            // Shift+click always forces a global all-followed tag search.
            // Otherwise the tag chip behaviour follows the toolbar search scope.
            bool forceAllFollowed = (e.KeyModifiers & KeyModifiers.Shift) == KeyModifiers.Shift;
            if (VM is { } vm)
            {
                if (forceAllFollowed || vm.SearchScope == GallerySearchScope.AllFollowedArtists)
                {
                    vm.IdSearchQuery = tag;
                    if (vm.SearchByTagCommand.CanExecute(tag))
                        _ = vm.SearchByTagCommand.ExecuteAsync(tag);
                }
                else
                {
                    vm.TagIncludeFilter = tag;
                    vm.ShowFilters = true;
                }
            }
        }
        e.Handled = true;
    }

    private void OnArtworkCheckboxClicked(object? sender, RoutedEventArgs e)
    {
        VM?.NotifySelectionChanged();
    }

    private void SwallowPointer(object? sender, PointerPressedEventArgs e) => e.Handled = true;

    private void OnContextDownloadAll(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is { } card) _ = VM?.DownloadSingleAsync(card);
    }
    private void OnContextDownloadThisPage(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is { } card) _ = VM?.DownloadSinglePageAsync(card, 0);
    }
    private async void OnContextOpenPopup(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        var window = TopLevel.GetTopLevel(this) as Window;
        if (window == null || VM == null) return;
        var viewer = new ArtworkViewerWindow(card.Artwork, VM);
        await viewer.ShowDialog(window);
    }

    private void OnContextOpenSidePanel(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card || VM == null) return;
        VM.OpenInViewer(card);
        VM.ShowPreview = true;
    }

    private void OnContextOpenFullScreen(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card || VM == null) return;
        VM.OpenInViewer(card);
        VM.IsViewerExpanded = true;
    }

    private void OnContextOpenInNewTab(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card || VM == null) return;
        VM.OpenInNewTab(card);
    }

    private void OnContextOpenArtistGalleryNewTab(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is { } item) ArtistGalleryLinks.OpenInNewTab(this, item.UserId, item.UserName);
    }

    private void OnContextOpenArtistGallery(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card || VM == null) return;
        _ = VM.LoadArtistByIdCommand.ExecuteAsync(card.UserId);
    }
    private void OnContextCopyId(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        CopyToClipboard(card.Id);
    }

    /// <summary>Exports the right-clicked artwork's metadata to a file.</summary>
    private async void OnContextExportMetadata(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        await ExportMetadataAsync([card.Artwork], $"{card.Id} - {card.Title}");
    }

    /// <summary>
    /// Exports every selected artwork. Falls back to the right-clicked one when nothing is
    /// selected, so the menu item is never a dead end.
    /// </summary>
    private async void OnContextExportSelectedMetadata(object? sender, RoutedEventArgs e)
    {
        var selected = VM?.FilteredArtworks.Where(a => a.IsSelected).ToList() ?? [];

        if (selected.Count == 0)
        {
            if (GetCardFromMenu(sender) is not { } card) return;
            selected = [card];
        }

        await ExportMetadataAsync(
            selected.Select(c => c.Artwork).ToList(),
            $"pikura-{selected.Count}-artworks");
    }

    private async Task ExportMetadataAsync(IReadOnlyList<Pikura.Core.Models.ArtworkPreview> artworks, string suggestedName)
    {
        if (TopLevel.GetTopLevel(this) is not Window window) return;

        var exporter = AppServices.Get<Services.MetadataExportService>();
        var count = await exporter.ExportAsync(artworks, window, suggestedName);

        if (VM != null && count > 0)
            VM.StatusMessage = string.Format(LocalizationService.Instance["Gallery_Status_ExportedMeta"], count);
    }

    // "Copy artist ID" on artwork cards — answers the user request to grab an
    // unfollowed artist's ID without first having to follow them. Mirrors the
    // same routing as the inline viewer's context menu so behaviour is
    // identical no matter which surface the user clicks from.
    private void OnContextCopyArtistId(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        if (string.IsNullOrWhiteSpace(card.UserId)) return;
        CopyToClipboard(card.UserId);
        try { Services.QuickClipboardService.CopyArtist(card.UserId); } catch { /* non-fatal */ }
        if (VM != null) VM.StatusMessage = string.Format(LocalizationService.Instance["Common_Status_CopiedArtistId"], card.UserId, card.UserName);
    }

    private void OnContextCopyImage(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        CopyBitmapToClipboard(card.Thumbnail);
    }

    private async void OnContextUseAsBackground(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        if (string.IsNullOrWhiteSpace(card.ThumbnailUrl)) return;
        try
        {
            await AppServices.Get<BackgroundOverlayService>()
                .UseAsBackgroundFromCardAsync(card, window: TopLevel.GetTopLevel(this) as Window);
        }
        catch { /* non-fatal */ }
    }

    private void CopyBitmapToClipboard(global::Avalonia.Media.Imaging.Bitmap? bmp)
    {
        if (bmp == null) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        _ = clipboard.SetBitmapAsync(bmp);
    }

    private void CopyToClipboard(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        var dt = new global::Avalonia.Input.DataTransfer();
        dt.Add(global::Avalonia.Input.DataTransferItem.CreateText(text));
        _ = clipboard.SetDataAsync(dt);
    }
    private void OnContextOpenPixiv(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        OpenUrl($"https://www.pixiv.net/artworks/{card.Id}");
    }

    private void OnContextToggleSelection(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        card.IsSelected = !card.IsSelected;
        VM?.NotifySelectionChanged();
    }

    private void OnContextToggleFavorite(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card) return;
        var favs = AppServices.Get<Pikura.Core.Services.LocalFavoritesService>();
        favs.Toggle(card.Artwork);
        card.IsLocalFavorite = favs.IsFavorite(card.Id);
    }

    private void OnHoshiButtonClicked(object? sender, RoutedEventArgs e)
    {
        var window = this.VisualRoot as Window ?? TopLevel.GetTopLevel(this) as Window;
        if (window is MainWindow mw) mw.HoshiButton_Click(sender, e);
    }

    private async void OnContextToggleFollow(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card || VM == null) return;
        await ToggleArtistFollowAsync(card.UserId, card.UserName, card.IsFollowed, VM,
            onChanged: followed => card.IsFollowed = followed);
    }

    /// <summary>Shared follow/unfollow logic used by artwork-card and artist-list context menus.</summary>
    private static async Task ToggleArtistFollowAsync(
        string userId, string userName, bool currentlyFollowed, GalleryViewModel vm, Action<bool> onChanged)
    {
        if (string.IsNullOrEmpty(userId)) return;
        var pixivClient = AppServices.Get<PixivClient>();
        var ok = currentlyFollowed
            ? await pixivClient.UnfollowUserAsync(userId)
            : await pixivClient.FollowUserAsync(userId);

        if (ok)
        {
            var followed = !currentlyFollowed;
            onChanged(followed);
            vm.SetArtistFollowed(userId, userName, followed);
            vm.StatusMessage = followed ? $"Following {userName}" : $"Unfollowed {userName}";
        }
        else
        {
            vm.StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Pikura_CouldNotUpdateFollowFollowUnfollow"];
        }
    }

    private void OnContextUgoiraOptions(object? sender, RoutedEventArgs e)
    {
        if (GetCardFromMenu(sender) is not { } card || VM == null) return;
        // Open the ugoira in Image Editor which will show the options dialog
        var window = TopLevel.GetTopLevel(this) as Window;
        if (window == null) return;

        _ = Task.Run(async () =>
        {
            try
            {
                var ugoiraService = AppServices.Get<UgoiraService>();
                var imageLoader = AppServices.Get<PixivImageLoader>();

                // Create EditableArtwork with IllustType = 2 (ugoira)
                var editable = new EditableArtwork
                {
                    ArtworkId = card.Id,
                    Title = card.Title,
                    UserName = card.UserName,
                    PageCount = card.PageCount,
                    IllustType = 2 // Mark as ugoira
                };

                // Show the Image Editor which will detect ugoira and show options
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
                    VM.StatusMessage = string.Format(LocalizationService.Instance["Common_Status_UgoiraFailed"], ex.Message);
                });
            }
        });
    }

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private void OnAddSelectedToTabGroupClicked(object? sender, RoutedEventArgs e)
    {
        if (VM == null || sender is not Control anchor) return;
        var selected = VM.FilteredArtworks.Where(a => a.IsSelected).ToList();
        if (selected.Count == 0) return;
        ViewerTabGroupMenuHelper.OpenAddToTabGroupMenu(
            anchor, this, VM, selected, VM.FilteredArtworks.ToList(),
            VM.SelectedArtist != null ? $"Gallery:{VM.SelectedArtist.UserId}" : "Gallery");
    }

    private void OnCardContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        ApplyContextMenuVisibility(menu);
        if (VM != null && ViewerTabGroupMenuHelper.ResolveCard<ArtworkCardViewModel>(menu) == null)
        {
            var selected = VM.FilteredArtworks.Where(a => a.IsSelected).ToList();
            if (selected.Count > 0)
                ViewerTabGroupMenuHelper.InjectAddToTabGroupMenu(
                    menu, this, VM, selected, VM.FilteredArtworks.ToList(),
                    VM.SelectedArtist != null ? $"Gallery:{VM.SelectedArtist.UserId}" : "Gallery");
        }
    }

    private void OnListCardContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
        => ApplyContextMenuVisibility(sender as ContextMenu);

    private void ApplyContextMenuVisibility(ContextMenu? menu)
    {
        if (menu is null) return;
        var card = ViewerTabGroupMenuHelper.ResolveCard<ArtworkCardViewModel>(menu);
        if (card is null) return;

        foreach (var item in menu.Items)
        {
            if (item is not MenuItem mi) continue;
            if (mi.Tag as string == "UgoiraOptions")
                mi.IsVisible = card.IllustType == 2;
        }

        if (VM != null)
        {
            var selected = VM.FilteredArtworks.Where(a => a.IsSelected).ToList();
            var targets = selected.Count > 1 || selected.Any(a => a.Id == card.Id)
                ? selected
                : new List<ArtworkCardViewModel> { card };
            ViewerTabGroupMenuHelper.InjectAddToTabGroupMenu(
                menu, this, VM, targets, VM.FilteredArtworks.ToList(),
                VM.SelectedArtist != null ? $"Gallery:{VM.SelectedArtist.UserId}" : "Gallery");
        }
    }

    private void OnTagClicked(string tag)
    {
        if (VM?.SearchByTagCommand is { } cmd && cmd.CanExecute(tag))
            _ = cmd.ExecuteAsync(tag);
    }

    private static ArtworkCardViewModel? GetCardFromMenu(object? sender)
    {
        // Context menu DataContext IS the ArtworkCardViewModel (set by x:DataType binding)
        if (sender is MenuItem { DataContext: ArtworkCardViewModel card }) return card;
        // Fallback: walk up to ContextMenu and use PlacementTarget
        if (sender is MenuItem mi)
        {
            var cm = mi.Parent as ContextMenu ?? mi.GetLogicalParent<ContextMenu>();
            if (cm?.PlacementTarget is Control ctrl)
                return ctrl.DataContext as ArtworkCardViewModel;
        }
        return null;
    }

    private void OnIdSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) VM?.SearchByIdCommand.Execute(null);
    }

    private void OnSortComboChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (VM == null || sender is not ComboBox cb || cb.SelectedIndex < 0) return;
        VM.SortMode = (ArtworkSortMode)cb.SelectedIndex;
        var other = cb.Name == "SortCombo"
            ? this.FindControl<ComboBox>("SortComboCondensed")
            : this.FindControl<ComboBox>("SortCombo");
        if (other != null && other.SelectedIndex != cb.SelectedIndex)
            other.SelectedIndex = cb.SelectedIndex;
    }

    private void OnClearFilters(object? sender, RoutedEventArgs e)
    {
        if (VM == null) return;
        VM.TagIncludeFilter = string.Empty;
        VM.TagExcludeFilter = string.Empty;
        VM.DateFrom = null;
        VM.DateTo = null;
        VM.SortMode = ArtworkSortMode.Default;
        if (this.FindControl<ComboBox>("SortCombo") is { } combo) combo.SelectedIndex = 0;
        if (this.FindControl<ComboBox>("SortComboCondensed") is { } combo2) combo2.SelectedIndex = 0;
    }

    private async void OnDownloadPresetClicked(object? sender, RoutedEventArgs e)
    {
        var vm = VM;
        if (vm == null) return;

        // Priority: 1) selected artworks  2) currently viewed (inline viewer)  3) error
        var picked = vm.VisibleArtworks.Where(a => a.IsSelected).ToList();
        if (picked.Count == 0 && vm.InlineViewerCard != null)
        {
            // Use the currently viewed artwork
            picked = new List<ArtworkCardViewModel> { vm.InlineViewerCard };
        }

        if (picked.Count == 0)
        {
            vm.StatusMessage = Pikura.Avalonia.Localization.LocalizationService.Instance["Pikura_NoArtworkSelectedOrOpenClick"];
            return;
        }

        // Show preset window with the first artwork as preview
        var dialogService = AppServices.Get<DialogService>();
        var firstArtwork = picked[0].Artwork;
        var additionalArtworks = picked.Skip(1).Select(c => c.Artwork).ToList();

        var preset = await dialogService.ShowDownloadPresetDialogAsync(firstArtwork, additionalArtworks);
        if (preset != null)
        {
            foreach (var card in picked)
            {
                await vm.DownloadWithPresetAsync(card, preset);
            }
            vm.StatusMessage = string.Format(LocalizationService.Instance["Common_Status_QueuedPreset"], picked.Count, preset.Name);
        }
    }

    private async void OnDownloadRangeClicked(object? sender, RoutedEventArgs e)
    {
        var vm = VM;
        if (vm?.SelectedArtist == null) return;
        var total = vm.ArtworksTotal;
        if (total <= 0) return;
        var window = TopLevel.GetTopLevel(this) as Window;
        if (window == null) return;

        var dialog = new RangePickerDialog(
            title: $"Download range — {vm.SelectedArtist.Name}",
            description: $"{vm.SelectedArtist.Name} has {total} artworks (newest-first). " +
                         "Enter positions like \"1-20\", \"1,5-10,50\".",
            maxInclusive: total,
            placeholder: $"1-{Math.Min(total, 20)}");

        var ok = await dialog.ShowDialog<bool?>(window);
        if (ok == true && dialog.SelectedIndexes.Count > 0)
            await vm.DownloadArtworkRangeAsync(dialog.SelectedIndexes);
    }

    private void OnArtistIdPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBlock tb) return;
        // Get UserId from Tag since DataContext might not be available directly
        var userId = tb.Tag?.ToString();
        if (string.IsNullOrEmpty(userId)) return;

        if (e.GetCurrentPoint(tb).Properties.IsLeftButtonPressed)
        {
            CopyArtistIdToClipboard(userId);

            // Visual feedback - change text temporarily
            var originalText = tb.Text;
            var originalForeground = tb.Foreground;
            tb.Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Common_IdCopied"], userId);
            if (tb.TryFindResource("SuccessForegroundBrush", tb.ActualThemeVariant, out var ok) && ok is global::Avalonia.Media.IBrush okBrush)
                tb.Foreground = okBrush;

            // Reset after 2 seconds
            System.Threading.Tasks.Task.Delay(2000).ContinueWith(_ =>
            {
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    tb.Text = originalText;
                    tb.Foreground = originalForeground;
                });
            });

            e.Handled = true; // Prevent row selection when clicking ID
        }
    }

    private ArtistCardViewModel? _lastRightClickedArtist;

    private void OnArtistRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint((Control?)sender).Properties;
        if (props.IsMiddleButtonPressed && sender is Control { Tag: string userId } && VM != null)
        {
            e.Handled = true;
            _ = VM.OpenArtistInNewTabAsync(userId, activate: false, allowDuplicate: true);
            return;
        }
        // Right-click only opens the context menu; it must not select (and load) the artist.
        if (props.IsRightButtonPressed)
        {
            _lastRightClickedArtist = (sender as Control)?.DataContext as ArtistCardViewModel;
            e.Handled = true;
        }
    }

    private void OnOpenArtistGalleryMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ArtistCardViewModel artist } && VM != null) VM.SelectedArtist = artist;
    }

    private void OnOpenArtistInNewTabMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string userId } && VM != null)
            _ = VM.OpenArtistInNewTabAsync(userId, activate: VM.SettingsService?.Current.AutoSwitchToNewTab ?? true, allowDuplicate: true);
    }

    private void OnArtistRowContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || VM is not { } vm) return;

        // Clear any previously injected dynamic group items
        for (int i = menu.Items.Count - 1; i >= 0; i--)
        {
            if (menu.Items[i] is Control { Tag: "ArtistRowGroupDyn" })
                menu.Items.RemoveAt(i);
        }

        // Resolve the right-clicked ArtistCardViewModel (TopLevel right-click tracker guarantees 1st-click hit)
        ArtistCardViewModel? artist = ViewerTabGroupMenuHelper.ResolveCard<ArtistCardViewModel>(menu)
            ?? _lastRightClickedArtist;
        if (artist == null)
        {
            var tagId = menu.Items.OfType<MenuItem>().Select(m => m.Tag as string).FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
            if (!string.IsNullOrWhiteSpace(tagId))
                artist = vm.Artists.FirstOrDefault(a => a.UserId == tagId);
        }
        if (artist == null || string.IsNullOrWhiteSpace(artist.UserId)) return;

        var existingTabs = vm.ArtistTabs.Where(t => t.UserId == artist.UserId).ToList();
        var groupedTabs = existingTabs.Where(t => t.GroupId != null).ToList();

        int insertAt = Math.Min(2, menu.Items.Count);
        void InsertDyn(Control item)
        {
            item.Tag = "ArtistRowGroupDyn";
            menu.Items.Insert(insertAt++, item);
        }

        InsertDyn(new Separator());

        // 1) Add / Copy artist instance to group (always allows multiple instances across groups)
        var addSub = new MenuItem
        {
            Header = "Add / Copy to artist group",
            Icon = new global::Pikura.Avalonia.Controls.AppIcon { Icon = "Folder", Size = 14 }
        };
        var newRand = new MenuItem { Header = "New group (random color)" };
        newRand.Click += (_, _) =>
        {
            var tab = vm.OpenFreshArtistTabInstance(artist.UserId, artist.Name, activate: true);
            if (tab != null) vm.CreateArtistTabGroupForTabs([tab]);
        };
        addSub.Items.Add(newRand);

        var newCustom = new MenuItem { Header = "New group (choose name & color…)" };
        newCustom.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window top) return;
            var defaultName = TabGroup.ResolveDefaultName(vm.ArtistTabGroups, null, artist.Name);
            var defaultColor = TabGroup.PickRandomColor(vm.ArtistTabGroups);
            var picked = await ShowNewGroupDialogAsync(top, defaultName, defaultColor);
            if (picked is { } p)
            {
                var tab = vm.OpenFreshArtistTabInstance(artist.UserId, artist.Name, activate: true);
                if (tab != null) vm.CreateArtistTabGroupForTabs([tab], p.Name, p.ColorHex);
            }
        };
        addSub.Items.Add(newCustom);

        var multiGrp = new MenuItem { Header = "Add to multiple groups…" };
        multiGrp.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            var res = await ViewerTabGroupMenuHelper.ShowMultiGroupDialogAsync(owner, vm.ArtistTabGroups.ToList(), artist.Name);
            if (res == null) return;
            GalleryArtistTab? last = null;
            foreach (var g in res.SelectedGroups)
                last = vm.OpenFreshArtistTabInstance(artist.UserId, artist.Name, g, activate: false) ?? last;
            if (res.CreateNewGroup)
            {
                var newNames = (res.NewGroupName ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (newNames.Length == 0) newNames = [string.Empty];
                for (int i = 0; i < newNames.Length; i++)
                {
                    var color = i == 0 ? res.NewGroupColorHex : TabGroup.PickRandomColor(vm.ArtistTabGroups);
                    var gName = string.IsNullOrWhiteSpace(newNames[i]) ? null : newNames[i];
                    var tab = vm.OpenFreshArtistTabInstance(artist.UserId, artist.Name, activate: false);
                    if (tab != null)
                    {
                        vm.CreateArtistTabGroupForTabs([tab], gName, color);
                        last = tab;
                    }
                }
            }
            if (last != null) vm.SelectedArtistTab = last;
        };
        addSub.Items.Add(multiGrp);

        if (vm.ArtistTabGroups.Count > 0)
        {
            addSub.Items.Add(new Separator());
            foreach (var grp in vm.ArtistTabGroups)
            {
                var captured = grp;
                bool alreadyInGroup = existingTabs.Any(t => t.GroupId == captured.Id);
                var gItem = new MenuItem
                {
                    Header = alreadyInGroup ? $"{grp.DisplayName} (copy)" : grp.DisplayName,
                    Icon = new Border
                    {
                        Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                        Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse(grp.ColorHex))
                    }
                };
                gItem.Click += (_, _) => vm.OpenFreshArtistTabInstance(artist.UserId, artist.Name, captured, activate: true);
                addSub.Items.Add(gItem);
            }
        }
        InsertDyn(addSub);

        // 2) Move existing open tab(s) to another group
        if (existingTabs.Count > 0 && vm.ArtistTabGroups.Count > 0)
        {
            var moveSub = new MenuItem { Header = existingTabs.Count == 1 ? "Move open tab to group" : $"Move {existingTabs.Count} open tabs to group" };
            foreach (var grp in vm.ArtistTabGroups)
            {
                var captured = grp;
                var gItem = new MenuItem
                {
                    Header = grp.DisplayName,
                    Icon = new Border
                    {
                        Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                        Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse(grp.ColorHex))
                    }
                };
                gItem.Click += (_, _) =>
                {
                    if (captured.IsCollapsed) captured.IsCollapsed = false;
                    vm.AddArtistTabsToGroup(existingTabs, captured);
                };
                moveSub.Items.Add(gItem);
            }
            InsertDyn(moveSub);
        }

        // 3) Remove from group
        if (groupedTabs.Count > 0)
        {
            var rem = new MenuItem { Header = groupedTabs.Count == 1 ? "Remove from artist group" : $"Remove {groupedTabs.Count} tabs from groups" };
            rem.Click += (_, _) => vm.RemoveArtistTabsFromGroup(groupedTabs);
            InsertDyn(rem);
        }
    }

    private const double ArtistTabDragThreshold = 4.0;
    private GalleryArtistTab? _dragArtistTab;
    private Point _dragArtistTabStart;
    private double _dragArtistGrabOffsetX;
    private bool _isDraggingArtistTab;

    private TabGroup? _dragArtistGroup;
    private Point _dragArtistGroupStart;
    private double _dragArtistGroupGrabOffsetX;
    private bool _isDraggingArtistGroup;

    private static void ClearStripDragVisuals(Panel? panel)
    {
        if (panel == null) return;
        foreach (var child in panel.Children)
        {
            child.ZIndex = 0;
            child.RenderTransform = null;
            foreach (var b in child.GetVisualDescendants().OfType<Border>())
            {
                if (b.Name is "ArtistTabItem" or "ArtistGroupPill")
                {
                    b.RenderTransform = null;
                    b.Opacity = 1.0;
                }
            }
        }
    }

    private static void ApplyStripGlideVisual(Panel panel, object targetDataContext, string borderName, double pointerX, double grabOffsetX)
    {
        foreach (var child in panel.Children)
        {
            bool match = ReferenceEquals(child.DataContext, targetDataContext);
            child.ZIndex = match ? 100 : 0;
            foreach (var b in child.GetVisualDescendants().OfType<Border>())
            {
                if (b.Name is not ("ArtistTabItem" or "ArtistGroupPill")) continue;
                if (match && b.Name == borderName && b.Bounds.Width > 0)
                {
                    b.RenderTransform = null;
                    var origin = b.TranslatePoint(default, panel);
                    if (origin is { } pt)
                    {
                        var maxGlide = Math.Max(24.0, b.Bounds.Width * 0.85);
                        var dx = Math.Clamp(pointerX - (pt.X + grabOffsetX), -maxGlide, maxGlide);
                        b.RenderTransform = new global::Avalonia.Media.TranslateTransform(dx, 0);
                        b.Opacity = 0.92;
                    }
                }
                else
                {
                    b.RenderTransform = null;
                    b.Opacity = 1.0;
                }
            }
        }
    }

    private static void AutoScrollStripEdge(ScrollViewer? scroll, PointerEventArgs e)
    {
        if (scroll == null || scroll.Bounds.Width <= 0) return;
        var viewX = e.GetPosition(scroll).X;
        const double edgeZone = 36.0;
        const double step = 16.0;
        if (viewX < edgeZone && scroll.Offset.X > 0)
            scroll.Offset = new Vector(Math.Max(0, scroll.Offset.X - step), scroll.Offset.Y);
        else if (viewX > scroll.Bounds.Width - edgeZone)
            scroll.Offset = new Vector(scroll.Offset.X + step, scroll.Offset.Y);
    }

    private static int FindArtistStripDropIndex(Panel panel, int currentIndex, double pointerX)
    {
        const double hysteresis = 4.0;
        int toIndex = currentIndex;
        for (int i = 0; i < panel.Children.Count; i++)
        {
            if (i == currentIndex) continue;
            var bounds = panel.Children[i].Bounds;
            if (bounds.Width <= 0) continue;
            var mid = bounds.X + bounds.Width / 2;
            if (i < currentIndex && pointerX < mid - hysteresis)
                return i;
            if (i > currentIndex && pointerX > mid + hysteresis)
                toIndex = i;
        }
        return toIndex;
    }

    private void OnArtistTabPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: GalleryArtistTab tab } border || VM is not { } vm) return;
        var props = e.GetCurrentPoint(border).Properties;
        e.Handled = true;
        if (props.IsMiddleButtonPressed) { vm.CloseArtistTab(tab); return; }
        if (props.IsLeftButtonPressed)
        {
            var mods = e.KeyModifiers;
            if (ViewerTabGroupMenuHelper.IsCtrlPressed(mods))
            {
                vm.ToggleArtistTabMultiSelect(tab);
                return;
            }
            if (ViewerTabGroupMenuHelper.IsShiftPressed(mods))
            {
                vm.SelectArtistTabRange(tab);
                return;
            }
            if (ArtistTabItems.ItemsPanelRoot is Panel panel)
            {
                _dragArtistTab = tab;
                _dragArtistTabStart = e.GetPosition(panel);
                _dragArtistGrabOffsetX = e.GetPosition(border).X;
                _isDraggingArtistTab = false;
                e.Pointer.Capture(ArtistTabItems);
            }
            else
            {
                vm.ClearArtistTabMultiSelection();
                vm.SelectedArtistTab = tab;
            }
            return;
        }
        if (!props.IsRightButtonPressed) return;

        var loc = LocalizationService.Instance;
        var menu = new ContextMenu();

        var selectedTabs = vm.GetMultiSelectedArtistTabs();
        var hasMulti = selectedTabs.Count >= 2;
        var targets = hasMulti ? selectedTabs : new List<GalleryArtistTab> { tab };
        var noun = targets.Count > 1 ? $"{targets.Count} artist tabs" : "artist tab";

        MenuItem BuildGroupSubmenu(string header, bool copy)
        {
            var sub = new MenuItem { Header = header };

            var newRandom = new MenuItem { Header = "New group (random color)" };
            newRandom.Click += (_, _) =>
            {
                if (copy) vm.CopyArtistTabsToNewGroup(targets);
                else vm.CreateArtistTabGroupForTabs(targets);
            };
            sub.Items.Add(newRandom);

            var newCustom = new MenuItem { Header = "New group (choose name & color…)" };
            newCustom.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is not Window top) return;
                var singleName = targets.Count == 1 ? targets[0].Header : null;
                var defaultName = TabGroup.ResolveDefaultName(vm.ArtistTabGroups, null, singleName);
                var defaultColor = TabGroup.PickRandomColor(vm.ArtistTabGroups);
                var res = await ShowNewGroupDialogAsync(top, defaultName, defaultColor);
                if (res is { } picked)
                {
                    if (copy) vm.CopyArtistTabsToNewGroup(targets, picked.Name, picked.ColorHex);
                    else vm.CreateArtistTabGroupForTabs(targets, picked.Name, picked.ColorHex);
                }
            };
            sub.Items.Add(newCustom);

            if (copy)
            {
                var multiCopy = new MenuItem { Header = "Copy to multiple groups…" };
                multiCopy.Click += async (_, _) =>
                {
                    if (TopLevel.GetTopLevel(this) is not Window top) return;
                    var singleName = targets.Count == 1 ? targets[0].Header : null;
                    var res = await ViewerTabGroupMenuHelper.ShowMultiGroupDialogAsync(top, vm.ArtistTabGroups.ToList(), singleName);
                    if (res == null) return;
                    foreach (var targetGroup in res.SelectedGroups)
                        vm.CopyArtistTabsToGroup(targets, targetGroup);
                    if (res.CreateNewGroup)
                    {
                        var newNames = (res.NewGroupName ?? string.Empty)
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (newNames.Length == 0) newNames = [string.Empty];
                        for (int i = 0; i < newNames.Length; i++)
                        {
                            var color = i == 0 ? res.NewGroupColorHex : TabGroup.PickRandomColor(vm.ArtistTabGroups);
                            var name = string.IsNullOrWhiteSpace(newNames[i]) ? null : newNames[i];
                            vm.CopyArtistTabsToNewGroup(targets, name, color);
                        }
                    }
                };
                sub.Items.Add(multiCopy);
            }

            if (vm.ArtistTabGroups.Count > 0)
            {
                sub.Items.Add(new Separator());
                foreach (var g in vm.ArtistTabGroups.ToList())
                {
                    var grp = g;
                    var mi = new MenuItem { Header = grp.DisplayName };
                    mi.Icon = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = grp.Brush };
                    mi.Click += (_, _) =>
                    {
                        if (copy) vm.CopyArtistTabsToGroup(targets, grp);
                        else vm.AddArtistTabsToGroup(targets, grp);
                    };
                    sub.Items.Add(mi);
                }
            }
            return sub;
        }

        if (vm.ArtistTabGroups.Count > 0)
        {
            menu.Items.Add(BuildGroupSubmenu($"Move {noun} to group", copy: false));
            menu.Items.Add(BuildGroupSubmenu($"Copy {noun} to group", copy: true));
        }
        else
        {
            menu.Items.Add(BuildGroupSubmenu($"Add {noun} to new group", copy: false));
            menu.Items.Add(BuildGroupSubmenu($"Copy {noun} to new group(s)", copy: true));
        }

        if (targets.Any(t => t.HasGroup))
        {
            var removeGrp = new MenuItem { Header = targets.Count > 1 ? $"Remove {targets.Count} tabs from group" : "Remove from group" };
            removeGrp.Click += (_, _) => vm.RemoveArtistTabsFromGroup(targets);
            menu.Items.Add(removeGrp);
        }

        if (hasMulti)
        {
            menu.Items.Add(new Separator());
            var closeSelected = new MenuItem { Header = $"Close {targets.Count} selected tabs" };
            closeSelected.Click += (_, _) => vm.CloseSelectedArtistTabs(targets);
            menu.Items.Add(closeSelected);

            var clearSel = new MenuItem { Header = "Clear tab selection" };
            clearSel.Click += (_, _) => vm.ClearArtistTabMultiSelection();
            menu.Items.Add(clearSel);
        }

        menu.Items.Add(new Separator());

        var close = new MenuItem { Header = loc["Viewer_CloseThisTab"] };
        close.Click += (_, _) => vm.CloseArtistTab(tab);
        menu.Items.Add(close);
        if (vm.ArtistTabs.Count > 1)
        {
            var others = new MenuItem { Header = loc["Viewer_CloseOtherTabs"] };
            others.Click += (_, _) => vm.CloseOtherArtistTabs(tab);
            menu.Items.Add(others);
        }
        if (vm.ArtistTabs.IndexOf(tab) < vm.ArtistTabs.Count - 1)
        {
            var right = new MenuItem { Header = loc["Viewer_CloseTabsToRight"] };
            right.Click += (_, _) => vm.CloseArtistTabsToRight(tab);
            menu.Items.Add(right);
        }
        menu.Open(border);
    }

    private async Task OpenArtistGroupDownloadDialogAsync(IReadOnlyList<TabGroup> groups)
    {
        if (VM is not { } vm || groups.Count == 0) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var (artistCount, loadedCount) = vm.GetArtistGroupDownloadStats(groups);
        var title = groups.Count == 1
            ? $"Download Artist Group \"{groups[0].DisplayName}\""
            : $"Download {groups.Count} Artist Groups";

        var modeLoaded = new RadioButton
        {
            GroupName = "ArtistGrpDlMode",
            Content = $"Loaded artworks only ({loadedCount} currently cached across {artistCount} artist{(artistCount == 1 ? "" : "s")})",
            IsChecked = loadedCount > 0
        };
        var modeAll = new RadioButton
        {
            GroupName = "ArtistGrpDlMode",
            Content = $"All artworks from every artist in the group ({artistCount} artist{(artistCount == 1 ? "" : "s")})",
            IsChecked = loadedCount == 0
        };
        var modePerArtist = new RadioButton
        {
            GroupName = "ArtistGrpDlMode",
            Content = "Up to X latest artworks per artist"
        };
        var modeGlobal = new RadioButton
        {
            GroupName = "ArtistGrpDlMode",
            Content = "Global cap of X artworks total (balanced across artists)"
        };

        var capBox = new NumericUpDown
        {
            Value = 20,
            Minimum = 1,
            Maximum = 10000,
            Increment = 5,
            FormatString = "0",
            Width = 120,
            IsEnabled = false
        };
        void SyncCapEnabled(object? _, RoutedEventArgs __)
            => capBox.IsEnabled = modePerArtist.IsChecked == true || modeGlobal.IsChecked == true;
        modeLoaded.IsCheckedChanged += SyncCapEnabled;
        modeAll.IsCheckedChanged += SyncCapEnabled;
        modePerArtist.IsCheckedChanged += SyncCapEnabled;
        modeGlobal.IsCheckedChanged += SyncCapEnabled;

        var singleBatchCheck = new CheckBox
        {
            Content = "Download as a single batch job per group (uncheck for one job per artist)",
            IsChecked = true
        };
        var groupFolderCheck = new CheckBox
        {
            Content = "Save into group folder(s) (<DownloadRoot>\\<GroupName>)",
            IsChecked = true
        };

        var okBtn = new Button { Content = "Download", Classes = { "accent" }, Padding = new Thickness(16, 6) };
        var cancelBtn = new Button { Content = "Cancel", Padding = new Thickness(14, 6) };

        var dlg = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(18),
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "What to download:", FontWeight = global::Avalonia.Media.FontWeight.SemiBold, FontSize = 13 },
                    modeLoaded,
                    modeAll,
                    modePerArtist,
                    modeGlobal,
                    new StackPanel
                    {
                        Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                        Spacing = 10,
                        VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = "Max count (X):", VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center },
                            capBox
                        }
                    },
                    new Separator(),
                    singleBatchCheck,
                    groupFolderCheck,
                    new StackPanel
                    {
                        Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Margin = new Thickness(0, 8, 0, 0),
                        Children = { cancelBtn, okBtn }
                    }
                }
            }
        };

        GalleryViewModel.ArtistGroupDownloadOptions? result = null;
        okBtn.Click += (_, _) =>
        {
            var mode = modeAll.IsChecked == true ? GalleryViewModel.ArtistGroupDownloadMode.AllArtworks
                : modePerArtist.IsChecked == true ? GalleryViewModel.ArtistGroupDownloadMode.PerArtistCap
                : modeGlobal.IsChecked == true ? GalleryViewModel.ArtistGroupDownloadMode.GlobalCap
                : GalleryViewModel.ArtistGroupDownloadMode.LoadedOnly;
            var cap = Math.Max(1, (int)(capBox.Value ?? 20));
            result = new GalleryViewModel.ArtistGroupDownloadOptions(
                mode, cap, singleBatchCheck.IsChecked == true, groupFolderCheck.IsChecked == true);
            dlg.Close();
        };
        cancelBtn.Click += (_, _) => dlg.Close();
        await dlg.ShowDialog(owner);

        if (result != null)
            _ = vm.DownloadArtistTabGroupsAsync(groups, result);
    }

    private void OnArtistGroupsMenuClick(object? sender, RoutedEventArgs e)
    {
        if (VM is not { } vm || sender is not Control anchor) return;
        var menu = new ContextMenu();

        var selectedGroups = vm.GetMultiSelectedArtistTabGroups();
        if (selectedGroups.Count >= 2)
        {
            if (selectedGroups.Any(g => g.IsCollapsed))
            {
                var expSel = new MenuItem { Header = $"Expand {selectedGroups.Count} selected groups" };
                expSel.Click += (_, _) => vm.SetArtistTabGroupsCollapsed(selectedGroups, collapsed: false);
                menu.Items.Add(expSel);
            }
            if (selectedGroups.Any(g => !g.IsCollapsed))
            {
                var colSel = new MenuItem { Header = $"Collapse {selectedGroups.Count} selected groups" };
                colSel.Click += (_, _) => vm.SetArtistTabGroupsCollapsed(selectedGroups, collapsed: true);
                menu.Items.Add(colSel);
            }
            var ungroupSel = new MenuItem { Header = $"Ungroup {selectedGroups.Count} selected groups" };
            ungroupSel.Click += (_, _) => vm.UngroupArtistTabGroups(selectedGroups);
            menu.Items.Add(ungroupSel);
            var dlSel = new MenuItem { Header = $"Download {selectedGroups.Count} selected artist groups…" };
            dlSel.Click += async (_, _) => await OpenArtistGroupDownloadDialogAsync(selectedGroups);
            menu.Items.Add(dlSel);
            var closeSel = new MenuItem { Header = $"Close {selectedGroups.Count} selected groups" };
            closeSel.Click += (_, _) => vm.CloseArtistTabGroups(selectedGroups);
            menu.Items.Add(closeSel);
            var clearSel = new MenuItem { Header = "Clear group selection" };
            clearSel.Click += (_, _) => vm.ClearArtistTabGroupMultiSelection();
            menu.Items.Add(clearSel);
            menu.Items.Add(new Separator());
        }

        if (vm.SelectedArtistTab is { } cur)
        {
            var newFromCur = new MenuItem { Header = "New group from current artist tab" };
            newFromCur.Click += (_, _) => vm.CreateArtistTabGroup(cur);
            menu.Items.Add(newFromCur);
        }
        var ungrouped = vm.ArtistTabs.Where(t => string.IsNullOrEmpty(t.GroupId)).ToList();
        if (ungrouped.Count > 0)
        {
            var newFromUngrouped = new MenuItem { Header = $"Group all ungrouped artist tabs ({ungrouped.Count})" };
            newFromUngrouped.Click += (_, _) => vm.CreateArtistTabGroupForTabs(ungrouped);
            menu.Items.Add(newFromUngrouped);
        }

        if (vm.ArtistTabGroups.Count > 0)
        {
            menu.Items.Add(new Separator());
            if (vm.ArtistTabGroups.Any(g => g.IsCollapsed))
            {
                var expandAll = new MenuItem { Header = "Expand all groups" };
                expandAll.Click += (_, _) => vm.SetArtistTabGroupsCollapsed(vm.ArtistTabGroups.ToList(), collapsed: false);
                menu.Items.Add(expandAll);
            }
            if (vm.ArtistTabGroups.Any(g => !g.IsCollapsed))
            {
                var collapseAll = new MenuItem { Header = "Collapse all groups" };
                collapseAll.Click += (_, _) => vm.SetArtistTabGroupsCollapsed(vm.ArtistTabGroups.ToList(), collapsed: true);
                menu.Items.Add(collapseAll);
            }

            menu.Items.Add(new Separator());
            foreach (var group in vm.ArtistTabGroups.ToList())
            {
                var captured = group;
                var row = new StackPanel
                {
                    Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                    Children =
                    {
                        new Border
                        {
                            Width = 10, Height = 10,
                            CornerRadius = new CornerRadius(5),
                            Background = group.Brush,
                            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = $"{group.DisplayName} ({group.MemberCount})",
                            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
                        }
                    }
                };
                var gSub = new MenuItem { Header = row };
                var toggle = new MenuItem { Header = group.IsCollapsed ? "Expand" : "Collapse" };
                toggle.Click += (_, _) => vm.ToggleArtistTabGroupCollapse(captured);
                gSub.Items.Add(toggle);

                var dlGrp = new MenuItem { Header = "Download group…" };
                dlGrp.Click += async (_, _) => await OpenArtistGroupDownloadDialogAsync([captured]);
                gSub.Items.Add(dlGrp);

                var rename = new MenuItem { Header = "Rename…" };
                rename.Click += async (_, _) =>
                {
                    if (TopLevel.GetTopLevel(this) is not Window top) return;
                    var newName = await ShowGroupRenameDialogAsync(top, captured.Name);
                    if (newName != null) vm.RenameArtistTabGroup(captured, newName);
                };
                gSub.Items.Add(rename);

                var ungroup = new MenuItem { Header = "Ungroup" };
                ungroup.Click += (_, _) => vm.UngroupArtistTabGroup(captured);
                gSub.Items.Add(ungroup);

                var close = new MenuItem { Header = "Close group" };
                close.Click += (_, _) => vm.CloseArtistTabGroup(captured);
                gSub.Items.Add(close);

                menu.Items.Add(gSub);
            }
        }

        menu.Open(anchor);
    }

    private void OnArtistStripPointerMoved(object? sender, PointerEventArgs e)
    {
        if (VM is not { } vm) return;
        if (_dragArtistTab == null && _dragArtistGroup == null) return;
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
        {
            EndArtistStripDrag(e.Pointer, completed: true);
            return;
        }
        if (ArtistTabItems.ItemsPanelRoot is not Panel panel || panel.Children.Count == 0) return;

        AutoScrollStripEdge(ArtistTabScroll, e);
        var pos = e.GetPosition(panel);

        if (_dragArtistTab is { } tab)
        {
            if (!_isDraggingArtistTab)
            {
                if (Math.Abs(pos.X - _dragArtistTabStart.X) < ArtistTabDragThreshold &&
                    Math.Abs(pos.Y - _dragArtistTabStart.Y) < ArtistTabDragThreshold)
                    return;
                _isDraggingArtistTab = true;
                ArtistTabItems.Cursor = new Cursor(StandardCursorType.DragMove);
            }

            var curIdx = vm.ArtistTabs.IndexOf(tab);
            if (curIdx >= 0)
            {
                var toIdx = FindArtistStripDropIndex(panel, curIdx, pos.X);
                if (toIdx != curIdx)
                    vm.MoveArtistTab(tab, toIdx, save: false);
                ApplyStripGlideVisual(panel, tab, "ArtistTabItem", pos.X, _dragArtistGrabOffsetX);
            }
            e.Handled = true;
            return;
        }

        if (_dragArtistGroup is { } group)
        {
            if (!_isDraggingArtistGroup)
            {
                if (Math.Abs(pos.X - _dragArtistGroupStart.X) < ArtistTabDragThreshold &&
                    Math.Abs(pos.Y - _dragArtistGroupStart.Y) < ArtistTabDragThreshold)
                    return;
                _isDraggingArtistGroup = true;
                ArtistTabItems.Cursor = new Cursor(StandardCursorType.DragMove);
            }

            var firstMember = vm.ArtistTabs.FirstOrDefault(t => t.GroupId == group.Id);
            if (firstMember != null)
            {
                var curIdx = vm.ArtistTabs.IndexOf(firstMember);
                var toIdx = FindArtistStripDropIndex(panel, curIdx, pos.X);
                if (toIdx != curIdx)
                    vm.MoveArtistTabGroup(group, toIdx, save: false);
                ApplyStripGlideVisual(panel, firstMember, "ArtistGroupPill", pos.X, _dragArtistGroupGrabOffsetX);
            }
            e.Handled = true;
        }
    }

    private void OnArtistStripPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragArtistTab == null && _dragArtistGroup == null) return;
        EndArtistStripDrag(e.Pointer, completed: true);
        e.Handled = true;
    }

    private void OnArtistStripPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_dragArtistTab == null && _dragArtistGroup == null) return;
        EndArtistStripDrag(pointer: null, completed: false);
    }

    private void EndArtistStripDrag(IPointer? pointer, bool completed)
    {
        ClearStripDragVisuals(ArtistTabItems.ItemsPanelRoot as Panel);
        ArtistTabItems.Cursor = null;
        pointer?.Capture(null);

        if (_dragArtistTab is { } tab)
        {
            var wasDragging = _isDraggingArtistTab;
            _dragArtistTab = null;
            _isDraggingArtistTab = false;
            if (wasDragging)
            {
                VM?.SaveArtistTabs();
            }
            else if (completed && VM is { } vm)
            {
                vm.ClearArtistTabMultiSelection();
                vm.SelectedArtistTab = tab;
            }
            return;
        }

        if (_dragArtistGroup is { } group)
        {
            var wasDragging = _isDraggingArtistGroup;
            _dragArtistGroup = null;
            _isDraggingArtistGroup = false;
            if (wasDragging) VM?.SaveArtistTabs();
            else if (completed) VM?.ToggleArtistTabGroupCollapse(group);
        }
    }

    private void OnArtistGroupPillPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: GalleryArtistTab { Group: { } group } } pill || VM is not { } vm) return;
        var props = e.GetCurrentPoint(pill).Properties;
        e.Handled = true;
        if (props.IsLeftButtonPressed)
        {
            var mods = e.KeyModifiers;
            if (ViewerTabGroupMenuHelper.IsCtrlPressed(mods))
            {
                vm.ToggleArtistTabGroupMultiSelect(group);
                return;
            }
            if (ViewerTabGroupMenuHelper.IsShiftPressed(mods))
            {
                vm.SelectArtistTabGroupRange(group);
                return;
            }
            if (ArtistTabItems.ItemsPanelRoot is Panel panel)
            {
                _dragArtistGroup = group;
                _dragArtistGroupStart = e.GetPosition(panel);
                _dragArtistGroupGrabOffsetX = e.GetPosition(pill).X;
                _isDraggingArtistGroup = false;
                e.Pointer.Capture(ArtistTabItems);
            }
            else
            {
                vm.ToggleArtistTabGroupCollapse(group);
            }
            return;
        }
        if (!props.IsRightButtonPressed) return;

        var menu = new ContextMenu();
        var selectedGroups = vm.GetMultiSelectedArtistTabGroups();
        if (selectedGroups.Count >= 2)
        {
            if (selectedGroups.Any(g => g.IsCollapsed))
            {
                var expSel = new MenuItem { Header = $"Expand {selectedGroups.Count} selected groups" };
                expSel.Click += (_, _) => vm.SetArtistTabGroupsCollapsed(selectedGroups, collapsed: false);
                menu.Items.Add(expSel);
            }
            if (selectedGroups.Any(g => !g.IsCollapsed))
            {
                var colSel = new MenuItem { Header = $"Collapse {selectedGroups.Count} selected groups" };
                colSel.Click += (_, _) => vm.SetArtistTabGroupsCollapsed(selectedGroups, collapsed: true);
                menu.Items.Add(colSel);
            }
            var ungroupSel = new MenuItem { Header = $"Ungroup {selectedGroups.Count} selected groups" };
            ungroupSel.Click += (_, _) => vm.UngroupArtistTabGroups(selectedGroups);
            menu.Items.Add(ungroupSel);
            var dlSel = new MenuItem { Header = $"Download {selectedGroups.Count} selected artist groups…" };
            dlSel.Click += async (_, _) => await OpenArtistGroupDownloadDialogAsync(selectedGroups);
            menu.Items.Add(dlSel);
            var closeSel = new MenuItem { Header = $"Close {selectedGroups.Count} selected groups" };
            closeSel.Click += (_, _) => vm.CloseArtistTabGroups(selectedGroups);
            menu.Items.Add(closeSel);
            var clearSel = new MenuItem { Header = "Clear group selection" };
            clearSel.Click += (_, _) => vm.ClearArtistTabGroupMultiSelection();
            menu.Items.Add(clearSel);
            menu.Items.Add(new Separator());
        }

        var dlSingle = new MenuItem { Header = $"Download group \"{group.DisplayName}\"…" };
        dlSingle.Click += async (_, _) => await OpenArtistGroupDownloadDialogAsync([group]);
        menu.Items.Add(dlSingle);
        menu.Items.Add(new Separator());

        var toggle = new MenuItem { Header = group.IsCollapsed ? "Expand group" : "Collapse group" };
        toggle.Click += (_, _) => vm.ToggleArtistTabGroupCollapse(group);
        menu.Items.Add(toggle);

        var rename = new MenuItem { Header = "Rename group..." };
        rename.Click += async (_, _) =>
        {
            var top = TopLevel.GetTopLevel(this) as Window;
            if (top == null) return;
            var name = await ShowGroupRenameDialogAsync(top, group.Name);
            if (!string.IsNullOrWhiteSpace(name)) vm.RenameArtistTabGroup(group, name);
        };
        menu.Items.Add(rename);

        var colorMenu = new MenuItem { Header = "Color" };
        foreach (var (cName, hex) in TabGroup.Palette)
        {
            var cHex = hex;
            var ci = new MenuItem { Header = cName };
            ci.Icon = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = global::Avalonia.Media.Brush.Parse(cHex) };
            ci.Click += (_, _) => vm.RecolorArtistTabGroup(group, cHex);
            colorMenu.Items.Add(ci);
        }
        colorMenu.Items.Add(new Separator());
        var customColor = new MenuItem { Header = "Custom color…" };
        customColor.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window top) return;
            var picked = await ShowGroupColorPickerDialogAsync(top, group.ColorHex);
            if (picked != null) vm.RecolorArtistTabGroup(group, picked);
        };
        colorMenu.Items.Add(customColor);
        menu.Items.Add(colorMenu);

        menu.Items.Add(new Separator());
        var ungroup = new MenuItem { Header = "Ungroup" };
        ungroup.Click += (_, _) => vm.UngroupArtistTabGroup(group);
        menu.Items.Add(ungroup);

        var closeGrp = new MenuItem { Header = "Close group" };
        closeGrp.Click += (_, _) => vm.CloseArtistTabGroup(group);
        menu.Items.Add(closeGrp);

        menu.Open(pill);
    }

    internal static async Task<string?> ShowGroupRenameDialogAsync(Window owner, string currentName)
    {
        var box = new TextBox { Text = currentName, MinWidth = 240, PlaceholderText = "Group name" };
        string? result = null;
        var ok = new Button { Content = "OK", Classes = { "accent" }, IsDefault = true, MinWidth = 72 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 72 };
        var dlg = new Window
        {
            Title = "Rename Tab Group",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    box,
                    new StackPanel
                    {
                        Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancel, ok }
                    }
                }
            }
        };
        ok.Click += (_, _) => { result = box.Text?.Trim(); dlg.Close(); };
        cancel.Click += (_, _) => dlg.Close();
        dlg.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        await dlg.ShowDialog(owner);
        return result;
    }

    internal static async Task<string?> ShowGroupColorPickerDialogAsync(Window owner, string currentHex)
    {
        var initial = global::Avalonia.Media.Color.TryParse(currentHex, out var parsed)
            ? parsed
            : global::Avalonia.Media.Color.Parse("#4C8BF5");
        var picker = new ColorView
        {
            Color = initial,
            IsAlphaEnabled = false,
            IsAlphaVisible = false,
            IsColorComponentsVisible = false,
            IsColorPaletteVisible = true,
            IsColorSpectrumVisible = true,
            IsHexInputVisible = true,
        };
        string? result = null;
        var ok = new Button { Content = "OK", Classes = { "accent" }, IsDefault = true, MinWidth = 72 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 72 };
        var dlg = new Window
        {
            Title = "Choose Group Color",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    picker,
                    new StackPanel
                    {
                        Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancel, ok }
                    }
                }
            }
        };
        ok.Click += (_, _) =>
        {
            var c = picker.Color;
            result = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            dlg.Close();
        };
        cancel.Click += (_, _) => dlg.Close();
        await dlg.ShowDialog(owner);
        return result;
    }

    internal static async Task<(string Name, string ColorHex)?> ShowNewGroupDialogAsync(
        Window owner, string defaultName, string defaultHex)
    {
        var box = new TextBox { Text = defaultName, MinWidth = 260, PlaceholderText = "Group name" };
        var initial = global::Avalonia.Media.Color.TryParse(defaultHex, out var parsed)
            ? parsed
            : global::Avalonia.Media.Color.Parse("#4C8BF5");
        var picker = new ColorView
        {
            Color = initial,
            IsAlphaEnabled = false,
            IsAlphaVisible = false,
            IsColorComponentsVisible = false,
            IsColorPaletteVisible = true,
            IsColorSpectrumVisible = true,
            IsHexInputVisible = true,
        };
        (string Name, string ColorHex)? result = null;
        var ok = new Button { Content = "Create Group", Classes = { "accent" }, IsDefault = true, MinWidth = 96 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 72 };
        var dlg = new Window
        {
            Title = "New Tab Group",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    box,
                    picker,
                    new StackPanel
                    {
                        Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancel, ok }
                    }
                }
            }
        };
        ok.Click += (_, _) =>
        {
            var c = picker.Color;
            var hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            var name = string.IsNullOrWhiteSpace(box.Text) ? defaultName : box.Text.Trim();
            result = (name, hex);
            dlg.Close();
        };
        cancel.Click += (_, _) => dlg.Close();
        dlg.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        await dlg.ShowDialog(owner);
        return result;
    }

    private TopLevel? _keyTopLevel;

    private void OnGalleryTabKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || (e.KeyModifiers & KeyModifiers.Control) == 0 || !IsEffectivelyVisible
            || VM is not { ShowArtistTabs: true } vm) return;
        e.Handled = true;
        vm.SelectAdjacentArtistTab((e.KeyModifiers & KeyModifiers.Shift) != 0 ? -1 : 1);
    }

    private void BringSelectedArtistTabIntoView()
    {
        if (VM?.SelectedArtistTab is not { } tab || ArtistTabItems.ContainerFromItem(tab) is not { } container) return;
        container.BringIntoView();
    }

    // The strip only scrolls sideways, so a normal mouse wheel scrolls it horizontally.
    private void OnArtistTabStripWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0 || ArtistTabScroll.Extent.Width <= ArtistTabScroll.Viewport.Width) return;
        var x = Math.Clamp(ArtistTabScroll.Offset.X - e.Delta.Y * 60, 0, ArtistTabScroll.Extent.Width - ArtistTabScroll.Viewport.Width);
        ArtistTabScroll.Offset = new Vector(x, ArtistTabScroll.Offset.Y);
        e.Handled = true;
    }

    private void OnArtistTabCloseClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: GalleryArtistTab tab }) VM?.CloseArtistTab(tab);
    }

    private void OnOpenArtistPageMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menuItem) return;
        var userId = menuItem.Tag?.ToString();
        if (!string.IsNullOrEmpty(userId))
        {
            var url = $"https://www.pixiv.net/en/users/{userId}";
            OpenUrl(url);
        }
    }

    private void OnCopyArtistIdMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menuItem) return;
        var userId = menuItem.Tag?.ToString();
        if (!string.IsNullOrEmpty(userId))
        {
            CopyArtistIdToClipboard(userId);
        }
    }

    private async void OnUnfollowArtistMenu(object? sender, RoutedEventArgs e)
    {
        if (VM == null) return;
        // The ContextMenu is set on the artist row Grid, so DataContext flows down to
        // the MenuItem as the row's ArtistCardViewModel.
        if (sender is not MenuItem { DataContext: ArtistCardViewModel artist }) return;
        await ToggleArtistFollowAsync(artist.UserId, artist.Name, currentlyFollowed: true, VM,
            onChanged: followed => artist.IsFollowed = followed);
    }

    private void CopyArtistIdToClipboard(string userId)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;

        var dt = new DataTransfer();
        dt.Add(DataTransferItem.CreateText(userId));
        _ = clipboard.SetDataAsync(dt);

        // Also save to quick clipboard
        QuickClipboardService.CopyArtist(userId);
    }
    
    private async void OnDownloadAllClicked(object? sender, RoutedEventArgs e)
    {
        var vm = VM;
        if (vm == null) return;
        await vm.DownloadAllAsync();
    }
    
    private async void OnDownloadLoadedClicked(object? sender, RoutedEventArgs e)
    {
        var vm = VM;
        if (vm == null) return;
        await vm.DownloadVisibleAsync();
    }
    
    private async void OnDownloadSelectedClicked(object? sender, RoutedEventArgs e)
    {
        var vm = VM;
        if (vm == null) return;
        await vm.DownloadSelectedAsync();
    }

    // Last non-mouse pointer type — distinguishes a touch tap from a scroll swipe.
    private PointerType _tapPtr = PointerType.Mouse;
    /// <summary>Touch/pen tap (finger lifted without scrolling): same action as the card click.</summary>
    private void OnArtworkCardClickedTapped(object? sender, TappedEventArgs e)
    {
        if (_tapPtr == PointerType.Mouse) return; // mouse already handled via PointerPressed
        if (sender is not Control c || c.DataContext is not ArtworkCardViewModel card) return;
        if (card.IsBlurred) card.IsBlurred = false; else { if (VM != null && !VM.ShowPreview) VM.ShowPreview = true; VM?.OpenInlineViewer(card); }
    }

    private void OnOpenSearchClicked(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Pikura.Avalonia.Views.MainWindow main) main.ShowSearchView();
    }
}
