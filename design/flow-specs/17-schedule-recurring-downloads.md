# Flow Spec 17: Schedule recurring downloads

**Goal:** A user wants new work from chosen artists or tags downloaded automatically.
**Covers:** R7, R5

---

## Entry Point

- **From Batch:** the user adds artists and saves a schedule.

---

## The Flow

### Step 1: Choose sources

**What they want:** to pick what to watch.

**What they see:** Batch with an artist list, input, Select followed artists and a preview.

**What they do:** Add artists or tags.

**What happens:** The list updates; already added ones are marked.

### Step 2: Set filters and timing

**What they want:** to download only what they want.

**What they see:** Content and tag filters and a schedule.

**What they do:** Set them and save.

**What happens:** The schedule is saved.

### Step 3: Check runs

**What they want:** to know it worked.

**What they see:** Runs in Jobs with results.

**What they do:** Open Jobs.

**What happens:** Each run shows new works saved.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| No new works | The run finishes and says nothing new. |
| Artist gone | The run skips it and reports it. |
| Run fails | The job shows the error with Retry. |
| Empty list | An empty state explains adding artists. |
| Preview loading | A loading indicator until the artist works appear. |

---

## UX Notes

- Schedules run in the background without interrupting browsing.

---

## Prototype Scope

- Batch with artists
- Batch empty
- Scheduled run in Jobs
