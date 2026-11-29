# Flow Spec 07: Download a novel or a series

**Goal:** A user wants to keep a novel, some chapters or a whole series as a file they can read offline.
**Covers:** R11, R6

---

## Entry Points

- **From the novel reader:** the user opens the Download menu.
- **From Rankings or Search:** the user ticks several novels.

---

## The Flow

### Step 1: Choose scope

**What they want:** to save exactly the chapters they want.

**What they see:** Download options: This chapter, Selected chapters, Whole series.

**What they do:** Pick a scope and tick chapters if needed.

**What happens:** The selection is shown with a chapter count.

### Step 2: Choose format and language

**What they want:** to read it on their device.

**What they see:** TXT, EPUB, PDF, DOCX and Original or Translated.

**What they do:** Pick formats and Translated.

**What happens:** A job is added to Jobs.

### Step 3: Follow the job

**What they want:** to know how far it is.

**What they see:** The Jobs card with Chapter N of M and the translator wait countdown.

**What they do:** Wait, or Retry now during a wait.

**What happens:** Chapters download and translate in order. Translated parts are saved, so a retry continues.

### Step 4: Open the file

**What they want:** to start reading.

**What they see:** A file named after the series, with the chapter range for selections.

**What they do:** Click Open folder.

**What happens:** The file manager shows the file.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Chapter deleted or private | The chapter is skipped and the file is still saved. |
| Translator keeps refusing | The job waits with longer waits, then fails with a message to try later or switch to Hoshi. |
| App closed mid-job | The job resumes after restart from the last saved chapter. |
| Selected chapter range | The file is named like Series (ch. 3–7).pdf (draft copy) so it does not overwrite the whole series. |
| No chapters ticked for Selected chapters | Download stays disabled with an empty-selection note. |

---

## UX Notes

- Waits explain themselves with a countdown; the job never looks frozen.

---

## Prototype Scope

- Novel download options with scope and formats
- Jobs card during translator wait
- Jobs card failed after waits
