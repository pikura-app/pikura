# Flow Spec 13: Look something up in Dic

**Goal:** A user wants to read the pixiv Encyclopedia article for a character, series or term.
**Covers:** R14

---

## Entry Points

- **From the sidebar:** the user picks Dic.
- **From a tag:** the user opens the tag in Dic.

---

## The Flow

### Step 1: Find an article

**What they want:** to learn about a term.

**What they see:** Dic with Popular, Updated and New articles, Saved, History, categories, a search box and EN/Japanese.

**What they do:** Search or pick an article.

**What happens:** The article opens.

### Step 2: Read it

**What they want:** to understand the term.

**What they see:** The article with sections, related articles and works.

**What they do:** Scroll or follow links.

**What happens:** Links open within Dic and history records them.

### Step 3: Move through lists

**What they want:** to see more articles.

**What they see:** Page controls with a page list and a jump-to-page box.

**What they do:** Pick a page.

**What happens:** Only the list changes page; the screen stays at the top of the list.

### Step 4: Save it

**What they want:** to come back later.

**What they see:** Save on the article.

**What they do:** Click Save.

**What happens:** It appears in Saved.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| No English article | The Japanese article opens with a note. |
| Article not found | An empty state with search suggestions. |
| Dic fails to load | An error with Retry. |
| Loading | A loading indicator in the article area. |

---

## UX Notes

- Dic keeps its own history and state across restarts.

---

## Prototype Scope

- Dic home
- Dic article
- Dic list with page picker
- Dic article not found
