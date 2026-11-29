# Flow Spec 04: Find artwork with Search tabs and tags

**Goal:** A user wants to find artworks, novels or users for a tag or keyword, and compare several searches side by side.
**Covers:** R8, R3

---

## Entry Points

- **From the sidebar:** the user picks Search.
- **From a tag in any viewer:** the user clicks a tag, or middle-clicks it to open a new search tab.

---

## The Flow

### Step 1: Start a search

**What they want:** to see works for a keyword.

**What they see:** Search with a query box, a tab strip, popular tags and the category options Illustrations, Manga, Novels and Users.

**What they do:** Type a query and press Search.

**What happens:** Results load in the current tab. The tab takes the query as its name.

### Step 2: Narrow it down

**What they want:** to see only what fits.

**What they see:** Safe/R-18 mode, sort order, Keywords and Options.

**What they do:** Change a filter.

**What happens:** Results reload for that tab only.

### Step 3: Open another search

**What they want:** to keep the first results while trying another query.

**What they see:** A + button and the existing tabs.

**What they do:** Click +, or middle-click a tag.

**What happens:** A new tab opens. The old tab keeps its query, filters, results and scroll.

### Step 4: Switch and close tabs

**What they want:** to move between searches.

**What they see:** Tabs with a right-click menu: Close, Close other tabs, Close tabs to the right.

**What they do:** Click a tab or use the menu.

**What happens:** The tab shows its results without searching again. Closing a tab frees its results.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| No results | An empty state that names the query and suggests fewer tags. |
| Search fails | An error with Retry in that tab only. |
| Ten tabs open | The + button is disabled with a note about the limit. |
| Hidden tab for a long time | Its thumbnails are dropped and reload when it is shown again. |
| Results loading | The tab shows a loading indicator in place of results. |

---

## UX Notes

- Open tabs return after a restart and reload when first shown.

---

## Prototype Scope

- Search with popular tags and one blank tab
- Search with three tabs and results
- Search empty results
- Tab limit reached
