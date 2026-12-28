# Changelog

All notable changes to Pikura are documented in this file.

## [2.9.4]

### Changes
- **Atelier redesign**: a calmer, neutral graphite theme across the whole app — off-white primary actions, restrained accent highlights, consistent 32px controls with more breathing room, and grouped sidebar navigation (**Browse · Explore · Personal · Tools**).
- **Gallery & Inline Viewer**: single-row command bar with **Download All ▾**, a three-way **Safe | All | R-18** filter (remembered across restarts), and a unified **Display ▾** popover for layout, card size, and overlays. The Inline Viewer now shows artwork info above the image, actions below it, page + zoom controls in one stage footer, labeled **Expand** / **Fullscreen (F11)** controls, and one-click Favorite, Open on Pixiv, Popup, and Copy buttons.
- **Rankings, Library & Pixivision**: compact two-row headers, segmented content/period strips, **Download Visible ▾** split button, and the same **Display ▾** popover as Gallery.
- **Every other tab**: Dic, Discover, Collections, Search (Chrome-style tabs), Bookmarks, Hoshi, History, Batch, Jobs, Analytics, and Settings now share the same toolbar, segmented controls, and Display popover; Settings keeps its horizontal tabs with a new page header.
- **R-18 styling**: R-18 toggles and header badges use a subtle rose style instead of bright red.

### Fixes
- The sidebar now follows **Settings → Appearance → Accent color** (active item text and bar) and the **Icons** style (Standard / Colored / Tiles).
- Fixed a crash when opening multi-page artworks in the Inline Viewer after the download buttons moved into the **Download ▾** menu.
- Fixed the Inline Viewer **Expand** button.

## [2.9.3]

🎄🕎🎆❄️🎉 Happy Holidays to everyone — Merry Christmas, Happy Hanukkah, Happy Festivus, and Happy New Year!

### New Features

- Chrome-style colored collapsible **Tab Groups** for **Inline Viewer tabs** alongside Gallery Artist tabs, Pixivision article tabs, and Search tabs — with Chrome-style bottom underlines, zero-gap collapsed pills, compact left `⊞` group trigger, and full restart persistence.
- **Butter-smooth Chrome-style drag reordering** (`ChromeTabStripDragHelper`) for single tabs and entire groups across Artist and Viewer strips with zero mid-drag layout churn, contiguous slot packing, and deferred click activation so dragging never reloads inactive tabs.
- **Multi-select & right-click group workflows** (`Ctrl`/`Shift`-click across tabs, skipping hidden collapsed-group tabs) with right-click actions across all image-bearing views to open independent Artist tab instances and add, move, or copy artworks/tabs into one or multiple groups.
- **Group-aware batch downloads & notifications**: download a single tab, multi-selected tabs, an entire colored group into its own sanitized folder, or multiple groups at once (including **All**, **Per-Artist**, and **Global round-robin** caps for Artist groups), with group-aware desktop & in-app notifications (`Group download started` / `complete` / `paused` / `resumed` / `failed`).
- **Zero-429 persistent disk & full-resolution caching**: `PixivMetadataCache` persists artwork `/pages`, `/illust` details, and Artist gallery snapshots under `%LOCALAPPDATA%\Pikura\metacache\`, `PersistedViewerTab` saves cached previews/collages for zero-network startup restore, and an 80-artwork LRU full-resolution bitmap cache renders revisited artworks instantaneously.
- **Settings → General → View What's New** button, keyboard navigation (`←` / `→` / `Esc`), and new Chrome drag & Artist/Viewer tab recordings in the 9-page Feature Highlights dialog.

### Changes

- **Upgraded Fullscreen Viewer**: moved the **Artworks** toggle to the centered top edge with 2.5s cursor-inactivity auto-hide (staying visible while hovered or while the strip is open), enforced strict Tab Group & Gallery Group source scoping, locked **Load more** and arrow-key paging to the active selection, and translated vertical mouse-wheel scrolling over the bottom thumbnail/page strips into smooth horizontal scrolling instead of zooming.
- **Gallery toolbar & changelog**: added Expanded (default) / Condensed Gallery toolbar toggle in Settings, and updated **View Changelog** to prepend local release notes for the running version when not yet published on GitHub.

### Fixes

- Fixed window **Maximize / Restore**: prevented `Maximized → Normal` re-entrancy from overwriting normal bounds with full-screen dimensions, persisted maximized/normal state immediately on toggle so it survives restarts and rebuilds, and updated the caption tooltip between **Maximize** and **Restore**.
- Scoped artwork card hover styles (`Border.artworkCard`) and unified `Hand` cursors across Gallery, Rankings, Search, Bookmarks, and Pixivision to eliminate Hand ↔ Arrow hover cursor flicker.
- Hardened single-instance right-click context menus across all views and fixed multi-select cleanup on group actions and deselection.
- Automatically prune temporary Windows toast thumbnail files (`%TEMP%\pikura-thumb-*`) after expiry and on app shutdown.

## [2.9.2]

### Added

- Chrome-style merged 2-tab Split View pills in the titlebar with support for **multiple independent split-view pairs** so you can switch directly between split pairs and standalone tabs with one click.
- Right-click **Open in Split View** submenu on workspace tabs (choose any currently open tab or open a new section alongside it) and **Arrange split view** submenu on merged split pills (**Separate views**, **Close left/top view**, **Close right/bottom view**, **Show stacked / Show side-by-side**, and **Reverse views**).
- Chrome-style colored collapsible **Tab Groups** for **Gallery artist tabs**, **Pixivision open-article tabs**, and **Search tabs** (left-click group pill to collapse/expand; right-click to rename, recolor, ungroup, or close group).
- Full session persistence across restarts/reboots for Workspace tabs, merged Split View pairs (including stacked vs. side-by-side layout), and Gallery / Pixivision / Search tabs & Tab Groups.
- New **Settings → General → Automatically switch to newly opened tabs** (`AutoSwitchToNewTab`) toggle honored by workspace, Gallery, and Pixivision **Open in New Tab** context actions.
- Pixivision article cards open in place on normal click and expose right-click **Open in New Tab** (preserving the currently open article as a tab when opening a related article in a new tab).
- Auto-wrapping toolbars in Gallery, Library, Rankings, and Search when cramped in Split View, `+` / `Split` positioned beside the latest tab, stronger active-tab highlighting, and solid opaque context menus on inactive tabs.

## [2.9.1]

### Changed

- Left-clicking sidebar navigation items now switches the active workspace view in place instead of automatically spawning a new titlebar tab; create new tabs explicitly via the titlebar `+` picker or by right-clicking any sidebar item (**Open in New Tab** / **Open in Split View**).
- Updated `README.md` and Pikura Wiki for v2.9 features.

## [2.9.0]

### Added

- Titlebar Workspace Tabs: open any left-menu section (Gallery, Rankings, Collections, Search, etc.) as compact titlebar tabs with a `+` picker, middle-click or `×` close, right-click Pin/Unpin, Close Others, and `Ctrl+Tab` / `Ctrl+Shift+Tab` / `Ctrl+1..9` switching.
- Side-by-side Split View: dock two workspace sections side-by-side via the titlebar **Split** button or tab context menu, with a draggable divider, pane swapping, and automatic main-sidebar collapse (restored on **Unsplit**).
- Independent & responsive side panels: `SidePanelSync` keeps each section's `Show/Hide Panel` toggle independent; Gallery's `230px` Artists rail has a collapsible **Artists** toggle; narrow split panes (`< 620px`) switch cleanly to full-pane viewer mode instead of clipping into slivers.
- Collection-named collages: opening a collection as a collage names the collage tab (with duplicate numbering) and `Download Collage` output folder after the collection.
- Streamlined Collections & Collage layout: consolidated single-row primary header, collapsible `Load` URL/ID bar, subtle segmented `Fixed`/`Natural` and `Grid`/`List` switches, unified button borders, distinct collection tag pills, ghost caption/tags disclosure, and grid icon + item count badge on Collage tabs.
- 2.9 What's New feature highlights slideshow (`WhatsNew29_*`) with visual previews.
- Expanded Analytics tracking: dedicated activity kinds, Total bar segments/legends, and breakdown cards for Collages, Dic encyclopedia terms (separated from Pixivision articles with per-visit timestamps), Collections, Hoshi AI sessions, Novel translations, and Searches via `FeatureActivityLog`.

### Fixed

- Collections `Badges` and `Tags` toggles now work across Fixed, Natural, and List layouts (fixing overlapping R-18/AI badges in List mode).
- Removed duplicate `Download Loaded` button in Collections, duplicate toolbar `Hide Panel` buttons in Gallery/Rankings/Collections when the viewer panel is already open, extra collage-only action row, and stale zoom `%` readout in Collage grid mode.
- Opening a collage from Collections, Rankings, Pixivision, Search, Discover, or Bookmarks only opens the originating pane's side panel instead of also forcing Gallery's panel open.

## [2.8.0]

### Added

- Gallery artist tabs: open in new tab from every artist context menu and middle-click; tabs append at the end and open in the background from Gallery; existing tabs are reused; per-tab page, filters, sort, artwork anchor and scroll persist across restarts.
- Novel translation covers every page of the episode; `NovelTranslationCache` saves translations per novel, translator and language.
- DeepL, Claude, OpenAI and Gemini novel translators; `CloudAi` for Claude/OpenAI/Gemini chat and completion.
- Hoshi backend setting (`local`, `claude`, `openai`, `gemini`) with per-provider model; backend switcher in the Hoshi tab; cloud backends skip Ollama.
- Novel Hoshi: Story, Characters, Themes and free-form questions in the reader; novel sessions (`ImageSource = "novel:{id}"`) in the Hoshi tab with novel quick actions; reader shows the session's history.
- Settings › Hoshi with Chat, Translation, Tagging, Models and API keys sub-tabs; SauceNAO key moved to API keys.
- Quick Setup step "Cloud AI & API keys" (`ApiKeysQuickSetup`); 2.8 What's New slideshow with the same key fields on its API keys page.

### Fixed

- Right-click on a Gallery artist no longer navigates; single artist tab is shown and restored; background tabs are named immediately.
- Viewer tab row and ☰ alignment; context menu icon column; Bookmarks and Collections use checkboxes; tab close icon hover color; keyboard focus style; accessible names on icon-only buttons.

## [2.7.7]

### Added

- Library toolbar rework: segmented Grid/List and Fixed/Natural switches, labelled Size slider, Folders and Filters flyouts (active filter count), one tags row with an AI/Pixiv switch, More menu for maintenance actions; the status bar shows only for multi-selection, jobs or messages.
- History `HideAi` toggle (`AppSettings.HistoryHideAi`), independent of `FilterAiGenerated`; `viewed_history.ai_type` column, saved on view and backfilled for older entries.

### Fixed

- `MasonryPanel` Natural mode keeps the measured column count on arrange and resizes columns to the final width.
- Library Browse content fills the window; scrollbar on the right edge with `AllowAutoHide="False"`.
- Seasonal falling pieces fade over controls, text, tags and artwork.

## [2.7.6]

### Added

- Settings reorganized into 11 horizontal tabs; duplicate Ugoira and metadata options merged; Update preferences save on change. Color mode, Themes and Background overlay share one Appearance section.
- Quick Setup Appearance step: Season/Holiday/Anime themes and Background overlay toggle.
- `IconStyle` setting (Standard, Colored, Tiles) in Settings and Quick Setup; `AppIcon`/`IconLabel` replace text glyphs in buttons, menus and tabs; flat secondary toolbar buttons with a 30px minimum height; Download Selected hidden until something is ticked.
- AI badge on artwork cards and viewer headers. `FilterAiGenerated` applies on every screen (`IsArtworkHidden(..., isAi)`), forces Search's `AiType`, and locks Search's local AI selector.
- `ActivityKind.Manga` and `ActivityKind.Ugoira`: separate totals, Today counts, bar segments and legends in Analytics.
- `SidePanelSync`: one persisted side-panel state (`ViewerBrowsePanelHidden`) shared by every screen.
- Per-monitor DPI V2 manifest; scaling-aware window restore; `WindowFit` for fixed-size dialogs.
- Flow specs 01-22 and `SCREENS.md` under `design/flow-specs/`.

### Fixed

- Retry on load failures: Gallery followed artists (`ArtistsLoadError`), inline viewer, fullscreen pages (`PageError`, `RetryPage`), Search (`SearchFailed`), Rankings (`LoadFailed`, Previous day), novel reader, History, Pixivision, Dic, Collections and Hoshi (`RetryLast`).
- Unavailable (404) artworks and novels show an unavailable message; the inline viewer offers Close.
- Fullscreen full-resolution loading indicator and first/last work note.
- Download folder write check (`CanWriteTo`); sign-in errors shown in Settings › Accounts; Remove all data warns about running jobs.
- Analytics loading bar and Incognito note; localized Check Now status and Cloudflare messages.
- Novel jobs: per-chapter progress, translator rate-limit countdown, cached translated batches.
- Theme-aware status colors, Hoshi bubbles and Dic/comment links; 8-9px text raised to 9-10px; more strings localized; English copy pass.
- `AppIcon` keeps XAML `IsVisible` bindings (Show/Hide Panel showed both icons); Library header text vertically centred.

## [2.7.5]

### Fixed

- WebView2 user data moved to `%LocalAppData%\Pikura\WebView2` (`WebViewDataFolder`: `WEBVIEW2_USER_DATA_FOLDER` at startup plus `UserDataFolder` on `EnvironmentRequested` for the Dic and login web views), so Program Files installs no longer fail with "couldn't create the data directory".

## [2.7.4]

### Added

- Bulk novel downloads from Rankings and Search: `NovelBatchDownloadViewModel` queues one job per format with one `TargetType.Novel` target (one file) per novel, with optional translation. Search novel cards gain a selection checkbox, Select all and Deselect all.
- Search tabs: `SearchTabsViewModel` holds one `GlobalSearchViewModel` per tab (max 10), and `AppServices.Get<GlobalSearchViewModel>()` returns the selected tab. `SearchTabsView` keeps one `GlobalSearchView` per tab. Tabs persist as `AppSettings.SearchTabs` / `SelectedSearchTab`, and search history is shared. `MainWindow.OpenSearch(..., newTab)`; closed tabs `Detach()` their event handlers; hidden tabs release thumbnails after 2 minutes.

## [2.7.3]

### Added

- Translated novel downloads: `ExportTranslated` in both novel Download menus; target IDs `FORMAT+translator.lang:ids` (`NovelTargetId`, `ParseNovelTranslation`); `NovelTranslation.TranslateChapterAsync` keeps markup, line breaks and indentation; files are named `Title [lang]`.

### Fixed

- Selected-chapter novel downloads are named `Series (ch. 1, 3–5, 8)` (`ChapterRange`, `Novel_ChapterRange`), so they don't overwrite the whole-series file.
- Translated downloads send Google batches one at a time and retry 429/405/503 with backoff; fetched chapters are cached across retry attempts; 404/403 chapters are skipped.
- Jobs show novel jobs as "Novel" with "N files saved".

## [2.7.2]

### Changed

- What's New (`BuildOnboardingPages`) describes 2.7: themes and effects, novels, Dic, Analytics, browsing and fixes (`WhatsNew27_*`, en/ja/ko/zh).

### Fixed

- What's New shows only when moving up to `HighlightsRelease` (2.7), not on any major.minor mismatch, so an older build no longer shows stale pages.
- With Auto-download on or an already verified download, the "is available" banner is skipped; downloading and restoring a download clear it, so it doesn't stack above "ready to install". The ready banner has Release Notes.

## [2.7.1]

### Added

- Anime themes `GokuGod` and `VegetaGod` (Super Saiyan God) in the Dragon Ball Super group; "Dragon Ball Super (all)" includes their effects.

## [2.7.0]

### Added

- Rankings › Novels (all-ages and R-18), parsed from the ranking page's `__NEXT_DATA__`; novel Saved, History and Favorites in `NovelLibraryService`.
- Novel reader in the shared inline viewer (`ViewerTab.Novel`, persisted `NovelId`): pages, series panel with chapter selection, comments popup with stamps, Like, Bookmark, local Favorite, Save, clickable tags, fullscreen and Expand.
- Novel downloads as `TargetType.Novel` jobs (TXT, EPUB, PDF, DOCX) for a chapter, selected chapters or a whole series.
- Novel translation (`NovelTranslation`) with Google or Hoshi into the app language, preserving blank lines and indentation.
- Dic tab for pixiv Encyclopedia via a hidden `NativeWebView` (`DicService`): lists, categories, search, rankings, articles, EN/JA, Saved and History, Pixivision-style paging.
- Analytics dashboard: totals, streaks, activity over time, time of day, weekday, top lists, per-section periods and a novels metric.
- Anime theme `DBZ` is labelled Dragon Ball Super and adds `GokuBlue`, `GokuUI`, `VegetaBlue`, `BeastGohan`, `Broly`, `Beerus` and `Whis`.
- Viewer tab menu: Close tab, Close other tabs, Close tabs to the right.

### Changed

- `DicService` runs up to 4 requests in parallel with a 10-minute cache, shared in-flight requests and prefetching; long articles render a section at a time.
- Dropdowns and popup menus use theme brushes.

## [2.6.9]

### Fixed

- `SeasonalParticles` / `EffectParticles`: glyphs drawn from cached `GlyphImage` bitmaps; timers pause while the window is minimized or hidden, an ancestor is hidden, or the control is detached; occlusion checks only run while corner scenery or a sprite is shown (#27).
- Seasonal tint no longer overrides High Contrast border brushes and is reapplied when High Contrast turns off; ambient schedules reset when the animation clock restarts (#28).
- Gallery: artist-list centering only on programmatic reveal, single `SelectedArtist` notification, `RevealArtworkAsync` adopts only lone tabs, page loads serialized (#29).
- Inline and fullscreen viewers follow `ShowPixivEffects` / `ReduceMotion` changes via `SettingsService.Changed` (#30).
- Fullscreen Load more / Load all: `LoadUntilArtworkAsync` loads up to the viewed artwork, restored tabs adopt the cached artist gallery, `MergeDuplicateTabs` merges same-artwork tabs, and duplicate sources (same artworks in any order) are dropped.
- Gallery Natural cards are exactly one column wide, so the hover/reveal outline isn't covered.
- Library cards are edge-to-edge; `MasonryPanel` `StretchToFill` measures at the arranged width so a column isn't dropped; filter dropdowns use `MinWidth`.

### Changed

- `LibraryAutoIndexDownloads` moved to Settings › Storage & Naming; `LibraryDuplicateThreshold` is set only from Library › Duplicates.

## [2.6.8]

### Added

- `SeasonalTheme` / `SeasonalParticles`: Season, Holiday and Anime themes with Light/Dark palettes, intensity, corner scenery, falling decorations, built-in `PixelSprite` motif sprites and per-character ambient effects (lightning, embers, ripples, mist, wind, sparkles, rising, Dragon Balls). Settings: `SeasonalTheme`, `HolidayTheme`, `AnimeTheme`, `ThemeColorsFrom`, `ThemeMixDecorations`, `ThemeBlendAccent`, `SeasonalTint`, `SeasonalIntensity`, `SeasonalScenery`, `SeasonalEffects`.
- Overlay occlusion: corner scenery hides and the sprite moves to the nearest clear spot, avoiding buttons (including disabled), inputs, text, images and tag chips.
- `PixivEffects` / `EffectParticles`: effect-tag recognition (`pixiv…Effect`, `pixiv<Name><year>`) and per-tag overlays in the inline viewer and fullscreen; `ShowPixivEffects` setting.
- Pixivision Pages mode articles-per-page selector.
- Tests: `SeasonalThemeTests`, `PixivEffectsTests`.

### Fixed

- "Open artist gallery" clears a hiding artist filter, scrolls the artist list to the artist, reveals the artwork (`RevealArtworkAsync`) and adopts the tab into the gallery navigation list.
- Gallery hover ring (`Border.hoverRing`) drawn above the card so all four sides show.

## [2.6.7]

### Fixed

- Library scroll paging moved into `LibraryScrollPager`, with generation tracking against overlapping loads and a `PagingUnblocked` re-check after busy work or deletions (#25).
- `LibraryIndexService.DeleteFilesAsync` returns the IDs actually deleted; `DeleteAndUnloadAsync` adjusts `_offset` around in-flight page loads, and appended pages are de-duplicated (#25).
- Library preview locates the current card by instance / `LibraryFileId` and merges nav cards per file, so multi-page artworks navigate correctly (#25).
- Deleting closes the viewer tab showing the file and removes it from other tabs' navigation lists (#25).
- `LoadChipsAsync` replaces tag chips instead of appending; source links are limited to http/https via `LibraryLinks.SourceUrlFor` (#25).

### Added

- `tests/Pikura.Avalonia.Tests` (39 tests); `LibraryRepository.SearchAsync` is virtual for tests (#25).

## [2.6.6]

### Fixed

- `LibraryViewModel` is a singleton; `InlineArtworkViewer` looks up library files through `LibraryIndexService.Repository` instead of resolving a new view model per lookup (#24).
- Library scroll paging triggers on distance to the bottom instead of `ExtentDelta.Y > 0`, and waits for the first page before paging (#24).
- Gallery defers `FilteredArtworks` rebuilds during batch adds (`DeferFilterRebuild`), so cached-artist restore, Load More and recent works rebuild once (#26).
- Gallery load-more failures are caught and reported in the status bar; auto-load backs off 30 s after HTTP 429/503 and 5 s after other errors.

### Improved

- Fullscreen artwork strip uses `VirtualizingStackPanel` and loads thumbnails nearest the current artwork first.
- Fullscreen page thumbnails load 4 at a time, nearest the current page first.

## [2.6.5]

### Fixed

- Update downloads are written to `.part`, verified against the GitHub asset `size` and `digest` (SHA-256), then moved into place with a `.sha256` record; unverified or partial files are discarded on startup, on update check and before install (`UpdateCheckService.IsVerifiedDownload`).
- Update downloads retry transient failures up to 3 times and fail on a 60 s stall.

## [2.6.4]

### New

- History R-18 filter (All / Hide / Only, filtered in SQL) and Blur R-18 toggle, persisted (`HistoryR18Filter`, `HistoryBlurR18`).
- Fullscreen R-18 filter for the artwork strip and ← / → (`FullscreenR18Filter`), shown only when R-18 mode is on and the source contains R-18 works.
- `SearchableComboBox`: type-to-filter for Library artist, folder, character and series dropdowns.
- Analytics: Most Viewed Artists from viewed history (`GetTopViewedArtistsAsync`).

### Improved

- History calendar blacks out (fades) dates with no viewed history.
- Pages ↔ autoload and items-per-page changes keep the topmost visible item in view and open its page (`ScrollAnchor`) across Gallery, Rankings, Search, History, Collections and Pixivision.
- Fullscreen: cached page lists, parallel preview/original fetch, off-thread decode, recent decoded originals kept by device tier, directional prefetch of the next artwork, `PixivImageLoader.IsCached`.
- Fullscreen page grid upgrades tiles to Large (1200 px) and reuses the current original; page indicators sit above the artwork strip.

### Fixed

- Search and Gallery reset to page 1 on mode/page-size changes; Rankings/History reopened a stale page; Collections and Pixivision autoload restarted from page 1 (Pixivision also cleared the active source); Pixivision mode switches replaced date-filtered results.
- Page-grid thumbnails could be downgraded by a later lower-resolution load.
- History R-18 visibility updated from a background settings thread.

## [2.6.3]

### Improved

- Fullscreen strip: artist entries can load that artist into the Gallery (restored tabs adopt the loaded gallery list); → at the end of a single-artwork tab does the same.
- Strip outlines and scrolls to the current artwork; defaults to the active tab (or the current artist) rather than "This submission".
- Leaving fullscreen restores the side panel to the last page viewed.
- Ugoira zoom and pan in fullscreen.
- → past the last loaded artwork loads the next page; Esc closes the page grid before fullscreen.
- Strip text localized (en/ja/zh/ko).

### Fixed

- Viewer nav lists and the fullscreen strip used the paginated Gallery page; they now use the full filtered, sorted list (`NavigableArtworks`).
- Load all offered without a selected artist; Load all hidden while the Gallery was loading.
- Arrow keys limited to one artwork after opening the strip; arrow keys and strip clicks now share one navigation path.

## [2.6.2]

### New

- Library template rename for selected files or all filtered results, with editable templates, token picker, preview, collision numbering, sidecar moves, index updates, empty-folder cleanup, library-root safety and Undo.
- `%character%` and `%series%` filename tokens from AI tags.
- Library artist dropdown (with counts) and folder filter (includes subfolders).
- AI tagger content rating stored; files without pixiv info count as R-18 when rated explicit. pixiv's rating takes precedence.

### Improved

- Find original uses SauceNAO's web search when no API key is set (and when a key lacks API access), skips the slow Danbooru tag lookup, and opens SauceNAO's results page in the browser. Viewer button shows progress and the result.

## [2.6.1]

### New

- Pixivision search (pixivision.net `/s/?q=`) with paging, active-search chip, client-side category filter and date range on results.
- Clickable article tags open pixivision tag pages (`/t/{id}`); older entries without tag ids search by name.
- Recent Pixivision searches (last 10).
- Viewed-article history grouped by day (last 500) with filter, remove, pause and clear.

### Improved

- Saved Articles hides the feed's category, date, Featured and pager controls; Saved and History honour Grid/List and card size and have a title/tag filter.
- Back from an article returns to Saved, History or search results.
- Translated "Save for later" button.

## [2.6.0]

### New

- Quick Setup wizard shown once after the splash (existing users once after updating): language, pixiv sign-in, downloads with template presets/tokens/path preview, existing-file handling, notifications, content filters, appearance, startup/tray/updates, optional Hoshi and anime tagger installs; Settings → About → Run setup again.
- Accent colour setting with eight presets and a Windows System accent that follows changes.
- Popup viewer page bar and all-pages grid; Popup opens at the current page.
- Hoshi follows the app language: language instruction in the prompt, translated quick-action requests and notes.

### Improved

- Live language switching across all screens, status messages, side panel, Settings, download queue and Hoshi; localized History dates.
- Pixivision reloads in the new language immediately.
- Fullscreen opens at the current page; translated Blocklist scope options.

### Fixed

- AI filter treated pixiv `aiType` 1 ("not AI-generated") as AI; only `aiType` 2 is filtered now (feeds and downloads).
- Blank side panel after opening an artwork from a Hoshi chat and navigating back.

## [2.5.2]

### Fixed

- Natural-height cards overlapped the next column in Rankings, Viewed history and Discover artist works; cards now take their column's width.

## [2.5.1]

### Fixed

- Pixivision article list, Monthly Ranking/Featured sidebar and related articles were empty after pixivision.net switched to absolute article links.
- Returning from an article to an empty Pixivision list reloads it instead of showing the article's status.
- What's New no longer reappears on patch updates.

## [2.5.0]

### New

- Library: indexes downloads and existing download folders; full-text search (incl. Japanese/Chinese), folders, Character/Series filters, exact and similar duplicate finder, metadata backfill, reverse search.
- Background AI tagging of the Library (pauses while Hoshi answers).
- Hoshi chat history in a local database with search, pinning, folders, archive, filters, grouping and cleanup; existing chats migrate automatically.
- Hoshi conversation memory, artwork awareness and actions (search, similar art/artists, open, download, favourite, suggest tags).
- Stop button for Hoshi answers.
- GPU acceleration: DirectML tagger with CPU fallback, optional integrated GPU for Ollama, Auto/GPU/CPU setting.
- Touch and pen support with a touch mode.
- Resumable downloads, always-on rate-limit backoff, visible retry countdowns.
- Artwork metadata export (CSV/TSV/JSON/text).
- Collage picker and fullscreen navigation strip.
- Full Japanese, Chinese and Korean translations with live language switching.
- Velopack installer with delta updates on Windows, with one-time migration from the old installer.

### Improved

- Hoshi: answers stay with their chat, chats start on request, per-chat images incl. downloaded files, Similar Artists thumbnails, smoother streaming, smaller images for Describe.
- Recommended -instruct models and a warning for thinking models.
- Optional tab restore, remembered viewer panel state, scrollable info row.
- Background overlays accept pixiv IDs/links and bulk input.
- Faster, crash-safe settings saves; faster Library hashing and thumbnails; off-UI-thread image decoding; prioritised viewer images.
- Consistent buttons, light-mode contrast, full-width Natural rows, centred touch-mode text.
- Cached followed-artists list; resizable Pixivision sidebar.

### Fixed

- Ollama installer never launched without consent; Restart Now, restart banner and update-banner dismissal (#23).
- Clear message for blocked/intercepted networks, HTTP/3 fallback, retries after connection errors.
- Followed-artists index retry after startup network failure.
- Crash when opening an artwork from Hoshi on an unreliable connection.
- Empty replies from thinking models; Ollama model list on first try.
- Library thumbnails respect Blur R-18; Discover loading indicator.
- Bookmark thumbnails vanishing on next page; cropped portrait pages in the all-pages grid.
- Tab image reload flash; clipped History card dates; surprise migration prompt.

### Changed

- Removed the Bookmarks "Liked" tab (pixiv cannot list liked artworks).

## [2.1.0]

### New

- Collections: full support for Pixiv's collection-curation feature: browse Featured and All collections, open details, download selected/entire collections, bookmark collections, and post/read collection comments.
- Collage: open selected artworks as a single, unique collage tab; add or remove individual images; download the whole collage.
- Pixiv-connected actions: likes, public/private bookmarks, follows/unfollows, views, comments, replies, stickers, and Pixiv emoji now operate on your real Pixiv account.

### Improved

- Chrome-style drag-to-reorder for inline viewer tabs — tabs now lift and neighboring tabs slide aside smoothly as you drag.
- "View in new tabs" support across Gallery, Discover, Rankings, Pixivision, Bookmarks, Search, and Collections.
- Bookmarks now includes every artwork you've liked on Pixiv (even ones that aren't bookmarked) alongside your public/private bookmarks and bookmarked collections.
- Search now has a History dropdown so you can jump back to a previous search (your last 25 queries, with the filters used at the time). Click outside it to close.
- Search now surfaces Popular Tags as clickable chips so you can search by tag with one click.
- Synchronization updates immediately across the gallery, Discover, Rankings, Search, Pixivision, bookmarks, and the inline viewer.
- Public artwork statistics reflect Pixiv's public like, bookmark, and view counts.
- Comment threads support correct-thread replies, text and sticker comments, Pixiv custom-emoji shortcodes, and deletion of your own comments after confirmation.
- Refined light and dark themes with improved contrast, button hover rounding, and better caption-button visibility.
- System theme mode now follows the OS light/dark preference correctly and updates live when the system theme changes.
- Feature highlight screenshots updated to show the refreshed UI, themes, and new Pixiv-connected actions.
- Collections tile context menu now has an "Open on pixiv.net" link alongside Copy collection link.
- Windows uninstaller can now fully remove Pikura (settings, saved Pixiv login, download history/database, cached images, and any downloaded AI tagging models) or keep that data in place for a future reinstall.

### Fixed

- Pixivision Monthly Ranking/Featured sidebar banners were unreadable in light/dark mode; both now use a fixed black background with white text.
- Updated the Pixiv-connected actions preview GIF used on the feature highlights page.
