# Requirements: Pikura

> Single source of truth for what Pikura must do. Every flow spec traces back to a numbered requirement through its `**Covers:**` line. Changes to this file are dated edits; see the Change Log.

## Problem Statement

Pixiv fans browse, collect and read a lot of artwork and novels. The pixiv website loses your place, downloads one file at a time, and gives you little control over mature content or how your saved files are named and organised. Pikura lets you browse pixiv, read novels and keep a local collection on your desktop, at the pace of hundreds of items a session, without losing your place.

## The User

- **Who:** a pixiv user, signed in with one or more accounts, who opens Pikura most days and follows many artists.
- **Context:** a desktop or laptop (Windows, macOS, Linux), mouse and keyboard, sometimes touch or pen. Sessions run long and switch between browsing, reading and downloading. Downloads keep running in the background.
- **Standing accessibility requirements (always apply):**
  - WCAG AA compliance, especially text contrast and size, in every color mode and theme
  - Light mode, dark mode, system and scheduled modes
  - Font switcher: system default plus at least one dyslexia-friendly option
  - Scannable UI: structured layouts, short text, clear hierarchy
  - Full keyboard navigation of viewers and lists
  - Reduced-motion support for animated themes and effects
  - English, Japanese, Korean and Chinese interface text

## Emotional Core

Your collection stays where you left it, and Pikura does the tedious work in the background.

## Functional Requirements

- **R1:** The app lets the user browse their followed-artist feed in a grid and open any artwork inline beside it, keeping their place in the grid.
- **R2:** The app lets the user view an artwork fullscreen, move through its pages and to the next or previous artwork, with an optional R-18 filter.
- **R3:** The app lets the user like, bookmark (public or private) and favourite artworks and novels.
- **R4:** The app lets the user download an artwork, a multipage work or an animated (ugoira) work, named by their templates.
- **R5:** The app lets the user download in bulk: an artist's gallery, their bookmarks, rankings or search results.
- **R6:** The app shows every download job with its progress, waits and errors, and lets the user pause, resume, retry or cancel it; interrupted jobs resume where they stopped.
- **R7:** The app lets the user schedule recurring downloads with their own content and tag filters.
- **R8:** The app lets the user search artworks, novels and users, keep several searches open in tabs, and filter by tags.
- **R9:** The app shows pixiv rankings for artworks and novels, in all-ages and R-18 modes.
- **R10:** The app lets the user read a novel inside Pikura: chapters, series, comments, tags, translation and fullscreen reading.
- **R11:** The app lets the user download a novel, selected chapters or a whole series as TXT, EPUB, PDF or DOCX, in the original text or translated.
- **R12:** The app lets the user search everything they downloaded by title, artist, pixiv tags, AI tags, character and series, find duplicates and reverse-search an image.
- **R13:** The app keeps a history of downloaded and viewed works by date, with R-18 filtering and blur.
- **R14:** The app lets the user read pixiv Encyclopedia (Dic) articles in English or Japanese, save them and revisit them.
- **R15:** The app lets the user read Pixivision articles and browse Discover recommendations.
- **R16:** The app lets the user browse pixiv collections and combine artworks into a collage.
- **R17:** The app lets the user chat with Hoshi, a local AI model, about artworks, and tag downloaded images with a local anime tagger.
- **R18:** The app lets the user hide, blur or skip R-18, R-18G and AI-generated content, and block tags and artists.
- **R19:** The app lets the user sign in with several pixiv accounts, switch between them and override download settings per account.
- **R20:** The app lets the user choose a color mode, accent color, seasonal, holiday and anime themes, and a background artwork overlay.
- **R21:** The app checks for updates, shows release notes and installs an update when the user chooses.
- **R22:** The app shows statistics about what the user viewed and downloaded.
- **R23:** The app restores open tabs, viewers and scroll positions after a restart.
- **R24:** The app guides a first-time user through signing in and choosing a download folder.
- **R25:** The app lets the user reset settings or remove all Pikura data, with a confirmation.

## Constraints

- **Design system:** Avalonia Fluent theme with Pikura's own color resources (`Container1BackgroundBrush`, `DefaultForegroundBrush*`) and theme layers.
- **Platform:** desktop app on .NET 10 and Avalonia 12, for Windows, macOS and Linux.
- **Technical:** local-first. Pikura talks to pixiv, FANBOX, Google Translate and local Ollama models only. Pixiv rate limits apply to every request.

## Out of Scope

- Uploading or editing works on pixiv
- A web or mobile version
- Hosting or redistributing downloaded artwork

## Change Log

- **2026-11-28:** Initial version.
