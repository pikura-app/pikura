# Flow Spec 18: Update Pikura

**Goal:** A user wants the latest version installed when it suits them.
**Covers:** R21

---

## Entry Points

- **From the update banner:** an update is found.
- **From Settings › Updates:** the user clicks Check Now.

---

## The Flow

### Step 1: Learn about it

**What they want:** to decide whether to update.

**What they see:** A banner with the version, Download and Release Notes.

**What they do:** Click Release Notes.

**What happens:** The notes for that exact version open.

### Step 2: Download

**What they want:** to get it.

**What they see:** Progress in the banner.

**What they do:** Click Download, or let auto-download run.

**What happens:** The package downloads and is verified.

### Step 3: Install

**What they want:** to apply it when ready.

**What they see:** Install & Restart and Later.

**What they do:** Click Install & Restart.

**What happens:** Pikura restarts on the new version and shows highlights once.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Check Now during a download | It reports the download in progress. |
| Download fails | The banner returns with Download and Release Notes. |
| Up to date | A message says so. |
| Checksum mismatch | The update is rejected with an error. |
| Release notes loading | A loading indicator until the notes appear. |
| No update found | An empty state says the version is current. |

---

## UX Notes

- Never restart without the user choosing.

---

## Prototype Scope

- Update banner
- Download progress
- Ready to install
- Updates tab
