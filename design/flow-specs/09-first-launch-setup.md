# Flow Spec 09: First launch: sign in and pick a folder

**Goal:** A new user wants Pikura ready to browse and download in a couple of minutes.
**Covers:** R24, R19, R20

---

## Entry Points

- **From first launch:** no account and no settings exist.
- **From Settings › About:** the user clicks Run setup again.

---

## The Flow

### Step 1: Sign in

**What they want:** to connect their pixiv account.

**What they see:** Quick Setup with a pixiv sign-in step.

**What they do:** Sign in through the pixiv window.

**What happens:** The account is saved and shown.

### Step 2: Pick a folder

**What they want:** to choose where files go.

**What they see:** A folder picker with the default folder shown.

**What they do:** Accept or browse.

**What happens:** The folder is checked for write access.

### Step 3: Choose content and naming

**What they want:** to start with sensible defaults.

**What they see:** R-18 and naming options with short explanations.

**What they do:** Pick options or keep defaults.

**What happens:** Settings are saved.

### Step 4: Choose appearance

**What they want:** to make it look right.

**What they see:** Color mode, accent, Season, Holiday, Anime themes and Background overlay on/off.

**What they do:** Pick options.

**What happens:** The app updates live. Images and opacity for the overlay stay in Settings.

### Step 5: Finish

**What they want:** to start using the app.

**What they see:** A summary with Finish.

**What they do:** Click Finish.

**What happens:** Pikura opens Gallery.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Sign-in window fails to load | An error explains the problem and offers Retry or Skip. |
| Folder not writable | The step says so and asks for another folder. |
| User skips sign-in | Setup finishes; browsing prompts sign-in later. |
| Appearance options do not fit | The step scrolls. |
| Sign-in window loading | A loading indicator until the pixiv page appears. |

---

## New User vs. Returning User

- New users run all steps.
- Returning users run it from About with current values filled in.

---

## UX Notes

- Setup delivers the user into Flow Spec 01.

---

## Prototype Scope

- Each Quick Setup step
- Sign-in error with Retry
- Folder not writable
