# Flow Spec 08: Download an artist's gallery and follow it in Jobs

**Goal:** A user wants every work from an artist saved, and to see the job through to the end.
**Covers:** R5, R6

---

## Entry Points

- **From Gallery:** the user picks an artist and clicks Download All or Download Range.
- **From the viewer:** the user clicks Artist and downloads all.

---

## The Flow

### Step 1: Start the bulk job

**What they want:** to save everything without clicking each work.

**What they see:** Download All, Download Loaded and Download Range.

**What they do:** Click Download All.

**What happens:** A job lists the works found and starts.

### Step 2: Watch progress

**What they want:** to know it is working.

**What they see:** Jobs with progress, speed, current work and waits.

**What they do:** Open Jobs.

**What happens:** The card updates as files save. Rate-limit waits show a countdown.

### Step 3: Pause or resume

**What they want:** to free the connection or stop for now.

**What they see:** Pause, Resume, Retry and Cancel on the card.

**What they do:** Click Pause, later Resume.

**What happens:** The job stops cleanly and continues where it stopped.

### Step 4: Check the result

**What they want:** to know nothing was missed.

**What they see:** A finished card with counts of saved, skipped and failed works.

**What they do:** Expand failed items.

**What happens:** Each failure shows its reason with Retry.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Artist has no works | The job finishes with zero works and says so. |
| Jobs empty | An empty state explains downloads appear here. |
| Some works fail | The job finishes with failures listed and Retry failed. |
| Job loading the work list | The card shows it is collecting works. |

---

## UX Notes

- A long job must survive restarts.

---

## Prototype Scope

- Jobs with one running and one paused job
- Finished job with failures expanded
- Empty Jobs
