# Flow Spec 02: Step through artworks fullscreen

**Goal:** A user wants to view artworks one after another at full size, without distractions.
**Covers:** R2, R18

---

## Entry Points

- **From the inline viewer:** the user clicks Fullscreen.
- **From a grid:** the user double-clicks a thumbnail.

---

## The Flow

### Step 1: Go fullscreen

**What they want:** to see the work as large as the screen allows.

**What they see:** The current page filling the screen, with controls that hide while idle.

**What they do:** Click Fullscreen or press F.

**What happens:** The window covers the screen and shows the current page at full quality.

### Step 2: Move through pages

**What they want:** to see every page of a multipage work.

**What they see:** A page counter and previous/next page controls.

**What they do:** Press the arrow keys or use the page controls.

**What happens:** The next page shows. Nearby pages load ahead so stepping is immediate.

### Step 3: Move to the next work

**What they want:** to keep browsing without returning to the grid.

**What they see:** Previous and next artwork controls and an optional R-18 filter toggle.

**What they do:** Press the next-artwork key or control.

**What happens:** The next work from the source grid shows. With the R-18 filter on, R-18 works are skipped. At the end of the grid, more works load.

### Step 4: Leave fullscreen

**What they want:** to return to the grid at the work they reached.

**What they see:** The grid with the last viewed work selected.

**What they do:** Press Esc.

**What happens:** Fullscreen closes and the grid scrolls to keep the last viewed work visible.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Full image loading | The preview shows scaled up with a loading indicator until the original arrives. |
| Image fails to load | An error message with Retry on that page. Other pages still work. |
| Last work in the list and nothing more to load | The next control stops and a short note says this is the last work. |
| Empty grid | Fullscreen is unavailable. |

---

## UX Notes

- Controls never cover the artwork while the user is looking at it.
- Reduced motion removes slide transitions between works.

---

## Prototype Scope

- Fullscreen with controls visible on a multipage work
- Fullscreen with controls hidden
- Fullscreen page load error with Retry
