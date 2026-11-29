# Flow Spec 12: Control mature content

**Goal:** A user wants R-18, R-18G and AI works hidden, blurred or shown according to their choice everywhere in the app.
**Covers:** R18

---

## Entry Points

- **From Settings › Content Filtering:** the user sets global rules.
- **From a grid toolbar:** the user toggles R-18 for this screen.

---

## The Flow

### Step 1: Set global rules

**What they want:** to decide once for the whole app.

**What they see:** Content Filtering with Show, Blur and Hide for R-18, R-18G and AI, plus blocked tags and artists.

**What they do:** Pick options and add blocks.

**What happens:** Every grid and viewer applies the rules.

### Step 2: Override per screen

**What they want:** to change it for one screen.

**What they see:** An R-18 toggle on grids.

**What they do:** Toggle it.

**What happens:** That screen updates; global rules stay.

### Step 3: Reveal a blurred work

**What they want:** to see one work.

**What they see:** A blurred card with a reveal action.

**What they do:** Click reveal.

**What happens:** That work shows unblurred until they leave.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| All works on a page filtered | An empty state says works were hidden by filters, with a link to Content Filtering. |
| Blocked tag added | Matching works disappear from loaded grids. |
| pixiv account has R-18 disabled | A note explains enabling it on pixiv. |
| Filters loading after restart | Grids wait for filters before showing works, so nothing flashes unfiltered. |
| Blocked list fails to save | An error and the previous list stays in effect. |

---

## UX Notes

- A filtered work must never appear briefly before the filter applies.

---

## Prototype Scope

- Content Filtering tab
- Grid with blurred works
- All filtered empty state
