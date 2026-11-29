# Flow Spec 22: Browse collections and make a collage

**Goal:** A user wants to look through pixiv collections and combine artworks into one image.
**Covers:** R16

---

## Entry Point

- **From the sidebar:** the user picks Collections.

---

## The Flow

### Step 1: Open a collection

**What they want:** to see its works.

**What they see:** Featured collections and a box for a collection URL or ID.

**What they do:** Pick one or paste a URL and Load.

**What happens:** The collection works load.

### Step 2: Download it

**What they want:** to keep the collection.

**What they see:** Select All, Download Loaded and One folder per collection.

**What they do:** Click Download Loaded.

**What happens:** A job is added to Jobs.

### Step 3: Make a collage

**What they want:** to combine works.

**What they see:** Collage with chosen works and layout options.

**What they do:** Add works and export.

**What happens:** The collage is saved to the download folder.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Invalid URL or ID | An error explains the expected format. |
| Empty collection | An empty state says the collection has no works. |
| Loading | A loading indicator in place of the grid. |

---

## UX Notes

- Collections share selection and download controls with Rankings.

---

## Prototype Scope

- Collections featured
- Collection loaded
- Collage editor
