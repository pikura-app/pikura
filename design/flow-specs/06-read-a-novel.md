# Flow Spec 06: Read a novel

**Goal:** A user wants to read a pixiv novel comfortably inside Pikura, chapter by chapter.
**Covers:** R10, R3

---

## Entry Point

- **From a novel card:** the user opens a novel from Search, Rankings, Bookmarks or an artist.

---

## The Flow

### Step 1: Open the novel

**What they want:** to start reading.

**What they see:** The novel reader in a viewer tab: title, author, cover, tags, text, and tabs for Text, Series and Comments.

**What they do:** Click the novel.

**What happens:** The text loads in the reader with the user's reading settings.

### Step 2: Read and move on

**What they want:** to keep reading the series.

**What they see:** Previous and next chapter controls and a Series list.

**What they do:** Click next chapter or pick one in Series.

**What happens:** The chapter loads in the same tab.

### Step 3: Translate

**What they want:** to read a Japanese novel in their language.

**What they see:** Translate with Google or Hoshi.

**What they do:** Click Translate.

**What happens:** Paragraphs are translated in place. The original stays available.

### Step 4: Read comments and tags

**What they want:** to see what others said or find similar novels.

**What they see:** Comments tab and clickable original tags.

**What they do:** Open Comments or click a tag.

**What happens:** Comments load. A tag opens a novel search for it.

### Step 5: Read fullscreen

**What they want:** to focus on the text.

**What they see:** Expand and Fullscreen.

**What they do:** Click Fullscreen.

**What happens:** The reader fills the screen with the same controls.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Novel deleted or private | The tab says it is unavailable. |
| Translator limit reached | A message with a countdown, and the original text stays readable. |
| No comments | An empty state says there are no comments yet. |
| Text loading | A loading indicator in the text area. |
| Chapter fails to load | An error with Retry in the text area. |

---

## UX Notes

- Tags stay in their original language and stay clickable.

---

## Prototype Scope

- Novel reader with text
- Novel reader Series tab
- Novel reader Comments tab and empty comments
- Translation limit message
