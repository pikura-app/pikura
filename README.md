<div align="center">
  <img src="src/Pikura.Avalonia/Assets/pikura-logo.png" width="96" height="96" alt="Pikura logo"/>
  <h1>Pikura · ピクラ</h1>
  <p>A modern desktop client for Pixiv artwork. Browse, download, schedule and organise your collection.</p>

  [![Release](https://img.shields.io/github/v/release/pikura-app/pikura?style=flat-square)](https://github.com/pikura-app/pikura/releases/latest)
  [![License](https://img.shields.io/badge/license-GPLv3-blue?style=flat-square)](LICENSE)
  [![.NET](https://img.shields.io/badge/.NET-10-purple?style=flat-square)](https://dotnet.microsoft.com)
  [![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey?style=flat-square)](#download)

  <br/>

  [![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/mrplusultra)
  [![Support me on Patreon](https://img.shields.io/badge/Patreon-Support-FF424D?style=flat-square&logo=patreon&logoColor=white)](https://www.patreon.com/mrplusultra/join)

  <br/>
</div>

---

## Screenshots

![Pikura Gallery screenshot](.github/screenshots/new_gallery.png)
---

## Features

- **Workspace Tabs & Split View**: open any section (Gallery, Rankings, Collections, Search, etc.) as compact titlebar tabs with Pin/Unpin and `Ctrl+Tab` / `Ctrl+1..9` switching, or dock two sections side-by-side in **Split View** with independent & responsive side panels
- **Gallery browser**: browse your Pixiv feed and followed artists with a collapsible Artists rail, grid or list view, and an inline side-panel viewer with metadata, tags, and quick actions (Prev/Next, Artist, Popup, Copy, Favorite, Hoshi)
- **Bookmarks**: browse and manage your Pixiv bookmarks (public and private) in one place
- **Rankings**: browse daily/weekly/AI/male/female Pixiv artwork and novel rankings
- **Discover**: explore recommended and trending artwork from Pixiv
- **Library**: search everything you've downloaded by title, artist, pixiv tags and AI tags; filter by character and series; find duplicates; reverse-search images
- **Collections & Collage**: browse and download Pixiv collections with a streamlined header, Badges/Tags across Fixed/Natural/List layouts, and collection-named Collage tabs & downloads
- **Novels & Dic**: built-in novel reader with whole-episode translation (Google, DeepL, Claude, OpenAI, Gemini), novel downloads, Hoshi Q&A, and pixiv Encyclopedia (Dic) articles & terms
- **Pixivision, Search & Viewed history**: read Pixivision articles, search artworks/novels/users in separate Search tabs, and revisit everything you've opened
- **History**: view your previously downloaded artworks with timestamps
- **Analytics**: period-filterable charts, heatmaps, and breakdowns for views, manga, ugoira, downloads, pixivision articles, Dic articles & terms, collages, collections, Hoshi AI, novel translations, and searches
- **Image editor**: non-destructive adjustments (brightness, contrast, saturation, hue, temperature, tint, highlights, shadows, blur, sharpness), color overlay, opacity slider, and live GPU-accelerated preview; export to PNG with alpha preserved
- **Batch download**: download entire artist galleries, bookmark collections, or search results; paginates through Pixiv's API to honour your Max Results setting
- **Schedules**: set recurring auto-downloads with per-schedule content filters and tag rules
- **Content filters**: skip AI-generated, Manga, Ugoira, R-18, R-18G content globally or per schedule
- **Tag filters**: include/exclude artworks by tag
- **FANBOX support**: download FANBOX posts alongside Pixiv artwork
- **Multi-account**: switch between multiple Pixiv accounts from the sidebar
- **Per-account settings**: override download root, filename templates, and filters per account
- **Hoshi AI**: chat about artworks with a local Ollama vision model; organised chat history with folders and archive; Hoshi can search, download and find similar art for you
- **AI tagging**: local anime tagger (GPU-accelerated via DirectML) for automatic Danbooru-style tags
- **Resumable downloads**: interrupted downloads continue where they left off, with automatic rate-limit handling
- **Metadata export**: CSV, TSV, JSON or text, on demand or alongside every download
- **Touch & pen**: pinch zoom, flick between pages, and a touch mode
- **Languages**: English, 日本語, 中文, 한국어
- **Auto-updater**: checks for updates on startup, downloads silently in the background, and installs with one click
- **System tray**: runs quietly in the background with tray icon and notifications
- **Themes**: light, dark, and system-default mode

## Download

| Platform | Installer | Portable |
|----------|-----------|----------|
| **Windows** | [Pikura-windows.exe](https://github.com/pikura-app/pikura/releases/latest) (Velopack, delta updates) | [.zip](https://github.com/pikura-app/pikura/releases/latest) |
| **macOS** | [Pikura.dmg](https://github.com/pikura-app/pikura/releases/latest) | — |
| **Linux** | [.AppImage](https://github.com/pikura-app/pikura/releases/latest) | [.tar.gz](https://github.com/pikura-app/pikura/releases/latest) |

> **macOS note:** Pikura is not notarised. On first launch right-click → Open to bypass Gatekeeper.
>
> **Windows note:** the legacy `Pikura-*-Setup.exe` (Inno Setup) still ships only so older versions can auto-update once; new installs should use `Pikura-*-windows.exe` (Velopack: delta updates, per-user install).

## What's New in v2.9

- **Workspace tabs in the titlebar**: open Gallery, Rankings, Collections, Search, or any other left-menu section as compact titlebar tabs (`+` picker, Pin/Unpin, Close Others, middle-click close, and `Ctrl+Tab` / `Ctrl+Shift+Tab` / `Ctrl+1..9` switching even with the sidebar collapsed).
- **Side-by-side Split View**: dock any two workspace sections side-by-side with a draggable divider, pane swapping, and automatic main-sidebar collapse (restored on **Unsplit**).
- **Independent & responsive side panels**: each workspace pane's **Show/Hide Panel** button works independently, Gallery's Followed Artists rail collapses in one click, and narrow split panes (`< 620px`) expand the open viewer to full pane width instead of clipping into a sliver.
- **Collections & named Collages**: opening a collection as a collage names the collage tab (with duplicate numbering) and **Download Collage** folder after the collection; streamlined Collections header with a collapsible **Load** toggle, **Single folder** option, grid icon + count badge on Collage tabs, and working **Badges** / **Tags** toggles across Fixed, Natural, and List layouts.
- **Expanded Analytics**: tracks **Collages**, **Dic articles & terms** (separate from pixivision, with repeat-visit timestamps), **Collections**, **Hoshi AI**, **Novel translations**, and **Searches**, with new Total bar segments and period-filterable breakdown cards.

See the [full release notes](RELEASE_NOTES.md) and the [Pikura Wiki](https://github.com/pikura-app/pikura/wiki).

## Requirements

- A Pixiv account
- Windows 10+, macOS 12+, or a modern Linux distro
- No separate .NET installation needed. The download is self-contained

## Building from source

**Prerequisites:** [.NET 10 SDK](https://dotnet.microsoft.com/download)

```bash
git clone https://github.com/pikura-app/pikura.git
cd pikura
dotnet build src/Pikura.Avalonia/Pikura.Avalonia.csproj
dotnet run --project src/Pikura.Avalonia/Pikura.Avalonia.csproj
```

## Project structure

```
src/
  Pikura.Core/        # Business logic, API clients, download services
  Pikura.Avalonia/    # Avalonia UI: views, viewmodels, assets
tools/
  MakeIco/            # CLI tool to generate pikura.ico from SVG
  installer/          # Inno Setup script for Windows installer
  convert-icon.ps1    # SVG → ICO helper script
.github/workflows/
  release.yml         # CI: builds & publishes all platforms on git tag
```

## Releasing

```bash
git tag v1.0.0
git push origin v1.0.0
```

GitHub Actions builds Windows, macOS, and Linux automatically and attaches them to the release.

### Windows artifacts

| Artifact | Purpose |
|----------|---------|
| `Pikura-{ver}-windows.exe` | **Velopack** setup: per-user install, delta updates (new installs) |
| `Pikura-{ver}-Setup.exe` | Legacy Inno Setup installer, kept so pre-Velopack clients can auto-update |
| `Pikura-{ver}-windows-portable.zip` | Portable zip (legacy updater) |
| `releases.win.json`, `assets.win.json`, `*.nupkg` | Velopack update feed + full/delta packages (GithubSource reads these) |

- **Team roles**: committers and approvers: mrplusultra.
- **Privacy**: Pikura does not transfer information to networked systems unless the user requests it. The only network features are: pixiv/FANBOX API access when you sign in, the automatic GitHub update check (can be changed in Settings), Ollama on localhost, and AI model downloads initiated by the user.

## License

Pikura is free and open-source software licensed under the [GNU General Public License v3.0](LICENSE).
You may use, study, modify, and redistribute it, including commercially, as long as any distributed derivative is also released under GPLv3 with its full source code.

**Commercial licensing:** If you want to use Pikura's code in a closed-source or proprietary product, or otherwise need terms other than the GPL, a separate commercial license is available from the copyright holder. Contact [mrplusultra@outlook.com](mailto:mrplusultra@outlook.com).

© 2026 mrplusultra
