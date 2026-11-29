# Flow Spec 19: Review my stats in Analytics

**Goal:** A user wants to see how much they viewed and downloaded, and when.
**Covers:** R22

---

## Entry Point

- **From the sidebar:** the user picks Analytics.

---

## The Flow

### Step 1: See totals

**What they want:** to get the overview.

**What they see:** Totals, streak and a period picker.

**What they do:** Pick a period.

**What happens:** Numbers update.

### Step 2: See patterns

**What they want:** to learn their habits.

**What they see:** A heatmap, time of day and weekday charts.

**What they do:** Hover a cell.

**What happens:** Details show for that cell.

### Step 3: See favorites

**What they want:** to know their top artists and tags.

**What they see:** Top lists.

**What they do:** Click an artist.

**What happens:** The artist opens in Gallery.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| No data | An empty state explains stats fill as they browse. |
| Loading | Placeholders until stats compute. |
| Stats fail | An error with Retry. |
| Incognito periods | Not counted, and a note says so. |

---

## UX Notes

- Only show metrics Pikura actually records.

---

## Prototype Scope

- Analytics with data
- Analytics empty
