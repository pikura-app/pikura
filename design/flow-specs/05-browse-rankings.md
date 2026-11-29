# Flow Spec 05: Browse rankings for artworks and novels

**Goal:** A user wants to see what is popular on pixiv today or this week, and download what they like.
**Covers:** R9, R5, R18

---

## Entry Point

- **From the sidebar:** the user picks Rankings.

---

## The Flow

### Step 1: Pick a ranking

**What they want:** to see the right list.

**What they see:** Rankings with Overall, Illustrations, Ugoira, Manga and Novels, and Daily, Weekly, AI, Male and Female, a date picker and an R-18 toggle.

**What they do:** Pick a category, period and date.

**What happens:** The ranking loads with rank numbers.

### Step 2: Select works

**What they want:** to download several at once.

**What they see:** Checkboxes on each card, Select All, Download Selected, Download Visible and Download Preset.

**What they do:** Tick works and click Download Selected.

**What happens:** A job per selection is added to Jobs.

### Step 3: Download novels

**What they want:** to save several ranked novels.

**What they see:** A Download novels menu with format and Translated options when novels are ticked.

**What they do:** Tick novels and pick formats.

**What happens:** Each novel gets its own file and job.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Ranking not published yet for the date | A message says the ranking is not out yet and offers the previous day. |
| R-18 mode while signed out or R-18 disabled on pixiv | A message explains R-18 needs to be enabled on the pixiv account. |
| Rankings fail to load | An error with Retry. |
| Ranking loading | A loading indicator in place of the grid. |
| Ticked novels sent to the artwork Download | A note points to Download novels. |
| Empty ranking for a category | An empty state says no works are ranked there. |

---

## UX Notes

- Rankings share the grid, viewer and selection controls from Flow Spec 01.

---

## Prototype Scope

- Rankings, Overall Daily
- Rankings, Novels with Download novels menu
- Rankings not yet published message
