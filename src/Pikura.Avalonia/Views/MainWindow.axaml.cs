using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Settings;
using Pikura.Core.Services;

namespace Pikura.Avalonia.Views;

public partial class MainWindow : Window
{
    private TrayIcon? _trayIcon;

    // Track normal window bounds before maximize (Avalonia doesn't have RestoreBounds)
    private double _normalWidth;
    private double _normalHeight;
    private int _normalX;
    private int _normalY;
    private bool _hasLoadedWindowBounds;
    private bool _isRestoringFromMaximize;

    public MainWindow()
    {
        InitializeComponent();
        AttachSidebarContextMenus();
        MainContentControl.PropertyChanged += (_, e) =>
        {
            if (e.Property == ContentControl.ContentProperty && !_suppressWorkspaceSync)
                UpdateActiveNav();
        };
        AddHandler(KeyDownEvent, OnWindowKeyDown, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        SidebarBorder.AddHandler(Button.ClickEvent, (_, ev) =>
        {
            if (_splitSectionKey == null) return;
            var cur = ev.Source as Control;
            while (cur != null && cur is not Button) cur = cur.Parent as Control;
            if (cur is not Button btn) return;
            var key = GetSectionKeyForNavButton(btn);
            if (key != null && key == _splitSectionKey)
            {
                ActivateWorkspaceSection(key);
                ev.Handled = true;
            }
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Touch mode: apply persisted mode, and "Auto" flips on first touch/pen press.
        AppServices.ApplyTouchMode(AppServices.Get<Pikura.Core.Settings.SettingsService>().Current.TouchMode);
        Gallery.ViewerTabGroupMenuHelper.EnsureRightClickTrackerInstalled();
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type is PointerType.Touch or PointerType.Pen)
                AppServices.NoteTouchInput();
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        // Windows needs a system resize frame for Aero Snap (Win+Arrow / drag-to-edge).
        // macOS and Linux keep the current borderless custom chrome.
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            WindowDecorations = WindowDecorations.BorderOnly;

        Loaded += OnLoaded;
        Closing += OnClosing;
        PropertyChanged += OnWindowPropertyChanged;
        ActualThemeVariantChanged += (_, _) => RebuildWorkspaceTabStrip();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property.Name == nameof(WindowState))
        {
            UpdateCaptionIcons();

            if (_hasLoadedWindowBounds && !_isRestoringFromMaximize && WindowState is WindowState.Normal or WindowState.Maximized)
            {
                var stateCode = WindowState == WindowState.Maximized ? 2 : 0;
                try
                {
                    var settings = AppServices.Get<SettingsService>();
                    settings.Update(s =>
                    {
                        s.WindowState = stateCode;
                        if (_normalWidth > 0 && _normalHeight > 0)
                        {
                            s.WindowWidth = _normalWidth;
                            s.WindowHeight = _normalHeight;
                            s.WindowX = _normalX;
                            s.WindowY = _normalY;
                        }
                    });
                }
                catch { /* best-effort */ }
            }
        }
        else if (_hasLoadedWindowBounds && !_isRestoringFromMaximize && WindowState == WindowState.Normal &&
                 (e.Property.Name == nameof(Width) || e.Property.Name == nameof(Height) || e.Property.Name == nameof(ClientSize)))
        {
            CaptureNormalBoundsIfValid();
        }
    }

    private void CaptureNormalBoundsIfValid()
    {
        if (WindowState != WindowState.Normal || Width <= 0 || Height <= 0) return;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var area = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1040);
        var scaling = screen?.Scaling ?? 1.0;
        var areaW = area.Width / scaling;
        var areaH = area.Height / scaling;
        // Ignore transient full-working-area bounds emitted mid-maximize/restore.
        if (Width >= areaW * 0.98 && Height >= areaH * 0.98) return;
        _normalWidth = Width;
        _normalHeight = Height;
        _normalX = Position.X;
        _normalY = Position.Y;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        // Re-apply now: in the constructor the app's MainWindow isn't assigned yet, so it was a no-op.
        AppServices.ApplyTouchMode(AppServices.Get<Pikura.Core.Settings.SettingsService>().Current.TouchMode);
        // Restore window size, position, and state
        try
        {
            var settings = AppServices.Get<SettingsService>();
            var s = settings.Current;

            // Screen bounds are in physical pixels; Width/Height are in DIPs (pixels / scaling).
            var saved = s.WindowX >= 0 && s.WindowY >= 0 ? new PixelPoint((int)s.WindowX, (int)s.WindowY) : (PixelPoint?)null;
            var screen = (saved is { } sp ? Screens.ScreenFromPoint(sp) : null) ?? Screens.Primary;
            var area = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1040);
            var scaling = screen?.Scaling ?? 1.0;
            var areaW = area.Width / scaling;
            var areaH = area.Height / scaling;

            // Small or highly scaled displays: never require a window larger than the screen.
            MinWidth = Math.Min(MinWidth, Math.Floor(areaW));
            MinHeight = Math.Min(MinHeight, Math.Floor(areaH));

            var targetWidth = s.WindowWidth >= MinWidth ? s.WindowWidth : Math.Min(1200, areaW * 0.9);
            var targetHeight = s.WindowHeight >= MinHeight ? s.WindowHeight : Math.Min(800, areaH * 0.9);
            targetWidth = Math.Min(targetWidth, areaW);
            targetHeight = Math.Min(targetHeight, areaH);

            Width = targetWidth;
            Height = targetHeight;

            var pxW = (int)(targetWidth * scaling);
            var pxH = (int)(targetHeight * scaling);
            if (saved is { } pos)
            {
                // Keep at least 100 DIPs of the window on the screen it was on.
                var margin = (int)(100 * scaling);
                var x = Math.Clamp(pos.X, area.X - pxW + margin, area.Right - margin);
                var y = Math.Clamp(pos.Y, area.Y, area.Bottom - margin);
                Position = new PixelPoint(x, y);
            }
            else
            {
                Position = new PixelPoint(area.X + Math.Max(0, (area.Width - pxW) / 2), area.Y + Math.Max(0, (area.Height - pxH) / 2));
            }

            // Initialize normal bounds from saved settings (before any maximize).
            // If a prior build saved full-screen dimensions as normal bounds, clamp to a usable restored size.
            if (targetWidth >= areaW * 0.98 && targetHeight >= areaH * 0.98)
            {
                _normalWidth = Math.Min(1280, areaW * 0.85);
                _normalHeight = Math.Min(820, areaH * 0.85);
                var normPxW = (int)(_normalWidth * scaling);
                var normPxH = (int)(_normalHeight * scaling);
                _normalX = area.X + Math.Max(0, (area.Width - normPxW) / 2);
                _normalY = area.Y + Math.Max(0, (area.Height - normPxH) / 2);
            }
            else
            {
                _normalWidth = targetWidth;
                _normalHeight = targetHeight;
                _normalX = Position.X;
                _normalY = Position.Y;
            }

            // Restore window state (Maximized only - don't start minimized)
            if (s.WindowState == 2) // Maximized
            {
                WindowState = WindowState.Maximized;
            }
            _hasLoadedWindowBounds = true;
            UpdateCaptionIcons();

            // Ensure sidebar is visible on startup (not collapsed)
            if (RootGrid?.ColumnDefinitions.Count > 0)
            {
                var col = RootGrid.ColumnDefinitions[0];
                if (col.Width.Value < 200)
                {
                    col.Width = new GridLength(200);
                    if (SidebarBorder != null) SidebarBorder.IsVisible = true;
                }
            }
        }
        catch
        {
            Width  = 1200;
            Height = 800;
        }

        // Build tray icon programmatically (Avalonia 12 requires this approach)
        BuildTrayIcon();

        // Initialize services that need the window reference
        try
        {
            var filePicker = AppServices.Get<FilePickerService>();
            filePicker.Initialize(this);

            var dialogService = AppServices.Get<DialogService>();
            dialogService.Initialize(this);
        }
        catch { /* Services may not be available during design time */ }

        // Subscribe to account switches so the chip refreshes
        try
        {
            var accountService = AppServices.Get<AccountService>();
            accountService.ActiveProfileChanged += (_, _) =>
            {
                var vm = DataContext as ViewModels.MainWindowViewModel;
                Dispatcher.UIThread.Post(() =>
                    vm?.GetType()
                        .GetMethod("RefreshUserChip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        ?.Invoke(vm, null));
            };
        }
        catch { }

        // Subscribe to changelog notification from ViewModel
        if (DataContext is ViewModels.MainWindowViewModel mainVm)
        {
            mainVm.PropertyChanged += async (_, ev) =>
            {
                if (ev.PropertyName == nameof(ViewModels.MainWindowViewModel.ChangelogAvailable)
                    && mainVm.ChangelogAvailable)
                {
                    await ShowChangelogDialogAsync(mainVm);
                }
            };
        }

        // On macOS, move the hamburger to the right edge of the sidebar column
        // (traffic lights occupy the left ~75px, so Column=0 right-aligned keeps it safe)
        if (OperatingSystem.IsMacOS())
        {
            HamburgerBtn.SetValue(Grid.ColumnProperty, 0);
            HamburgerBtn.HorizontalAlignment = HorizontalAlignment.Right;
            HamburgerBtn.Margin = new Thickness(0, 4, 6, 0);
        }

        LoadStartupTab(AppServices.Get<SettingsService>().Current);

        // Reopen whatever inline-viewer tabs (artwork + collage) were open when the app last
        // closed. Fire-and-forget: each tab re-fetches its artwork from Pixiv individually,
        // so a failure on one tab shouldn't block the others or the rest of startup.
        _ = Task.Run(() => AppServices.Get<Pikura.Avalonia.ViewModels.GalleryViewModel>().RestoreViewerTabsAsync());

        // Pre-warm the bookmark-ID cache in the background so bookmark badges are correct
        // wherever an artwork card shows up (Gallery, Discover, Rankings, Search) without
        // requiring the user to visit the Bookmarks tab first. Fire-and-forget; failures here
        // shouldn't block startup — badges will just stay unresolved until the user visits
        // Bookmarks manually, same as before this existed.
        _ = Task.Run(async () =>
        {
            try
            {
                var bookmarksVm = AppServices.Get<Pikura.Avalonia.ViewModels.BookmarksViewModel>();
                await bookmarksVm.LoadTabAsync(0); // Public
                await bookmarksVm.LoadTabAsync(1); // Private
            }
            catch { /* non-fatal — badges just won't be pre-warmed this session */ }
        });

        // Wire up overlay image pan + zoom. The image is placed inside a Canvas and
        // sized/positioned explicitly so the full image fits the window by default,
        // then panned/zoomed by the user's saved per-image settings.
        try
        {
            void UpdateOverlayTransform()
            {
                if (OverlayImage?.Source is not Bitmap bmp) return;
                if (DataContext is not MainWindowViewModel { OverlayService: { } svc }) return;

                var natural = bmp.PixelSize;
                var viewport = OverlayCanvas.Bounds;
                if (natural.Width <= 0 || natural.Height <= 0 || viewport.Width <= 0 || viewport.Height <= 0)
                    return;

                // Fit the image inside the viewport, then apply user zoom on top.
                var baseScale = Math.Min(viewport.Width / natural.Width, viewport.Height / natural.Height);
                var zoom = Math.Max(0.1, svc.Zoom);
                var effectiveScale = baseScale * zoom;

                var displayWidth = natural.Width * effectiveScale;
                var displayHeight = natural.Height * effectiveScale;

                OverlayImageHost.Width = displayWidth;
                OverlayImageHost.Height = displayHeight;

                // Center in viewport, then apply normalized pan.
                var x = (viewport.Width - displayWidth) / 2.0 + svc.PanX * displayWidth;
                var y = (viewport.Height - displayHeight) / 2.0 + svc.PanY * displayHeight;

                Canvas.SetLeft(OverlayImageHost, x);
                Canvas.SetTop(OverlayImageHost, y);
            }

            if (DataContext is MainWindowViewModel { OverlayService: { } svc })
            {
                svc.PropertyChanged += (_, ev) =>
                {
                    if (ev.PropertyName is nameof(svc.PanX) or nameof(svc.PanY) or nameof(svc.Zoom) or nameof(svc.CurrentImage))
                        UpdateOverlayTransform();
                };
            }

            OverlayCanvas.LayoutUpdated += (_, _) => UpdateOverlayTransform();
            OverlayImage.PropertyChanged += (_, ev) =>
            {
                if (ev.Property?.Name == nameof(Image.Source))
                    UpdateOverlayTransform();
            };
        }
        catch { /* non-fatal */ }
    }

    private void LoadStartupTab(AppSettings s)
    {
        if (s.WorkspaceTabs is { Count: > 0 })
        {
            _isRestoringWorkspace = true;
            try
            {
                var validKeys = new System.Collections.Generic.HashSet<string>(AllWorkspaceSections.Select(x => x.Key));
                _workspaceTabs.Clear();
                foreach (var t in s.WorkspaceTabs)
                {
                    if (!string.IsNullOrWhiteSpace(t.Key) && validKeys.Contains(t.Key) && !_workspaceTabs.Any(x => x.Key == t.Key))
                        _workspaceTabs.Add(new WorkspaceTabEntry { Key = t.Key, IsPinned = t.IsPinned });
                }
                _splitPairs.Clear();
                foreach (var p in s.WorkspaceSplitPairs)
                {
                    if (!string.IsNullOrWhiteSpace(p.PrimaryKey) && !string.IsNullOrWhiteSpace(p.SecondaryKey)
                        && p.PrimaryKey != p.SecondaryKey
                        && _workspaceTabs.Any(x => x.Key == p.PrimaryKey)
                        && _workspaceTabs.Any(x => x.Key == p.SecondaryKey)
                        && !IsInSplitPair(p.PrimaryKey) && !IsInSplitPair(p.SecondaryKey))
                    {
                        _splitPairs.Add(new SplitPair
                        {
                            PrimaryKey = p.PrimaryKey,
                            SecondaryKey = p.SecondaryKey,
                            IsStacked = p.IsStacked,
                        });
                    }
                }
                if (_workspaceTabs.Count > 0)
                {
                    var target = !string.IsNullOrWhiteSpace(s.ActiveWorkspaceSection) && _workspaceTabs.Any(x => x.Key == s.ActiveWorkspaceSection)
                        ? s.ActiveWorkspaceSection!
                        : _workspaceTabs[0].Key;
                    var pair = s.ActiveWorkspaceIsSplit ? FindSplitPair(target) : null;
                    if (pair != null)
                        ShowSplitPair(pair.PrimaryKey, pair.SecondaryKey);
                    else
                        NavigateToSectionCore(target);
                    return;
                }
            }
            finally
            {
                _isRestoringWorkspace = false;
                RebuildWorkspaceTabStrip();
            }
        }

        switch (s.StartupTab)
        {
            case "Rankings": RankingsButton_Click(null, new RoutedEventArgs()); break;
            case "Pixivision": PixivisionButton_Click(null, new RoutedEventArgs()); break;
            case "Dic": DicButton_Click(null, new RoutedEventArgs()); break;
            case "Discover": DiscoverButton_Click(null, new RoutedEventArgs()); break;
            case "Search": SearchButton_Click(null, new RoutedEventArgs()); break;
            case "Bookmarks": BookmarksButton_Click(null, new RoutedEventArgs()); break;
            case "Hoshi 星": HoshiButton_Click(null, new RoutedEventArgs()); break;
            case "Viewed": ViewedButton_Click(null, new RoutedEventArgs()); break;
            case "Batch": BatchDownloadButton_Click(null, new RoutedEventArgs()); break;
            case "Jobs": JobsButton_Click(null, new RoutedEventArgs()); break;
            case "Library": LibraryButton_Click(null, new RoutedEventArgs()); break;
            default: LoadGalleryView(); break;
        }
    }

    private async Task ShowChangelogDialogAsync(ViewModels.MainWindowViewModel mainVm)
    {
        try
        {
            // The changelog check often completes while the startup splash is still
            // covering a hidden main window, and the feature-highlights dialog opens
            // right after it appears. Wait until the startup dialog sequence has fully
            // completed and this window is visible before presenting the changelog.
            while (!IsVisible || !App.StartupDialogsComplete || OwnedWindows.Count > 0)
                await Task.Delay(250);

            var dialog = new Dialogs.ChangelogDialog(
                mainVm.ChangelogVersion,
                mainVm.ChangelogNotes,
                mainVm.ChangelogReleaseUrl);
            await dialog.ShowDialog(this);
            mainVm.DismissChangelogCommand.Execute(null);
        }
        catch { /* non-fatal */ }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        try
        {
            AppServices.Get<ViewModels.GalleryViewModel>().SaveViewerTabsState();
            AppServices.Get<Pikura.Core.Settings.SettingsService>().Flush();
        }
        catch { /* non-fatal */ }

        try
        {
            var settings = AppServices.Get<SettingsService>();
            var currentState = WindowState;

            settings.Update(s =>
            {
                // Save window state (0=Normal, 1=Minimized, 2=Maximized)
                s.WindowState = currentState switch
                {
                    WindowState.Normal => 0,
                    WindowState.Minimized => 1,
                    WindowState.Maximized => 2,
                    _ => 0
                };

                // Save size only if not minimized
                if (currentState != WindowState.Minimized)
                {
                    // If maximized, save the normal bounds (tracked before maximize)
                    if (currentState == WindowState.Maximized)
                    {
                        s.WindowWidth = _normalWidth > 0 ? _normalWidth : 1200;
                        s.WindowHeight = _normalHeight > 0 ? _normalHeight : 800;
                        s.WindowX = _normalX;
                        s.WindowY = _normalY;
                    }
                    else
                    {
                        s.WindowWidth = Width;
                        s.WindowHeight = Height;
                        s.WindowX = Position.X;
                        s.WindowY = Position.Y;
                    }
                }
            });

            var s = settings.Current;
            if (s.CloseToTray || s.KeepSchedulesRunningInBackground)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            // The app is actually exiting now. Hoshi session saves are fire-and-forget
            // during normal use (streaming chat, image seeding, etc.) — without this
            // flush, a save still in flight when the process terminates is lost, and
            // the session looks empty/stale the next time the app starts.
            //
            // IMPORTANT: this runs on the UI thread (Closing is a normal event), and
            // SaveCurrentSessionAsync's awaits (a SemaphoreSlim + File.WriteAllTextAsync)
            // don't use ConfigureAwait(false) — their continuations want to resume on the
            // UI thread's synchronization context. Blocking that same thread with
            // .GetResult() while a continuation is queued for it is a deadlock: the app
            // just hangs on close instead of exiting. Task.Run escapes the UI thread's
            // sync context so the save can actually complete before we block on it.
            try
            {
                Task.Run(() => AppServices.Get<AiViewModel>().SaveCurrentSessionAsync()).GetAwaiter().GetResult();
            }
            catch { /* best-effort */ }
        }
        catch { }
    }

    // Cached view instances — reused across navigation so attached controls never miss events
    private Pikura.Avalonia.Views.Gallery.GalleryView? _galleryView;
    private Pikura.Avalonia.Views.Rankings.EnhancedRankingsView? _rankingsView;
    private Pikura.Avalonia.Views.Discover.DiscoverView? _discoverView;
    private Pikura.Avalonia.Views.Settings.SettingsView? _settingsView;
    private Pikura.Avalonia.Views.Search.SearchTabsView? _searchView;
    private Pikura.Avalonia.Views.Bookmarks.BookmarksView? _bookmarksView;
    private Pikura.Avalonia.Views.Hoshi.HoshiView? _hoshiView;
    private Pikura.Avalonia.Views.Analytics.AnalyticsView? _analyticsView;
    private BatchDownloadView? _batchView;
    private Pikura.Avalonia.Views.History.HistoryView? _historyView;
    private Pikura.Avalonia.Views.History.ViewedHistoryView? _viewedHistoryView;
    private Pikura.Avalonia.Views.Pixivision.PixivisionView? _pixivisionView;
    private Pikura.Avalonia.Views.Dic.DicView? _dicView;
    private Pikura.Avalonia.Views.Collections.CollectionsView? _collectionsView;

    private static LocalizationService Loc => LocalizationService.Instance;

    private void SetSectionTitle(string section) => Title = $"Pikura — {section}";

    public void LoadGalleryView()
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.GalleryViewModel>();
            _galleryView ??= new Pikura.Avalonia.Views.Gallery.GalleryView { DataContext = vm };
            MainContentControl.Content = _galleryView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Gallery"]);
            vm.RefreshLikedBookmarkedFavoriteFlags();
        }
        catch (Exception ex)
        {
            var msg = ex.ToString();
            var logPath = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Pikura", "gallery_crash.txt");
            System.IO.File.WriteAllText(logPath, msg);
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_SignInFirst"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Gallery"]), FontSize = 18, Foreground = Brush.Parse("#9CA3AF") };
        }
    }

    // ── Titlebar Workspace Tabs & Split View ─────────────────────────────────────────────
    private sealed class WorkspaceTabEntry
    {
        public required string Key { get; set; }
        public bool IsPinned { get; set; }
    }

    private sealed class SplitPair
    {
        public string PrimaryKey { get; set; } = "";
        public string SecondaryKey { get; set; } = "";
        public bool IsStacked { get; set; }
        public bool Contains(string? key) => key != null && (PrimaryKey == key || SecondaryKey == key);
    }

    private readonly System.Collections.Generic.List<WorkspaceTabEntry> _workspaceTabs = new();
    private readonly System.Collections.Generic.List<SplitPair> _splitPairs = new();
    private SplitPair? _activeSplitPair;
    private string? _activeSectionKey;
    private string? _splitSectionKey;
    private bool _suppressWorkspaceSync;
    private bool _isRestoringWorkspace;

    private void SaveWorkspaceState()
    {
        if (_isRestoringWorkspace || _workspaceTabs.Count == 0) return;
        try
        {
            var tabs = _workspaceTabs.Select(t => new WorkspaceTabStateEntry { Key = t.Key, IsPinned = t.IsPinned }).ToList();
            var pairs = _splitPairs.Select(p => new WorkspaceSplitPairEntry
            {
                PrimaryKey = p.PrimaryKey,
                SecondaryKey = p.SecondaryKey,
                IsStacked = p.IsStacked,
            }).ToList();
            var activeKey = _activeSectionKey;
            var activeIsSplit = _activeSplitPair != null;
            AppServices.Get<SettingsService>().Update(s =>
            {
                s.WorkspaceTabs = tabs;
                s.WorkspaceSplitPairs = pairs;
                s.ActiveWorkspaceSection = activeKey;
                s.ActiveWorkspaceIsSplit = activeIsSplit;
            });
        }
        catch { /* non-fatal */ }
    }

    private SplitPair? FindSplitPair(string? key) => key == null ? null : _splitPairs.FirstOrDefault(p => p.Contains(key));
    private bool IsInSplitPair(string? key) => FindSplitPair(key) != null;

    private static readonly (string Key, string ResourceKey, string FallbackTitle, string IconResourceKey, string Tone)[] AllWorkspaceSections =
    [
        ("Gallery",     "Nav_Gallery",     "Gallery",     "GalleryIconGeometry",     "Blue"),
        ("Library",     "Nav_Library",     "Library",     "LibraryIconGeometry",     "Amber"),
        ("Rankings",    "Nav_Rankings",    "Rankings",    "RankingsIconGeometry",    "Yellow"),
        ("Pixivision",  "",                "Pixivision",  "PixivisionIconGeometry",  "Cyan"),
        ("Dic",         "Nav_Dic",         "Dic",         "DicIconGeometry",         "Violet"),
        ("Discover",    "Nav_Discover",    "Discover",    "DiscoverIconGeometry",    "Green"),
        ("Collections", "Nav_Collections", "Collections", "CollectionsIconGeometry", "Pink"),
        ("Search",      "Nav_Search",      "Search",      "SearchIconGeometry",      "Sky"),
        ("Bookmarks",   "Nav_Bookmarks",   "Bookmarks",   "BookmarksIconGeometry",   "Red"),
        ("Hoshi",       "",                "Hoshi 星",    "HoshiIconGeometry",       "Purple"),
        ("Viewed",      "Nav_History",     "History",     "ViewedIconGeometry",      "Teal"),
        ("Batch",       "Nav_Batch",       "Batch",       "BatchIconGeometry",       "Green"),
        ("Jobs",        "Nav_Jobs",        "Jobs",        "JobsIconGeometry",        "Orange"),
        ("Analytics",   "Nav_Analytics",   "Analytics",   "AnalyticsIconGeometry",   "Indigo"),
        ("Settings",    "Nav_Settings",    "Settings",    "SettingsIconGeometry",    "Gray"),
    ];

    private string GetSectionDisplayName(string key)
    {
        foreach (var s in AllWorkspaceSections)
        {
            if (s.Key != key) continue;
            if (string.IsNullOrEmpty(s.ResourceKey)) return s.FallbackTitle;
            var loc = LocalizationService.Instance[s.ResourceKey];
            return string.IsNullOrWhiteSpace(loc) ? s.FallbackTitle : loc;
        }
        return key;
    }

    private string? GetSectionKeyForNavButton(Button btn)
    {
        if (btn == NavGallery) return "Gallery";
        if (btn == NavLibrary) return "Library";
        if (btn == NavRankings) return "Rankings";
        if (btn == NavPixivision) return "Pixivision";
        if (btn == NavDic) return "Dic";
        if (btn == NavDiscover) return "Discover";
        if (btn == NavCollections) return "Collections";
        if (btn == NavSearch) return "Search";
        if (btn == NavBookmarks) return "Bookmarks";
        if (btn == NavHoshi) return "Hoshi";
        if (btn == NavViewed) return "Viewed";
        if (btn == NavBatchDownload) return "Batch";
        if (btn == NavJobs) return "Jobs";
        if (btn == NavAnalytics) return "Analytics";
        if (btn == NavSettings) return "Settings";
        return null;
    }

    private string? GetSectionKeyForContent(object? content) => content switch
    {
        Views.Gallery.GalleryView => "Gallery",
        Views.Library.LibraryView => "Library",
        Views.Rankings.EnhancedRankingsView => "Rankings",
        Views.Pixivision.PixivisionView => "Pixivision",
        Views.Dic.DicView => "Dic",
        Views.Discover.DiscoverView => "Discover",
        Views.Collections.CollectionsView => "Collections",
        Views.Search.SearchTabsView => "Search",
        Views.Bookmarks.BookmarksView => "Bookmarks",
        Views.Hoshi.HoshiView => "Hoshi",
        Views.History.ViewedHistoryView => "Viewed",
        BatchDownloadView => "Batch",
        Views.History.HistoryView => "Jobs",
        Views.Analytics.AnalyticsView => "Analytics",
        Views.Settings.SettingsView => "Settings",
        _ => null,
    };

    private void NavigateToSectionCore(string key)
    {
        var args = new RoutedEventArgs();
        switch (key)
        {
            case "Gallery":     GalleryButton_Click(null, args); break;
            case "Library":     LibraryButton_Click(null, args); break;
            case "Rankings":    RankingsButton_Click(null, args); break;
            case "Pixivision":  PixivisionButton_Click(null, args); break;
            case "Dic":         DicButton_Click(null, args); break;
            case "Discover":    DiscoverButton_Click(null, args); break;
            case "Collections": CollectionsButton_Click(null, args); break;
            case "Search":      SearchButton_Click(null, args); break;
            case "Bookmarks":   BookmarksButton_Click(null, args); break;
            case "Hoshi":       HoshiButton_Click(null, args); break;
            case "Viewed":      ViewedButton_Click(null, args); break;
            case "Batch":       BatchDownloadButton_Click(null, args); break;
            case "Jobs":        JobsButton_Click(null, args); break;
            case "Analytics":   AnalyticsButton_Click(null, args); break;
            case "Settings":    SettingsButton_Click(null, args); break;
        }
    }

    private void AttachSidebarContextMenus()
    {
        var navButtons = new[]
        {
            NavGallery, NavLibrary, NavRankings, NavPixivision, NavDic, NavDiscover, NavCollections,
            NavSearch, NavBookmarks, NavHoshi, NavViewed, NavBatchDownload, NavJobs, NavAnalytics, NavSettings
        };
        foreach (var btn in navButtons)
        {
            var key = GetSectionKeyForNavButton(btn);
            if (key == null) continue;
            var openTab = new MenuItem { Header = "Open in New Tab" };
            openTab.Click += (_, _) =>
            {
                EnsureWorkspaceTab(key);
                if (AppServices.Get<SettingsService>().Current.AutoSwitchToNewTab)
                    ActivateWorkspaceSection(key);
                else
                    RebuildWorkspaceTabStrip();
            };
            var openSplit = new MenuItem { Header = "Open in Split View" };
            openSplit.Click += (_, _) => OpenSectionInSplit(key);
            btn.ContextMenu = new ContextMenu { Items = { openTab, openSplit } };
        }
    }

    private void EnsureWorkspaceTab(string key)
    {
        if (_workspaceTabs.Any(t => t.Key == key)) return;
        _workspaceTabs.Add(new WorkspaceTabEntry { Key = key });
    }

    private Control? GetOrCreateSectionView(string key)
    {
        try
        {
            switch (key)
            {
                case "Gallery":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.GalleryViewModel>();
                    _galleryView ??= new Pikura.Avalonia.Views.Gallery.GalleryView { DataContext = vm };
                    return _galleryView;
                }
                case "Library":
                {
                    _libraryView ??= new Views.Library.LibraryView
                    {
                        DataContext = AppServices.Get<Pikura.Avalonia.ViewModels.LibraryViewModel>()
                    };
                    return _libraryView;
                }
                case "Rankings":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.EnhancedRankingsViewModel>();
                    _rankingsView ??= new Pikura.Avalonia.Views.Rankings.EnhancedRankingsView { DataContext = vm };
                    vm.RefreshLikedBookmarkedFavoriteFlags();
                    return _rankingsView;
                }
                case "Pixivision":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.PixivisionViewModel>();
                    _pixivisionView ??= new Pikura.Avalonia.Views.Pixivision.PixivisionView { DataContext = vm };
                    return _pixivisionView;
                }
                case "Dic":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.DicViewModel>();
                    _dicView ??= new Pikura.Avalonia.Views.Dic.DicView { DataContext = vm };
                    return _dicView;
                }
                case "Discover":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.DiscoverViewModel>();
                    _discoverView ??= new Pikura.Avalonia.Views.Discover.DiscoverView { DataContext = vm };
                    vm.OnNavigatedTo();
                    vm.RefreshLikedBookmarkedFavoriteFlags();
                    return _discoverView;
                }
                case "Collections":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.CollectionsViewModel>();
                    _collectionsView ??= new Pikura.Avalonia.Views.Collections.CollectionsView { DataContext = vm };
                    return _collectionsView;
                }
                case "Search":
                {
                    var tabs = AppServices.Get<Pikura.Avalonia.ViewModels.SearchTabsViewModel>();
                    _searchView ??= new Pikura.Avalonia.Views.Search.SearchTabsView { DataContext = tabs };
                    tabs.EnsureLoaded();
                    tabs.Active.RefreshPopularTags();
                    return _searchView;
                }
                case "Bookmarks":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.BookmarksViewModel>();
                    _bookmarksView ??= new Pikura.Avalonia.Views.Bookmarks.BookmarksView { DataContext = vm };
                    vm.OnNavigatedTo();
                    return _bookmarksView;
                }
                case "Hoshi":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.AiViewModel>();
                    _hoshiView ??= new Pikura.Avalonia.Views.Hoshi.HoshiView { DataContext = vm };
                    return _hoshiView;
                }
                case "Viewed":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.ViewedHistoryViewModel>();
                    var isFirst = _viewedHistoryView == null;
                    _viewedHistoryView ??= new Pikura.Avalonia.Views.History.ViewedHistoryView { DataContext = vm };
                    if (!isFirst) _ = vm.RefreshOnActivateAsync();
                    return _viewedHistoryView;
                }
                case "Batch":
                {
                    _batchView ??= new BatchDownloadView { DataContext = AppServices.Get<BatchDownloadViewModel>() };
                    return _batchView;
                }
                case "Jobs":
                {
                    var vm = AppServices.Get<HistoryViewModel>();
                    var isFirst = _historyView == null;
                    _historyView ??= new History.HistoryView { DataContext = vm };
                    if (isFirst) _ = vm.ReloadAsync();
                    return _historyView;
                }
                case "Analytics":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.AnalyticsViewModel>();
                    _analyticsView ??= new Pikura.Avalonia.Views.Analytics.AnalyticsView { DataContext = vm };
                    return _analyticsView;
                }
                case "Settings":
                {
                    var vm = AppServices.Get<Pikura.Avalonia.ViewModels.SettingsViewModel>();
                    _settingsView ??= new Pikura.Avalonia.Views.Settings.SettingsView { DataContext = vm };
                    return _settingsView;
                }
            }
        }
        catch (Exception ex)
        {
            return new TextBlock
            {
                Text = ex.Message,
                FontSize = 14,
                Foreground = Brush.Parse("#9CA3AF"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }
        return null;
    }

    private void ActivateWorkspaceSection(string key)
    {
        EnsureWorkspaceTab(key);

        // Clicking either half of any merged 2-tab split pair switches directly to that pair.
        var pair = FindSplitPair(key);
        if (pair != null)
        {
            if (ReferenceEquals(pair, _activeSplitPair) && key == pair.SecondaryKey)
            {
                ReverseSplitViews(pair);
                return;
            }
            ShowSplitPair(pair.PrimaryKey, pair.SecondaryKey);
            return;
        }

        // Switching to a standalone tab hides the split host while preserving all merged pairs.
        if (_activeSplitPair != null)
            HideSplitHostOnly();

        NavigateToSectionCore(key);
    }

    private bool _sidebarWasOpenBeforeSplit;

    private void ApplySplitHostLayout(bool showSplit, bool isStacked = false)
    {
        if (WorkspaceHostGrid == null) return;
        if (!showSplit)
        {
            if (WorkspaceSplitter != null) WorkspaceSplitter.IsVisible = false;
            if (SecondaryPaneBorder != null) SecondaryPaneBorder.IsVisible = false;
            WorkspaceHostGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            WorkspaceHostGrid.ColumnDefinitions[1].Width = new GridLength(0, GridUnitType.Pixel);
            WorkspaceHostGrid.ColumnDefinitions[2].Width = new GridLength(0, GridUnitType.Pixel);
            WorkspaceHostGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            WorkspaceHostGrid.RowDefinitions[1].Height = new GridLength(0, GridUnitType.Pixel);
            WorkspaceHostGrid.RowDefinitions[2].Height = new GridLength(0, GridUnitType.Pixel);
            Grid.SetRow(MainContentControl, 0);
            Grid.SetColumn(MainContentControl, 0);
            return;
        }

        if (isStacked)
        {
            WorkspaceHostGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            WorkspaceHostGrid.ColumnDefinitions[1].Width = new GridLength(0, GridUnitType.Pixel);
            WorkspaceHostGrid.ColumnDefinitions[2].Width = new GridLength(0, GridUnitType.Pixel);
            WorkspaceHostGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            WorkspaceHostGrid.RowDefinitions[1].Height = new GridLength(5, GridUnitType.Pixel);
            WorkspaceHostGrid.RowDefinitions[2].Height = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(MainContentControl, 0);
            Grid.SetColumn(MainContentControl, 0);
            if (WorkspaceSplitter != null)
            {
                Grid.SetRow(WorkspaceSplitter, 1);
                Grid.SetColumn(WorkspaceSplitter, 0);
                WorkspaceSplitter.ResizeDirection = GridResizeDirection.Rows;
                WorkspaceSplitter.Width = double.NaN;
                WorkspaceSplitter.Height = 5;
                WorkspaceSplitter.IsVisible = true;
            }
            if (SecondaryPaneBorder != null)
            {
                Grid.SetRow(SecondaryPaneBorder, 2);
                Grid.SetColumn(SecondaryPaneBorder, 0);
                SecondaryPaneBorder.BorderThickness = new Thickness(0, 1, 0, 0);
                SecondaryPaneBorder.IsVisible = true;
            }
        }
        else
        {
            WorkspaceHostGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            WorkspaceHostGrid.RowDefinitions[1].Height = new GridLength(0, GridUnitType.Pixel);
            WorkspaceHostGrid.RowDefinitions[2].Height = new GridLength(0, GridUnitType.Pixel);
            WorkspaceHostGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            WorkspaceHostGrid.ColumnDefinitions[1].Width = new GridLength(5, GridUnitType.Pixel);
            WorkspaceHostGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(MainContentControl, 0);
            Grid.SetColumn(MainContentControl, 0);
            if (WorkspaceSplitter != null)
            {
                Grid.SetRow(WorkspaceSplitter, 0);
                Grid.SetColumn(WorkspaceSplitter, 1);
                WorkspaceSplitter.ResizeDirection = GridResizeDirection.Columns;
                WorkspaceSplitter.Width = 5;
                WorkspaceSplitter.Height = double.NaN;
                WorkspaceSplitter.IsVisible = true;
            }
            if (SecondaryPaneBorder != null)
            {
                Grid.SetRow(SecondaryPaneBorder, 0);
                Grid.SetColumn(SecondaryPaneBorder, 2);
                SecondaryPaneBorder.BorderThickness = new Thickness(1, 0, 0, 0);
                SecondaryPaneBorder.IsVisible = true;
            }
        }
    }

    private void ShowSplitPair(string primaryKey, string secondaryKey)
    {
        if (primaryKey == secondaryKey) return;
        EnsureWorkspaceTab(primaryKey);
        EnsureWorkspaceTab(secondaryKey);

        var primaryContent = GetOrCreateSectionView(primaryKey);
        var secondaryContent = GetOrCreateSectionView(secondaryKey);
        if (primaryContent == null || secondaryContent == null || ReferenceEquals(primaryContent, secondaryContent))
            return;

        // Auto-collapse the main left navigation sidebar when entering Split View so both
        // panes get maximum horizontal space (Titlebar Workspace Tabs handle navigation).
        if (_activeSplitPair == null && RootGrid?.ColumnDefinitions.Count > 0 && RootGrid.ColumnDefinitions[0].Width.Value > 0)
        {
            _sidebarWasOpenBeforeSplit = true;
            RootGrid.ColumnDefinitions[0].Width = new GridLength(0);
            if (SidebarBorder != null) SidebarBorder.IsVisible = false;
        }

        // Reuse an existing pair if both keys already match; otherwise detach either key from any prior pair.
        var existing = _splitPairs.FirstOrDefault(p => p.Contains(primaryKey) && p.Contains(secondaryKey));
        if (existing != null)
        {
            existing.PrimaryKey = primaryKey;
            existing.SecondaryKey = secondaryKey;
        }
        else
        {
            _splitPairs.RemoveAll(p => p.Contains(primaryKey) || p.Contains(secondaryKey));
            existing = new SplitPair { PrimaryKey = primaryKey, SecondaryKey = secondaryKey };
            _splitPairs.Add(existing);
        }

        var savedTransition = MainContentControl.PageTransition;
        _suppressWorkspaceSync = true;
        try
        {
            MainContentControl.PageTransition = null;
            SecondaryContentControl.Content = null;
            MainContentControl.Content = null;
            MainContentControl.Content = primaryContent;
            SecondaryContentControl.Content = secondaryContent;
        }
        finally
        {
            MainContentControl.PageTransition = savedTransition;
            _suppressWorkspaceSync = false;
        }

        _activeSplitPair = existing;
        _splitSectionKey = secondaryKey;
        _activeSectionKey = primaryKey;
        ApplySplitHostLayout(showSplit: true, isStacked: existing.IsStacked);
        UpdateActiveNavHighlightOnly();
        RebuildWorkspaceTabStrip();
    }

    private void HideSplitHostOnly()
    {
        SecondaryContentControl.Content = null;
        _activeSplitPair = null;
        _splitSectionKey = null;
        ApplySplitHostLayout(showSplit: false);
    }

    private void OpenSectionInSplit(string key)
    {
        var primary = _activeSectionKey ?? _workspaceTabs.FirstOrDefault()?.Key ?? "Gallery";
        if (primary == key)
        {
            key = _workspaceTabs.FirstOrDefault(t => t.Key != primary && !IsInSplitPair(t.Key))?.Key
                  ?? _workspaceTabs.FirstOrDefault(t => t.Key != primary)?.Key
                  ?? (primary == "Rankings" ? "Gallery" : "Rankings");
        }
        ShowSplitPair(primary, key);
    }

    private void ReverseSplitViews(SplitPair? pair = null)
    {
        pair ??= _activeSplitPair;
        if (pair == null) return;
        ShowSplitPair(pair.SecondaryKey, pair.PrimaryKey);
    }

    private void ToggleSplitOrientation(SplitPair? pair = null)
    {
        pair ??= _activeSplitPair;
        if (pair == null) return;
        pair.IsStacked = !pair.IsStacked;
        if (!ReferenceEquals(pair, _activeSplitPair))
            ShowSplitPair(pair.PrimaryKey, pair.SecondaryKey);
        else
        {
            ApplySplitHostLayout(showSplit: true, isStacked: pair.IsStacked);
            RebuildWorkspaceTabStrip();
        }
    }

    private void CloseSplitPane(SplitPair pair, bool closeFirst)
    {
        var doomed = closeFirst ? pair.PrimaryKey : pair.SecondaryKey;
        var survivor = closeFirst ? pair.SecondaryKey : pair.PrimaryKey;
        SeparateSplitViews(pair, focusKey: survivor);
        CloseWorkspaceTab(doomed);
    }

    private void SeparateSplitViews(SplitPair? pair = null, string? focusKey = null)
    {
        pair ??= _activeSplitPair;
        if (pair == null) return;
        var wasActive = ReferenceEquals(pair, _activeSplitPair);
        var target = focusKey ?? (wasActive ? _activeSectionKey ?? pair.PrimaryKey : null);
        _splitPairs.Remove(pair);
        if (wasActive)
        {
            _activeSplitPair = null;
            CloseSplitView();
            if (target != null && target != _activeSectionKey)
                ActivateWorkspaceSection(target);
        }
        else
        {
            RebuildWorkspaceTabStrip();
        }
    }

    private void CloseSplitView()
    {
        SecondaryContentControl.Content = null;
        _activeSplitPair = null;
        _splitSectionKey = null;
        ApplySplitHostLayout(showSplit: false);
        if (_sidebarWasOpenBeforeSplit)
        {
            _sidebarWasOpenBeforeSplit = false;
            if (RootGrid?.ColumnDefinitions.Count > 0)
                RootGrid.ColumnDefinitions[0].Width = new GridLength(200);
            if (SidebarBorder != null) SidebarBorder.IsVisible = true;
        }
        RebuildWorkspaceTabStrip();
    }

    private void CloseWorkspaceTab(string key)
    {
        if (_workspaceTabs.Count <= 1) return;
        var idx = _workspaceTabs.FindIndex(t => t.Key == key);
        if (idx < 0 || _workspaceTabs[idx].IsPinned) return;

        var pair = FindSplitPair(key);
        if (pair != null)
        {
            var survivor = key == pair.PrimaryKey ? pair.SecondaryKey : pair.PrimaryKey;
            var wasShowingThisPair = ReferenceEquals(pair, _activeSplitPair);
            _splitPairs.Remove(pair);
            _workspaceTabs.RemoveAt(idx);
            if (wasShowingThisPair)
            {
                var survivorContent = GetOrCreateSectionView(survivor);
                var savedTransition = MainContentControl.PageTransition;
                _suppressWorkspaceSync = true;
                try
                {
                    MainContentControl.PageTransition = null;
                    SecondaryContentControl.Content = null;
                    MainContentControl.Content = null;
                    MainContentControl.Content = survivorContent;
                }
                finally
                {
                    MainContentControl.PageTransition = savedTransition;
                    _suppressWorkspaceSync = false;
                }
                CloseSplitView();
                _activeSectionKey = survivor;
                UpdateActiveNavHighlightOnly();
                RebuildWorkspaceTabStrip();
                return;
            }
        }
        else
        {
            _workspaceTabs.RemoveAt(idx);
        }

        if (_activeSectionKey == key)
        {
            var next = _workspaceTabs[Math.Clamp(idx, 0, _workspaceTabs.Count - 1)];
            ActivateWorkspaceSection(next.Key);
        }
        else
        {
            RebuildWorkspaceTabStrip();
        }
    }

    private void TogglePinWorkspaceTab(string key)
    {
        var tab = _workspaceTabs.FirstOrDefault(t => t.Key == key);
        if (tab == null) return;
        tab.IsPinned = !tab.IsPinned;
        // Keep pinned tabs grouped on the left, preserving relative order.
        var pinned = _workspaceTabs.Where(t => t.IsPinned).ToList();
        var unpinned = _workspaceTabs.Where(t => !t.IsPinned).ToList();
        _workspaceTabs.Clear();
        _workspaceTabs.AddRange(pinned);
        _workspaceTabs.AddRange(unpinned);
        RebuildWorkspaceTabStrip();
    }

    private StackPanel BuildTabSegment(WorkspaceTabEntry tab, bool isHighlighted, bool showClose)
    {
        var meta = AllWorkspaceSections.FirstOrDefault(s => s.Key == tab.Key);
        var title = GetSectionDisplayName(tab.Key);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(meta.IconResourceKey) &&
            this.TryFindResource(meta.IconResourceKey, out var geoObj) &&
            geoObj is StreamGeometry geo)
        {
            row.Children.Add(new Pikura.Avalonia.Controls.AppIcon
            {
                Data = geo,
                Tone = meta.Tone,
                Size = 13,
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        if (!tab.IsPinned)
        {
            var fgKey = isHighlighted ? "DefaultForegroundBrush" : "DefaultForegroundBrushSecondary";
            var label = new TextBlock
            {
                Text = title,
                FontSize = 11.5,
                FontWeight = isHighlighted ? FontWeight.SemiBold : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 100
            };
            if (this.TryFindResource(fgKey, ActualThemeVariant, out var fgObj) && fgObj is IBrush fgBrush)
                label.Foreground = fgBrush;
            row.Children.Add(label);
        }

        if (showClose && !tab.IsPinned && _workspaceTabs.Count > 1)
        {
            var closeBtn = new Button
            {
                Content = new Pikura.Avalonia.Controls.AppIcon
                {
                    Icon = "Close",
                    Size = 9,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            closeBtn.Classes.Add("ws-close");
            var keyCopy = tab.Key;
            closeBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                CloseWorkspaceTab(keyCopy);
            };
            row.Children.Add(closeBtn);
        }
        return row;
    }

    private ContextMenu BuildSplitPairContextMenu(SplitPair pair)
    {
        var menu = new ContextMenu();

        var arrange = new MenuItem { Header = "Arrange split view" };

        var separateItem = new MenuItem { Header = "Separate views" };
        separateItem.Click += (_, _) => SeparateSplitViews(pair);
        arrange.Items.Add(separateItem);

        arrange.Items.Add(new Separator());

        var closeFirst = new MenuItem { Header = pair.IsStacked ? "Close top view" : "Close left view" };
        closeFirst.Click += (_, _) => CloseSplitPane(pair, closeFirst: true);
        arrange.Items.Add(closeFirst);

        var closeSecond = new MenuItem { Header = pair.IsStacked ? "Close bottom view" : "Close right view" };
        closeSecond.Click += (_, _) => CloseSplitPane(pair, closeFirst: false);
        arrange.Items.Add(closeSecond);

        arrange.Items.Add(new Separator());

        var toggleStack = new MenuItem { Header = pair.IsStacked ? "Show side-by-side" : "Show stacked" };
        toggleStack.Click += (_, _) => ToggleSplitOrientation(pair);
        arrange.Items.Add(toggleStack);

        var reverseItem = new MenuItem { Header = "Reverse views" };
        reverseItem.Click += (_, _) => ReverseSplitViews(pair);
        arrange.Items.Add(reverseItem);

        menu.Items.Add(arrange);

        if (_workspaceTabs.Count > 2)
        {
            menu.Items.Add(new Separator());
            var closeOthers = new MenuItem { Header = "Close Other Tabs" };
            closeOthers.Click += (_, _) =>
            {
                foreach (var other in _workspaceTabs.Where(t => !pair.Contains(t.Key) && !t.IsPinned).Select(t => t.Key).ToList())
                    CloseWorkspaceTab(other);
            };
            menu.Items.Add(closeOthers);
        }
        return menu;
    }

    private void RebuildWorkspaceTabStrip()
    {
        if (WorkspaceTabsPanel == null) return;
        WorkspaceTabsPanel.Children.Clear();

        var renderedPairs = new System.Collections.Generic.HashSet<SplitPair>();
        foreach (var tab in _workspaceTabs)
        {
            // Render each merged 2-tab split pair as a single Chrome-style paired pill.
            var pair = FindSplitPair(tab.Key);
            if (pair != null)
            {
                if (!renderedPairs.Add(pair)) continue;

                var firstTab = _workspaceTabs.FirstOrDefault(t => t.Key == pair.PrimaryKey);
                var secondTab = _workspaceTabs.FirstOrDefault(t => t.Key == pair.SecondaryKey);
                if (firstTab != null && secondTab != null)
                {
                    var pairIsActive = ReferenceEquals(pair, _activeSplitPair);
                    var pairRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

                    var firstSeg = BuildTabSegment(firstTab, isHighlighted: pairIsActive, showClose: true);
                    var firstHit = new Border { Child = firstSeg, Background = Brushes.Transparent };
                    firstHit.PointerPressed += (_, ev) =>
                    {
                        var pt = ev.GetCurrentPoint(firstHit);
                        if (pt.Properties.IsMiddleButtonPressed) { CloseWorkspaceTab(firstTab.Key); ev.Handled = true; }
                        else if (pt.Properties.IsLeftButtonPressed) { ShowSplitPair(firstTab.Key, secondTab.Key); ev.Handled = true; }
                    };
                    pairRow.Children.Add(firstHit);

                    var divBrush = this.TryFindResource("Container1BorderBrush", ActualThemeVariant, out var db) && db is IBrush b ? b : Brushes.Gray;
                    pairRow.Children.Add(new Border { Width = 1, Height = 14, Background = divBrush, VerticalAlignment = VerticalAlignment.Center });

                    var secondSeg = BuildTabSegment(secondTab, isHighlighted: pairIsActive, showClose: true);
                    var secondHit = new Border { Child = secondSeg, Background = Brushes.Transparent };
                    secondHit.PointerPressed += (_, ev) =>
                    {
                        var pt = ev.GetCurrentPoint(secondHit);
                        if (pt.Properties.IsMiddleButtonPressed) { CloseWorkspaceTab(secondTab.Key); ev.Handled = true; }
                        else if (pt.Properties.IsLeftButtonPressed)
                        {
                            if (pairIsActive) ReverseSplitViews(pair);
                            else ShowSplitPair(firstTab.Key, secondTab.Key);
                            ev.Handled = true;
                        }
                    };
                    pairRow.Children.Add(secondHit);

                    var pairBorder = new Border { Child = pairRow };
                    pairBorder.Classes.Add("ws-tab");
                    pairBorder.Classes.Add("split");
                    if (pairIsActive) pairBorder.Classes.Add("active");
                    var t1 = GetSectionDisplayName(firstTab.Key);
                    var t2 = GetSectionDisplayName(secondTab.Key);
                    ToolTip.SetTip(pairBorder, $"{t1} | {t2} (Split View — right-click to arrange)");
                    pairBorder.ContextMenu = BuildSplitPairContextMenu(pair);
                    WorkspaceTabsPanel.Children.Add(pairBorder);
                    continue;
                }
            }

            var title = GetSectionDisplayName(tab.Key);
            var isActive = tab.Key == _activeSectionKey && _splitSectionKey == null;
            var row = BuildTabSegment(tab, isHighlighted: isActive, showClose: true);

            var border = new Border { Child = row };
            border.Classes.Add("ws-tab");
            if (isActive) border.Classes.Add("active");
            ToolTip.SetTip(border, tab.IsPinned ? $"{title} (Pinned)" : title);

            var tabKey = tab.Key;
            border.PointerPressed += (_, ev) =>
            {
                var pt = ev.GetCurrentPoint(border);
                if (pt.Properties.IsMiddleButtonPressed)
                {
                    CloseWorkspaceTab(tabKey);
                    ev.Handled = true;
                }
                else if (pt.Properties.IsLeftButtonPressed)
                {
                    ActivateWorkspaceSection(tabKey);
                    ev.Handled = true;
                }
            };

            var menu = new ContextMenu();
            var pinItem = new MenuItem { Header = tab.IsPinned ? "Unpin Tab" : "Pin Tab" };
            pinItem.Click += (_, _) => TogglePinWorkspaceTab(tabKey);
            menu.Items.Add(pinItem);

            var splitItem = new MenuItem { Header = "Open in Split View" };
            var openOtherKeys = _workspaceTabs.Where(t => t.Key != tabKey).Select(t => t.Key).ToList();
            foreach (var otherKey in openOtherKeys)
            {
                var partner = otherKey;
                var mi = new MenuItem { Header = GetSectionDisplayName(partner) };
                mi.Click += (_, _) => ShowSplitPair(tabKey, partner);
                splitItem.Items.Add(mi);
            }
            if (openOtherKeys.Count > 0)
                splitItem.Items.Add(new Separator());
            foreach (var s in AllWorkspaceSections)
            {
                if (s.Key == tabKey || openOtherKeys.Contains(s.Key)) continue;
                var partner = s.Key;
                var mi = new MenuItem { Header = $"New: {GetSectionDisplayName(partner)}" };
                mi.Click += (_, _) => ShowSplitPair(tabKey, partner);
                splitItem.Items.Add(mi);
            }
            menu.Items.Add(splitItem);

            if (!tab.IsPinned && _workspaceTabs.Count > 1)
            {
                menu.Items.Add(new Separator());
                var closeItem = new MenuItem { Header = "Close Tab" };
                closeItem.Click += (_, _) => CloseWorkspaceTab(tabKey);
                menu.Items.Add(closeItem);

                var closeOthersItem = new MenuItem { Header = "Close Other Tabs" };
                closeOthersItem.Click += (_, _) =>
                {
                    foreach (var other in _workspaceTabs.Where(t => t.Key != tabKey && !t.IsPinned).Select(t => t.Key).ToList())
                        CloseWorkspaceTab(other);
                };
                menu.Items.Add(closeOthersItem);
            }
            border.ContextMenu = menu;

            WorkspaceTabsPanel.Children.Add(border);
        }

        if (SplitViewBtn != null)
        {
            SplitViewBtn.Classes.Set("active", _splitSectionKey != null);
            if (SplitViewBtnLabel != null)
                SplitViewBtnLabel.Text = _splitSectionKey != null ? "Unsplit" : "Split";
        }
        SaveWorkspaceState();
    }

    private void AddWorkspaceTabBtn_Click(object? sender, RoutedEventArgs e)
    {
        if (AddWorkspaceTabBtn == null) return;
        var flyout = new MenuFlyout();
        foreach (var s in AllWorkspaceSections)
        {
            var key = s.Key;
            var item = new MenuItem { Header = GetSectionDisplayName(key) };
            item.Click += (_, _) =>
            {
                EnsureWorkspaceTab(key);
                ActivateWorkspaceSection(key);
            };
            flyout.Items.Add(item);
        }
        flyout.ShowAt(AddWorkspaceTabBtn, showAtPointer: false);
    }

    private void SplitViewBtn_Click(object? sender, RoutedEventArgs e)
    {
        if (_splitSectionKey != null)
        {
            SeparateSplitViews();
            return;
        }
        if (SplitViewBtn == null) return;
        var flyout = new MenuFlyout();
        foreach (var s in AllWorkspaceSections)
        {
            if (s.Key == _activeSectionKey) continue;
            var key = s.Key;
            var item = new MenuItem { Header = $"Split with {GetSectionDisplayName(key)}" };
            item.Click += (_, _) => OpenSectionInSplit(key);
            flyout.Items.Add(item);
        }
        flyout.ShowAt(SplitViewBtn, showAtPointer: false);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (_workspaceTabs.Count == 0) return;

        if (e.Key == Key.Tab)
        {
            if (_workspaceTabs.Count <= 1) return;
            var idx = _workspaceTabs.FindIndex(t => t.Key == _activeSectionKey);
            if (idx < 0) idx = 0;
            var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1;
            var nextIdx = (idx + step + _workspaceTabs.Count) % _workspaceTabs.Count;
            ActivateWorkspaceSection(_workspaceTabs[nextIdx].Key);
            e.Handled = true;
            return;
        }

        if (e.Key is >= Key.D1 and <= Key.D9 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            var tabIdx = (int)(e.Key - Key.D1);
            if (tabIdx < _workspaceTabs.Count)
            {
                ActivateWorkspaceSection(_workspaceTabs[tabIdx].Key);
                e.Handled = true;
            }
        }
    }

    private void UpdateActiveNavHighlightOnly()
    {
        var active = MainContentControl.Content switch
        {
            Views.Gallery.GalleryView => NavGallery,
            Views.Library.LibraryView => NavLibrary,
            Views.Rankings.EnhancedRankingsView => NavRankings,
            Views.Pixivision.PixivisionView => NavPixivision,
            Views.Dic.DicView => NavDic,
            Views.Discover.DiscoverView => NavDiscover,
            Views.Collections.CollectionsView => NavCollections,
            Views.Search.SearchTabsView => NavSearch,
            Views.Bookmarks.BookmarksView => NavBookmarks,
            Views.Hoshi.HoshiView => NavHoshi,
            Views.History.ViewedHistoryView => NavViewed,
            BatchDownloadView => NavBatchDownload,
            Views.History.HistoryView => NavJobs,
            Views.Analytics.AnalyticsView => NavAnalytics,
            Views.Settings.SettingsView => NavSettings,
            _ => null,
        };
        if (active == null) return;
        foreach (var b in new[] { NavGallery, NavLibrary, NavRankings, NavPixivision, NavDic, NavDiscover, NavCollections,
                     NavSearch, NavBookmarks, NavHoshi, NavViewed, NavBatchDownload, NavJobs, NavAnalytics, NavSettings })
            b.Classes.Set("active", b == active);
    }

    private void UpdateActiveNav()
    {
        UpdateActiveNavHighlightOnly();

        var key = GetSectionKeyForContent(MainContentControl.Content);
        if (key != null)
        {
            if (_splitSectionKey != null && !IsInSplitPair(key))
                HideSplitHostOnly();
            var prevKey = _activeSectionKey;
            _activeSectionKey = key;
            if (_workspaceTabs.Count == 0)
            {
                EnsureWorkspaceTab(key);
            }
            else if (!_workspaceTabs.Any(t => t.Key == key))
            {
                // Left-clicking sidebar items navigates in place rather than spawning new tabs;
                // new tabs are created explicitly via the '+' button or sidebar right-click menu.
                var replace = _workspaceTabs.FirstOrDefault(t => t.Key == prevKey && !t.IsPinned && !IsInSplitPair(t.Key))
                              ?? _workspaceTabs.FirstOrDefault(t => !t.IsPinned && !IsInSplitPair(t.Key));
                if (replace != null)
                    replace.Key = key;
            }
            RebuildWorkspaceTabStrip();
        }
    }

    private void GalleryButton_Click(object? sender, RoutedEventArgs e) => LoadGalleryView();

    private void HomeButton_Click(object? sender, RoutedEventArgs e) => LoadGalleryView();

    private void SettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.SettingsViewModel>();
            _settingsView ??= new Pikura.Avalonia.Views.Settings.SettingsView { DataContext = vm };
            MainContentControl.Content = _settingsView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Settings"]);
        }
        catch
        {
            MainContentControl.Content = new TextBlock { Text = Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Settings"], FontSize = 18, Foreground = Brush.Parse("#9CA3AF") };
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Settings"]);
        }
    }

    private void RankingsButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.EnhancedRankingsViewModel>();
            _rankingsView ??= new Pikura.Avalonia.Views.Rankings.EnhancedRankingsView { DataContext = vm };
            MainContentControl.Content = _rankingsView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Rankings"]);
            vm.RefreshLikedBookmarkedFavoriteFlags();
        }
        catch
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_SignInFirst"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Rankings"]), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    private void DiscoverButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.DiscoverViewModel>();
            _discoverView ??= new Pikura.Avalonia.Views.Discover.DiscoverView { DataContext = vm };
            MainContentControl.Content = _discoverView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Discover"]);
            vm.OnNavigatedTo();
            vm.RefreshLikedBookmarkedFavoriteFlags();
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Discover"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    /// <summary>Switches to Search and runs <paramref name="query"/> there.</summary>
    public void ShowSearchView() => SearchButton_Click(null, new RoutedEventArgs());

    public void OpenSearch(string query, string? category = null, bool newTab = false)
    {
        SearchButton_Click(null, new RoutedEventArgs());
        var tabs = AppServices.Get<Pikura.Avalonia.ViewModels.SearchTabsViewModel>();
        if (newTab) tabs.AddTab();
        var vm = tabs.Active;
        if (category is not null) vm.SearchCategory = category;
        vm.SearchQuery = query;
        _ = vm.SearchAsync();
    }

    private void SearchButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var tabs = AppServices.Get<Pikura.Avalonia.ViewModels.SearchTabsViewModel>();
            var vm = tabs.Active;
            _searchView ??= new Pikura.Avalonia.Views.Search.SearchTabsView { DataContext = tabs };
            MainContentControl.Content = _searchView;
            tabs.EnsureLoaded();
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Search"]);
            vm.RefreshPopularTags();
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Search"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    private void BookmarksButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.BookmarksViewModel>();
            _bookmarksView ??= new Pikura.Avalonia.Views.Bookmarks.BookmarksView { DataContext = vm };
            MainContentControl.Content = _bookmarksView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Bookmarks"]);
            vm.OnNavigatedTo();
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Bookmarks"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    private async void JobsButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<HistoryViewModel>();
            var isFirstLoad = _historyView == null;
            _historyView ??= new History.HistoryView { DataContext = vm };
            MainContentControl.Content = _historyView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Jobs"]);
            // Only reload on first visit to prevent re-render flicker when switching tabs
            if (isFirstLoad)
                await vm.ReloadAsync();
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Jobs"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    private Views.Library.LibraryView? _libraryView;
    private async void LibraryButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _libraryView ??= new Views.Library.LibraryView
            {
                DataContext = AppServices.Get<Pikura.Avalonia.ViewModels.LibraryViewModel>()
            };
            MainContentControl.Content = _libraryView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Library"]);
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Library"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
        await Task.CompletedTask;
    }

    private void ViewedButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.ViewedHistoryViewModel>();
            var isFirstLoad = _viewedHistoryView == null;
            _viewedHistoryView ??= new Pikura.Avalonia.Views.History.ViewedHistoryView { DataContext = vm };
            MainContentControl.Content = _viewedHistoryView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Viewed"]);
            if (!isFirstLoad)
                _ = vm.RefreshOnActivateAsync();
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Viewed"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    public Pikura.Avalonia.ViewModels.CollectionsViewModel LoadCollectionsView()
    {
        var vm = AppServices.Get<Pikura.Avalonia.ViewModels.CollectionsViewModel>();
        try
        {
            _collectionsView ??= new Pikura.Avalonia.Views.Collections.CollectionsView { DataContext = vm };
            MainContentControl.Content = _collectionsView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Collections"]);
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Collections"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
        return vm;
    }

    private void CollectionsButton_Click(object? sender, RoutedEventArgs e) => LoadCollectionsView();

    private void PixivisionButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.PixivisionViewModel>();
            _pixivisionView ??= new Pikura.Avalonia.Views.Pixivision.PixivisionView { DataContext = vm };
            MainContentControl.Content = _pixivisionView;
            SetSectionTitle("Pixivision");
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], "Pixivision", ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    public void OpenDicArticle(string tag, string lang)
    {
        DicButton_Click(null, new RoutedEventArgs());
        var vm = AppServices.Get<Pikura.Avalonia.ViewModels.DicViewModel>();
        if (vm.Language != lang) vm.Language = lang;
        _ = vm.OpenArticleAsync(tag);
    }

    public void OpenPixivisionArticle(Pikura.Core.Models.PixivisionArticleSummary summary)
    {
        PixivisionButton_Click(null, new RoutedEventArgs());
        _ = AppServices.Get<Pikura.Avalonia.ViewModels.PixivisionViewModel>().OpenArticleAsync(new Pikura.Avalonia.ViewModels.PixivisionArticleCardViewModel(summary));
    }

    private void DicButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.DicViewModel>();
            _dicView ??= new Pikura.Avalonia.Views.Dic.DicView { DataContext = vm };
            MainContentControl.Content = _dicView;
            SetSectionTitle("pixiv Encyclopedia");
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], "Dic", ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    private void AnalyticsButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var vm = AppServices.Get<AnalyticsViewModel>();
            vm.ResetPeriods();
            if (_analyticsView != null) _ = vm.LoadMostViewedArtistsAsync(); // History changes while browsing
            _analyticsView ??= new Pikura.Avalonia.Views.Analytics.AnalyticsView { DataContext = vm };
            MainContentControl.Content = _analyticsView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Analytics"]);
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Analytics"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Analytics"]);
        }
    }

    private void BatchDownloadButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _batchView ??= new BatchDownloadView { DataContext = AppServices.Get<BatchDownloadViewModel>() };
            MainContentControl.Content = _batchView;
            SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_BatchDownload"]);
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorFormat"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_BatchDownload"], ex.Message), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }

    private void ArtistsButton_Click(object? sender, RoutedEventArgs e)
    {
        MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ComingSoon"], Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Artists"]), FontSize = 18, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        SetSectionTitle(Pikura.Avalonia.Localization.LocalizationService.Instance["Nav_Artists"]);
    }

    internal void HoshiButton_Click(object? sender, RoutedEventArgs e) => LoadHoshiView();

    /// <summary>
    /// Switches the main content to the full Hoshi tab. AiViewModel is a singleton (shared with
    /// the inline viewer's embedded Hoshi panel), so this just re-hosts the same chat session in
    /// the bigger view — no session transfer needed.
    /// </summary>
    public void LoadHoshiView()
    {
        try
        {
            var vm = AppServices.Get<Pikura.Avalonia.ViewModels.AiViewModel>();
            _hoshiView ??= new Pikura.Avalonia.Views.Hoshi.HoshiView { DataContext = vm };
            MainContentControl.Content = _hoshiView;
            SetSectionTitle("Hoshi");
        }
        catch (Exception ex)
        {
            MainContentControl.Content = new TextBlock { Text = string.Format(Pikura.Avalonia.Localization.LocalizationService.Instance["Main_ErrorSuffix"], "Hoshi", ex.Message), FontSize = 14, Foreground = Brush.Parse("#9CA3AF"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, Margin = new global::Avalonia.Thickness(20) };
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void ResizeBorder_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // On Windows the window has a real (invisible) native resize frame via
        // WindowDecorations.BorderOnly, which owns edge hit-testing, Aero Snap, and Snap
        // Layouts. Handling resize manually here too raced with that native frame and was
        // the cause of the right/bottom edge clipping and inexact snapping — so only do the
        // manual 8px-edge fallback on macOS/Linux, where the window is fully undecorated.
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var pos  = e.GetCurrentPoint(this).Position;
        var w    = Bounds.Width;
        var h    = Bounds.Height;
        const int edge = 8;
        bool left   = pos.X <= edge;
        bool right  = pos.X >= w - edge;
        bool top    = pos.Y <= edge;
        bool bottom = pos.Y >= h - edge;

        var dir = (left, right, top, bottom) switch
        {
            (true,  false, true,  false) => WindowEdge.NorthWest,
            (false, true,  true,  false) => WindowEdge.NorthEast,
            (true,  false, false, true ) => WindowEdge.SouthWest,
            (false, true,  false, true ) => WindowEdge.SouthEast,
            (true,  false, false, false) => WindowEdge.West,
            (false, true,  false, false) => WindowEdge.East,
            (false, false, true,  false) => WindowEdge.North,
            (false, false, false, true ) => WindowEdge.South,
            _ => (WindowEdge?)null
        };

        if (dir.HasValue)
        {
            e.Handled = true;
            BeginResizeDrag(dir.Value, e);
        }
    }

    private void MinimizeBtn_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaximizeBtn_Click(object? sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            var area = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1040);
            var scaling = screen?.Scaling ?? 1.0;
            var areaW = area.Width / scaling;
            var areaH = area.Height / scaling;

            // Snapshot target restored bounds BEFORE changing WindowState so synchronous
            // PropertyChanged callbacks never overwrite _normalWidth/_normalHeight with maximized size.
            double restoreW = _normalWidth;
            double restoreH = _normalHeight;
            int restoreX = _normalX;
            int restoreY = _normalY;
            if (restoreW < MinWidth || restoreH < MinHeight || (restoreW >= areaW * 0.98 && restoreH >= areaH * 0.98))
            {
                restoreW = Math.Max(MinWidth, Math.Min(1280, areaW * 0.85));
                restoreH = Math.Max(MinHeight, Math.Min(820, areaH * 0.85));
                var pxW = (int)(restoreW * scaling);
                var pxH = (int)(restoreH * scaling);
                restoreX = area.X + Math.Max(0, (area.Width - pxW) / 2);
                restoreY = area.Y + Math.Max(0, (area.Height - pxH) / 2);
            }

            _isRestoringFromMaximize = true;
            try
            {
                WindowState = WindowState.Normal;
                Width = restoreW;
                Height = restoreH;
                Position = new PixelPoint(restoreX, restoreY);
                _normalWidth = restoreW;
                _normalHeight = restoreH;
                _normalX = restoreX;
                _normalY = restoreY;
            }
            finally
            {
                _isRestoringFromMaximize = false;
            }

            // Persist restored Normal state immediately.
            try
            {
                AppServices.Get<SettingsService>().Update(s =>
                {
                    s.WindowState = 0;
                    s.WindowWidth = restoreW;
                    s.WindowHeight = restoreH;
                    s.WindowX = restoreX;
                    s.WindowY = restoreY;
                });
            }
            catch { /* best-effort */ }
            UpdateCaptionIcons();
        }
        else
        {
            CaptureNormalBoundsIfValid();
            WindowState = WindowState.Maximized;
        }
    }

    private void FullscreenBtn_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.FullScreen
            ? WindowState.Normal
            : WindowState.FullScreen;
    }

    private void InstallAndRestartBtn_Click(object? sender, RoutedEventArgs e)
    {
        var vm = DataContext as ViewModels.MainWindowViewModel;
        if (vm is null) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await vm.InstallAndRestartAsync();
            }
            catch (Exception ex)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                    vm.UpdateStatusText = string.Format(LocalizationService.Instance["Update_Status_InstallFailed"], ex.Message));
            }
        });
    }

    private void CloseBtn_Click(object? sender, RoutedEventArgs e)
        => Close();

    private void UpdateCaptionIcons()
    {
        // Swap vector icon data and tooltip based on current window state.
        var isMax = WindowState == WindowState.Maximized;
        if (MaximizeIcon is { } maxIcon)
            maxIcon.Data = (Geometry?)this.FindResource(isMax ? "RestoreIcon" : "MaximizeIcon");
        if (MaximizeBtn is { } maxBtn)
            ToolTip.SetTip(maxBtn, LocalizationService.Instance[isMax ? "Viewer_Restore" : "Common_Maximize"]);

        if (FullscreenIcon is { } fsIcon)
            fsIcon.Data = (Geometry?)this.FindResource(WindowState == WindowState.FullScreen ? "FullscreenExitIcon" : "FullscreenEnterIcon");
    }

    private void AccountChip_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var accountService = AppServices.Get<AccountService>();
            var profiles = accountService.Profiles;

            AccountList.Items.Clear();
            foreach (var profile in profiles)
            {
                var p = profile; // capture
                var btn = new Button
                {
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children =
                        {
                            new Border
                            {
                                Background = Brushes.SteelBlue, CornerRadius = new CornerRadius(10),
                                Width = 20, Height = 20,
                                Child = new TextBlock
                                {
                                    Text = (p.DisplayLabel.Length > 0 ? p.DisplayLabel[0].ToString().ToUpper() : "?"),
                                    FontSize = 10, FontWeight = FontWeight.Bold,
                                    Foreground = Brushes.White,
                                    HorizontalAlignment = HorizontalAlignment.Center,
                                    VerticalAlignment = VerticalAlignment.Center,
                                }
                            },
                            new StackPanel
                            {
                                Spacing = 1,
                                Children =
                                {
                                    new TextBlock { Text = p.DisplayLabel, FontSize = 12, FontWeight = FontWeight.SemiBold },
                                    new TextBlock { Text = p.UserId != null ? $"ID: {p.UserId}" : "Not verified", FontSize = 10,
                                                    Foreground = new SolidColorBrush(Color.Parse("#888888")) }
                                }
                            }
                        }
                    },
                    Background = accountService.ActiveProfile?.Id == p.Id
                        ? new SolidColorBrush(Color.Parse("#1A5599FF"))
                        : Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(6),
                    CornerRadius = new CornerRadius(4),
                };
                btn.Click += async (_, _) =>
                {
                    AppServices.Get<AccountService>().SwitchTo(p.Id);
                    AccountChipBtn.Flyout?.Hide();
                    RefreshUserChipFromView();
                    await RefreshGalleryAsync();
                };
                AccountList.Items.Add(btn);
            }
        }
        catch { /* non-fatal */ }
    }

    // The two platform-specific helpers (DoLinuxNativeWebDialogLoginAsync + manual
    // cookie fallback) that used to live here were ~120 lines of code duplicated in
    // SettingsViewModel. They're now in Services/PixivLoginService.cs, which picks
    // the right backend per OS (WebView2 on Windows, Playwright Chromium on Linux,
    // manual cookie only if the primary backend errors).
    private async void AddAccountBtn_Click(object? sender, RoutedEventArgs e)
    {
        AccountChipBtn.Flyout?.Hide();
        try
        {
            var login = Services.AppServices.Get<Services.PixivLoginService>();
            var result = await login.LoginAsync(this, clearCookies: true);
            if (result.Success)
            {
                RefreshUserChipFromView();
                await RefreshGalleryAsync();
            }
        }
        catch { /* non-fatal */ }
    }

    private void RefreshUserChipFromView()
    {
        var vm = DataContext as ViewModels.MainWindowViewModel;
        vm?.GetType().GetMethod("RefreshUserChip",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.Invoke(vm, null);
    }

    private async Task RefreshGalleryAsync()
    {
        try
        {
            var galleryVm = AppServices.Get<ViewModels.GalleryViewModel>();
            await galleryVm.SwitchAccountAsync();
        }
        catch { /* non-fatal */ }
    }

    // ── Tray icon (programmatic) ──────────────────────────────────────────────
    private void BuildTrayIcon()
    {
        try
        {
            var openItem = new NativeMenuItem(Pikura.Avalonia.Localization.LocalizationService.Instance["Tray_Open"]);
            openItem.Click += (_, _) => ShowFromTray();

            var pauseItem = new NativeMenuItem(Pikura.Avalonia.Localization.LocalizationService.Instance["Tray_PauseSchedules"]);
            pauseItem.Click += (_, _) =>
            {
                try { AppServices.Get<Pikura.Core.Services.ScheduleExecutorService>().Stop(); }
                catch { }
            };

            var exitItem = new NativeMenuItem(Pikura.Avalonia.Localization.LocalizationService.Instance["Tray_Exit"]);
            exitItem.Click += (_, _) =>
            {
                // Unsubscribing OnClosing bypasses the hide-to-tray branch so Exit always
                // really quits — but that also skips the Hoshi session flush and viewer-tab
                // save inside it, so do both here instead.
                try { AppServices.Get<AiViewModel>().SaveCurrentSessionAsync().GetAwaiter().GetResult(); }
                catch { /* best-effort */ }
                try { AppServices.Get<ViewModels.GalleryViewModel>().SaveViewerTabsState(); }
                catch { /* best-effort */ }
                try { AppServices.Get<Pikura.Core.Settings.SettingsService>().Flush(); }
                catch { /* best-effort */ }
                Closing -= OnClosing;
                Close();
            };

            var menu = new NativeMenu();
            menu.Add(openItem);
            menu.Add(new NativeMenuItemSeparator());
            menu.Add(pauseItem);
            menu.Add(new NativeMenuItemSeparator());
            menu.Add(exitItem);

            _trayIcon = new TrayIcon
            {
                ToolTipText = Pikura.Avalonia.Localization.LocalizationService.Instance["Pikura_Pikura"],
                Icon        = new WindowIcon(global::Avalonia.Platform.AssetLoader.Open(new Uri("avares://Pikura/Assets/pikura-logo.png"))),
                Menu        = menu,
                IsVisible   = true,
            };
            _trayIcon.Clicked += (_, _) => ShowFromTray();

            Loc.PropertyChanged += (_, e2) =>
            {
                if (e2.PropertyName != "Item[]") return;
                openItem.Header = Pikura.Avalonia.Localization.LocalizationService.Instance["Tray_Open"];
                pauseItem.Header = Pikura.Avalonia.Localization.LocalizationService.Instance["Tray_PauseSchedules"];
                exitItem.Header = Pikura.Avalonia.Localization.LocalizationService.Instance["Tray_Exit"];
            };

            // Register so Avalonia lifecycle knows about it
            TrayIcon.SetIcons(global::Avalonia.Application.Current!, new TrayIcons { _trayIcon });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"TrayIcon init failed: {ex.Message}");
        }
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void HamburgerBtn_Click(object? sender, RoutedEventArgs e)
    {
        var col = RootGrid.ColumnDefinitions[0];
        if (col.Width.Value > 0)
        {
            col.Width = new GridLength(0);
            SidebarBorder.IsVisible = false;
        }
        else
        {
            col.Width = new GridLength(200);
            SidebarBorder.IsVisible = true;
        }
    }
}