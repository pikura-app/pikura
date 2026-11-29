# Flow Spec 15: Change how Pikura looks

**Goal:** A user wants Pikura to look the way they like, including seasonal, holiday and anime themes, while staying readable.
**Covers:** R20

---

## Entry Points

- **From Settings › Appearance:** the user wants a different look.
- **From Quick Setup:** the user is in the Appearance step.

---

## The Flow

### Step 1: Pick a color mode

**What they want:** to match their system or time of day.

**What they see:** Color mode: Light, Dark, System, Scheduled, and accent.

**What they do:** Pick one.

**What happens:** The app updates live.

### Step 2: Add themes

**What they want:** to decorate the app.

**What they see:** Season with Tint, Scenery, Effects and intensity; Holiday; Anime.

**What they do:** Pick themes.

**What happens:** Decorations appear around content, never over controls or artwork.

### Step 3: Add an overlay

**What they want:** to show artwork behind the app.

**What they see:** Background overlay with images, opacity and cycling.

**What they do:** Turn it on and add images.

**What happens:** The overlay shows behind content.

### Step 4: Adjust accessibility

**What they want:** to read comfortably.

**What they see:** High contrast, large fonts, spacing and reduced motion.

**What they do:** Toggle options.

**What happens:** The app updates; reduced motion stops animated effects.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Several themes on | One theme sets the palette; decorations combine. |
| Overlay with no images | The option says to add images first. |
| Low-power device | Effects intensity can be lowered or off. |
| Theme assets loading | The app keeps the previous look until ready. |
| Overlay image fails to load | That image is skipped and an error note names it. |
| No themes picked | The app uses the color mode only; the empty theme pickers read Off. |

---

## UX Notes

- Text must meet contrast in every mode and theme.

---

## Prototype Scope

- Appearance tab
- Quick Setup Appearance step
- Theme combination example
