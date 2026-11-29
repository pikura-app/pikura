# Flow Spec 21: Read Pixivision and browse Discover

**Goal:** A user wants to find new artists and works beyond the ones they follow.
**Covers:** R15

---

## Entry Point

- **From the sidebar:** the user picks Pixivision or Discover.

---

## The Flow

### Step 1: Read a feature

**What they want:** to see curated picks.

**What they see:** Pixivision articles by category.

**What they do:** Open an article.

**What happens:** The article shows its featured works.

### Step 2: Open a featured work

**What they want:** to look closer.

**What they see:** Works in the article with the inline viewer.

**What they do:** Click a work.

**What happens:** The work opens inline.

### Step 3: Browse recommendations

**What they want:** to find more like what they like.

**What they see:** Discover with Works and Users recommendations.

**What they do:** Scroll or Refresh.

**What happens:** New recommendations load.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| No articles | An empty state with Refresh. |
| Loading | A loading indicator in place of the list. |
| Load fails | An error with Retry. |

---

## UX Notes

- These screens reuse the grid and viewer from Flow Spec 01.

---

## Prototype Scope

- Pixivision list
- Pixivision article
- Discover works
