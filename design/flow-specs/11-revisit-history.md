# Flow Spec 11: Revisit what I viewed or downloaded

**Goal:** A user wants to find a work they saw or saved on a past day.
**Covers:** R13, R18

---

## Entry Point

- **From the sidebar:** the user picks History.

---

## The Flow

### Step 1: Pick a day

**What they want:** to go back to a session.

**What they see:** History with a date picker where days without activity are faded and cannot be picked, and Viewed and Downloaded views.

**What they do:** Pick a date or All time.

**What happens:** Works from that day load in the grid.

### Step 2: Filter mature works

**What they want:** to browse safely.

**What they see:** All, Hide R-18, R-18 only and Blur R-18.

**What they do:** Pick a filter.

**What happens:** The grid updates without reloading the day.

### Step 3: Open or download again

**What they want:** to look again or save it.

**What they see:** The inline viewer and download controls from Flow Spec 01 and 03.

**What they do:** Click a work.

**What happens:** The work opens inline.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| No history yet | An empty state explains history fills as they browse. |
| Incognito on | A banner says viewing is not being recorded. |
| Work since deleted on pixiv | The card shows the saved thumbnail and marks the work unavailable. |
| Loading a large day | A loading indicator, then works fill in pages. |
| History fails to load | An error with Retry. |

---

## UX Notes

- Faded empty days stop dead-end clicks.

---

## Prototype Scope

- History grid for a day
- History date picker with faded days
- Empty History
