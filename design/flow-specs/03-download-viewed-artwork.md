# Flow Spec 03: Download the artwork I'm viewing

**Goal:** A user wants to save the artwork they are viewing to their collection, named the way they chose.
**Covers:** R4, R6

---

## Entry Point

- **From the inline or fullscreen viewer:** the user likes the work and wants a local copy.

---

## The Flow

### Step 1: Choose what to save

**What they want:** to save the whole work, one page or a preset.

**What they see:** Download with Page and Preset options in the viewer toolbar.

**What they do:** Click Download, or choose Page or a Preset.

**What happens:** A job is added to Jobs and the control shows progress.

### Step 2: See it finish

**What they want:** to know the file was saved.

**What they see:** Progress on the control and a notification when done, with Open folder.

**What they do:** Wait, or keep browsing.

**What happens:** Files are written with the naming template. Ugoira works are converted to the chosen animation format.

### Step 3: Find the file

**What they want:** to use the saved file.

**What they see:** The saved file in the download folder and in Library.

**What they do:** Click Open folder.

**What happens:** The file manager opens with the file selected.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| File already exists | The overwrite setting decides: skip, overwrite or rename. Skipped files are reported. |
| Download folder missing or not writable | The job fails with a message that names the folder and links to Settings › Downloads. |
| Rate limited by pixiv | The job waits and shows a countdown, then continues. |
| Network drop mid-download | The job pauses and resumes where it stopped. |
| Nothing in the job yet | The empty job card says it is collecting files. |
| Job loading | A loading indicator on the Download control until the job starts. |

---

## UX Notes

- A download must never block browsing.

---

## Prototype Scope

- Viewer toolbar with Download, Page and Preset
- Download finished notification with Open folder
- Failed download with folder error
