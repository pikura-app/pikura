using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Core.Data;
using Pikura.Core.Services;
using Pikura.Core.Settings;
using Pikura.Core.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Pikura.Avalonia.ViewModels;
/// <summary>A single message in the AI chat.</summary>
public partial class AiChatMessage : ObservableObject
{
    public string Role { get; init; } = "user";      // "user" | "assistant" | "system"
    [ObservableProperty] private string _content = string.Empty;
    /// <summary>Optional image to display inline — settable so lazy thumbnails can
    /// fill in after the bubble is already visible.</summary>
    public byte[]? ImageBytes
    {
        get => _imageBytes;
        set { _imageBytes = value; OnPropertyChanged(); OnPropertyChanged(nameof(ImageSource)); OnPropertyChanged(nameof(HasImage)); OnPropertyChanged(nameof(HasVisibleImage)); }
    }
    private byte[]? _imageBytes;
    /// <summary>Store-cached thumbnail (decoded at display size, bounded LRU).</summary>
    public Bitmap? CachedImage
    {
        get => _cachedImage;
        set { _cachedImage = value; OnPropertyChanged(); OnPropertyChanged(nameof(ImageSource)); OnPropertyChanged(nameof(HasVisibleImage)); }
    }
    private Bitmap? _cachedImage;
    public Bitmap? ImageSource
    {
        get
        {
            // Always create a fresh bitmap from the stored bytes. This avoids the thumbnail
            // disappearing when the chat control is detached and re-attached (Avalonia disposes
            // the previous Bitmap when the visual leaves the tree, so a cached one would stay dead).
            if (CachedImage != null) return CachedImage;
            if (ImageBytes is { Length: > 0 })
            {
                try { using var ms = new MemoryStream(ImageBytes); return Bitmap.DecodeToWidth(ms, 200); }
                catch { /* best-effort: leave null if bytes are invalid */ }
            }
            return null;
        }
    }
    public string? ArtworkId { get; init; }           // For "Open in viewer" quick action
    public string? ArtistId  { get; init; }           // For "Go to gallery" quick action
    public bool IsUser      => Role == "user";
    public bool IsAssistant => Role == "assistant";
    public bool IsSystem    => Role == "system";
    public bool HasImage    => ImageBytes != null && ImageBytes.Length > 0;
    /// <summary>Any renderable image — live bytes OR a persisted thumbnail resolved via CachedImage.</summary>
    public bool HasVisibleImage => ImageSource != null;
    public bool HasArtworkAction => !string.IsNullOrEmpty(ArtworkId);
    public bool HasArtistAction  => !string.IsNullOrEmpty(ArtistId);
    public bool HasAnyAction     => HasArtworkAction || HasArtistAction;
    public bool HasUrlAction     => !string.IsNullOrEmpty(PixivUrl);
    /// <summary>Pixiv URL for the quick-action "Open URL" button.</summary>
    public string? PixivUrl =>
        !string.IsNullOrEmpty(ArtworkId) ? $"https://www.pixiv.net/artworks/{ArtworkId}" :
        !string.IsNullOrEmpty(ArtistId)  ? $"https://www.pixiv.net/users/{ArtistId}" :
        null;
    /// <summary>Label shown on the message bubble — "You" / "Hoshi" / "System" instead of the raw role string.</summary>
    public string DisplayName => Role switch
    {
        "user" => "You",
        "assistant" => "Hoshi",
        _ => "System",
    };
    /// <summary>Right-aligns your own messages and left-aligns Hoshi's/system messages, mirroring a normal chat layout.</summary>
    public global::Avalonia.Layout.HorizontalAlignment BubbleAlignment =>
        IsUser ? global::Avalonia.Layout.HorizontalAlignment.Right : global::Avalonia.Layout.HorizontalAlignment.Left;
}
/// <summary>
/// ViewModel that backs the AI assistant panel.
/// Exposed as a singleton so both the viewer and the sidebar can bind to it.
/// </summary>
public partial class AiViewModel : ViewModelBase
{
    /// <summary>Multi-select mode for the sessions sidebar (⋯ → Select).</summary>
    [ObservableProperty] private bool _isSelectionMode;
    private readonly OllamaService _ollama;
    private readonly LocalFavoritesService _favorites;
    private readonly PixivDownloadService _downloader;
    private readonly DownloadJobRepository _jobRepository;
    private readonly DownloadCoordinator _coordinator;
    private readonly HoshiSessionService _sessions;
    private readonly PixivClient _pixiv;
    private readonly PixivImageLoader _imageLoader;
    private readonly SettingsService _settings;
    private readonly ImageLookupService _imageLookup;
    private readonly AnimeTaggerService _tagger;
    private readonly DialogService _dialogs;
    [ObservableProperty] private bool _isPanelOpen;
    [ObservableProperty] private bool _isEnabled;
    /// <summary>True while a Hoshi answer is streaming IN THIS chat — per-session, so
    /// switching chats doesn't show a phantom thinking state.</summary>
    public bool IsThinking => (_thinkingSessionId != null && _thinkingSessionId == CurrentSession?.Id) || _modelBusy;
    /// <summary>Any in-flight generation — drives the Stop button (unlike IsThinking,
    /// this stays true even when the origin chat isn't the visible one).</summary>
    public bool IsGenerating => _thinkingSessionId != null || _modelBusy;
    private bool _stopRequested;
    private string? _thinkingSessionId;
    /// <summary>Busy for non-chat operations (model enable, similar-art fetches).</summary>
    private bool _modelBusy;
    private void SetModelBusy(bool v) { _modelBusy = v; OnPropertyChanged(nameof(IsThinking)); OnPropertyChanged(nameof(IsGenerating)); }
    [ObservableProperty] private string _inputText = string.Empty;
    [ObservableProperty] private string _statusText = "Hoshi is off";
    [ObservableProperty] private bool _isModelReady;
    /// <summary>The artwork card currently in the viewer — set by the host (inline viewer flow).</summary>
    [ObservableProperty] private ArtworkCardViewModel? _currentCard;
    partial void OnCurrentCardChanged(ArtworkCardViewModel? value) => OnPropertyChanged(nameof(IsCurrentSubmissionMultiPage));
    /// <summary>True when the open artwork has more than one page — used to show the
    /// "Describe all pages" option only when there's actually more than one page to describe.</summary>
    public bool IsCurrentSubmissionMultiPage => CurrentCard is { PageCount: > 1 };
    /// <summary>
    /// The current page thumbnail bytes used for vision queries.
    /// When a standalone session is active, this mirrors the session's image bytes.
    /// </summary>
    public byte[]? CurrentImageBytes
    {
        get => _currentImageBytes;
        set
        {
            if (_currentImageBytes == value) return;
            _currentImageBytes = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasImage));
            // NOTE: never persists to a session here — clicking another artwork while a
            // chat is open would overwrite that chat's saved image. Only explicit in-chat
            // actions (SetSessionImage / SetContextImage's first-attach path) write it.
        }
    }
    private byte[]? _currentImageBytes;
    /// <summary>True when an image is attached for vision queries.</summary>
    public bool HasImage => _currentImageBytes is { Length: > 0 };
    /// <summary>The active standalone session, or null when bound to the inline viewer's transient context.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThinking))]
    [NotifyPropertyChangedFor(nameof(IsNovelChat))]
    private HoshiSession? _currentSession;
    /// <summary>True when the open chat is about a pixiv novel rather than an image.</summary>
    public bool IsNovelChat => NovelIdOf(CurrentSession) != null;
    /// <summary>All persisted sessions (sorted most-recent-first).</summary>
    public ObservableCollection<HoshiSession> Sessions => _sessions.Sessions;
    /// <summary>Sessions grouped by date for the sidebar.</summary>
    public List<SessionGroupViewModel> GroupedSessions => _sessions.GetGroupedSessions();
    /// <summary>Chat-list filter ("All" | "Pinned" | "Archived") persisted in settings.</summary>
    public string SessionFilter
    {
        get => _settings.Current.HoshiSessionFilter;
        set
        {
            _settings.Update(x => x.HoshiSessionFilter = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FlattenedSessions));
        }
    }
    public int SessionFilterIndex
    {
        get => SessionFilter switch { "Pinned" => 1, "Archived" => 2, _ => 0 };
        set => SessionFilter = value switch { 1 => "Pinned", 2 => "Archived", _ => "All" };
    }
    public int SessionGroupingIndex
    {
        get => SessionGrouping == "Kind" ? 1 : 0;
        set => SessionGrouping = value == 1 ? "Kind" : "Date";
    }

    /// <summary>Chat-list grouping ("Date" | "Kind") persisted in settings.</summary>
    public string SessionGrouping
    {
        get => _settings.Current.HoshiSessionGrouping;
        set
        {
            _settings.Update(x => x.HoshiSessionGrouping = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FlattenedSessions));
        }
    }

    /// <summary>A folder-header row in the flattened session list.</summary>
    public sealed class FolderRow
    {
        public required Pikura.Core.Services.Hoshi.HoshiFolderRow Folder { get; init; }
        public int Count { get; init; }
        public bool Collapsed => Folder.Collapsed;
    }

    /// <summary>Groups flattened into rows (headers + sessions) for the virtualized ListBox.</summary>
    public List<object> FlattenedSessions
    {
        get
        {
            var filter = _settings.Current.HoshiSessionFilter;
            var rows = new List<object>();
            IEnumerable<HoshiSession> pool = Sessions;

            if (filter == "Archived")
            {
                var archived = pool.Where(s => s.Archived)
                    .GroupBy(s => s.UpdatedAt.ToLocalTime().Date)
                    .OrderByDescending(g => g.Key);
                foreach (var g in archived)
                {
                    rows.Add(new SessionGroupViewModel(g.Key, g.ToList()));
                    foreach (var s in g.OrderByDescending(s => s.UpdatedAt)) rows.Add(s);
                }
                return rows;
            }
            pool = pool.Where(s => !s.Archived);

            if (filter == "Pinned")
            {
                foreach (var s in pool.Where(s => s.Pinned).OrderByDescending(s => s.UpdatedAt)) rows.Add(s);
                return rows;
            }

            // All: pinned group → folder headers → unfiled grouped by Date or Kind.
            var pinned = pool.Where(s => s.Pinned).OrderByDescending(s => s.UpdatedAt).ToList();
            if (pinned.Count > 0)
            {
                rows.Add(new SessionGroupViewModel(DateTime.MinValue, pinned) { IsPinnedGroup = true });
                rows.AddRange(pinned.Cast<object>());
            }
            foreach (var f in _sessions.Folders)
            {
                var members = pool.Where(s => s.FolderId == f.Id).OrderByDescending(s => s.UpdatedAt).ToList();
                rows.Add(new FolderRow { Folder = f, Count = members.Count });
                if (!f.Collapsed) rows.AddRange(members.Cast<object>());
            }
            var unfiled = pool.Where(s => s.FolderId == null && !s.Pinned).ToList();
            if (_settings.Current.HoshiSessionGrouping == "Kind")
            {
                var art = unfiled.Where(s => !string.IsNullOrEmpty(s.PixivArtworkId)).ToList();
                var solo = unfiled.Where(s => string.IsNullOrEmpty(s.PixivArtworkId)).ToList();
                if (art.Count > 0) { rows.Add(new KindRow("artwork")); rows.AddRange(art.OrderByDescending(s => s.UpdatedAt).Cast<object>()); }
                if (solo.Count > 0) { rows.Add(new KindRow("standalone")); rows.AddRange(solo.OrderByDescending(s => s.UpdatedAt).Cast<object>()); }
            }
            else
            {
                foreach (var g in unfiled.GroupBy(s => s.UpdatedAt.ToLocalTime().Date).OrderByDescending(g => g.Key))
                {
                    rows.Add(new SessionGroupViewModel(g.Key, g.ToList()));
                    rows.AddRange(g.OrderByDescending(s => s.UpdatedAt).Cast<object>());
                }
            }
            return rows;
        }
    }

    /// <summary>A kind-header row (Artwork chats / Standalone chats) in the flattened list.</summary>
    public sealed class KindRow : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, Pikura.Avalonia.Localization.ILanguageAware
    {
        public KindRow(string kind) { Kind = kind; Pikura.Avalonia.Localization.LocalizationService.Instance.Register(this); }
        public string Kind { get; }
        void Pikura.Avalonia.Localization.ILanguageAware.OnLanguageChanged()
            => Pikura.Avalonia.Localization.LanguageRefresh.RaiseComputedStrings(this, OnPropertyChanged);
        public string DisplayName => Pikura.Avalonia.Localization.LocalizationService.Instance[
            Kind == "artwork" ? "Hoshi_ArtworkChats" : "Hoshi_StandaloneChats"];
    }
    [ObservableProperty] private string? _sessionSearchText;
    [ObservableProperty] private string? _migrationStatusText;
    public ObservableCollection<HoshiSession> SearchResultSessions { get; } = new();
    public HoshiSessionService SessionsService => _sessions;
    partial void OnSessionSearchTextChanged(string? value) => DebounceSessionSearch(value);
    private CancellationTokenSource? _searchCts;
    private void DebounceSessionSearch(string? value)
    {
        _searchCts?.Cancel();
        if (string.IsNullOrWhiteSpace(value)) { SearchResultSessions.Clear(); return; }
        var t = (_searchCts = new CancellationTokenSource()).Token;
        var q = value.Trim();
        Task.Delay(300, t).ContinueWith(async _ =>
        {
            if (t.IsCancellationRequested) return;
            var hits = await _sessions.SearchAsync(q);
            if (t.IsCancellationRequested) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                SearchResultSessions.Clear();
                foreach (var h in hits)
                {
                    var s = _sessions.Sessions.FirstOrDefault(x => x.Id == h.SessionId);
                    if (s == null) continue;
                    s.SearchSnippet = h.Snippet;
                    SearchResultSessions.Add(s);
                }
            });
        }, TaskScheduler.Default);
    }
    public ObservableCollection<AiChatMessage> Messages { get; } = [];
    private CancellationTokenSource? _cts;       // for send
    private CancellationTokenSource? _enableCts;  // for enable
    private bool _nextSendWithImage;              // true = next SendAsync attaches image bytes
    private bool _sessionAutoNamed;               // true = session title was already auto-set
    private bool _suppressSave;                   // true during LoadSession to avoid saving []
    // Tracks the artist most recently discussed (via "who is the artist" or a recommended-artists
    // list) so follow-up questions like "what is their artist id" or "show more from them" resolve
    // without the user having to repeat the artist's name.
    private string? _lastMentionedArtistId;
    private string? _lastMentionedArtistName;
    // Tracks which artwork/artist results the Similar Art / Similar Artists buttons have
    // already shown for the current seed image, so repeated clicks surface fresh picks from
    // the recommendation pool instead of the same top-5 every time. Reset whenever the seed
    // (i.e. the artwork being viewed) changes.
    private string? _lastSimilarSeedId;
    private readonly HashSet<string> _shownSimilarWorkIds = new();
    private readonly HashSet<string> _shownSimilarArtistIds = new();
    /// <summary>True if a session title is still the default "New chat" name in any
    /// supported language (titles are persisted, so older/other-language values occur).</summary>
    public static bool IsDefaultChatTitle(string? title)
    {
        if (string.IsNullOrEmpty(title)) return true;
        if (title == "New chat") return true;
        var rm = new System.Resources.ResourceManager(
            "Pikura.Avalonia.Localization.Strings", typeof(Localization.LocalizationService).Assembly);
        foreach (var c in new[] { "en", "ja", "zh", "ko" })
        {
            try { if (rm.GetString("Hoshi_NewChat", System.Globalization.CultureInfo.GetCultureInfo(c)) == title) return true; }
            catch { }
        }
        return false;
    }
    public AiViewModel(
        OllamaService ollama,
        LocalFavoritesService favorites,
        PixivDownloadService downloader,
        DownloadJobRepository jobRepository,
        DownloadCoordinator coordinator,
        HoshiSessionService sessions,
        PixivClient pixiv,
        PixivImageLoader imageLoader,
        SettingsService settings,
        ImageLookupService imageLookup,
        AnimeTaggerService tagger,
        DialogService dialogs)
    {
        _ollama        = ollama;
        _favorites     = favorites;
        _downloader    = downloader;
        _jobRepository = jobRepository;
        _coordinator   = coordinator;
        _sessions      = sessions;
        _pixiv         = pixiv;
        _imageLoader   = imageLoader;
        _settings      = settings;
        _imageLookup   = imageLookup;
        _tagger        = tagger;
        _dialogs       = dialogs;
        _ollama.StateChanged += (_, _) => Dispatcher.UIThread.Post(SyncOllamaState);
        _settings.Changed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            OnPropertyChanged(nameof(BackendIndex));
            OnPropertyChanged(nameof(ActiveModelName));
        });
        SyncOllamaState();
        // Restore Hoshi enabled state from settings. If Ollama isn't installed, skip
        // silently — never prompt or auto-install on startup (issue #23).
        if (_settings.Current.HoshiEnabled)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(500); // Small delay to ensure services are ready
                if (_ollama.IsCloud || await _ollama.IsOllamaAvailableAsync())
                {
                    await _ollama.EnableAsync();
                    Dispatcher.UIThread.Post(SyncOllamaState);
                }
                else
                {
                    _settings.Update(s => s.HoshiEnabled = false);
                    Dispatcher.UIThread.Post(() =>
                    {
                        SyncOllamaState();
                        StatusText = Localization.LocalizationService.Instance["Hoshi_OllamaNotInstalled"];
                    });
                }
            });
        }
        // Auto-persist the current session whenever messages change
        Messages.CollectionChanged += (_, ce) =>
        {
            if (_suppressSave) return;
            // Subscribe to content changes on newly added messages (streaming)
            if (ce.NewItems != null)
            {
                foreach (var item in ce.NewItems)
                {
                    if (item is AiChatMessage msg)
                        msg.PropertyChanged += (_, _) => PersistCurrentSession();
                }
            }
            PersistCurrentSession();
        };
        
        // Notify when sessions collection changes to update grouped sessions
        _sessions.Sessions.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(GroupedSessions));
            OnPropertyChanged(nameof(FlattenedSessions));
        };
        _sessions.MigrationStatusChanged += (_, _) => MigrationStatusText = _sessions.MigrationStatus;
        // When the sessions directory is swapped (account switch), clear the
        // current session/messages so we don't keep showing the previous account's chat.
        _sessions.SessionsChanged += (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                _suppressSave = true;
                try
                {
                    CurrentSession    = null;
                    Messages.Clear();
                    CurrentImageBytes = null;
                    _sessionAutoNamed = false;
                    _ollama.ClearHistory();
                }
                finally { _suppressSave = false; }
                OnPropertyChanged(nameof(GroupedSessions));
            });
        };
        // Restore the most recently active session (image + full chat history) so it
        // survives an app restart instead of only reappearing once the user re-opens
        // the same artwork. Sessions are already sorted most-recent-first.
        if (_sessions.Sessions.Count > 0)
            LoadSession(_sessions.Sessions[0]);
    }
    // ── Sessions ──────────────────────────────────────────────────────────────
    /// <summary>Creates a new empty session and switches to it.</summary>
    public HoshiSession StartNewSession(string? title = null)
    {
        var s = _sessions.CreateNew(title);
        LoadSession(s);
        return s;
    }
    /// <summary>Viewer navigation context: updates the current card WITHOUT creating or
    /// switching any session — sessions are only created on explicit opens.</summary>
    /// <summary>Viewer navigation: load the artwork's own session if it has one,
    /// otherwise DETACH — the previous artwork's chat must not absorb the new image.</summary>
    public void SetViewerContext(ArtworkCardViewModel card)
    {
        CurrentCard = card;
        var existing = SessionForArtwork(card.Id);
        if (existing != null)
        {
            if (!ReferenceEquals(CurrentSession, existing)) LoadSession(existing);
            else if (existing.ImageBytes is { Length: > 0 })
                CurrentImageBytes = existing.ImageBytes;
            return;
        }
        // No chat for this artwork — detach so sends/images can't leak into the old chat.
        if (CurrentSession != null)
        {
            CurrentSession = null;
            Messages.Clear();
            OnPropertyChanged(nameof(CurrentSession));
        }
        CurrentImageBytes = null;
    }
    /// <summary>Guarantee a real session exists before any user-initiated action writes
    /// a message — transient viewer context (null session) gets the current artwork's
    /// chat, otherwise a fresh standalone chat.</summary>
    private async Task EnsureSessionForContextAsync()
    {
        await _sessionLoad; // a load in flight must land before we judge "no session"
        if (CurrentSession != null) return;
        var card = CurrentCard;
        var s = card != null ? StartArtworkChat(card) : StartNewSession();
        await _sessionLoad; // StartArtworkChat may have kicked a load
        if (s == null) return;
        // The viewer only seeds images into chats that already exist, so a chat created by this
        // action has no picture yet — fetch it now so a typed question gets the image too.
        if (CurrentImageBytes is not { Length: > 0 } && s.ImageBytes is not { Length: > 0 } && s.ImageSha == null
            && card != null && await FetchCardImageAsync(card) is { } bytes && ReferenceEquals(CurrentSession, s))
            CurrentImageBytes = bytes;
        if (CurrentImageBytes is { Length: > 0 } && s.ImageBytes is not { Length: > 0 })
        {
            s.ImageBytes = CurrentImageBytes;
            _ = _sessions.SaveAsync(s);
        }
    }

    /// <summary>Creates (or opens) the chat for the current context — used by viewer actions
    /// such as Fav/DL that post messages without going through Send.</summary>
    public Task EnsureSessionAsync() => EnsureSessionForContextAsync();

    /// <summary>Image bytes for a card: the file on disk for Library cards (resized for the
    /// model), otherwise the pixiv thumbnail (usually already in the memory cache).</summary>
    private async Task<byte[]?> FetchCardImageAsync(ArtworkCardViewModel card)
    {
        try
        {
            if (card.LocalPath is { } path && System.IO.File.Exists(path))
                return await Task.Run(() => LoadLocalImageForVision(path));
            if (!string.IsNullOrEmpty(card.ThumbnailUrl))
                return await _imageLoader.FetchBytesAsync(card.ThumbnailUrl);
        }
        catch { /* caller reports "no image" */ }
        return null;
    }

    /// <summary>Decodes a local image and re-encodes it at ≤1024px JPEG — what the vision model
    /// gets anyway, without holding a multi-MB original in the chat.</summary>
    public static byte[]? LoadLocalImageForVision(string path)
    {
        using var codec = SkiaSharp.SKCodec.Create(path);
        if (codec == null) return null;
        using var full = SkiaSharp.SKBitmap.Decode(codec);
        if (full == null) return null;
        var scale = Math.Min(1.0, 1024.0 / Math.Max(full.Width, full.Height));
        using var resized = scale < 1.0
            ? full.Resize(new SkiaSharp.SKImageInfo((int)(full.Width * scale), (int)(full.Height * scale)),
                new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.None))
            : null;
        using var img = SkiaSharp.SKImage.FromBitmap(resized ?? full);
        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static string ImageSourceFor(ArtworkCardViewModel card)
        => card.LocalPath is { } p ? $"file:{p}" : $"pixiv:{card.Id}";
    private Task _sessionLoad = Task.CompletedTask;
    /// <summary>The session for <paramref name="artworkId"/> if one exists (in-memory — no DB scan).</summary>
    public HoshiSession? SessionForArtwork(string artworkId)
    {
        // Scan the live list rather than caching: a cache built once missed chats linked to an
        // artwork later (Hoshi page, "+ New" then attach) and kept deleted ones, so the viewer
        // showed a blank panel for artworks that do have a chat.
        HoshiSession? best = null;
        foreach (var se in _sessions.Sessions)
            if (se.PixivArtworkId == artworkId && (best == null || se.UpdatedAt > best.UpdatedAt))
                best = se;
        return best;
    }
    // ── Novel chats: a session per novel, linked by an image source of "novel:{id}" ──
    private readonly Dictionary<string, NovelText> _novels = new();

    public static string? NovelIdOf(HoshiSession? session) => NovelHoshiContext.NovelIdOf(session?.ImageSource);

    public HoshiSession? SessionForNovel(string novelId)
    {
        HoshiSession? best = null;
        foreach (var se in _sessions.Sessions)
            if (NovelIdOf(se) == novelId && (best == null || se.UpdatedAt > best.UpdatedAt))
                best = se;
        return best;
    }

    private HoshiSession GetOrCreateNovelSession(NovelText novel)
    {
        _novels[novel.Id] = novel;
        if (SessionForNovel(novel.Id) is { } existing) return existing;
        var s = _sessions.CreateNew(novel.Title);
        s.ImageSource = NovelHoshiContext.SourcePrefix + novel.Id;
        _ = _sessions.SaveAsync(s);
        _ = AttachNovelCoverAsync(s, novel);
        return s;
    }

    private async Task AttachNovelCoverAsync(HoshiSession session, NovelText novel)
    {
        if (string.IsNullOrEmpty(novel.CoverUrl) || session.HasImage) return;
        try
        {
            if (await _imageLoader.FetchBytesAsync(novel.CoverUrl) is { Length: > 0 } bytes)
                Dispatcher.UIThread.Post(() => SetSessionImageBytes(session, bytes));
        }
        catch { /* the chat works without a cover */ }
    }

    /// <summary>Switches the Hoshi tab to the novel's chat, creating it on first use.</summary>
    public async Task OpenNovelChatAsync(NovelText novel)
    {
        var s = GetOrCreateNovelSession(novel);
        CurrentCard = null;
        if (!ReferenceEquals(CurrentSession, s)) LoadSession(s);
        await _sessionLoad;
    }

    /// <summary>The novel chat's questions and answers, oldest first.</summary>
    public async Task<IReadOnlyList<(string Question, string Answer)>> NovelExchangesAsync(string novelId)
    {
        if (SessionForNovel(novelId) is not { } s) return [];
        if (ReferenceEquals(CurrentSession, s)) return PairExchanges(Messages.Select(m => (m.Role, m.Content)).ToList());
        if (s.Messages.Count == 0 && s.MessageCount > 0)
            await Task.Run(() => _sessions.LoadMessagesAsync(s));
        return PairExchanges(s.Messages.Select(m => (m.Role, m.Content)).ToList());
    }

    internal static IReadOnlyList<(string Question, string Answer)> PairExchanges(IEnumerable<(string Role, string Content)> messages)
    {
        var pairs = new List<(string, string)>();
        string? question = null;
        foreach (var (role, content) in messages)
        {
            if (role == "user") question = content;
            else if (role == "assistant" && question != null && content.Length > 0) { pairs.Add((question, content)); question = null; }
        }
        return pairs;
    }

    /// <summary>Adds a question asked in the novel reader, and Hoshi's answer, to the novel's chat.</summary>
    public async Task RecordNovelExchangeAsync(NovelText novel, string question, string answer)
    {
        var s = GetOrCreateNovelSession(novel);
        if (ReferenceEquals(CurrentSession, s))
        {
            AddUserMessage(question);
            AddAssistantMessage(answer);
            _ollama.ResetHistory(Pikura.Core.Services.Hoshi.HoshiContextBudget.Select(
                Messages.Select(m => (m.Role, m.Content))), null);
            return;
        }
        if (s.Messages.Count == 0 && s.MessageCount > 0)
            await Task.Run(() => _sessions.LoadMessagesAsync(s));
        s.Messages.Add(new PersistedMessage { Role = "user", Content = question });
        s.Messages.Add(new PersistedMessage { Role = "assistant", Content = answer });
        await _sessions.SaveAsync(s);
        _sessions.Touch(s);
    }

    /// <summary>Novel chat quick actions: "story", "characters" or "themes".</summary>
    [RelayCommand]
    private async Task AskNovelAsync(string topic)
    {
        if (!IsNovelChat || IsThinking) return;
        InputText = Pikura.Avalonia.Localization.LocalizationService.Instance[topic switch
        {
            "story" => "Hoshi_Prompt_NovelStory",
            "characters" => "Hoshi_Prompt_NovelCharacters",
            _ => "Hoshi_Prompt_NovelThemes",
        }];
        await SendAsync();
    }

    /// <summary>Cloud models have large context windows, so they read the whole episode.</summary>
    internal const int CloudWholeTextMax = 150_000;

    private async Task<NovelText?> GetNovelAsync(string novelId, CancellationToken ct)
    {
        if (_novels.TryGetValue(novelId, out var cached)) return cached;
        var novel = await _pixiv.GetNovelTextAsync(novelId, ct);
        if (novel is { Content.Length: > 0 }) _novels[novelId] = novel;
        return novel;
    }

    /// <summary>Explicit open: create or reuse the artwork's chat. Only called when the user
    /// opens Hoshi (toggle button, start-chat, or a send/quick action) — never on navigation.</summary>
    public HoshiSession? StartArtworkChat(ArtworkCardViewModel card)
    {
        CurrentCard = card;
        if (!IsEnabled) return null;
        var existing = SessionForArtwork(card.Id);
        if (existing != null) { LoadSession(existing); return existing; }
        return SwitchToArtworkSessionCore(card);
    }
    private HoshiSession? SwitchToArtworkSessionCore(ArtworkCardViewModel card)
    {
        // If the active session is still "blank" (freshly started via "+ New" — no artwork
        // attached and no messages yet), attach THIS artwork to it instead of switching to a
        // different per-artwork session. This lets the user click "+ New" then click an image
        // to start a session for that image, rather than always auto-creating one per artwork.
        if (CurrentSession is { PixivArtworkId: null or "" } pinned && Messages.Count == 0)
        {
            pinned.PixivArtworkId = card.Id;
            pinned.ImageSource = ImageSourceFor(card);
            if (!_sessionAutoNamed || IsDefaultChatTitle(pinned.Title))
            {
                pinned.Title = card.Title;
                _sessionAutoNamed = true;
            }
            _ = _sessions.SaveAsync(pinned);
            return pinned;
        }
        // Save the current session before switching
        if (CurrentSession is { } prev)
        {
            prev.Messages = Messages.Select(ToPersistedMessage).ToList();
            _ = _sessions.SaveAsync(prev);
        }
        // Find an existing session for this artwork
        var existing = _sessions.Sessions.FirstOrDefault(s => s.PixivArtworkId == card.Id);
        if (existing != null)
        {
            LoadSession(existing);
            return existing;
        }
        else
        {
            // Create a fresh session pre-loaded with the artwork ID and title
            var s = _sessions.CreateNew(card.Title);
            s.PixivArtworkId = card.Id;
            s.ImageSource = ImageSourceFor(card);
            _suppressSave = true;
            try
            {
                CurrentSession = s;
                _sessionAutoNamed = true; // title already set
                Messages.Clear();
                _ollama.ClearHistory();
            }
            finally { _suppressSave = false; }
            _ = _sessions.SaveAsync(s);
            return s;
        }
    }
    /// <summary>
    /// Persists image bytes directly to <paramref name="session"/>, even if the user has
    /// since switched to a different artwork before the fetch that produced these bytes
    /// completed. Without this, a late-arriving image fetch would otherwise be dropped
    /// (session never gets an image) or — worse — get written into whatever session
    /// happens to be "current" by the time the fetch resolves, corrupting an unrelated
    /// session's image. Also updates the live <see cref="CurrentImageBytes"/> when
    /// <paramref name="session"/> is still the active one, so the viewer stays in sync.
    /// </summary>
    public void SetSessionImageBytes(HoshiSession session, byte[] bytes)
    {
        if (session.PixivArtworkId != null && CurrentCard != null && session.PixivArtworkId != CurrentCard.Id)
            return; // nav-time write aimed at a different artwork's chat — drop it
        session.ImageBytes = bytes;
        _ = _sessions.SaveAsync(session);
        if (ReferenceEquals(CurrentSession, session))
        {
            _currentImageBytes = bytes;
            OnPropertyChanged(nameof(CurrentImageBytes));
            OnPropertyChanged(nameof(HasImage));
        }
    }
    /// <summary>Switches to an existing session: loads its image + messages lazily, then seeds model context.</summary>
    public void LoadSession(HoshiSession session) => _sessionLoad = LoadSessionAsync(session);
    private int _loadGen;
    private async Task LoadSessionAsync(HoshiSession session)
    {
        var gen = ++_loadGen;
        // Messages + image load off the UI thread (headers only until now).
        if (session.Messages.Count == 0 && session.MessageCount > 0)
            await Task.Run(() => _sessions.LoadMessagesAsync(session));
        if (gen != _loadGen) return; // a newer load superseded this one
        if (session.ImageBytes == null && session.ImageSha != null)
            session.ImageBytes = await Task.Run(() => _sessions.LoadImageAsync(session.ImageSha));
        if (gen != _loadGen) return;
        // Message thumbnails resolve from the bounded LRU at display size.
        _suppressSave = true;
        try
        {
            foreach (var o in FlattenedSessions.OfType<HoshiSession>()) o.IsCurrent = false;
            session.IsCurrent = true;
            CurrentSession = session;
            _sessionAutoNamed = session.Messages.Count > 0 || !IsDefaultChatTitle(session.Title);
            Messages.Clear();
            foreach (var m in session.Messages)
            {
                var am = ToAiChatMessage(m);
                if (m.ImageSha != null)
                    am.CachedImage = await _sessions.GetThumbnailAsync(m.ImageSha);
                Messages.Add(am);
            }
            var live = session.PixivArtworkId != null && session.PixivArtworkId == CurrentCard?.Id
                ? _currentImageBytes : null;
            CurrentImageBytes = session.ImageBytes ?? (live is { Length: > 0 } ? live : null);
            if (session.ImageBytes == null && live is { Length: > 0 })
                session.ImageBytes = live; // next real save persists it
            _lastTaggerTags = null;
            // Seed model context from persisted turns (budgeted, newest first).
            var turns = Pikura.Core.Services.Hoshi.HoshiContextBudget.Select(
                session.Messages.Select(m => (m.Role, m.Content)));
            byte[]? firstImg = await _ollama.SupportsVisionAsync() ? session.ImageBytes : null;
            _ollama.ResetHistory(turns, firstImg);
        }
        finally { _suppressSave = false; }
    }
    private static PersistedMessage ToPersistedMessage(AiChatMessage msg)
    {
        var pm = new PersistedMessage
        {
            Role = msg.Role,
            Content = msg.Content,
            ArtworkId = msg.ArtworkId,
            ArtistId = msg.ArtistId
        };
        if (msg.ImageBytes is { Length: > 0 } bytes)
            pm.ImageBase64 = Convert.ToBase64String(bytes);
        return pm;
    }
    private static AiChatMessage ToAiChatMessage(PersistedMessage m)
    {
        try
        {
            return new AiChatMessage
            {
                Role = m.Role,
                Content = m.Content,
                ArtworkId = m.ArtworkId,
                ArtistId = m.ArtistId,
                ImageBytes = string.IsNullOrEmpty(m.ImageBase64) ? null : Convert.FromBase64String(m.ImageBase64)
            };
        }
        catch
        {
            // corrupt base64 — return message without image
            return new AiChatMessage { Role = m.Role, Content = m.Content, ArtworkId = m.ArtworkId, ArtistId = m.ArtistId };
        }
    }
    private void PersistCurrentSession()
    {
        if (CurrentSession is not { } s) return;
        s.Messages = Messages.Select(ToPersistedMessage).ToList();
        _ = _sessions.SaveAsync(s);
    }
    /// <summary>Explicitly saves the current session state.</summary>
    public async Task SaveCurrentSessionAsync()
    {
        if (CurrentSession is { } s)
        {
            s.Messages = Messages.Select(ToPersistedMessage).ToList();
            await _sessions.SaveAsync(s);
        }
    }
    /// <summary>Called when the Hoshi view is being unloaded/navigated away from.</summary>
    public async Task OnViewUnloadingAsync()
    {
        // Save the current session to prevent data loss
        await SaveCurrentSessionAsync();
    }
    /// <summary>Cancels any in-flight AI generation request.</summary>
    public void CancelPending()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }
    /// <summary>Abort the in-flight generation — only one query runs at a time, so
    /// this works from any chat.</summary>
    [RelayCommand]
    public void Stop()
    {
        if (!IsGenerating) return;
        _stopRequested = true;
        CancelPending();
        StatusText = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Stopped"];
    }
    /// <summary>Viewer-artwork context image: shows immediately but only lands in the
    /// open chat when that chat doesn't already have its own image (first attach).</summary>
    private void SetContextImage(byte[] bytes)
    {
        // A chat that already has its own image keeps showing (and asking about) it —
        // browsing other artworks must not swap the displayed image either.
        if (CurrentSession is { } own && (own.ImageBytes != null || own.ImageSha != null)) return;
        CurrentImageBytes = bytes;
        if (CurrentSession is { } s)
        {
            s.ImageBytes = bytes;
            _ = _sessions.SaveAsync(s);
        }
    }
    /// <summary>Updates the current session's image and persists.</summary>
    public void SetSessionImage(byte[]? bytes, string? source = null, string? pixivArtworkId = null)
    {
        _lastTaggerTags = null;
        CurrentImageBytes = bytes;
        if (CurrentSession is { } s)
        {
            s.ImageBytes = bytes;
            s.ImageSource = source;
            if (pixivArtworkId != null) s.PixivArtworkId = pixivArtworkId;
            _ = _sessions.SaveAsync(s);
        }
    }
    /// <summary>Renames the current session and persists.</summary>
    public void RenameCurrentSession(string newTitle)
    {
        if (CurrentSession is not { } s) return;
        s.Title = string.IsNullOrWhiteSpace(newTitle) ? Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Untitled"] : newTitle.Trim();
        _ = _sessions.SaveAsync(s);
    }
    /// <summary>Deletes a session. If it was the current one, clears the view.</summary>
    public async Task DeleteSessionAsync(HoshiSession session)
    {
        var wasCurrent = CurrentSession?.Id == session.Id;
        await _sessions.DeleteAsync(session.Id);
        if (wasCurrent)
        {
            CurrentSession = null;
            Messages.Clear();
            CurrentImageBytes = null;
            _ollama.ClearHistory();
        }
    }
    /// <summary>Duplicates a session (preserves image + messages) and switches to the copy.</summary>
    public HoshiSession DuplicateSession(HoshiSession source)
    {
        var copy = _sessions.Duplicate(source);
        LoadSession(copy);
        return copy;
    }
    /// <summary>Deletes all sessions and clears the view.</summary>
    public async Task DeleteAllSessionsAsync()
    {
        var sessionIds = _sessions.Sessions.Select(s => s.Id).ToList();
        foreach (var id in sessionIds)
        {
            await _sessions.DeleteAsync(id);
        }
        CurrentSession = null;
        Messages.Clear();
        CurrentImageBytes = null;
        _ollama.ClearHistory();
    }
    // ── Toggle enable/disable ────────────────────────────────────────────────
    [RelayCommand]
    public Task ToggleEnabledAsync() => ToggleEnabledAsync(null);
    public async Task ToggleEnabledAsync(IProgress<string>? externalProgress)
    {
        if (IsEnabled)
        {
            Disable();
        }
        else
        {
            // If Ollama isn't installed, ask first — never install unprompted (#23).
            if (!_ollama.IsCloud && !await _ollama.IsOllamaAvailableAsync())
            {
                var install = false;
                if (OperatingSystem.IsWindows())
                {
                    var loc = Localization.LocalizationService.Instance;
                    install = await _dialogs.ShowConfirmationAsync(
                        loc["Hoshi_InstallOllamaTitle"], loc["Hoshi_InstallOllamaPrompt"])
                        && await _ollama.InstallOllamaAsync(CancellationToken.None);
                }
                if (!install)
                {
                    SetModelBusy(false);
                    _settings.Update(s => s.HoshiEnabled = false);
                    SyncOllamaState();
                    StatusText = Localization.LocalizationService.Instance["Hoshi_OllamaNotInstalled"];
                    return;
                }
            }
            IsEnabled    = true;
            SetModelBusy(true);
            StatusText   = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Starting"];
            var progress = new Progress<string>(msg =>
                Dispatcher.UIThread.Post(() => { StatusText = msg; externalProgress?.Report(msg); }));
            _enableCts?.Cancel();
            _enableCts = new CancellationTokenSource();
            await _ollama.EnableAsync(progress, _enableCts.Token);
            SetModelBusy(false);
            SyncOllamaState();
            if (_ollama.IsReady)
            {
                IsPanelOpen = true;
                AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_HoshiReadyICanDescribeImages"]);
                
                // Save enabled state to settings
                _settings.Update(s => s.HoshiEnabled = true);
            }
        }
    }
    public static readonly string[] Backends = ["local", "claude", "openai", "gemini"];

    /// <summary>Where Hoshi chats: this PC (Ollama) or a cloud model. Shared by Settings and the Hoshi tab.</summary>
    public int BackendIndex
    {
        get => Math.Max(0, Array.IndexOf(Backends, _ollama.Backend));
        set => _ = SetBackendAsync(Backends[Math.Clamp(value, 0, Backends.Length - 1)]);
    }

    public string ActiveModelName => _ollama.ModelName;

    /// <summary>Saves the backend and, if Hoshi is on, restarts it on the new one.</summary>
    public async Task SetBackendAsync(string backend)
    {
        if (backend == _ollama.Backend) return;
        _settings.Update(s => s.HoshiBackend = backend);
        OnPropertyChanged(nameof(BackendIndex));
        OnPropertyChanged(nameof(ActiveModelName));
        if (!IsEnabled) return;
        Disable();
        await ToggleEnabledAsync();
    }

    public void Disable()
    {
        _ollama.Disable();
        IsEnabled    = false;
        IsModelReady = false;
        IsPanelOpen  = false;
        
        // Save disabled state to settings
        _settings.Update(s => s.HoshiEnabled = false);
    }
    // ── Open/close panel without toggling enable ─────────────────────────────
    [RelayCommand]
    public void TogglePanel() => IsPanelOpen = IsEnabled && !IsPanelOpen;
    // ── Similar Art / Similar Artists quick actions ──────────────────────────
    // These are wired directly from the Hoshi toolbar buttons rather than routed through
    // ── Artwork facts (pixiv metadata) for the system prompt ─────────────────
    private readonly Dictionary<string, Pikura.Core.Services.Hoshi.ArtworkFacts> _factsCache = new();
    /// <summary>Fetches + caches pixiv details for one artwork id; null on any failure.</summary>
    private async Task<Pikura.Core.Services.Hoshi.ArtworkFacts?> GetFactsAsync(string artworkId, CancellationToken ct)
    {
        if (_factsCache.TryGetValue(artworkId, out var cached)) return cached;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var b = await _pixiv.GetArtworkDetailAsync(artworkId, timeout.Token);
            if (b == null) return null;
            var facts = MapFacts(b);
            _factsCache[artworkId] = facts;
            return facts;
        }
        catch { return null; } // omit the facts block silently
    }
    private static Pikura.Core.Services.Hoshi.ArtworkFacts MapFacts(Pikura.Core.Models.ArtworkDetailBody b)
    {
        DateTimeOffset? created = null;
        if (DateTimeOffset.TryParse(b.CreateDate ?? b.UploadDate, out var dt)) created = dt;
        var tags = b.Tags?.Tags?
            .Where(t => t.Tag != null)
            .Select(t => (t.Tag!, (string?)null))
            .ToList();
        return new Pikura.Core.Services.Hoshi.ArtworkFacts(
            Title: b.IllustTitle,
            ArtworkId: b.IllustId,
            UserName: b.UserName,
            UserId: b.UserId,
            CreateDate: created,
            Tags: tags,
            ViewCount: b.ViewCount,
            LikeCount: b.LikeCount,
            BookmarkCount: b.BookmarkCount,
            PageCount: b.PageCount > 0 ? b.PageCount : null,
            XRestrict: b.XRestrict,
            AiType: b.AiType is 1 or 2 ? b.AiType : null,
            Caption: b.IllustComment);
    }
    /// <summary>Tags detected by the last local-tagger run on the current image.</summary>
    private List<string>? _lastTaggerTags;
    // ── Tools for tool-capable models (spec §2) ──────────────────────────────
    private List<OllamaService.HoshiTool> BuildHoshiTools(CancellationToken ct)
    {
        string? CurId() => CurrentCard?.Id ?? CurrentSession?.PixivArtworkId;
        string? Arg(IReadOnlyDictionary<string, string?> a, string k)
            => a.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        async Task<string> NeedCurrent(Func<string, Task<string>> f)
            => CurId() is { } id ? await f(id) : "Error: no current artwork.";
        // Tool bodies mutate UI state (CurrentCard, Messages, viewer) — run on the UI thread.
        Func<Func<IReadOnlyDictionary<string, string?>, CancellationToken, Task<string>>,
             Func<IReadOnlyDictionary<string, string?>, CancellationToken, Task<string>>> OnUi
            = f => (a, c) => Dispatcher.UIThread.InvokeAsync(() => f(a, c));
        async Task<string?> CurArtistId(CancellationToken c)
            => CurrentCard?.UserId
               ?? (CurId() is { } aid ? (await GetFactsAsync(aid, c))?.UserId : null);
        var raw = new List<OllamaService.HoshiTool>
        {
            new OllamaService.HoshiTool { Name = "get_artwork_info", RequiredParams = ["artwork_id"],
                Description = "Look up pixiv details (title, artist, upload date, tags, stats) for a specific artwork ID.",
                Parameters = new() { ["artwork_id"] = "pixiv artwork ID" },
                InvokeAsync = async (a, c) =>
                {
                    var id = Arg(a, "artwork_id");
                    if (id == null) return "Error: artwork_id required.";
                    var facts = await GetFactsAsync(id, c);
                    return facts == null
                        ? $"Error: could not fetch artwork {id}."
                        : Pikura.Core.Services.Hoshi.HoshiPrompt.FormatFacts(facts, DateTimeOffset.Now);
                } },
            new OllamaService.HoshiTool { Name = "search_pixiv", RequiredParams = ["query"],
                Description = "Search pixiv for artworks matching keywords or tags and show the results in the chat.",
                Parameters = new() { ["query"] = "search keywords or tags" },
                InvokeAsync = async (a, c) =>
                {
                    var q = Arg(a, "query");
                    if (q == null) return "Error: query required.";
                    var r = await _pixiv.SearchArtworksAsync(q, ct: c);
                    var works = r?.IllustManga.Data?.Take(6).ToList();
                    if (works == null || works.Count == 0) return "No results found.";
                    await PostWorksAsync(works);
                    return $"Showed {works.Count} search results in the chat.";
                } },
            new OllamaService.HoshiTool { Name = "find_similar_artworks",
                Description = "Show artworks similar to the current artwork in the chat.",
                InvokeAsync = async (_, c) =>
                    await NeedCurrent(async _ => { await RunRelatedFetchAsync(false); return "Showed similar artworks in the chat."; }) },
            new OllamaService.HoshiTool { Name = "find_similar_artists",
                Description = "Show artists similar to the current artwork's artist in the chat.",
                InvokeAsync = async (_, c) =>
                    await NeedCurrent(async _ => { await RunRelatedFetchAsync(true); return "Showed similar artists in the chat."; }) },
            new OllamaService.HoshiTool { Name = "show_artwork", RequiredParams = ["artwork_id"],
                Description = "Fetch an artwork by its pixiv ID and show it in the chat, making it the current artwork.",
                Parameters = new() { ["artwork_id"] = "pixiv artwork ID" },
                InvokeAsync = async (a, c) =>
                {
                    var id = Arg(a, "artwork_id");
                    var card = id == null ? null : await FetchArtworkByIdAsync(id, c);
                    if (card == null) return "Error: artwork not found.";
                    CurrentCard = card;
                    var bytes = string.IsNullOrEmpty(card.ThumbnailUrl) ? null : await _imageLoader.FetchBytesAsync(card.ThumbnailUrl);
                    if (bytes != null) SetSessionImageBytes(CurrentSession!, bytes);
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_Found", card.Title, card.UserName));
                    return $"Showed '{card.Title}' (ID {card.Id}).";
                } },
            new OllamaService.HoshiTool { Name = "open_in_viewer",
                Description = "Open an artwork in Pikura's viewer. Defaults to the current artwork.",
                Parameters = new() { ["artwork_id"] = "pixiv artwork ID (optional — defaults to current)" },
                InvokeAsync = async (a, c) =>
                {
                    var id = Arg(a, "artwork_id") ?? CurId();
                    if (id == null) return "Error: no current artwork.";
                    await OpenArtworkInViewerAsync(id);
                    return $"Opened artwork {id} in the viewer.";
                } },
            new OllamaService.HoshiTool { Name = "open_artist_gallery",
                Description = "Open an artist's gallery in Pikura. Defaults to the current artwork's artist.",
                Parameters = new() { ["artist_id"] = "pixiv user ID (optional — defaults to current artist)" },
                InvokeAsync = async (a, c) =>
                {
                    var id = Arg(a, "artist_id") ?? await CurArtistId(c);
                    if (id == null) return "Error: no artist in context.";
                    await GoToArtistGalleryAsync(id);
                    return $"Opened artist {id}'s gallery.";
                } },
            new OllamaService.HoshiTool { Name = "more_by_artist",
                Description = "Show a random artwork by an artist in the chat. Defaults to the current artwork's artist.",
                Parameters = new() { ["artist_id"] = "pixiv user ID or name (optional)" },
                InvokeAsync = async (a, c) =>
                {
                    var id = Arg(a, "artist_id") ?? await CurArtistId(c);
                    if (id == null) return "Error: no artist in context.";
                    var card = await FetchRandomByArtistAsync(id, useRecent: false);
                    if (card == null) return "Error: no works found for that artist.";
                    await PostWorksAsync([card.Artwork]);
                    return $"Showed '{card.Title}' by {card.UserName}.";
                } },
            new OllamaService.HoshiTool { Name = "download_artwork",
                Description = "Download an artwork to the user's download folder. Only call this when the user explicitly asks to download. Defaults to the current artwork.",
                Parameters = new() { ["artwork_id"] = "pixiv artwork ID (optional — defaults to current)" },
                InvokeAsync = async (a, c) =>
                {
                    var id = Arg(a, "artwork_id");
                    var card = id != null ? await FetchArtworkByIdAsync(id, c)
                                          : await ResolveContextArtworkAsync(c);
                    if (card == null) return "Error: no current artwork.";
                    await DownloadArtworkWithJobAsync(card, c);
                    return $"Downloaded '{card.Title}' (ID {card.Id}).";
                } },
            new OllamaService.HoshiTool { Name = "add_favorite",
                Description = "Add the current artwork to the user's local favorites. Only call this when the user explicitly asks.",
                InvokeAsync = (a, c) =>
                {
                    if (CurrentCard == null) return Task.FromResult("Error: no current artwork.");
                    if (_favorites.IsFavorite(CurrentCard.Id))
                        return Task.FromResult($"{CurrentCard.Title} is already in your local favorites.");
                    _favorites.Add(CurrentCard.Artwork);
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FavAdded", CurrentCard.Title));
                    return Task.FromResult($"Added '{CurrentCard.Title}' to favorites.");
                } },
            new OllamaService.HoshiTool { Name = "remove_favorite",
                Description = "Remove the current artwork from the user's local favorites. Only call this when the user explicitly asks.",
                InvokeAsync = (a, c) =>
                {
                    if (CurrentCard == null) return Task.FromResult("Error: no current artwork.");
                    if (!_favorites.IsFavorite(CurrentCard.Id))
                        return Task.FromResult($"{CurrentCard.Title} is not in your favorites.");
                    _favorites.Remove(CurrentCard.Id);
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FavRemoved", CurrentCard.Title));
                    return Task.FromResult($"Removed '{CurrentCard.Title}' from favorites.");
                } },
            new OllamaService.HoshiTool { Name = "suggest_tags",
                Description = "Suggest descriptive tags for the current image.",
                InvokeAsync = async (a, c) =>
                {
                    if (CurrentImageBytes == null) return "Error: no image attached.";
                    await SuggestTagsAsync();
                    return "Suggested tags for the current image.";
                } },
        };
        // Every tool body mutates UI state — dispatch all of them to the UI thread.
        var wrapped = new List<OllamaService.HoshiTool>(raw.Count);
        foreach (var t in raw)
            wrapped.Add(new OllamaService.HoshiTool
            {
                Name = t.Name, Description = t.Description, Parameters = t.Parameters,
                RequiredParams = t.RequiredParams,
                InvokeAsync = (a, c) => Dispatcher.UIThread.InvokeAsync(() => t.InvokeAsync(a, c)),
            });
        return wrapped;
    }
    /// <summary>Builds the per-request system prompt (spec §1): base + tools line + facts + tagger tags.</summary>
    private async Task<string> BuildPromptAsync(bool toolsEnabled, CancellationToken ct)
    {
        var novelId = NovelIdOf(CurrentSession);
        var id = novelId != null ? null : CurrentCard?.Id ?? CurrentSession?.PixivArtworkId;
        var facts = id == null ? null : await GetFactsAsync(id, ct);
        var appLanguage = Pikura.Avalonia.Localization.LocalizationService.Instance.Culture
            .TwoLetterISOLanguageName switch
        {
            "ja" => "Japanese",
            "zh" => "Chinese (Simplified)",
            "ko" => "Korean",
            _ => (string?)null,
        };
        var prompt = Pikura.Core.Services.Hoshi.HoshiPrompt.BuildSystemPrompt(
            facts, _lastTaggerTags, toolsEnabled, DateTimeOffset.Now, appLanguage);
        if (novelId == null) return prompt;
        NovelText? novel = null;
        try { novel = await GetNovelAsync(novelId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* answer without the text */ }
        if (novel is not { Content.Length: > 0 }) return prompt;
        // Chat history shares the 8K window, so only short episodes go in whole.
        var source = await NovelHoshiContext.GetSourceAsync(novel, _ollama, _ollama.IsCloud ? CloudWholeTextMax : 3000,
            (i, n) => Dispatcher.UIThread.Post(() =>
                StatusText = Pikura.Avalonia.Localization.LocalizationService.F("Novel_HoshiReadingPart", i, n)), ct);
        return prompt + "\n\nThe user is asking about this pixiv novel episode. Answer from its text below; " +
               "if the text doesn't say, say so instead of guessing.\n" + NovelHoshiContext.Header(novel) + "\n" + source;
    }
    // SendAsync's free-text intent parser (TryHandleIntentAsync). That parser matches on
    // loose keyword co-occurrence (e.g. "artist" + "similar" anywhere in the message), so
    // the "Similar Art" prompt — which mentions "artists" only as an aside ("titles or
    // artists if you can") — was misclassified as a "Similar Artists" request. Calling the
    // underlying fetch directly avoids that ambiguity entirely.
    [RelayCommand]
    public async Task FindSimilarArtworksAsync()
    {
        await EnsureSessionForContextAsync();
        if (IsThinking) return;
        AddUserMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Msg_SimilarArtworks"]);
        await RunRelatedFetchAsync(wantArtists: false);
    }
    [RelayCommand]
    public async Task FindSimilarArtistsAsync()
    {
        await EnsureSessionForContextAsync();
        if (IsThinking) return;
        AddUserMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Msg_SimilarArtists"]);
        await RunRelatedFetchAsync(wantArtists: true);
    }
    private async Task RunRelatedFetchAsync(bool wantArtists)
    {
        var seedId = CurrentCard?.Id ?? CurrentSession?.PixivArtworkId;
        if (string.IsNullOrEmpty(seedId))
        {
            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance[wantArtists ? "Hoshi_Note_OpenArtworkSimilarArtists" : "Hoshi_Note_OpenArtworkSimilarArtworks"]);
            return;
        }
        // A new seed image means "start over" — clear what we've already shown so the
        // exclusion logic below doesn't bleed between unrelated artworks.
        if (seedId != _lastSimilarSeedId)
        {
            _lastSimilarSeedId = seedId;
            _shownSimilarWorkIds.Clear();
            _shownSimilarArtistIds.Clear();
        }
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetModelBusy(true);
        try
        {
            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance[wantArtists ? "Hoshi_Note_FindingArtists" : "Hoshi_Note_FindingArtworks"]);
            // Pull a larger pool than we'll show (Pixiv caps this endpoint at 180) so repeated
            // clicks have real variety to draw from instead of re-deriving the same top-5 from
            // a tiny 24-item response.
            var related = await _pixiv.GetRelatedWorksAsync(seedId, 90, ct);
            var illusts = related?.Illusts ?? [];
            if (illusts.Count == 0)
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoRelated"]);
                return;
            }
            if (wantArtists)
            {
                var candidates = illusts
                    .Where(i => !string.IsNullOrEmpty(i.UserId) && i.UserId != CurrentCard?.UserId)
                    .GroupBy(i => i.UserId)
                    .Select(g => g.First())
                    .ToList();
                if (candidates.Count == 0)
                {
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoOtherArtists"]);
                    return;
                }
                var artists = PickUnseenAndShuffle(candidates, i => i.UserId!, _shownSimilarArtistIds, 5);
                await PostArtistsAsync(artists, ct);
            }
            else
            {
                var candidates = illusts.Where(i => !string.IsNullOrEmpty(i.Id)).ToList();
                var picked = PickUnseenAndShuffle(candidates, i => i.Id!, _shownSimilarWorkIds, 5);
                var works = picked.Select(i => i.ToArtworkPreview()).ToList();
                await PostWorksAsync(works);
            }
        }
        catch (OperationCanceledException) { /* cancelled by a newer request */ }
        catch (Exception ex)
        {
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FetchRelatedFailed", ex.Message));
        }
        finally
        {
            SetModelBusy(false);
        }
    }
    /// <summary>
    /// Randomly picks up to <paramref name="count"/> items from <paramref name="candidates"/>,
    /// preferring ones not already recorded in <paramref name="seen"/> so repeated calls (e.g.
    /// mashing the "Similar Art"/"Similar Artists" button) surface new results instead of the
    /// same top-N every time. Once every candidate has been shown at least once, <paramref
    /// name="seen"/> is reset so the pool becomes fully eligible again rather than going stale.
    /// </summary>
    private static List<T> PickUnseenAndShuffle<T>(
        List<T> candidates, Func<T, string> idSelector, HashSet<string> seen, int count)
    {
        var unseen = candidates.Where(c => !seen.Contains(idSelector(c))).ToList();
        if (unseen.Count == 0)
        {
            seen.Clear();
            unseen = candidates;
        }
        var picked = unseen.OrderBy(_ => Random.Shared.Next()).Take(count).ToList();
        // If there weren't enough fresh items to fill the batch, top up with already-seen ones
        // (still shuffled) rather than showing fewer results than requested.
        if (picked.Count < count)
        {
            var pickedIds = picked.Select(idSelector).ToHashSet();
            var extra = candidates
                .Where(c => !pickedIds.Contains(idSelector(c)))
                .OrderBy(_ => Random.Shared.Next())
                .Take(count - picked.Count);
            picked.AddRange(extra);
        }
        foreach (var p in picked) seen.Add(idSelector(p));
        return picked;
    }
    // ── Send message ─────────────────────────────────────────────────────────
    private string? _lastPrompt;
    [ObservableProperty] private bool _hasFailedPrompt;

    [RelayCommand]
    private async Task RetryLastAsync()
    {
        if (_lastPrompt is not { Length: > 0 } prompt || IsThinking) return;
        HasFailedPrompt = false;
        InputText = prompt;
        await SendAsync();
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    public async Task SendAsync()
    {
        if (IsThinking) return; // ignore re-entrant calls (e.g. double-clicking a quick-action button)
        if (_thinkingSessionId != null && _thinkingSessionId != CurrentSession?.Id)
        {
            StatusText = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_BusyOtherChat"];
            return;
        }
        var text = InputText.Trim();
        if (string.IsNullOrEmpty(text)) return;
        InputText = string.Empty;
        _lastPrompt = text;
        HasFailedPrompt = false;
        await EnsureSessionForContextAsync();
        if (CurrentSession is { Archived: true } archivedSession)
            _ = _sessions.SetSessionArchivedAsync(archivedSession, false);
        AddUserMessage(text);
        // Auto-create a session on first message if none exists (e.g. inline viewer)
        if (CurrentSession == null)
        {
            var s = _sessions.CreateNew();
            if (CurrentCard != null)
            {
                s.PixivArtworkId = CurrentCard.Id;
                if (CurrentImageBytes is { Length: > 0 } img)
                {
                    s.ImageBytes = img;
                    s.ImageSource = ImageSourceFor(CurrentCard);
                }
            }
            CurrentSession = s;
            _sessionAutoNamed = false;
        }
        // Auto-name the session from the first user message
        if (CurrentSession is { } sess && !_sessionAutoNamed)
        {
            _sessionAutoNamed = true;
            var autoTitle = CurrentCard != null
                ? CurrentCard.Title
                : (text.Length > 40 ? text[..40].TrimEnd() + "…" : text);
            if (!string.IsNullOrWhiteSpace(autoTitle) && IsDefaultChatTitle(sess.Title))
                RenameCurrentSession(autoTitle);
        }
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var origin = CurrentSession;         // remember which chat this send belongs to
        _thinkingSessionId = origin?.Id;
        OnPropertyChanged(nameof(IsGenerating));
        AiChatMessage? assistantMsg = null;   // hoisted so  can persist it to origin
        OnPropertyChanged(nameof(IsThinking));
        try
        {
            // Attach image when explicitly requested OR when an image is attached and
            // the message sounds like it's about the image (avoids sending it for every chat msg).
            var hasImage = CurrentImageBytes?.Length > 0;
            var lowerText = text.ToLowerInvariant();
            var looksImageRelated = hasImage && (
                lowerText.Contains("image") || lowerText.Contains("picture") ||
                lowerText.Contains("photo") || lowerText.Contains("artwork") ||
                lowerText.Contains("artist") || lowerText.Contains("art") ||
                lowerText.Contains("draw") || lowerText.Contains("paint") ||
                lowerText.Contains("character") || lowerText.Contains("style") ||
                lowerText.Contains("tag") || lowerText.Contains("this") ||
                lowerText.Contains("her") || lowerText.Contains("him") ||
                lowerText.Contains("they") || lowerText.Contains("it") ||
                lowerText.Contains("show") || lowerText.Contains("look") ||
                lowerText.Contains("see") || lowerText.Contains("what") ||
                lowerText.Contains("who") || lowerText.Contains("how") ||
                lowerText.Contains("color") || lowerText.Contains("colour") ||
                lowerText.Contains("nsfw") || lowerText.Contains("r-18") ||
                lowerText.Contains("background") || lowerText.Contains("scene") ||
                lowerText.Contains("text") || lowerText.Contains("japanese") ||
                Messages.Count <= 4  // always include for early messages in a session
            );
            // A novel chat's image is just its cover; only send it when explicitly asked.
            var useImage = (_nextSendWithImage || (looksImageRelated && NovelIdOf(CurrentSession) == null)) && hasImage;
            _nextSendWithImage = false;
            // Tool-capable models get the tool list instead of the keyword intents.
            // Keyword intents run first for EVERY model — small models sometimes narrate
            // fake results instead of emitting tool calls, so intents stay the reliable path.
            if (await TryHandleIntentAsync(text, ct))
            {
                _thinkingSessionId = null;
            OnPropertyChanged(nameof(IsGenerating));
                OnPropertyChanged(nameof(IsThinking));
            OnPropertyChanged(nameof(IsGenerating));
                return;
            }
            var toolsEnabled = await _ollama.SupportsToolsAsync(useImage, ct);
            var tools = toolsEnabled ? BuildHoshiTools(ct) : null;
            var systemPrompt = await BuildPromptAsync(toolsEnabled, ct);
            // Stream response — add bubble only after first token arrives
            var stream = _ollama.SendAsync(text, useImage ? CurrentImageBytes : null, systemPrompt, tools, ct: ct);
            // Coalesce rapid token arrivals instead of round-tripping to the UI thread (and
            // re-triggering LinkTextBlock's markdown/link rebuild) on every single token — a
            // fast local model can emit dozens of tokens/sec, and dispatching each one
            // individually was a real source of UI stutter during long streamed responses
            // (e.g. Describe), which read as the app "almost crashing". Flushing at most every
            // ~40ms keeps the response feeling live while cutting UI work by an order of
            // magnitude for fast streams.
            var pending = new System.Text.StringBuilder();
            var lastFlush = System.Diagnostics.Stopwatch.StartNew();
            const int flushIntervalMs = 40;
            async Task FlushAsync(bool force = false)
            {
                if (pending.Length == 0) return;
                if (!force && lastFlush.ElapsedMilliseconds < flushIntervalMs) return;
                var toAppend = pending.ToString();
                pending.Clear();
                lastFlush.Restart();
                if (assistantMsg == null)
                    assistantMsg = new AiChatMessage { Role = "assistant", Content = "" };
                assistantMsg.Content += toAppend;
                if (CurrentSession == origin)
                {
                    var captured = assistantMsg!;
                    if (!Messages.Contains(captured))
                    {
                        if (Dispatcher.UIThread.CheckAccess()) Messages.Add(captured);
                        else await Dispatcher.UIThread.InvokeAsync(() => Messages.Add(captured));
                    }
                    else if (Dispatcher.UIThread.CheckAccess())
                    { /* content already updated on the shared object */ }
                }
            }
            await foreach (var chunk in stream.WithCancellation(ct))
            {
                if (ct.IsCancellationRequested) break;
                pending.Append(chunk);
                await FlushAsync();
            }
            await FlushAsync(force: true);
            // If model returned nothing, show a fallback
            if (assistantMsg == null && !ct.IsCancellationRequested && CurrentSession == origin)
                AddAssistantMessage("…");
        }
        catch (OperationCanceledException)
        {
            if (_stopRequested)
            {
                if (assistantMsg != null) assistantMsg.Content += "\n\n_(stopped)_";
                else if (CurrentSession == origin)
                    AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Stopped"]);
            }
        }
        catch (Exception ex)
        {
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_Error", ex.Message));
            HasFailedPrompt = true;
        }
        finally
        {
            _thinkingSessionId = null;
            OnPropertyChanged(nameof(IsGenerating));
            OnPropertyChanged(nameof(IsThinking));
            OnPropertyChanged(nameof(IsGenerating));
            // Persist into the ORIGIN session even if the user switched chats mid-stream.
            if (CurrentSession == origin)
            {
                await SaveCurrentSessionAsync();
            }
            else if (origin != null && assistantMsg != null)
            {
                origin.Messages.Add(ToPersistedMessage(assistantMsg));
                await _sessions.SaveAsync(origin);
            }
            else if (origin != null)
            {
                await _sessions.SaveAsync(origin);
            }
        }
    }
    private bool CanSend() => IsModelReady && !IsThinking && !string.IsNullOrWhiteSpace(InputText);
    /// <summary>Marks the next SendAsync to include the current image bytes (vision query).</summary>
    public void RequestImageSend() => _nextSendWithImage = true;
    // Helper methods for image fetching intents
    private async Task<ArtworkCardViewModel?> FetchArtworkByIdAsync(string id, CancellationToken ct = default)
    {
        if (!ulong.TryParse(id, out var artworkId))
            return null;
        // Use the single-artwork endpoint (/ajax/illust/{id}) — it doesn't require a userId,
        // unlike GetArtworksMetadataAsync which needs one in the URL path and 404s without it.
        var b = await _pixiv.GetArtworkDetailAsync(artworkId.ToString(), ct);
        if (b == null) return null;
        var preview = new ArtworkPreview
        {
            Id = b.IllustId ?? artworkId.ToString(),
            Title = b.IllustTitle ?? artworkId.ToString(),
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
        return new ArtworkCardViewModel(preview);
    }
    /// <summary>
    /// Resolves the artwork that best represents the current chat context.
    /// Prefers the currently viewed card, then the most recent assistant message
    /// that references an artwork, then the session's stored Pixiv artwork ID.
    /// </summary>
    internal async Task<ArtworkCardViewModel?> ResolveContextArtworkAsync(CancellationToken ct = default)
    {
        if (CurrentCard is { } card)
            return card;
        var lastArtworkMsg = Messages.LastOrDefault(m => m.IsAssistant && !string.IsNullOrEmpty(m.ArtworkId));
        if (lastArtworkMsg != null)
        {
            try { return await FetchArtworkByIdAsync(lastArtworkMsg.ArtworkId!, ct); }
            catch { /* fall through */ }
        }
        if (CurrentSession?.PixivArtworkId is { Length: > 0 } sessionId)
        {
            try { return await FetchArtworkByIdAsync(sessionId, ct); }
            catch { /* fall through */ }
        }
        return null;
    }
    private async Task<ArtworkCardViewModel?> FetchRandomByArtistAsync(string artistIdentifier, bool useRecent = false)
    {
        // Try to parse as artist ID first, then search by name
        string? artistId = null;
        if (ulong.TryParse(artistIdentifier, out var parsedId))
        {
            artistId = parsedId.ToString();
        }
        else
        {
            // Search for user by name
            var users = await _pixiv.SearchArtistsAsync(artistIdentifier);
            var first = users?.FirstOrDefault();
            if (first != null)
                artistId = first.UserId;
        }
        if (string.IsNullOrEmpty(artistId))
            return null;
        // Get user's artworks
        var artworksResponse = await _pixiv.GetUserIllustsAsync(artistId, 0, 48, CancellationToken.None);
        var artworks = artworksResponse?.Illusts ?? new List<ArtworkPreview>();
        if (!artworks.Any())
            return null;
        // Pick random or most recent
        var selected = useRecent ? artworks.First() : artworks[new Random().Next(artworks.Count)];
        var card = new ArtworkCardViewModel(selected);
        return card;
    }
    private async Task<ArtworkCardViewModel?> FetchRandomArtworkAsync()
    {
        // Use discovery artworks and pick random
        var discovery = await _pixiv.GetDiscoveryArtworksAsync();
        if (discovery?.Thumbnails?.Illust == null || !discovery.Thumbnails.Illust.Any())
            return null;
        var selected = discovery.Thumbnails.Illust[new Random().Next(discovery.Thumbnails.Illust.Count)];
        
        // Get the artwork ID and fetch full metadata
        if (ulong.TryParse(selected.Id, out var artworkId))
        {
            return await FetchArtworkByIdAsync(artworkId.ToString());
        }
        
        return null;
    }
    // ── Quick action buttons ─────────────────────────────────────────────────
    [RelayCommand]
    public async Task DescribeImageAsync()
    {
        await EnsureSessionForContextAsync();
        if (!await EnsureImageBytesAsync()) return;
        _nextSendWithImage = true;
        InputText = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Prompt_Describe"];
        await SendAsync();
    }
    [RelayCommand]
    public async Task SuggestTagsAsync()
    {
        await EnsureSessionForContextAsync();
        if (!await EnsureImageBytesAsync()) return;
        // Prefer the local ONNX tagger if enabled and installed; it produces much better
        // Danbooru-style tags than a general-purpose LLM.
        if (_settings.Current.HoshiUseAnimeTagger)
        {
            var model = KnownAnimeTaggerModels.GetByKey(_settings.Current.HoshiAnimeTaggerModel)
                ?? KnownAnimeTaggerModels.WdSwinV2TaggerV3;
            if (AnimeTaggerService.IsModelInstalled(model))
            {
                await GenerateTagsWithTaggerAsync(model);
                return;
            }
            StatusText = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_AnimeTaggerModelIsNotInstalled"];
            // Fall through to the LLM fallback so the user still gets some result.
        }
        _nextSendWithImage = true;
        InputText = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Prompt_SuggestTags"];
        await SendAsync();
    }
    private async Task GenerateTagsWithTaggerAsync(TaggerModelInfo model)
    {
        SetModelBusy(true);
        StatusText = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_RunningAnimeTagger"];
        try
        {
            var result = await _tagger.TagImageAsync(
                CurrentImageBytes!,
                model,
                _settings.Current.HoshiAnimeTaggerThreshold,
                _settings.Current.HoshiAnimeTaggerMaxTags);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("**" + Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Tagger_Heading"] + "**");
            sb.AppendLine();
            if (result.Character.Count > 0)
                sb.AppendLine(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Tagger_Character"] + ": " + string.Join(", ", result.Character.Select(t => t.Name)));
            if (result.Copyright.Count > 0)
                sb.AppendLine(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Tagger_Copyright"] + ": " + string.Join(", ", result.Copyright.Select(t => t.Name)));
            if (result.Artist.Count > 0)
                sb.AppendLine(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Tagger_Artist"] + ": " + string.Join(", ", result.Artist.Select(t => t.Name)));
            if (result.General.Count > 0)
                sb.AppendLine(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Tagger_General"] + ": " + string.Join(", ", result.General.Select(t => t.Name)));
            _lastTaggerTags = result.General.Concat(result.Character).Concat(result.Copyright)
                .Concat(result.Artist).Select(t => t.Name).Distinct().Take(30).ToList();
            if (result.Meta.Count > 0)
                sb.AppendLine(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Tagger_Meta"] + ": " + string.Join(", ", result.Meta.Select(t => t.Name)));
            var tagText = sb.ToString().Trim();
            Messages.Add(new AiChatMessage
            {
                Role = "user",
                Content = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Msg_SuggestTags"],
                ImageBytes = CurrentImageBytes
            });
            Messages.Add(new AiChatMessage
            {
                Role = "assistant",
                Content = tagText
            });
            PersistCurrentSession();
        }
        catch (Exception ex)
        {
            // Surface the failure in the chat itself — StatusText alone isn't enough since the
            // finally block below resets it right after, making tagger errors invisible otherwise.
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_TaggerFailed", ex.Message));
        }
        finally
        {
            SetModelBusy(false);
            StatusText = IsModelReady ? Pikura.Avalonia.Localization.LocalizationService.Instance["Editor_Ready"] : Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_HoshiIsOff"];
        }
    }
    /// <summary>
    /// Runs the vision model over every page of a multi-page submission, instead of just the
    /// currently-displayed one. Local vision models (moondream, etc. via Ollama) only accept a
    /// single image per query, so this fetches each page individually and posts one bubble per
    /// page — there's no way to hand the model all pages "at once" the way a person would flip
    /// through them, but this at least covers pages the user hasn't manually navigated to.
    /// </summary>
    [RelayCommand]
    public async Task DescribeAllPagesAsync()
    {
        await EnsureSessionForContextAsync();
        if (IsThinking) return;
        var card = CurrentCard;
        if (card == null)
        {
            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_OpenArtworkPages"]);
            return;
        }
        if (card.PageCount <= 1)
        {
            // Nothing to page through — same as the regular Describe action.
            await DescribeImageAsync();
            return;
        }
        AddUserMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Msg_DescribeAllPages", card.PageCount));
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetModelBusy(true);
        try
        {
            if (!_ollama.IsReady)
            {
                AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_HoshiIsnTReadyYetEnable"]);
                return;
            }
            var pages = await _pixiv.GetArtworkPagesAsync(card.Id, ct);
            if (pages.Count == 0)
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_PagesLoadFailed"]);
                return;
            }
            // Cap how many pages actually go through the vision model — a long manga
            // chapter would otherwise take minutes and flood the chat with results.
            const int maxPages = 10;
            var toDescribe = pages.Take(maxPages).ToList();
            AddAssistantMessage(pages.Count > maxPages
                ? Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Msg_DescribingFirstN", maxPages, pages.Count)
                : Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Msg_DescribingAll", pages.Count));
            for (int i = 0; i < toDescribe.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var page = toDescribe[i];
                var url = page.Urls.Regular ?? page.Urls.Small ?? page.Urls.Original ?? page.Urls.ThumbMini;
                if (string.IsNullOrEmpty(url)) continue;
                byte[]? bytes;
                try { bytes = await _imageLoader.FetchBytesAsync(url, ct); }
                catch { bytes = null; }
                if (bytes is not { Length: > 0 })
                {
                    AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_PageLoadFailed", i + 1));
                    continue;
                }
                var sb = new System.Text.StringBuilder();
                var pagePrompt = await BuildPromptAsync(false, ct);
                await foreach (var chunk in _ollama.SendAsync(
                    Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Prompt_Describe"],
                    bytes, pagePrompt, null, remember: false, ct: ct))
                {
                    sb.Append(chunk);
                }
                var msg = new AiChatMessage
                {
                    Role = "assistant",
                    Content = $"**{Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Msg_PageHeader", i + 1, pages.Count)}**\n{sb}",
                    ImageBytes = bytes
                };
                await Dispatcher.UIThread.InvokeAsync(() => Messages.Add(msg));
            }
            PersistCurrentSession();
        }
        catch (OperationCanceledException)
        {
            if (_stopRequested)
                AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Stopped"]);
            /* otherwise cancelled by a newer request */
        }
        catch (Exception ex)
        {
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_DescribeFailed", ex.Message));
        }
        finally
        {
            SetModelBusy(false);
        }
    }
    [RelayCommand]
    public async Task AskR18Async()
    {
        await EnsureSessionForContextAsync();
        if (!await EnsureImageBytesAsync()) return;
        _nextSendWithImage = true;
        InputText = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Prompt_R18"];
        await SendAsync();
    }
    /// <summary>
    /// Guarantees <see cref="CurrentImageBytes"/> is populated before a vision
    /// query is sent. The inline viewer normally seeds this from the thumbnail
    /// the moment a card is opened; this is the belt-and-suspenders fallback
    /// for: (a) the seed task is still racing the user's button click, or
    /// (b) the standalone Hoshi tab where no card is attached.
    /// Returns false if no image is available — the caller surfaces that as
    /// a friendly status message rather than letting the model hallucinate
    /// "I can't see the image" against a text-only prompt.
    /// </summary>
    private async Task<bool> EnsureImageBytesAsync()
    {
        if (CurrentImageBytes is { Length: > 0 }) return true;
        await _sessionLoad;
        if (CurrentImageBytes is { Length: > 0 }) return true;
        if (CurrentSession is { } sess)
        {
            if (sess.ImageBytes is { Length: > 0 })
            {
                CurrentImageBytes = sess.ImageBytes;
                return true;
            }
            if (sess.ImageSha != null)
            {
                var b = await Task.Run(() => _sessions.LoadImageAsync(sess.ImageSha));
                if (b is { Length: > 0 })
                {
                    sess.ImageBytes = b;
                    CurrentImageBytes = b;
                    return true;
                }
            }
        }
        // No bytes yet but we know which card is open — the Library file on disk, or the pixiv
        // thumbnail (memory-cached when the card was drawn in the grid, so effectively instant).
        if (CurrentCard is { } card && await FetchCardImageAsync(card) is { Length: > 0 } bytes)
        {
            CurrentImageBytes = bytes;
            if (CurrentSession is { } s2 && s2.ImageBytes is not { Length: > 0 } && s2.ImageSha == null)
            {
                s2.ImageBytes = bytes;
                _ = _sessions.SaveAsync(s2);
            }
            return true;
        }
        AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_NoImageAttachedYetWaitFor"]);
        return false;
    }
    [RelayCommand]
    public void ClearChat()
    {
        Messages.Clear();
        _ollama.ClearHistory();
        if (_ollama.IsReady)
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_ChatCleared"]);
    }
    /// <summary>
    /// Downloads an artwork using the DownloadJob pipeline so it appears in History
    /// (Active → Completed/Failed) just like downloads triggered from the artwork viewer.
    /// Reports progress as chat messages instead of failing silently.
    /// </summary>
    public async Task DownloadArtworkWithJobAsync(ArtworkCardViewModel card, CancellationToken ct = default)
    {
        AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_Downloading", card.Title));
        var target = new DownloadTarget
        {
            TargetId     = card.Artwork.Id,
            Name         = card.Artwork.Title,
            ThumbnailUrl = card.Artwork.ThumbnailUrl,
            UserName     = card.Artwork.UserName,
            UserId       = card.Artwork.UserId,
            Type         = TargetType.Artwork,
            Status       = TargetStatus.Running,
        };
        var job = new DownloadJob
        {
            Name      = card.Artwork.Title,
            Type      = DownloadJobType.ImageId,
            Status    = JobStatus.Running,
            StartedAt = DateTime.UtcNow,
            Targets   = [target],
        };
        await _jobRepository.SaveJobAsync(job);
        Console.Error.WriteLine($"[Hoshi] NotifyJobStarted: {job.Id} '{job.Name}'");
        _coordinator.NotifyJobStarted(job);
        await Task.Delay(50); // let HistoryViewModel's UI-thread Post run before download begins
        try
        {
            var paths = await _downloader.DownloadArtworkAsync(card.Artwork, ct: ct);
            target.Status = TargetStatus.Completed;
            target.DownloadedItems = paths.Count;
            job.Status = JobStatus.Completed;
            job.OutputFolder = paths.Count > 0 ? System.IO.Path.GetDirectoryName(paths[0]) : null;
            if (paths.Count == 0)
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_NoFilesDownloaded", card.Title));
            }
            else
            {
                var folder = job.OutputFolder ?? "(unknown)";
                var fileWord = paths.Count == 1 ? "file" : "files";
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_Downloaded", paths.Count, fileWord, card.Title, folder));
            }
        }
        catch (OperationCanceledException)
        {
            target.Status = TargetStatus.Cancelled;
            job.Status = JobStatus.Cancelled;
        }
        catch (Exception ex)
        {
            target.Status = TargetStatus.Failed;
            target.ErrorMessage = ex.Message;
            job.Status = JobStatus.Failed;
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_DownloadFailed", card.Title, ex.Message));
        }
        finally
        {
            job.CompletedAt = DateTime.UtcNow;
            await _jobRepository.SaveJobAsync(job);
            Console.Error.WriteLine($"[Hoshi] NotifyJobSaved: {job.Id} status={job.Status}");
            _coordinator.NotifyJobSaved(job);
        }
    }
    // ── Intent detection: handle known commands without calling the model ────
    private async Task<bool> TryHandleIntentAsync(string input, CancellationToken ct)
    {
        var lower = input.ToLowerInvariant();
        // Download
        if (lower.Contains("download"))
        {
            var card = await ResolveContextArtworkAsync(ct);
            if (card != null)
            {
                await DownloadArtworkWithJobAsync(card, ct);
                return true;
            }
            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoImageToDownload"]);
            return true;
        }
        // Add to favorites
        if ((lower.Contains("favorite") || lower.Contains("favourite")) && lower.Contains("add") && CurrentCard != null)
        {
            if (!_favorites.IsFavorite(CurrentCard.Id))
            {
                _favorites.Add(CurrentCard.Artwork);
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FavAdded", CurrentCard.Title));
            }
            else
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FavAlready", CurrentCard.Title));
            }
            return true;
        }
        // Remove from favorites
        if ((lower.Contains("favorite") || lower.Contains("favourite")) && lower.Contains("remove") && CurrentCard != null)
        {
            if (_favorites.IsFavorite(CurrentCard.Id))
            {
                _favorites.Remove(CurrentCard.Id);
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FavRemoved", CurrentCard.Title));
            }
            else
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FavNot", CurrentCard.Title));
            }
            return true;
        }
        // Set folder
        if (lower.Contains("folder") && lower.Contains("move") && CurrentCard != null)
        {
            var idx = lower.IndexOf(" to ", StringComparison.Ordinal);
            if (idx >= 0)
            {
                var folder = input[(idx + 4)..].Trim().Trim('"', '\'');
                if (!string.IsNullOrEmpty(folder))
                {
                    if (!_favorites.IsFavorite(CurrentCard.Id))
                        _favorites.Add(CurrentCard.Artwork);
                    _favorites.SetFolder(CurrentCard.Id, folder);
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_MovedToFolder", CurrentCard.Title, folder));
                    return true;
                }
            }
        }
        // Show image by ID
        if (lower.Contains("show") && lower.Contains("image") && (lower.Contains("id") || lower.Contains("by id")))
        {
            var match = System.Text.RegularExpressions.Regex.Match(input, @"(\d+)");
            if (match.Success)
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FetchingById", match.Value));
                try
                {
                    var card = await FetchArtworkByIdAsync(match.Value);
                    if (card != null)
                    {
                        // Set as current card and load image bytes
                        CurrentCard = card;
                        var bytes = string.IsNullOrEmpty(card.ThumbnailUrl) ? null : await _imageLoader.FetchBytesAsync(card.ThumbnailUrl);
                        if (bytes != null)
                        {
                            if (CurrentSession != null)
                                SetContextImage(bytes);
                            else
                                CurrentImageBytes = bytes;
                            
                            // Add message with image thumbnail
                            var msg = new AiChatMessage 
                            { 
                                Role = "assistant", 
                                Content = $"✓ Found: {card.Title} by {card.UserName}",
                                ImageBytes = bytes
                            };
                            Messages.Add(msg);
                        }
                        else
                        {
                            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_Found", card.Title, card.UserName));
                        }
                    }
                    else
                    {
                        AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_ImageNotFound", match.Value));
                    }
                }
                catch (Exception ex)
                {
                    AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FetchImageFailed", ex.Message));
                }
                return true;
            }
        }
        // Show random/recent image from artist
        if ((lower.Contains("random") || lower.Contains("recent")) && lower.Contains("artist"))
        {
            var useRecent = lower.Contains("recent");
            // Extract artist identifier (ID or name)
            var match = System.Text.RegularExpressions.Regex.Match(input, @"artist\s+(.+?)(?:\s|$)");
            if (match.Success)
            {
                var artistIdentifier = match.Groups[1].Value.Trim().Trim('"', '\'');
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F(useRecent ? "Hoshi_Note_FetchingRecentArtistImage" : "Hoshi_Note_FetchingRandomArtistImage", artistIdentifier));
                try
                {
                    var card = await FetchRandomByArtistAsync(artistIdentifier, useRecent);
                    if (card != null)
                    {
                        CurrentCard = card;
                        var bytes = string.IsNullOrEmpty(card.ThumbnailUrl) ? null : await _imageLoader.FetchBytesAsync(card.ThumbnailUrl);
                        if (bytes != null)
                        {
                            if (CurrentSession != null)
                                SetContextImage(bytes);
                            else
                                CurrentImageBytes = bytes;
                            
                            // Add message with image thumbnail
                            var msg = new AiChatMessage 
                            { 
                                Role = "assistant", 
                                Content = $"✓ Found: {card.Title} by {card.UserName}",
                                ImageBytes = bytes
                            };
                            Messages.Add(msg);
                        }
                        else
                        {
                            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_Found", card.Title, card.UserName));
                        }
                    }
                    else
                    {
                        AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_ArtistArtworksNotFound", artistIdentifier));
                    }
                }
                catch (Exception ex)
                {
                    AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FetchArtistArtworkFailed", ex.Message));
                }
                return true;
            }
        }
        // ── Pixiv API metadata queries ────────────────────────────────────────
        // Detect questions about the current artwork that the Pixiv API can answer
        // directly — no vision model needed.
        var isArtistQ   = lower.Contains("who is the artist") || lower.Contains("who made") || lower.Contains("who drew") || lower.Contains("who created") || lower.Contains("who is the creator") || lower.Contains("who is the author") || lower.Contains("who drew this") || lower.Contains("artist name") || lower.Contains("artist?");
        var isDateQ     = (lower.Contains("when") && (lower.Contains("upload") || lower.Contains("post") || lower.Contains("publish") || lower.Contains("release") || lower.Contains("made") || lower.Contains("create"))) || lower.Contains("upload date") || lower.Contains("posted date") || lower.Contains("release date");
        var isStatsQ    = (lower.Contains("how many") && (lower.Contains("view") || lower.Contains("like") || lower.Contains("bookmark"))) || lower.Contains("view count") || lower.Contains("like count") || lower.Contains("bookmark count") || (lower.Contains("how popular"));
        var isTagQ      = (lower.Contains("what") && lower.Contains("tag")) || lower.Contains("list the tag") || lower.Contains("show the tag") || lower.Contains("what are the tag");
        // Vision models have no access to Pixiv's actual metadata — asking them "what is the
        // title" just makes them hallucinate something from the pixels (e.g. a stray number).
        // Pull it from the API like every other metadata question here instead.
        var isTitleQ    = lower.Contains("title") || lower.Contains("what is this called") || lower.Contains("what's this called") || lower.Contains("artwork name") || lower.Contains("name of this artwork") || lower.Contains("name of the artwork") || lower.Contains("what is it called");
        var isAboutQ    = lower.Contains("tell me about") || lower.StartsWith("info ") || lower == "info" || lower.StartsWith("about this") || lower.Contains("artwork info") || lower.Contains("artwork detail") || lower.Contains("pixiv info");
        var looksLikeMetaQ = isArtistQ || isDateQ || isStatsQ || isTagQ || isTitleQ || isAboutQ;
        // Resolve a card for the metadata query: use CurrentCard, or recover from session's stored
        // artwork ID — but only when the message actually looks like a metadata question. Doing this
        // unconditionally on every message (even "hello") wastes a network call, and if it ever fails
        // (deleted artwork, network hiccup) would otherwise surface as an unrelated chat error.
        ArtworkCardViewModel? metaCardResolved = CurrentCard;
        if (looksLikeMetaQ && metaCardResolved == null && CurrentSession?.PixivArtworkId is { Length: > 0 } sessionArtworkId)
        {
            // Best-effort only — swallow failures (deleted artwork, network hiccup, etc.) so an
            // unrelated Pixiv lookup error never surfaces as a chat error for a question the user
            // didn't ask. AiViewModel has no ILogger, so this is intentionally silent.
            try { metaCardResolved = await FetchArtworkByIdAsync(sessionArtworkId); }
            catch { /* ignore */ }
        }
        var isPixivMetaQ = looksLikeMetaQ && metaCardResolved != null;
        if (isPixivMetaQ && metaCardResolved is { } metaCard)
        {
            // Update CurrentCard so subsequent vision queries also have it
            if (CurrentCard == null) CurrentCard = metaCard;
            // Create the placeholder message up-front so PropertyChanged subscription fires correctly
            var placeholder = new AiChatMessage { Role = "assistant", Content = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_LookingUpArtwork"] };
            await Dispatcher.UIThread.InvokeAsync(() => Messages.Add(placeholder));
            try
            {
                var body = await _pixiv.GetArtworkDetailAsync(metaCard.Id, ct);
                if (body == null)
                {
                    placeholder.Content = $"⚠ Could not load details for this artwork (ID: {metaCard.Id}). The artwork may be private or unavailable.";
                    return true;
                }
                else
                {
                    // Fetch artist profile for extra info
                    var artistUserId = body.UserId ?? metaCard.UserId;
                    PixivUserInfo? artistInfo = null;
                    if (!string.IsNullOrEmpty(artistUserId))
                        artistInfo = await _pixiv.GetArtistAsync(artistUserId, ct);
                    // Remember this artist so follow-ups like "what is their artist id" or
                    // "show more from them" resolve without re-asking who the artist is.
                    _lastMentionedArtistId   = artistUserId;
                    _lastMentionedArtistName = body.UserName ?? metaCard.UserName;
                    // Build response from what the user actually asked
                    var sb = new System.Text.StringBuilder();
                    if (isAboutQ || (isArtistQ && isDateQ) || (isArtistQ && isStatsQ))
                    {
                        // Full summary
                        sb.AppendLine($"**\"{body.IllustTitle ?? metaCard.Title}\"**");
                        sb.AppendLine($"🎨 **Artist:** {body.UserName ?? metaCard.UserName} (ID: {artistUserId}) — pixiv.net/users/{artistUserId}");
                        if (artistInfo?.Comment is { Length: > 0 } bio)
                            sb.AppendLine($"ℹ️ Bio: {bio}");
                        if (body.CreateDate is { Length: > 0 } cd)
                        {
                            if (DateTime.TryParse(cd, out var dt))
                                sb.AppendLine($"📅 **Uploaded:** {dt:MMMM d, yyyy} ({(DateTime.UtcNow - dt).Days} days ago)");
                            else
                                sb.AppendLine($"📅 **Uploaded:** {cd}");
                        }
                        sb.AppendLine($"👁 **Views:** {body.ViewCount:N0}   ❤️ **Likes:** {body.LikeCount:N0}   🔖 **Bookmarks:** {body.BookmarkCount:N0}");
                        if (body.XRestrict == 1) sb.AppendLine("🔞 Rated R-18");
                        if (body.AiType == 2)    sb.AppendLine("🤖 AI-generated");
                        if (body.PageCount > 1)  sb.AppendLine($"📄 {body.PageCount} pages");
                        var tags = body.Tags?.Tags.Select(t => t.Tag).Where(t => !string.IsNullOrEmpty(t)).ToList();
                        if (tags?.Count > 0)
                            sb.AppendLine($"🏷 **Tags:** {string.Join(", ", tags)}");
                        sb.AppendLine($"🔗 pixiv.net/artworks/{metaCard.Id}");
                    }
                    else if (isArtistQ)
                    {
                        sb.AppendLine($"🎨 **Artist:** {body.UserName ?? metaCard.UserName}");
                        sb.AppendLine($"🆔 User ID: {artistUserId}");
                        sb.AppendLine($"🔗 pixiv.net/users/{artistUserId}");
                        if (artistInfo?.Comment is { Length: > 0 } bio2)
                            sb.AppendLine($"ℹ️ Bio: {bio2}");
                        if (artistInfo?.IsFollowed == true)
                            sb.AppendLine("✅ You follow this artist.");
                    }
                    else if (isDateQ)
                    {
                        if (body.CreateDate is { Length: > 0 } cd2)
                        {
                            if (DateTime.TryParse(cd2, out var dt2))
                                sb.AppendLine($"📅 Uploaded on **{dt2:MMMM d, yyyy}** ({(DateTime.UtcNow - dt2).Days} days ago)");
                            else
                                sb.AppendLine($"📅 Upload date: {cd2}");
                        }
                        else
                            sb.AppendLine("📅 Upload date not available.");
                    }
                    else if (isStatsQ)
                    {
                        sb.AppendLine($"📊 **Stats for \"{body.IllustTitle ?? metaCard.Title}\"**");
                        sb.AppendLine($"👁 Views: {body.ViewCount:N0}");
                        sb.AppendLine($"❤️ Likes: {body.LikeCount:N0}");
                        sb.AppendLine($"🔖 Bookmarks: {body.BookmarkCount:N0}");
                        sb.AppendLine($"💬 Comments: {body.CommentCount:N0}");
                    }
                    else if (isTagQ)
                    {
                        var tags2 = body.Tags?.Tags.Select(t => t.Tag).Where(t => !string.IsNullOrEmpty(t)).ToList();
                        if (tags2?.Count > 0)
                            sb.AppendLine($"🏷 **Tags:** {string.Join(", ", tags2)}");
                        else
                            sb.AppendLine("🏷 No tags found.");
                    }
                    else if (isTitleQ)
                    {
                        sb.AppendLine($"📌 **Title:** {body.IllustTitle ?? metaCard.Title}");
                        sb.AppendLine($"🔗 pixiv.net/artworks/{metaCard.Id}");
                    }
                    placeholder.Content = sb.ToString().TrimEnd();
                    return true;
                }
            }
            catch (OperationCanceledException) { return true; }
            catch (Exception ex)
            {
                placeholder.Content = $"⚠ API error: {ex.Message}";
                return true;
            }
        }
        // ── Related artworks / artists, and context follow-ups ──────────────────
        // These reuse whatever artist/artwork was last discussed in this chat (tracked via
        // _lastMentionedArtistId/Name) so "what is their artist id" or "show more from them"
        // work without repeating the artist's name.
        var isRecommendedArtistsQ = lower.Contains("artist") &&
            (lower.Contains("recommended") || lower.Contains("similar") || lower.Contains("other"));
        var isRecommendedWorksQ = !isRecommendedArtistsQ &&
            (lower.Contains("similar") || lower.Contains("recommended") || lower.Contains("related")) &&
            (lower.Contains("image") || lower.Contains("artwork") || lower.Contains("work") || lower.Contains("picture"));
        var isMoreByArtistQ = !isRecommendedArtistsQ && !isRecommendedWorksQ &&
            (lower.Contains("other work") || lower.Contains("more work") || lower.Contains("works by") || lower.Contains("more from"));
        var isArtistIdFollowUpQ = lower.Contains("artist id") ||
            ((lower.Contains("their") || lower.Contains("his") || lower.Contains("her")) && lower.Contains("id"));
        var isLinkFollowUpQ = !isRecommendedWorksQ && !isMoreByArtistQ &&
            (lower.Contains("link") || (lower.Contains("url") && lower.Contains("pixiv")));
        if (isRecommendedArtistsQ || isRecommendedWorksQ || isMoreByArtistQ || isArtistIdFollowUpQ || isLinkFollowUpQ)
        {
            var seedId = CurrentCard?.Id ?? CurrentSession?.PixivArtworkId;
            if (isArtistIdFollowUpQ)
            {
                var id   = _lastMentionedArtistId   ?? CurrentCard?.UserId;
                var name = _lastMentionedArtistName ?? CurrentCard?.UserName;
                AddAssistantMessage(id is { Length: > 0 }
                    ? Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_ArtistId", name ?? Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Artist"], id)
                    : Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoArtistContext"]);
                return true;
            }
            if (isLinkFollowUpQ)
            {
                AddAssistantMessage(seedId is { Length: > 0 }
                    ? $"🔗 https://www.pixiv.net/artworks/{seedId}"
                    : Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoArtworkToLink"]);
                return true;
            }
            if (isMoreByArtistQ)
            {
                var artistId = _lastMentionedArtistId ?? CurrentCard?.UserId;
                if (string.IsNullOrEmpty(artistId))
                {
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_ArtistUnknown"]);
                    return true;
                }
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_FetchingMoreWorks"]);
                try
                {
                    var resp = await _pixiv.GetUserIllustsAsync(artistId, 0, 24, ct);
                    var works = resp?.Illusts?.Take(5).ToList() ?? [];
                    if (works.Count == 0)
                        AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoOtherWorks"]);
                    else
                        await PostWorksAsync(works);
                }
                catch (Exception ex)
                {
                    AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FetchWorksFailed", ex.Message));
                }
                return true;
            }
            // Recommended works / recommended artists both derive from the related-works feed
            if (string.IsNullOrEmpty(seedId))
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_OpenArtworkSimilarAll"]);
                return true;
            }
            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance[isRecommendedArtistsQ ? "Hoshi_Note_FindingArtists" : "Hoshi_Note_FindingArtworks"]);
            try
            {
                var related = await _pixiv.GetRelatedWorksAsync(seedId, 24, ct);
                var illusts = related?.Illusts ?? [];
                if (illusts.Count == 0)
                {
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoRelated"]);
                    return true;
                }
                if (isRecommendedArtistsQ)
                {
                    var artists = illusts
                        .Where(i => !string.IsNullOrEmpty(i.UserId) && i.UserId != CurrentCard?.UserId)
                        .GroupBy(i => i.UserId)
                        .Select(g => g.First())
                        .Take(5)
                        .ToList();
                    if (artists.Count == 0)
                    {
                        AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoOtherArtists"]);
                        return true;
                    }
                    await PostArtistsAsync(artists, ct);
                }
                else
                {
                    // Recommended/similar works — one bubble per result, each with its own thumbnail + link
                    var works = illusts.Take(5).Select(i => i.ToArtworkPreview()).ToList();
                    await PostWorksAsync(works);
                }
            }
            catch (Exception ex)
            {
                AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FetchRelatedFailed", ex.Message));
            }
            return true;
        }
        // Show random artwork
        if (lower.Contains("random") && lower.Contains("artwork"))
        {
            AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_FetchingRandom"]);
            try
            {
                var card = await FetchRandomArtworkAsync();
                if (card != null)
                {
                    CurrentCard = card;
                    var bytes = string.IsNullOrEmpty(card.ThumbnailUrl) ? null : await _imageLoader.FetchBytesAsync(card.ThumbnailUrl);
                    if (bytes != null)
                    {
                        if (CurrentSession != null)
                            SetContextImage(bytes);
                        else
                            CurrentImageBytes = bytes;
                        
                        // Add message with image thumbnail
                        var msg = new AiChatMessage 
                        { 
                            Role = "assistant", 
                            Content = $"✓ Found: {card.Title} by {card.UserName}",
                            ImageBytes = bytes
                        };
                        Messages.Add(msg);
                    }
                    else
                    {
                        AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_Found", card.Title, card.UserName));
                    }
                }
                else
                {
                    AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_RandomFailed"]);
                }
            }
            catch (Exception ex)
            {
                AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_FetchRandomFailed", ex.Message));
            }
            return true;
        }
        // ── Character / source identification ────────────────────────────────
        var isIdentifyQ = lower.Contains("who is") || lower.Contains("identify") ||
                          lower.Contains("what character") || lower.Contains("which character") ||
                          lower.Contains("character name") || lower.Contains("what series") ||
                          lower.Contains("source?") || lower.Contains("what anime") ||
                          lower.Contains("what game") || lower.Contains("what manga") ||
                          lower == "identify" || lower == "source" || lower == "characters";
        if (isIdentifyQ)
        {
            var pixivId = CurrentCard?.Id ?? CurrentSession?.PixivArtworkId;
            var hasImg  = CurrentImageBytes is { Length: > 0 };
            if (string.IsNullOrEmpty(pixivId) && !hasImg)
            {
                AddAssistantMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_NoImageIdentify"]);
                return true;
            }
            var placeholder = new AiChatMessage { Role = "assistant", Content = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_Note_LookingUpCharacter"] };
            await Dispatcher.UIThread.InvokeAsync(() => Messages.Add(placeholder));
            try
            {
                ImageLookupResult? result = null;
                // Prefer Pixiv ID lookup via Danbooru (fast, no image upload needed)
                if (!string.IsNullOrEmpty(pixivId))
                    result = await _imageLookup.LookupByPixivIdAsync(pixivId, ct);
                // Fall back to SauceNAO reverse image search if we have bytes
                if (result == null && hasImg)
                    result = await _imageLookup.LookupByImageBytesAsync(CurrentImageBytes!,
                        AppServices.Get<Pikura.Core.Settings.SettingsService>().Current.SauceNaoApiKey, ct);
                var sb = new System.Text.StringBuilder();
                if (result == null)
                {
                    // External lookup failed — fall back to Pixiv metadata we already have
                    var card = CurrentCard;
                    if (card != null)
                    {
                        sb.AppendLine($"🔍 **Image Identification** *(via Pixiv metadata — not indexed on Danbooru/SauceNAO)*");
                        sb.AppendLine($"🎨 **Artist:** {card.UserName}");
                        sb.AppendLine($"📌 **Title:** {card.Title}");
                        if (card.Tags?.Count > 0)
                        {
                            var tagList = string.Join(", ", card.Tags.Take(20));
                            sb.AppendLine($"🏷 **Pixiv Tags:** {tagList}");
                        }
                        sb.AppendLine($"🔗 **Source:** https://www.pixiv.net/artworks/{card.Id}");
                        sb.AppendLine();
                        sb.AppendLine("ℹ️ Character names aren't available — this artwork isn't in Danbooru or SauceNAO's database. Try asking Hoshi to **describe** the image for a visual breakdown.");
                        placeholder.Content = sb.ToString().TrimEnd();
                    }
                    else
                    {
                        placeholder.Content = Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_CouldNotIdentifyThisImageIt"];
                    }
                    return true;
                }
                sb.AppendLine($"🔍 **Image Identification** *(via {result.Provider})*");
                if (!string.IsNullOrEmpty(result.CharacterTags))
                    sb.AppendLine($"👤 **Characters:** {result.CharacterTags}");
                else
                    sb.AppendLine("👤 **Characters:** Not identified");
                if (!string.IsNullOrEmpty(result.CopyrightTags))
                    sb.AppendLine($"📖 **Series/Copyright:** {result.CopyrightTags}");
                if (!string.IsNullOrEmpty(result.ArtistTags))
                    sb.AppendLine($"🎨 **Artist:** {result.ArtistTags}");
                if (!string.IsNullOrEmpty(result.GeneralTags))
                    sb.AppendLine($"🏷 **Tags:** {result.GeneralTags}");
                if (!string.IsNullOrEmpty(result.SourceUrl))
                    sb.AppendLine($"🔗 **Source:** {result.SourceUrl}");
                if (result.Similarity < 1.0)
                    sb.AppendLine($"📊 **Confidence:** {result.Similarity:F1}%");
                // Enrich with Pixiv tags if we didn't get character tags from external source
                if (string.IsNullOrEmpty(result.CharacterTags) && CurrentCard?.Tags?.Count > 0)
                {
                    var pixivTags = string.Join(", ", CurrentCard.Tags.Take(15));
                    sb.AppendLine($"🏷 **Pixiv Tags:** {pixivTags}");
                }
                placeholder.Content = sb.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                placeholder.Content = $"✗ Identification failed: {ex.Message}";
            }
            return true;
        }
        return false;
    }
    // ── Helpers ──────────────────────────────────────────────────────────────
    private void SyncOllamaState()
    {
        IsEnabled    = _ollama.IsEnabled;
        StatusText   = _ollama.StatusText;
        IsModelReady = _ollama.IsReady;
        SendCommand.NotifyCanExecuteChanged();
    }
    // Add directly when already on the UI thread so the bubble appears in the
    // chat list *before* any subsequent awaits start streaming the response.
    // Dispatcher.Post was queueing the user/system message at default priority
    // and the queued add was racing — or being clobbered by — the streaming
    // assistant message that arrives a few ms later, leaving the user with a
    // chat that shows only the answer with no record of what they asked.
    private void AddUserMessage(string text)      => AddMessage("user", text);
    private void AddAssistantMessage(string text) => AddMessage("assistant", text);
    private void AddSystemMessage(string text)    => AddMessage(Pikura.Avalonia.Localization.LocalizationService.Instance["Hoshi_System"], text);
    private void AddMessage(string role, string text)
    {
        var msg = new AiChatMessage { Role = role, Content = text };
        if (Dispatcher.UIThread.CheckAccess())
            Messages.Add(msg);
        else
            Dispatcher.UIThread.Post(() => Messages.Add(msg));
    }
    /// <summary>Posts one chat bubble per artist, each with a profile thumbnail and a
    /// "Gallery" quick action. Used for "recommended artists" results.</summary>
    private async Task PostArtistsAsync(IReadOnlyList<RecommendIllustEntry> artists, CancellationToken ct)
    {
        var top = artists[0];
        foreach (var a in artists)
        {
            // Fetch public profile so we can show the artist's avatar next to the result.
            byte[]? bytes = null;
            string? imageUrl = null;
            try
            {
                var info = await _pixiv.GetArtistAsync(a.UserId!, ct);
                imageUrl = info?.ImageBigUrl ?? info?.ImageUrl;
                if (!string.IsNullOrEmpty(imageUrl))
                    bytes = await _imageLoader.FetchBytesAsync(imageUrl);
            }
            catch { /* profile/thumbnail is best-effort — still show text/button if it fails */ }
            var msg = new AiChatMessage
            {
                Role = "assistant",
                Content = $"🎨 **{a.UserName}** (ID: {a.UserId})\n🔗 pixiv.net/users/{a.UserId}",
                ImageBytes = bytes,
                ArtistId = a.UserId
            };
            if (Dispatcher.UIThread.CheckAccess())
                Messages.Add(msg);
            else
                await Dispatcher.UIThread.InvokeAsync(() => Messages.Add(msg));
        }
        PersistCurrentSession();
        // Remember the top one so follow-up questions like "what is their artist id" resolve.
        _lastMentionedArtistId   = top.UserId;
        _lastMentionedArtistName = top.UserName;
    }
    /// <summary>Posts one chat bubble per artwork, each with its own thumbnail and a clickable
    /// Pixiv link — used for "recommended works", "similar images", and "more from this artist"
    /// results, so the answer looks like a real result list instead of plain text.</summary>
    private async Task PostWorksAsync(IReadOnlyList<ArtworkPreview> works)
    {
        foreach (var w in works)
        {
            byte[]? bytes = null;
            if (!string.IsNullOrEmpty(w.ThumbnailUrl))
                try { bytes = await _imageLoader.FetchBytesAsync(w.ThumbnailUrl); }
                catch { /* thumbnail is best-effort — still show the text/link if it fails */ }
            var msg = new AiChatMessage
            {
                Role = "assistant",
                Content = $"**{w.Title}** by {w.UserName}\n🔗 pixiv.net/artworks/{w.Id}",
                ImageBytes = bytes,
                ArtworkId = w.Id,
                ArtistId = w.UserId
            };
            if (Dispatcher.UIThread.CheckAccess())
                Messages.Add(msg);
            else
                await Dispatcher.UIThread.InvokeAsync(() => Messages.Add(msg));
        }
        PersistCurrentSession();
    }
    // ── Chat result quick-actions ────────────────────────────────────────────
    // Bound by the message bubble template to let users jump straight from a
    // recommended/similar work result into the inline viewer or the artist's gallery.
    // The buttons that trigger these commands are hosted inside ItemsControl item templates,
    // so binding directly to the ViewModel command is fragile. The views use code-behind
    // click handlers that first switch to the Gallery view, then call these commands.
    [RelayCommand]
    public async Task OpenArtworkInViewerAsync(string? artworkId)
    {
        if (string.IsNullOrEmpty(artworkId)) return;
        try
        {
            var galleryVm = AppServices.Get<GalleryViewModel>();
            await galleryVm.LoadArtworkByIdCommand.ExecuteAsync(artworkId);
        }
        catch (Exception ex)
        {
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_OpenArtworkFailed", ex.Message));
        }
    }
    [RelayCommand]
    public async Task GoToArtistGalleryAsync(string? artistId)
    {
        if (string.IsNullOrEmpty(artistId)) return;
        try
        {
            var galleryVm = AppServices.Get<GalleryViewModel>();
            await galleryVm.LoadArtistByIdCommand.ExecuteAsync(artistId);
        }
        catch (Exception ex)
        {
            AddSystemMessage(Pikura.Avalonia.Localization.LocalizationService.F("Hoshi_Note_OpenArtistFailed", ex.Message));
        }
    }
}