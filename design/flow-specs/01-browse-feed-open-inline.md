# Flow Spec 01: Browse the feed and open an artwork inline

**Goal:** A signed-in pixiv user wants to look through new work from artists they follow and look closely at one without losing their place.
**Covers:** R1, R3, R23

---

## Entry Points

- **From app launch:** Pikura opens on Gallery, the last screen used, or the screen chosen in Settings › General.
- **From the sidebar:** the user picks Gallery to catch up on followed artists.

---

## The Flow

### Step 1: Pick an artist or the feed

**What they want:** to see what is new.

**What they see:** Gallery with a searchable list of followed artists, Recent Works, and an empty state that asks them to pick an artist.

**What they do:** Select an artist or Recent Works.

**What happens:** The grid loads the first page of works. Thumbnails fill in as they arrive.

### Step 2: Scan the grid

**What they want:** to spot something worth a closer look.

**What they see:** A grid of thumbnails with page count, R-18 and AI badges, titles and the artist name.

**What they do:** Scroll, or switch between Pages and autoload.

**What happens:** More works load at the end of the list, or the next page loads in Pages mode. The scroll position is kept.

### Step 3: Open one inline

**What they want:** to see the full image without leaving the grid.

**What they see:** The inline viewer beside the grid, with a tab per open artwork, page controls, Follow, Like, Bookmark, Download and the work's tags.

**What they do:** Click a thumbnail. Middle-click opens it in a new viewer tab.

**What happens:** The viewer shows the image at full quality when loaded, reusing the cached copy when the work was seen before. The grid keeps its selection and scroll.

### Step 4: React to it

**What they want:** to save or acknowledge what they like.

**What they see:** Like, Bookmark (public or private) and Favorite actions with their current state.

**What they do:** Click Like or Bookmark.

**What happens:** The action is sent to pixiv and the control shows the new state. On failure the state reverts and a short error appears.

### Step 5: Come back later

**What they want:** to pick up where they stopped.

**What they see:** The same screen, tabs and scroll position after a restart.

**What they do:** Restart Pikura.

**What happens:** Open viewer tabs and the grid position are restored. Tabs reload their images when shown.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| No followed artists | An empty state that explains following artists on pixiv fills this list, with a link to Search. |
| Feed fails to load (network or rate limit) | An inline error with Retry. Already loaded works stay. |
| Image still loading | The thumbnail stays in place with a loading indicator until the full image arrives. |
| Work deleted or private | The viewer tab says the work is unavailable and offers Close. |
| R-18 hidden by filters | Filtered works do not appear. Blurred works show blurred until revealed. |

---

## New User vs. Returning User

- New users see the empty state and a prompt to pick an artist.
- Returning users land on their restored tabs and scroll position.

---

## UX Notes

- Keeping the grid position is the emotional core: opening a work must never move the grid.
- Every viewer control is reachable by keyboard; arrow keys move between pages.

---

## Prototype Scope

- Gallery with artist list, grid and empty inline viewer
- Gallery with an artwork open in two viewer tabs
- Viewer tab for a deleted work
- Feed error with Retry over a partly loaded grid
