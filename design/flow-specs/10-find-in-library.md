# Flow Spec 10: Find something I downloaded in Library

**Goal:** A user wants to find a file they downloaded, by artist, tag, character or series.
**Covers:** R12

---

## Entry Point

- **From the sidebar:** the user picks Library.

---

## The Flow

### Step 1: Search the collection

**What they want:** to find a file.

**What they see:** Library with a search box, artist, folder, character and series selectors, dates, media and orientation filters, and AI and pixiv tag chips.

**What they do:** Type or pick filters.

**What happens:** Results update with a count.

### Step 2: Open the file

**What they want:** to look at it.

**What they see:** The inline viewer for local files.

**What they do:** Click a result.

**What happens:** The file opens with its pixiv info when known.

### Step 3: Clean up

**What they want:** to remove duplicates.

**What they see:** The Duplicates tab.

**What they do:** Open Duplicates.

**What happens:** Groups of similar files show with keep and delete choices.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Library not indexed | An empty state offers to add a folder and index it. |
| Indexing | A progress note; results appear as files are indexed. |
| No matches | An empty state that lists the active filters with Clear. |
| File moved or deleted | The result says the file is missing and offers Rescan. |
| Index read fails | An error with Rescan. |
| Index loading after restart | A loading indicator until results appear. |

---

## UX Notes

- Searchable selectors keep long artist and character lists usable.

---

## Prototype Scope

- Library with filters and results
- Library not indexed
- Duplicates tab
