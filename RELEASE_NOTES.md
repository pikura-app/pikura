## Pikura 2.9.4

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

## Pikura 2.9.3

🎄🕎🎆❄️🎉 Happy Holidays to everyone — Merry Christmas, Happy Hanukkah, Happy Festivus, and Happy New Year! Thank you for using Pikura.

### New Features

- **Chrome-style Tab Groups & butter-smooth drag reordering**: organize Gallery Artist tabs, Inline Viewer tabs, Pixivision articles, and Search tabs into colored collapsible groups with Chrome-style underlines and zero-gap collapsed pills. Drag single tabs or entire groups smoothly without reloading, multi-select with `Ctrl`/`Shift`-click, and right-click artworks or Followed Artists across any view to open independent instances or add/copy into one or multiple groups.
- **Group-aware batch downloads & notifications**: download a single tab, multi-selected tabs, an entire colored group into its own folder, or multiple groups at once — with **All**, **Per-Artist**, and **Global round-robin** caps for Artist groups and group-aware desktop/in-app notifications showing the group name and progress.
- **Zero-429 persistent disk caching & instant full-res switching**: open Viewer tabs, Collages, artwork pages/details, and Artist gallery snapshots persist across restarts under `%LOCALAPPDATA%\Pikura\metacache\` so rebooting restores tabs instantaneously with zero redundant Pixiv requests, while an 80-artwork in-memory LRU cache keeps full-resolution artworks instant when switching back.
- **Settings → General → View What's New**: reopen the 9-page Feature Highlights slideshow anytime (with `←` / `→` / `Esc` keyboard navigation and new Chrome drag & Artist/Viewer tab recordings).

### Changes

- **Upgraded Fullscreen Viewer**: moved the **Artworks** toggle to the centered top edge with 2.5s cursor-inactivity auto-hide (stays visible while hovered or while the strip is open), enforced strict Tab Group and Artist Gallery source scoping, locked **Load more** and arrow-key paging to the active selection, and translated vertical mouse-wheel scrolling over the bottom thumbnail/page strips into smooth horizontal scrolling instead of zooming.
- **Toolbar & layout controls**: added an Expanded (default) / Condensed Gallery toolbar toggle in Settings, a compact left `⊞` Tab Groups trigger, and automatic inclusion of local release notes in **View Changelog** for pre-release/offline builds.

### Fixes

- **Window Maximize / Restore persistence & restore button**: fixed `Maximized → Normal` re-entrancy that overwrote normal bounds with full-screen dimensions and prevented restoring, persisted maximized/normal state immediately on toggle so it survives restarts and rebuilds, and updated the caption tooltip between **Maximize** and **Restore**.
- **Hover cursor flicker**: scoped artwork card hover styles (`Border.artworkCard`) and unified `Hand` cursors across Gallery, Rankings, Search, Bookmarks, and Pixivision.
- **Context menus, multi-select & privacy**: hardened single-instance right-click menus across all views, fixed multi-select cleanup on group actions/deselection, and auto-pruned temporary Windows toast thumbnails (`%TEMP%\pikura-thumb-*`) after expiry and on app shutdown.

## Pikura 2.9.2

### New

- **Multiple merged 2-tab Split View pills**: split any two tabs into a merged Chrome-style pill and keep multiple independent split-view pairs open simultaneously for 1-click switching.
- **Split View menus**: right-click any tab for **Open in Split View** (pick any open tab or a new section) and right-click any merged split pill for **Arrange split view** (**Separate views**, **Close left/top view**, **Close right/bottom view**, **Show stacked / side-by-side**, and **Reverse views**).
- **Tab Groups in Gallery, Pixivision & Search**: organize Gallery artist tabs, Pixivision open-article tabs, and Search tabs into colored, collapsible Chrome-style groups (left-click pill to collapse/expand; right-click to rename, recolor, ungroup, or close group).
- **Full restart persistence**: Workspace tabs, merged Split View pairs (including stacked/side-by-side layout), and Gallery, Pixivision, and Search tabs & Tab Groups are remembered across restarts.
- **Tab behavior & Settings**: normal clicks on Pixivision articles open in place while right-click → **Open in New Tab** creates a tab (preserving the current article as a tab too), and **Settings → General → Automatically switch to newly opened tabs** lets you choose whether context-menu tabs open in the foreground or background.
- **Responsive Split View toolbars & polish**: Library, Gallery, Rankings, and Search toolbars auto-wrap when cramped, `+` / `Split` stay beside the latest tab, the active tab is clearly highlighted, and inactive tab context menus stay solid and opaque.

## Pikura 2.9.1

### Changes

- **Explicit workspace tab creation**: left-clicking items in the left sidebar now navigates in place instead of piling up new titlebar tabs. Open additional workspace tabs intentionally via the **`+`** button in the titlebar or by right-clicking any sidebar item (**Open in New Tab** or **Open in Split View**).
- **Updated documentation**: refreshed `README.md` and the Pikura Wiki with v2.9 features (Workspace Tabs, Split View, Collections/Collage, and Expanded Analytics).

## Pikura 2.9.0

### New

- **Workspace tabs in the titlebar**: open Gallery, Rankings, Collections, Search, or any other section as compact tabs right in the titlebar. Use `+` to open a section, middle-click or `×` to close, right-click to Pin/Unpin or Close Others, and switch instantly with `Ctrl+Tab` / `Ctrl+Shift+Tab` or `Ctrl+1..9` even with the sidebar collapsed.
- **Side-by-side Split View**: click **Split** in the titlebar (or right-click any tab → **Open in Split View**) to compare two sections side-by-side with a draggable divider. Entering Split View automatically collapses the main left sidebar for extra breathing room and restores it when you **Unsplit**.
- **Independent & responsive side panels**: each workspace section's **Show/Hide Panel** button now works independently so hiding the viewer in one split pane leaves the other untouched. Gallery's Followed Artists rail now collapses in one click, and narrow split panes automatically expand the open viewer to full pane width so it never clips into a tiny sliver.
- **Collection-named collages & downloads**: opening a collection as a collage names the collage tab after the collection (with `2`, `3` numbering for duplicates), and **Download Collage** saves into a folder with the collection's name.
- **Streamlined Collections & Collage layout**: the collection title, creator, Bookmark, Single folder toggle, and Download Collection CTA now share one top row while the URL/ID bar tucks behind a compact **Load** button. Collage tabs show a grid icon and item count badge, and **Download Collage** sits cleanly on the main viewer toolbar.
- **Expanded Analytics**: Analytics now tracks **Collages**, **Dic encyclopedia terms** (separated from Pixivision articles, with repeat-visit tracking and a **Top Dic terms** card), **Collections**, **Hoshi AI**, **Novel translations**, and **Searches**, with new breakdown cards and Total bar segments.

### Fixes

- **Badges & Tags in Collections**: toggling **Badges** and **Tags** now works across Fixed, Natural, and List layouts, and R-18/AI badges no longer overlap in List mode.
- **Less duplicate chrome**: removed the duplicate **Download Loaded** button in Collections, removed duplicate toolbar **Hide Panel** buttons in Gallery, Rankings, and Collections when the viewer panel is already open, and hid the single-image zoom `%` readout while in Collage grid mode.
- **Scoped collage opening**: opening a collage from Collections, Rankings, Pixivision, Search, Discover, or Bookmarks opens only that pane's side panel instead of also forcing Gallery's panel open.

## Pikura 2.8.0

### New

- **Artist tabs in Gallery**: open several artist galleries as tabs. Right-click an artist on any screen and choose Open artist gallery in new tab, or middle-click one in Gallery. New tabs open at the right end without leaving the gallery you're on, and an artist who already has a tab isn't opened twice. Each tab keeps its page, filters, sort and scroll position, also after a restart. Ctrl+Tab switches tabs.
- **Whole-episode novel translation**: Translate does every page of the episode, starting with the one on screen. Translations are saved per novel and translator, so a novel you read translated opens translated next time.
- **DeepL, Claude, ChatGPT and Gemini translators**: pick them in the reader's Translate menu or Settings › Hoshi › Translation. Each needs your own API key.
- **Hoshi for novels**: the reader's Hoshi button has Story, Characters, Themes and a question box. Each novel gets its own chat in the Hoshi tab with novel buttons (Story, Characters, Themes, Open novel), and the reader shows earlier answers. Continue in the Hoshi tab keeps the conversation going.
- **Hoshi on Claude, ChatGPT or Gemini**: Hoshi can run on a cloud model with your API key instead of Ollama on this PC. Pick the service at the top of the Hoshi tab and the model in Settings. Cloud replies arrive all at once, and Hoshi's built-in tools (such as library search) only work on this PC.
- **Settings › Hoshi**: the AI settings tab is now Hoshi, split into Chat, Translation, Tagging, Models and API keys. All keys (Claude, OpenAI, Gemini, DeepL, SauceNAO) are in one place.
- **Quick Setup, API keys step**: first-time setup has an optional step to choose where Hoshi runs, pick a novel translator and paste API keys. The What's New slideshow has the same fields for existing users.

### Fixes

- **Right-click on an artist** in Gallery opens the menu without opening their gallery.
- **The current artist's tab** shows even when only one gallery is open, and reopens that artist after a restart.
- **Viewer tabs** sit on their own row, with the ☰ button level with them.
- **Clearer controls**: an icon on every right-click menu row, Grid/List and Fixed/Natural switches, Info/Tags/Badges checkboxes on every screen (including Bookmarks and Collections), card checkboxes on hover, larger small text, grey tab × that turns red on hover, a visible keyboard focus ring, and Favorite/Download labels in Hoshi.

## Pikura 2.7.7

### New

- **Library, reworked**: Grid/List and Fixed/Natural are two switches, and the size slider is labelled. A Folders button opens the folder list, and a Filters button holds folder, year, dates, media type, orientation and R-18, with a count of active filters. AI tags and Pixiv tags share one row. Rescan, Fetch missing info, Tag untagged, Rename all results and Auto-tag are under More, and the bottom bar only appears for selections, jobs or messages.
- **History, Hide AI**: a toggle next to Blur R-18 hides AI-generated works in History. It is separate from Settings › Content Filtering, so you can keep AI works you've already viewed visible in History.
- **History, AI badge on older views**: History now saves whether a work is AI-generated, and looks up older entries on pixiv in the background.

### Fixes

- **Natural grids**: no longer drop a column and leave gaps on both sides at fractional display scaling or after a resize.
- **Library width**: the grid fills the window and its scrollbar sits on the right edge, the same as other screens.
- **Seasonal themes**: falling pieces fade out over buttons, text, tags and artwork.

---

## Pikura 2.7.6

### New

- **Settings, reorganized**: 11 tabs along the top: General, Appearance, Downloads, Files & Naming, Image & Animation, Content Filtering, Hoshi AI & Translation, Advanced, Accounts, Updates and About. Ugoira formats and metadata export now appear once each, and Updates saves as soon as you change it.
- **Appearance**: Color mode, Themes and Background overlay share one section. Quick Setup's Appearance step now has the Season, Holiday and Anime themes and a Background overlay switch.
- **Icons**: Settings › Appearance › Icons offers Standard, Coloured and Coloured tiles. Buttons, menus and tabs use one set of drawn icons instead of text symbols.
- **AI badge**: AI-generated works show an "AI" badge next to the R-18 badge on cards and in the viewer.
- **Filter AI-generated content** now applies on every screen. Search's own AI option is greyed out while it's on.
- **Analytics**: manga and Ugoira each get their own part of the total bar, a legend line and a count in Today. Recently viewed and Most viewed include them.
- **Side panel**: hiding the panel on one screen hides it on every screen, and it stays hidden when you come back.

### Fixes

- **Retry**: failed loads in Gallery's artist list, the viewer, fullscreen pages, Search, Rankings, novels, History, Pixivision, Dic, Collections and Hoshi now show a Retry button. Rankings also offers Previous day.
- **Empty and missing content**: deleted or private artworks and novels say they're unavailable, and the artwork tab offers Close. Search names the query that found nothing, Library offers Clear filters when no files match, and novels with no comments say so.
- **Fullscreen**: shows "Loading full-resolution image…" while the original downloads, and a note at the first or last work.
- **Download folder**: Pikura checks that it can save files in a new folder before using it.
- **Sign-in**: a failed sign-in in Settings › Accounts now shows the error.
- **Remove all data**: the confirmation warns when download jobs are running.
- **Novel jobs**: show per-chapter progress and a countdown while the translator is rate limited.
- **Readability**: error, success and warning text has its own Light and Dark colours, Hoshi chat bubbles follow Light/Dark, and the smallest text is 1px larger.
- **Display scaling**: per-monitor DPI awareness, and windows fit the screen at any scale.
- **Text**: more messages are translated into Japanese, Korean and Chinese, and English messages are shorter.
- **Library toolbar**: the file count lines up with the buttons, and selected view buttons are highlighted instead of greyed out.

---

## Pikura 2.7.5

### Fixes

- **Dic in installed copies**: opening Dic in a copy installed under Program Files showed "We couldn't create the data directory", because the hidden browser tried to save its data next to Pikura.exe. It now keeps it in `%LocalAppData%\Pikura\WebView2`. The pixiv login window uses the same folder.

---

## Pikura 2.7.4

### New

- **Download several novels at once**: in Rankings (Novels) and Search (Novels), tick novels and use **Download novels ▾** to save them together, or download every novel shown. Pick TXT, EPUB, PDF and/or DOCX, and optionally "Translated text". Each novel is saved as its own file in `Novels/<author>/`, and the downloads appear in Jobs.
- **Search tabs**: Search now has tabs, like a browser. Click **+** for a new search, or Ctrl+click or middle-click a tag to open it in a new tab. "Search in a new Search tab" is also on artwork tag menus. Each tab keeps its own query, filters, results and scroll position. Right-click a tab to close it, the other tabs or the tabs to its right. Open tabs come back after a restart and search again when you open them. Up to 10 tabs; tabs hidden for 2 minutes free their thumbnails until you return.

### Fixes

- **What's New after updating from 2.7.0 or 2.7.1**: the 2.7 highlights now appear once, since those versions still showed the old pages.
- **Release Notes button**: opens the notes for the version in the banner (including pre-releases), not whatever the latest stable release is.
- **Failed auto-download**: the banner with Download and Release Notes comes back instead of disappearing.
- **Check Now while downloading**: reports the download in progress instead of "You're up to date", and no longer restarts it.
- **Installed (Setup) builds**: with auto-download on, Pikura now waits for **Install & Restart** instead of restarting as soon as the download finishes.

---

## Pikura 2.7.3

### New

- **Translated novel downloads**: tick "Translated text" in a novel's Download menu to save the text already translated into the app's language, with Google Translate or Hoshi. Paragraphs, blank lines, page breaks, images and chapter headings are kept, and the file name ends in the language (for example `[en]`), so it doesn't replace the original download.

### Fixes

- **Selected chapters**: downloading selected chapters names the file after them, for example `(ch. 3–7)`, so it no longer overwrites the whole-series file.
- **Long series**: translated series downloads pace their requests to Google and wait when Google limits them. A retry continues where it stopped, and a deleted or private chapter is skipped instead of failing the whole series.
- **Jobs**: novel downloads show "Novel" and "files saved" instead of "Image" and "artworks downloaded".

---

## Pikura 2.7.2

### Improvements

- **What's New**: the welcome screen after updating now shows 2.7's features: themes and effects, novels, pixiv Encyclopedia, the Analytics overhaul and easier browsing.
- **Updates**: with auto-download on, a downloaded update shows one banner with Release Notes, Install & Restart and Later.

### Fixes

- **What's New**: the 2.6.0 highlights no longer appear after switching between versions.

---

## Pikura 2.7.1

### New

- **Super Saiyan God**: Goku and Vegeta in their Super Saiyan God forms join the Dragon Ball Super theme, with red colors, a red aura sprite and red embers.

---

## Pikura 2.7.0

Novels, pixiv Encyclopedia and a new Analytics page.

### New

- **Novels**: Rankings › Novels shows the daily, weekly and other novel rankings, including R-18. Novels open as tabs in the same viewer as artworks, with pages, Series, Comments, Like, Bookmark, Favorite and Save for later. Click a tag to search for novels with it.
- **Novel downloads**: download a chapter, selected chapters or a whole series as TXT, EPUB, PDF or DOCX. Each download is a job in Jobs.
- **Novel translation**: Translate turns the current page into the app's language with Google Translate or Hoshi, keeping paragraphs and spacing.
- **Dic**: browse pixiv Encyclopedia inside Pikura: popular, new and updated articles, categories, search, rankings, English and Japanese, saved articles and history.
- **Analytics**: totals, streaks, activity over time, time of day and weekday charts, and top artists, tags and downloads. Pick a period for the whole page or for each section, and see artworks, articles and novels separately.
- **Dragon Ball Super theme**: the Dragon Ball theme is now Dragon Ball Super and adds Super Saiyan Blue Goku and Vegeta, Ultra Instinct Goku, Beast Gohan, Broly, Beerus and Whis, each with its own colors, motif sprite and aura effect.
- **Tab menu**: right-click a viewer tab to close it, close the other tabs or close the tabs to its right.

### Improvements

- **Dic speed**: pages and articles load in parallel and are kept for 10 minutes, the next page loads in the background, and long articles appear a section at a time.
- **Themes**: open dropdowns and menus follow the current theme.

---

## Pikura 2.6.9

Smoother themes, fullscreen Load more that keeps your place, and Library card fixes.

### Fixes

- **Performance**: theme decorations and pixiv effects are much cheaper to draw, and stop animating while the window is minimized, closed to the tray, or the viewer is hidden (#27).
- **High Contrast**: borders stay white or black when a theme is on or turned off, and character effects resume right away after toggling them (#28).
- **Gallery artist list**: no longer re-centers while you click or scroll, opening an artist from a Rankings or Search tab keeps that tab's list, and pages can't be skipped during fast scrolling (#29).
- **pixiv effects**: turning ✨ on or off in fullscreen, another viewer or Settings updates every open viewer immediately (#30).
- **Fullscreen Load more / Load all**: loads the artist's gallery up to the artwork you're viewing, so it sits at its real position (e.g. 10 / 272), including tabs restored after a restart. The restored tab merges into the gallery instead of leaving a duplicate tab or source entry.
- **Gallery cards**: the selection outline is no longer cut off on the left.
- **Library cards**: thumbnails fill the card edge to edge like the Gallery, Natural mode fills the full width instead of leaving wide gaps, and the filter dropdowns fit their text.

### Improvements

- **Settings**: "Index downloaded files into the local library" moved to Storage & Naming. The duplicate threshold lives only in Library › Duplicates, labeled "Similarity (0 = identical, 7 = loose)".

---

## Pikura 2.6.8

Seasonal, holiday and anime themes, pixiv effect tags, and smoother "Open artist gallery".

### New

- **Themes** (Settings › Appearance › Themes): optional Season, Holiday and Anime themes recolor the whole app, with separate Light and Dark palettes. Decorations sit in the corners and fall gently; Intensity sets how strong they are, and each part can be turned off. Corner pieces and sprites move out of the way of buttons, text, tags and artwork.
  - **Seasons and holidays**: Spring, Summer, Fall, Winter, Halloween, Thanksgiving, Christmas, New Year and Valentine's Day, or Auto to follow the date.
  - **Anime**: Hatsune Miku, The Quintessential Quintuplets, Demon Slayer, Jujutsu Kaisen, Naruto, One Piece and Dragon Ball Z, each with an "All characters" option and the main cast in a cascading menu. Every character has its own colors, motifs, an original pixel-art motif sprite and a signature effect, such as lightning for Zenitsu, embers for Rengoku or the seven Dragon Balls for Goku.
  - **Combining themes**: when several are on, pick which one supplies the colors, mix their decorations, and optionally blend accents.
- **pixiv effect tags**: artworks tagged with a pixiv effect (e.g. `#pixivHalloweenEffect`, `#pixivSnow2024`) play a matching falling effect in the viewer and fullscreen, with an on/off button. Artworks without an effect tag are unchanged.
- **Pixivision articles per page**: Pages mode has a dropdown for 10, 20, 30, 50 or 100 articles.

### Improvements

- **Open artist gallery from a tab**: selects the artist, scrolls the artist list to them, jumps to the artwork in their gallery and outlines it; the viewer counter shows its real position instead of 1 / 1.
- **Gallery hover outline**: the card outline is drawn on all four sides.

All theme animations stay off with Reduce motion.

---

## Pikura 2.6.7

More Library fixes, contributed by @bailong-Hakuryu in #25.

### Fixes

- **Deleting files while scrolling the Library**: later pages no longer skip items after a delete. The preview tab of a deleted file closes, and other open tabs drop it.
- **Multi-page artworks in the Library preview**: Next/Prev now steps through every page (p0 → p1 → p2) of the same artwork.
- **Paging after a Rescan**: the Library loads the next page by itself once a scan or delete finishes, even when the first page fills the whole window.
- **Tag chips**: they no longer appear twice after reloading.
- **"Open source page"**: only opens web (http/https) links, and is hidden when an item has no web link.

### Internal

- New `Pikura.Avalonia.Tests` project with 39 Library browsing tests.

---

## Pikura 2.6.6

Fixes for Library paging, faster Gallery and fullscreen loading, and no more crash reports when Pixiv limits requests.

### Fixes

- **Library keeps loading as you scroll**: the grid sometimes stopped after the first 200 items; it now loads the next page whenever you reach the bottom (#24).
- **Library preview no longer slows down over time**: moving through artworks in the preview created a hidden copy of the Library each time, and each copy loaded thumbnails and stayed in memory (#24).
- **Switching back to an artist in Gallery is instant**: restoring cached artworks rebuilt the list once per artwork; it now rebuilds once (#26).
- **No crash report on Pixiv rate limits**: when Pixiv answered "429 Too Many Requests" while loading more of an artist's works, Pikura wrote a crash report and kept retrying on every scroll. It now shows a status message and waits 30 seconds before trying again.

### Improvements

- **Fullscreen artwork strip**: only the thumbnails you can see are created, so long lists open quickly, and thumbnails load starting from the artwork on screen.
- **Fullscreen page thumbnails**: multi-page works load page thumbnails 4 at a time, starting from the page you're on.

---

## Pikura 2.6.5

Safer in-app updates: an interrupted or damaged update download is no longer offered for install.

### Fixes

- **"The setup files are corrupted"**: if an update download was cut off, Pikura kept offering the partial file as "ready to install" and the installer rejected it. Downloads are now saved as a temporary `.part` file and only marked ready once their size and SHA-256 checksum match the release. Leftover or unverified files are discarded and downloaded again.
- **Checked again before installing**: Install & Restart re-checks the file and downloads a fresh copy if it has changed or is incomplete.
- **Retries**: a dropped or stalled connection (no data for 60 seconds) is retried up to 3 times, and a failed download now shows "Download failed" instead of "ready to install".

> If you're updating from 2.6.4 or earlier and see "The setup files are corrupted", delete `%TEMP%\Pikura-update-*.exe` and restart Pikura, or install `Pikura-2.6.5-Setup.exe` from this page.

---

## Pikura 2.6.4

Faded empty days in the History calendar, R-18 filters and blur, type-to-filter Library dropdowns, faster and sharper fullscreen, Pages / auto-scroll that keeps your place, and Most Viewed Artists in Analytics.

### New Features

- **History R-18 filter and blur**: **All / Hide R-18 / R-18 only** and a **Blur R-18** toggle in History's action bar, both remembered. Counts, Grouped/List views and the calendar follow the filter. Hidden when R-18 mode is off.
- **Fullscreen R-18 filter**: in fullscreen's **Artworks** strip, show all, hide R-18 or show only R-18 works; ← / → skip what's filtered out. Only offered when the list actually contains R-18 works.
- **Type to filter in Library**: the Any artist, All folders, character and series dropdowns open with a "Type to filter…" box; arrow keys and Enter pick a result.
- **Most Viewed Artists** in Analytics: your top artists by how many of their artworks are in your History.

### Improvements

- **History calendar**: days with nothing in your History are faded and can't be picked, as you move between months.
- **Pages / auto-scroll keep your place**: switching modes, or changing items per page, keeps the artwork you were looking at in view and opens the page it's on, in Followed Artists, Rankings, Search, History, Collections and Pixivision.
- **Faster full quality in fullscreen**: originals you've opened before show straight away, the full-quality image downloads alongside the preview, large images are decoded in the background instead of freezing the window, and the next page and artwork are prepared ahead of time.
- **Sharper "All pages" grid**: multi-page tiles load at 1200 px, and your current page reuses the full-quality image.
- **Page numbers above the artwork strip**: for multi-page works in fullscreen, while the strip is open.

### Fixes

- Switching Search or Followed Artists to Pages, or changing items per page, jumped back to page 1.
- Switching Rankings or History to Pages reopened an old page instead of where you'd scrolled to.
- Collections' "Load more" mode and Pixivision's auto-scroll restarted from the top; Pixivision also cleared its search or tag filter.
- A multi-page tile in the "All pages" grid could be replaced by a blurrier copy.

---

## Pikura 2.6.3

Fullscreen viewer fixes: Load all, the artwork strip, arrow keys, ugoira zoom, and restored tabs.

### Improvements

- **Restored tabs reach their artist's gallery**: a tab reopened at startup only remembers its one artwork. In fullscreen, the artist's entry in the artwork strip now offers **Load more / Load all**, which loads that artist into the Gallery; the tab then follows the artist's works (counter, ← / →). Pressing → at the end of such a tab does the same.
- **The artwork strip follows you**: the artwork on screen is outlined and scrolled into view, and the strip opens on the tab you're viewing instead of a single thumbnail.
- **Back to the same page**: leaving fullscreen turns the side panel to the page you ended on.
- **Animated (ugoira) artworks** can be zoomed with the mouse wheel and dragged in fullscreen.
- **→ at the end of the loaded artworks** fetches the next page and keeps going.
- **Esc** closes the all-pages grid first, then fullscreen.
- The artwork strip is translated.

### Fixes

- **Load all** in the fullscreen strip showed nothing new when the Gallery uses pages: the strip and viewer only ever received the page on screen. They now cover every loaded artwork that matches your filters, which also lets the viewer's arrows go past the current Gallery page.
- **Load all** no longer appears where it can't load anything (Recent works, searches), and no longer disappears when the Gallery is already loading.
- Opening the artwork strip no longer stops ← / → from moving between artworks.

---

## Pikura 2.6.2

Rename your Library files from templates, filter by artist and folder, R-18 detection from AI tags, and a Find original that actually searches.

### New Features

- **Rename files**: rename selected files (**Rename (N)**) or every file matching your filters (**Rename all results…**) using the folder and filename templates from Settings. Edit the templates for one rename, insert tokens, preview old → new names with a summary of what's skipped or unchanged, then **Undo** if needed. Name clashes are numbered, `.tags.txt` sidecars move with their files, empty folders are cleaned up, and files never leave their library folder.
- **New tokens**: `%character%` and `%series%` from AI tags, for downloads and renames.
- **Artist and folder filters**: an **Any artist** dropdown with file counts replaces the Artist ID box, and **All folders** filters to a folder and its subfolders.
- **R-18 from AI tagging**: files without pixiv info count as R-18 when the AI tagger rates them explicit, for Include R-18, blur and the separate R-18 folder. pixiv's own rating still wins when it's known. Already-tagged files are re-tagged in the background to get a rating.

### Improvements

- **Find original** searches SauceNAO from inside Pikura, with no API key needed. A match saves the pixiv ID and opens the artwork, and SauceNAO's results page for that search opens in your browser. Progress and results show under the viewer's Find original button too.

---

## Pikura 2.6.1

Search, history and tags for the Pixivision tab.

### New Features

- **Pixivision search**: search pixivision's articles from the box at the top, with page controls. A chip shows the active search; ✕ returns to the normal feed. The category buttons and the date picker filter the results.
- **Clickable tags**: click any tag on an article card to see pixivision's articles with that tag.
- **Recent searches**: the search box remembers your last 10 searches; remove one or clear them all.
- **Viewed-article history**: a new 🕘 History button lists the articles you've opened, grouped by day (last 500). Filter it, remove single articles, pause recording, or clear it all.

### Improvements

- **Saved Articles** no longer shows the feed's category bar, date picker, Featured sidebar and page controls. Saved and History follow Grid/List and the card size, and both have a filter box for titles and tags.
- Going back from an article you opened from Saved, History or search results returns you there.
- The "Save for later" button is translated.

---

## Pikura 2.6.0

Quick Setup to get you configured in a minute, accent colours, page controls in the Popup viewer, and language switching that reaches every screen, Hoshi included.

### New Features

- **Quick Setup**: a step-by-step setup opens once after the splash screen: app and pixiv content language, pixiv sign-in, download folder with folder/filename presets, tokens and a live example path, what to do with existing files, download notifications, content filters, appearance, startup, tray and update checks, and optionally Hoshi (Ollama vision model and anime tagger, installed with one click). Existing users see it once after updating; run it again any time from Settings → About.
- **Accent colours**: choose Pikura blue, indigo, purple, pink, red, orange, green or teal in Settings → Appearance. On Windows, **System** follows your Windows accent colour and updates when you change it.
- **Pages in the Popup viewer**: the Popup opens on the page you were viewing, with a page bar to step through or jump to pages, and an **All** button that shows every page as a grid.
- **Hoshi speaks your language**: Hoshi answers in the app language unless you write to it in another one. Describe, Tags, R-18 and Describe all pages ask in your language, and Hoshi's own notes are translated.

### Improvements

- Changing the language now updates every screen immediately: labels, status messages, the side panel, Settings options, the download queue and Hoshi. History uses your language's date format.
- Pixivision reloads articles in the new language straight away, including an open article.
- Fullscreen opens at the current page of a multi-page work.
- The Blocklist scope options are translated.

### Fixes

- **Hide AI-generated works hid normal art**: works that the artist marked as *not* AI-generated were hidden too. Only works pixiv labels as AI-generated are filtered now, in feeds and when downloading.
- Opening an artwork from a Hoshi chat with **View Artwork** and going back no longer leaves the side panel blank.

---

## Pikura 2.5.2

A quick fix release for Natural-height layouts.

### Fixes

- **Overlapping cards in Natural mode**: in Rankings, cards could spill over the neighbouring column when the grid fitted in an extra, slightly narrower column. Cards now size to their column. The same fix applies to Viewed history and to an artist's works in Discover.

---

## Pikura 2.5.1

A quick fix release for the Pixivision tab.

### Fixes

- **Pixivision showed no articles**: pixivision.net changed how its pages link to articles, so Pikura found only one article per page and the Monthly Ranking / Featured sidebar stayed empty. Article lists, the sidebar, related articles and cards inside articles all load again.
- Returning from an article to an empty Pixivision list now reloads it, instead of showing the last article's "featured artwork(s)" count.
- The What's New screen no longer reappears after small patch updates such as this one.

---

## Pikura 2.5.0

The biggest update since 2.0: a local Library for everything you've downloaded, a rebuilt Hoshi with GPU acceleration, touch and pen support, full Japanese/Chinese/Korean translations, and far more reliable downloads and networking.

### New Features

- **Library**: Pikura now indexes every file you download, plus a one-time scan of your existing download folders. Search titles, artists, pixiv tags and AI tags (Japanese and Chinese included), browse by folder, filter by Character and Series, find exact and visually similar duplicates and move them to the Recycle Bin, fetch missing metadata, and reverse-search any image.
- **Background AI tagging**: untagged Library images are tagged automatically in the background. It pauses while Hoshi is answering and can be paused or switched off.
- **Hoshi chat history**: chats now live in a fast local database: instant startup, search, pinning, folders, archive, All / Pinned / Archived filters, grouping by date or type, automatic cleanup and a storage panel. Existing chats migrate automatically.
- **Hoshi knows and does more**: Hoshi remembers each conversation, knows the details of the artwork you're viewing, and can act for you: search pixiv, find similar art and artists, open artworks and galleries, download, favourite and suggest tags.
- **Stop button for Hoshi**: cancel a long answer at any time; whatever was written so far is kept.
- **GPU acceleration**: the anime tagger runs on your GPU through DirectML (about 3× faster in testing) and falls back to the CPU automatically. Hoshi can optionally use integrated GPUs such as Intel Arc through Ollama. New Auto / GPU / CPU setting.
- **Touch and pen support**: tap vs. scroll, pinch to zoom, free drag, page flicking, and a dedicated touch mode.
- **Resumable downloads**: interrupted downloads continue where they left off. pixiv rate limits are always waited out, with visible countdowns and a Retry now button.
- **Metadata export**: export artwork metadata as CSV, TSV, JSON or text from the Gallery or History, or automatically alongside every download (opt-in).
- **Collage picker**: add artworks to any open collage, several at once, or a new one from the Add to Collage menu.
- **Fullscreen navigation**: jump between the current submission, collages, open tabs or an artist's gallery from a thumbnail strip.
- **Fully translated**: the entire interface is available in Japanese, Chinese and Korean, and changing the language applies instantly without a restart.
- **Faster Windows updates**: a new Velopack installer with small delta updates. Existing installs are offered a one-time migration that keeps all your data.

### Improvements

- **Hoshi**: answers stay in the chat they were asked in, chats only start when you use Hoshi, each chat keeps its own image (downloaded files included), Similar Artists shows thumbnails, streaming is smoother, and Describe sends smaller images for faster answers.
- Settings recommends fast non-thinking (`-instruct`) vision models and warns when a slow "thinking" model is selected.
- Optional tab restore on startup; the viewer panel remembers whether it was hidden; the artwork info row scrolls on narrow windows.
- Background overlays accept pixiv IDs and links, and many entries at once.
- **Performance**: crash-safe background settings saves, faster Library hashing and thumbnails, image decoding off the UI thread, viewer images load ahead of background thumbnails, and fullscreen opens instantly.
- Consistent buttons, better light-mode contrast, Natural-height rows that fill the window width, and centred text in touch mode.
- The followed-artists list is cached for a faster start.
- The Pixivision Monthly Ranking / Featured sidebar is resizable.

### Fixes

- Pikura no longer launches the Ollama installer without asking (#23).
- "Restart Now" works, Settings no longer shows a restart banner just from being opened, and a dismissed update banner stays dismissed (#23).
- Networks that block or intercept pixiv now show a clear explanation instead of a raw SSL error; on in-flight and public Wi-Fi Pikura falls back to HTTP/3, and pixiv requests are retried after connection errors.
- The followed-artists index retries soon after a network failure at startup.
- Fixed a crash when opening an artwork from Hoshi on an unreliable connection.
- Hoshi no longer returns empty "…" replies with thinking models, and the Ollama model list is found on the first try after Ollama was idle.
- Library thumbnails respect the Blur R-18 setting.
- Discover shows a loading indicator instead of an empty page while loading.
- Bookmark thumbnails no longer vanish when the next page loads; portrait pages in the all-pages grid are no longer cropped.
- Switching back to an open tab no longer reloads the image; History card dates are no longer clipped.
- No more surprise installer-migration prompt.

### Changes

- The Bookmarks "Liked" tab was removed: pixiv offers no way to list liked artworks, so it couldn't be kept accurate. The Like button still works.

---

## Pikura 2.1.0

Collections, Collage, and Pixiv-connected actions — likes, bookmarks, follows, and comments now operate on your real Pixiv account, plus a refreshed light/dark theme.

### New Features

- **Collections**: full support for Pixiv's collection-curation feature: browse Featured and All collections, open details, download selected or entire collections, bookmark collections, and post/read collection comments.
- **Collage**: open any selection of artworks as a single unique collage tab, add or remove individual images, and download the whole collage. Viewer tabs, including the collage tab, persist and reopen across restarts.
- **Pixiv-connected actions**: likes, public/private bookmarks, follows/unfollows, views, comments, replies, stickers, and Pixiv emoji now operate on your real Pixiv account and stay in sync across the app.

### Improvements

- **Chrome-style drag-to-reorder** for inline viewer tabs — tabs lift and neighboring tabs slide aside smoothly as you drag.
- **"View in new tabs"** support across Gallery, Discover, Rankings, Pixivision, Bookmarks, Search, and Collections.
- **Bookmarks** now includes every artwork you've liked on Pixiv (even ones that aren't bookmarked) alongside your public/private bookmarks and bookmarked collections.
- **Search History dropdown** so you can jump back to a previous search (your last 25 queries, with the filters used at the time) — click outside it to close.
- **Search Popular Tags** shown as clickable chips so you can search by tag with one click.
- **Smoother sync**: likes, bookmarks, follows, and view counts update immediately across the gallery, Discover, Rankings, Search, Pixivision, bookmarks, and the inline viewer.
- **Public artwork statistics** reflect Pixiv's public like, bookmark, and view counts.
- **Comment threads** support correct-thread replies, text and sticker comments, Pixiv custom-emoji shortcodes, and deletion of your own comments after confirmation.
- **Refreshed themes**: light and dark modes have better contrast, rounded button hover highlights, visible caption-button hover states, and a working system-theme toggle that follows the OS preference live.
- **Feature highlight screenshots** updated to show the refreshed UI, themes, and new Pixiv-connected actions.
- Collections tile context menu now has an "Open on pixiv.net" link alongside Copy collection link.
- The Windows uninstaller can now fully remove Pikura (settings, saved Pixiv login, download history/database, cached images, and downloaded AI tagging models) or keep that data in place for a future reinstall.

### Fixes

- **Pixivision Monthly Ranking/Featured sidebar banners were unreadable in light/dark mode**: both now use a fixed black background with white text, matching pixivision's own styling.
- Updated the Pixiv-connected actions preview GIF used on the feature highlights page to the correct capture.

---

## Pikura 2.0.0

Pikura 2.0.0 is a **major release**: the biggest update yet, introducing three brand-new tabs, a new onboarding experience, and significant performance work across the app.

### New Features

- **Pixivision tab**: browse official Pixivision articles, artist interviews and featured spotlights without leaving the app; save articles, filter content, and go back to previous articles using the built-in calendar
- **Search tab**: global search across artworks, artists, novels and users with a single query
- **Viewed tab**: every artwork you open is remembered; scroll back through your history or use the built-in calendar to jump to any past day. Clear history from the past hour, day, week, month, year, or all time — or set it to clear automatically after a configurable retention window in Settings
- **Artwork background overlay**: use any artwork as a full-window background with per-image opacity, brightness, pan and zoom; cycle through up to five favorites
- **Gallery search**: search inside the gallery by tag, title, artist, caption, date range, R-18 mode, AI generation and more
- **Advanced filtering**: filter by AI generation, R-18 type, blocklist scope, tags, titles and artists independently in Gallery, Rankings, Discover, Search, Pixivision, Viewed and Bookmarks

### Performance Improvements

- Reduced memory usage and faster startup
- Smoother gallery scrolling
- More responsive download coordination
- Thread-safe animated image decoding with instant-display frame preloading

### Other Changes

- What's New onboarding splash showcasing new features on major updates
- GitHub Page link and View Changelog button on the About settings page
- Numerous bug fixes and UI polish throughout the app

---

## Pikura 1.8.5

Follow-up hotfix for bookmark pagination (issue #22 was still occurring after 1.8.4 for a different reason).

### Fixes

- **Private/public bookmarks still stalling pagination past ~96 items**: Pixiv's bookmarks endpoint occasionally returns a raw numeric JSON token for `works[N].id` (and related id fields) instead of a quoted string once you page deep enough into the list. The strict `string`-typed model threw a `JsonException` on that token, silently dropping the entire page and stalling pagination — a different root cause than the `lang=` fix shipped in 1.8.4. `BookmarkedArtwork.Id`, `BookmarkedArtwork.UserId`, and `BookmarkData.Id` now use a lenient converter that accepts either a JSON string or number.

---

## Pikura 1.8.4

Hotfix for bookmark pagination. Adds the `lang=` query parameter to Pixiv's bookmark AJAX endpoints so offset pagination no longer caps public/private bookmarks at ~96/144 images.

### Fixes

- **Bookmarks stopped loading after the first chunk**: `PixivClient.GetBookmarkedArtworksAsync`, `GetBookmarkedNovelsAsync`, and `GetRecentBookmarksAsync` now send `lang=` alongside `tag=` and `rest=`. Without this, Pixiv's server returns only the initial slice of bookmarks regardless of `offset`, causing the Bookmarks tab to stop at two pages for public (96 images) and three for private (144 images).

---

## Pikura 1.8.3

Local ONNX anime image tagger and a curated recommended-model catalog for Hoshi AI, plus a broad pass of Hoshi AI reliability, UI, and performance fixes.

### New Features

- **Anime image tagger (ONNX)**: new section in Settings → Hoshi AI lets you enable a local Danbooru-style tagger for accurate anime / Pixiv tag prediction. Supports WD SwinV2 Tagger v3, ML-Danbooru Caformer, and PixAI Tagger v0.9.
- **Curated recommended models**: one-click install chips for Ollama text and vision models, plus install buttons for ONNX anime taggers. Tagger models download from Hugging Face on demand.
- **Auto-tag downloaded images**: optional setting runs the selected ONNX tagger on every downloaded image and writes a sidecar `<filename>.tags.txt` file with predicted Character, Copyright, Artist, General, and Meta tags.
- **AI chat tag suggestions prefer the ONNX tagger**: the Hoshi AI panel's *Suggest tags* command uses the local tagger when enabled and installed, falling back to the vision model otherwise.
- **Hoshi AI in the inline viewer gets Similar Art / Similar Artists**: the compact Hoshi panel embedded in the artwork viewer now has the same recommendation actions as the full Hoshi tab.
- **Multi-page submission support for Hoshi AI**: a new "Describe all pages" option (via the Describe dropdown, which only appears once a multi-page submission is detected) runs the vision model over every page instead of just the one you're viewing.
- **"Full View" shortcut**: jump from the inline viewer's compact Hoshi panel straight to the full-size Hoshi tab, continuing the same chat session.
- **Device-aware performance scaling**: the app now detects available CPU cores and memory at startup and scales image-fetch concurrency, decoded-image cache size, and background fetch parallelism accordingly, instead of assuming a high-end desktop.
- **Real vector icons for the sidebar navigation**, replacing the emoji-glyph placeholders.
- **Click-to-enlarge on Hoshi's attached-image thumbnail**, since the compact strip preview is too small to see details on its own.

### Improvements

- **Hoshi AI settings reorganized** into two focused cards: Active models and Model management. All install, refresh, and model-management actions live under Model management.
- **Unified recommended models list**: Ollama text/vision models and ONNX anime taggers now appear together as chips. Hovering shows each model's category, description, and estimated size.
- **Active model selectors are now dropdowns**: choose the Ollama text and vision models from the list of installed models instead of typing names.
- **Tagger settings are conditional**: threshold, max tags, and auto-tag only appear after the selected ONNX tagger model is installed.
- **Installed models list now includes everything**: Ollama and installed ONNX anime taggers appear together, with category-appropriate actions (use for chat/vision/tagger, uninstall).
- **AnimeTaggerService tag-list support** now covers CSV, plain-text, and JSON tag files.
- **Hoshi AI answers artwork-title questions from Pixiv's real metadata** instead of letting the vision model guess from pixels alone (it has no access to the actual title and would otherwise hallucinate).
- **Smoother streamed chat responses**: tokens are now coalesced into UI updates roughly every 40ms instead of one dispatch per token, fixing stutter during long responses like Describe.
- **Hoshi's image preprocessing (resize/encode for vision queries) now runs off the UI thread**, so attaching a large image no longer momentarily freezes the window.
- **"Similar Art" / "Similar Artists" no longer misfire into each other** (a shared keyword-matching bug), and results are now shuffled/rotated across a larger pool instead of always returning the same picks.
- **Local Favorites star badge** repositioned to sit consistently at the top-right of a card (was overlapping the selection checkbox in one layout, and floating in an empty gap in others) and now renders as a proper vector icon instead of a plain glyph.
- **Windows Aero Snap / Snap Layouts / maximize no longer clip window edges** (Avalonia 12.0.3 → 12.1.0 upgrade, plus removal of a redundant legacy resize handler that was fighting the OS's native resize frame).
- **"View Artwork" from a Hoshi chat result** now opens the artwork in a **new viewer tab** instead of silently doing nothing, and works for both the full Hoshi tab and the compact inline-viewer Hoshi panel.
- **Top "View Artwork" button in the Hoshi tab** now uses the selected session's own artwork ID, so switching to another session no longer opens the previous session's artwork.
- **"Open URL" quick action** added to Hoshi chat results — opens the artwork or artist Pixiv page directly in the default browser.
- **"Hoshi is thinking…" indicator** now also shows in the inline viewer's compact Hoshi panel, not just the full Hoshi tab, so it's clear a request is actually in progress.

### Fixes

- **Tagger install progress** now reports percent and status correctly during ONNX model downloads.
- **App no longer hangs indefinitely when closing the main window**: fixed a UI-thread deadlock in the session-save-on-exit path.
- **Local-favorite thumbnails permanently failing to load** for artworks added via a Hoshi "Open" action (wrong Pixiv API field mapping) — existing broken entries are now automatically repaired the next time Local Favorites loads.
- **Followed-artists list fetch no longer fires unbounded concurrent requests** at every startup; it's now throttled and scaled to the device's capability.
- **Hoshi session duplication** now preserves the linked Pixiv artwork ID, so the top "View Artwork" button stays available on copied sessions.
- **Hoshi chat quick actions** now read artwork/artist IDs and the Pixiv URL directly from the message DataContext and use Avalonia's cross-platform `Launcher`, fixing cases where the buttons appeared but did nothing.

---

## Pikura 1.8.2

Per-artwork / per-page preset apply controls and batch download scope fixes.

### New Features

- **Per-artwork page selection**: the Download Preset dialog now shows a page-selection text box for each selected artwork so you can choose which pages to download (e.g. `1,3,5-6`; default `all`).
- **Per-page preset apply**: new Apply buttons in the page picker let you apply the current preset only to selected pages, while a separate button applies it to the whole artwork.
- **Preset download scope**: choose whether to apply presets to the original image, the processed image, or both.

### Improvements

- **Batch preset lookup correctness**: downloads now use the original artwork index for per-artwork and per-page preset lookups, so presets apply to the correct artworks even after filtering or sorting.
- **Explicit artwork/page selection parsing**: the manual download-artworks text box now supports strings like `1-3:1-2,5; 5:1,3`.

### Fixes

- **Mismatched preset application on filtered galleries**: `batchArtworkIndex` now references the original index instead of the filtered index.

---

## Pikura 1.8.1

Inline viewer navigation and tab-state improvements across Gallery, Rankings, Discover, and Bookmarks.

### New Features
- **First and last artwork controls**: Added `<<` and `>>` buttons for immediate navigation to the beginning or end of the active tab's artwork list.
- **Jump to artwork**: Enter an artwork position and press Enter to navigate directly to it.

### Improvements
- **Section-specific navigation totals**: Each viewer tab now keeps the artwork list and total from the section that opened it instead of inheriting Gallery's initial batch count.
- **End-of-list navigation**: Advancing from the last loaded artwork now loads more and continues to the next artwork automatically when more results are available.

### Fixes
- **Tabs preserved when filtering**: Applying tag filters or starting tag searches no longer closes existing viewer tabs.
- **Incorrect repeated `96 / 96` counters**: Reused tabs now update their source correctly, preventing Gallery synchronization from replacing Rankings, Discover, or Bookmarks navigation lists.
- **Rankings counters**: Rankings viewer tabs display and jump by the actual rank number instead of the filtered-list index.
- **Backward navigation after reaching the end**: Previous-artwork navigation now consistently uses the active tab's retained list.

---

## Pikura 1.8.0

Live settings, artist profile image downloads, 429 error recovery, and UI polish.

### New Features

- **Download artist avatar and banner**: new checkbox in Settings → Advanced → Download Behavior. When enabled, Pikura fetches the artist's full profile and saves `avatar.jpg` and `banner.jpg` to their folder before downloading artworks.
- **HTTP 429 error panel in viewer**: when Pixiv rate-limits an image load in the inline gallery viewer, a clearly-worded error panel with a Retry button is shown instead of a blank tile. Click Retry to reload without navigating away.
- **Fullscreen viewer keyboard navigation shows full resolution**: pressing arrow keys to move between artworks now correctly loads the full-size original image for each artwork, with canvas state fully reset between navigations.

### Improvements

- **Live settings for running download jobs**: Safe Mode, delay between downloads, retry count, and retry delay are now read from current settings at each use point. Toggling Safe Mode or adjusting delays mid-job takes effect at the next artwork boundary without restarting.
- **R-18 toggle button spacing**: Content mode (Off / Show / Only) and Type filter (Both / R-18 / R-18G) buttons have improved padding and spacing for a cleaner look.
- **Overwrite behavior button spacing**: Skip / Overwrite / Backup buttons match the improved toggle style.
- **Blocklist Add button spacing**: The gap between the text input and Add button in the Tags, Titles, and Member IDs columns is improved.

### Changes

- **Blacklist renamed to Blocklist**: the section label in Settings is updated to "Blocklist (block download)".

---

## Pikura 1.7.5

Download queue reliability, retry performance, and History date grouping.

### New Features

- **History — date-grouped, collapsible sections**: Completed, Failed, and Cancelled tabs now group download jobs by date with collapsible headers ("Today", "Yesterday", weekday, or full date). Each header shows the job count and can be clicked to expand or collapse the group. The list is fully virtualized so it stays performant with 1000+ history entries.

### Improvements

- **Retry speed for failed / cancelled jobs**: Per-target completion status is now persisted to the database immediately when each artwork finishes, so retrying a partially-completed job skips already-downloaded artworks instantly without re-fetching metadata.
- **Download behavior is now universal**: The Overwrite Mode setting (Skip / Overwrite / Backup) is applied consistently across all download types: gallery, bookmarks, discover, rankings, and scheduled artist downloads.

### Fixes

- **App freeze during "Download All"**: Queue placeholder job creation is now fully async; the UI thread is never blocked during large bulk-queue operations.
- **Downloads wouldn't start while others were running**: Removed RelayCommand auto-disable that was preventing new downloads from being queued while concurrent slots were occupied.
- **Queued jobs stuck as paused**: Fixed atomic slot-claiming so queued jobs correctly start as soon as a running slot becomes free, respecting the Max Concurrent Jobs setting.
- **"Select an artist first" error on loaded gallery**: Preserves the selected artist during followed-artist list refresh so navigation state is never lost.
- **Stuck loading spinner**: IsLoading is now correctly reset on cache hits when switching artist galleries.
- **Orphaned queued jobs on startup**: Stale Queued/Pending jobs from previous sessions are cleaned up on launch.

---

## Pikura 1.7.4

Quality-of-life fixes for bookmark sorting, cross-section viewer persistence, and crash report noise.

### Features

- **Bookmark sorting**: New sort dropdown in the Bookmarks toolbar lets you order by Newest Bookmarked (default/API order), Newest Posted, Oldest Posted, Title A→Z, Title Z→A, or Most Pages. Sorting is client-side and applies instantly across all three tabs (Public, Private, Local Favorites).

### Fixes

- **Viewer image blank when switching sections**: Navigating back to Bookmarks or Rankings when a viewer tab was already open left the image panel empty. Each section now forces the inline viewer to reload the current card on attach.
- **Stale crash report dialog**: The crash report dialog no longer appears for crashes older than 5 minutes or for XamlLoadException (which is a build-artifact issue, not a real app crash). The flag is cleared automatically in both cases.

---

## Pikura 1.7.3

Quality-of-life improvements to job naming, followed-artists loading reliability, and download job lifecycle fixes.

### Fixes

- **Followed artists — overlapping page fetch to prevent gap drift**: Pagination now steps by half the page size (24 instead of 48) so consecutive windows overlap. Artists that shift between pages mid-fetch due to Pixiv's unstable offset ordering are no longer missed. The shared deduplication set discards any duplicates introduced by the overlap.
- **Pause triggers "Completed" notification**: Pausing a job no longer double-fires the JobCompleted event. The ContinueWith handler now owns the event exclusively, preventing paused jobs from appearing in the Completed list.
- **Job restart loop after pause**: Pausing a job no longer triggers TryStartNextPendingJobAsync, which was causing the just-paused job (or another queued job) to restart immediately.
- **Cancel does not route to Cancelled list**: Fixed a JobStatus enum ordering regression introduced in 1.7.2 where adding Queued without explicit integer values shifted all existing database status codes by one, causing Cancelled jobs to be read as Failed, Paused jobs to restart as Running, and so on. All enum values now have explicit fixed integers.
- **Orphaned Queued/Pending jobs restart on launch**: Startup cleanup now cancels all Queued and Pending jobs from prior sessions, not just Running ones.

### Improvements

- **Descriptive download job names**: Artist download jobs now show the artist name instead of "Download N Artists". Single artist shows name and ID; 2–3 artists listed by name; 4 or more shows the first three names and a count of the rest.
- **Gallery job names include artist**: Downloading selected or all artworks from an artist's gallery now prefixes the job name with the artist's name (e.g. "ArtistName: 42 artworks").
- **Scheduled job names include artist**: Scheduled artist downloads show the same descriptive artist label in the job name.

---

## Pikura 1.7.2

Followed-artists pagination reliability, download queue status accuracy, and job lifecycle fixes.

### Fixes

- **Followed artists — missing artists after partial load (#18)**
  Fixed: sequential pagination was stopping early whenever Pixiv returned a short page
  (e.g. 46 instead of 48). Pixiv returns inconsistently-sized pages throughout the list,
  not just at the end, so a short page is not a reliable end-of-list signal. Pagination
  now only stops on a truly empty page or when `offset >= Total`. Also switched from
  parallel to sequential per-branch fetching so that page drift caused by follows/unfollows
  mid-fetch no longer causes missed or duplicated artists.

- **Download queue — incorrect initial job status**
  Fixed: `CreateJobAsync` had a dead-code branch (`startImmediately ? Pending : Pending`)
  that always saved jobs as `Pending` regardless of slot availability. A new `Queued`
  status has been added to `JobStatus` to distinguish jobs waiting for a slot from jobs
  about to start. The UI now shows **⏳ Queued** for waiting jobs and **⏳ Starting…**
  for jobs about to execute, with correct cancellable/resumable button visibility.

- **Pause triggers "Completed" notification**
  Fixed: `PauseJobAsync` was firing `JobCompleted` immediately after cancelling the task
  token, while `ContinueWith` was also about to fire it once the task actually ended.
  The double-fire caused paused jobs to appear in the Completed list. `PauseJobAsync`
  no longer fires the event directly — `ContinueWith` now owns it exclusively.

- **Job restart loop after pause**
  Fixed: the `ContinueWith` Paused guard was calling `TryStartNextPendingJobAsync()`
  before returning, which could pick up the paused job (or another queued job) and
  restart it immediately. Pausing a job no longer triggers the next-job dequeue.

---

## Pikura 1.7.1

Polish and bug-fix release covering job queue UX, download history, folder resolution, and selection controls across all views. Closes issues #18, #19, and #20.

### New Features
- **Select All / Deselect All**: Added to the main toolbar in **Gallery**, **Bookmarks**, **Discover**, and **Rankings**. "☑ Select All" is always visible; "☒ Deselect All (n)" appears whenever items are selected. Consistent across all four views.
- **Queue number badge**: Active job cards in History now show a numbered badge (1, 2, 3…) indicating their position in the running queue, updating dynamically as jobs start, pause, and complete.
- **Open Folder — multi-artist jobs**: "Open Folder" for Discover / Rankings / Bookmarks "Download Selected" jobs (which span multiple artists) now opens the **DownloadRoot** directly instead of one artist's subfolder.

### Improvements
- **Job queue ordering**: Running jobs are always sorted to the top of the Active list; Paused jobs appear next; Pending jobs at the bottom.
- **Pause / Resume responsiveness**: Pause and Resume commands update the UI optimistically before the async call completes, eliminating the visible lag.
- **Progress preserved across pause/resume**: Resuming a paused job reuses the existing VM so the completed/total counter and progress bar are never reset to zero. A fresh progress subscription is registered on each resume so events continue flowing.
- **Initial progress on resume**: An immediate progress event is emitted at the start of job execution so the counter is correct from the very first frame after resume.
- **Open Folder — artist-level resolution**: For single-artist jobs with multi-page subfolders or R-18 subfolders (`ArtistName/R-18/12345_Title/`), Open Folder now correctly walks up to the artist-level folder (the direct child of DownloadRoot), not the artwork subfolder.
- **Open Folder — legacy jobs**: Jobs downloaded before `output_folder` was tracked now fall back to searching DownloadRoot for a folder whose name contains the artist's user ID.
- **Gallery toolbar**: "☒ Deselect All" button added to the top toolbar (next to "Download Selected"), matching the existing bottom-area button.

### Fixes
- **Folder named by member ID only (closes #19)**: "Download Selected" (image ID) jobs were creating folders named `(141556065)` with no artist name. Root cause: `ArtworkDetailBody` had wrong JSON property names (`"id"` / `"name"` instead of `"userId"` / `"userName"`), so the artist name always deserialized as null and `%artist%` resolved to empty in the folder template. Fixed.
- **Output folder not saved for image ID jobs (closes #20)**: `DownloadArtworkAsync` never captured the saved file's directory and never set `job.OutputFolder`, so "Open Folder" never appeared for image-ID download jobs. Fixed by adding an `onOutputFolder` callback matching the pattern used by artist downloads.
- **R-18 badge overlapping checkbox in Bookmarks**: The R-18 badge was positioned top-left, colliding with the selection checkbox. Moved to top-right in both Fixed card templates, matching Gallery layout.
- **Blue selection highlight clipped in Bookmarks**: Selection border overlay was inside a `ClipToBounds` container and not visible. Restructured so the overlay sits outside the clipped border.

---

## Pikura 1.7.0

Safer downloads with a new Safe Mode toggle, reliable Linux sign-in via Playwright Chromium, Hoshi sidebar fixes, and a fix for incomplete followed-artists lists.

### New Features
- **Safe Mode (anti-suspension)**: New toggle in **Settings → Downloads → Download Behavior**, default OFF. When enabled, downloads run sequentially with 2–4 s jittered gaps between artworks, 300–800 ms between pages of multi-page works, 2–4 s between targets in multi-target batch jobs, and honor `Retry-After` headers with exponential backoff on HTTP 429/503 — so Pikura no longer trips Pixiv's "unauthorized access attempts" suspensions on long batch jobs.
- **Copy artist ID anywhere**: Added "Copy artist ID" to the inline viewer image context menu and to every gallery card context menu (grid + list, natural + fixed). The artist name in the inline viewer is now also a single-click copy target. Mirrors to both the OS clipboard and the in-app artist-ID queue.
- **Linux sign-in via Playwright Chromium**: Linux login no longer relies on WPE WebKit / libwebkit2gtk and no longer asks users to paste their PHPSESSID. A real Chromium window opens, the user signs in normally, and the session cookie is captured automatically. First-run downloads ~150 MB of bundled Chromium with a clear progress dialog; subsequent sign-ins are instant. Works on Ubuntu, Debian, Fedora, Arch, openSUSE, and other distros.
- **Pinned Chromium cache**: Playwright's Chromium is installed into a Pikura-owned cache directory so future upgrades don't silently re-download the browser when the existing install is still usable.

### Improvements
- **Inline viewer status feedback**: Copy actions now show confirmation in the status bar (e.g. *"Copied artist ID 12345 (Username)"*).
- **Manual PHPSESSID dialog**: Reworded as an emergency fallback with an explanation of why it's appearing; shown only if the Playwright Chromium install fails. Most users will never see it again.
- **Windows — Control Panel**: Pikura now shows its icon in Programs and Features (previously a generic placeholder). The version is also displayed without the leading "v". Upgrading from an old "Pixora" install? The new installer detects and offers to remove the old entry automatically.
- **Windows installer — old Pixora cleanup**: The installer scans the registry for any existing "Pixora" uninstall entry and offers to silently remove it before installing Pikura, so users don't end up with two entries in Programs and Features.

### Fixes
- **Linux — Chromium permission denied on launch**: Fixed: .NET's single-file extractor unpacks embedded binaries without the executable bit set on Linux. Pikura now runs `chmod +x` on its embedded Playwright `node` binary before every login attempt, preventing the `EACCES (13)` error that caused the Chromium window to never open and fall back to the manual cookie dialog.
- **Linux — Chromium login dialog threading**: Fixed: the Chromium install progress dialog and fallback manual-cookie dialog were being constructed on a background thread, causing a cross-thread `InvalidOperationException`. All Avalonia window creation is now correctly marshalled to the UI thread.
- **Followed artists — incomplete list (#18)**: Fixed: only 48 of N followed artists loaded. Root causes: (a) required Pixiv URL params (`tag=`, `acceptingRequests=0`, `lang=`) were missing, causing Pixiv to ignore `offset` and return the first page repeatedly; (b) the loader stopped paginating when `total` came back as 0 — sequential discovery is now used as a fallback; (c) the deduplication `seen` set was seeded without holding `seenLock`, creating a race condition where parallel page tasks could insert duplicate artists; (d) `GalleryViewModel` was never receiving a real `ILogger`: it inherited `NullLogger.Instance` from `ViewModelBase`, silently swallowing all `[FollowedArtists]` log lines; fixed by injecting `ILogger<GalleryViewModel>` via DI. Verbose `[FollowedArtists]` diagnostic lines are now confirmed working.
- **Hoshi sidebar — prompt bubble disappearing mid-response**: Fixed: clicking *Describe*/*Tags*/*R-18* showed the prompt briefly, then it vanished as the AI streamed its answer. The `SessionsChanged` event used by the account-switch handler was being raised by routine session create/delete/duplicate operations and wiping the active chat. It now fires only on actual account swaps.
- **Hoshi sidebar — "I don't have the ability to see the image"**: Fixed: Pikura wiped the AI's image bytes on every card switch and only repopulated them after the full-resolution image finished downloading. The quick-action buttons now have an instant thumbnail-byte seed plus a belt-and-suspenders fallback that re-fetches from the cache before sending a vision query.
- **Inline viewer — chat bubble race**: Assistant streaming chunks now marshal cleanly to the UI thread via `Dispatcher.InvokeAsync` instead of racing with the user prompt add from a background thread.

