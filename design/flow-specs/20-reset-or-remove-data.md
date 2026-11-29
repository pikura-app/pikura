# Flow Spec 20: Reset settings or remove all data

**Goal:** A user wants to start over, by resetting settings or removing everything Pikura stored.
**Covers:** R25

---

## Entry Points

- **From Settings › Advanced:** the user wants defaults back.
- **From Settings › About:** the user wants to remove all data.

---

## The Flow

### Step 1: Pick what to reset

**What they want:** to undo only what they want.

**What they see:** Reset to defaults and Remove all Pikura data, each with what it removes.

**What they do:** Click one.

**What happens:** A confirmation names exactly what will be removed.

### Step 2: Confirm

**What they want:** to be sure.

**What they see:** A confirmation dialog with Cancel as the default.

**What they do:** Confirm.

**What happens:** Data is removed. Downloaded files are kept.

### Step 3: Start again

**What they want:** to use the app fresh.

**What they see:** Quick Setup after removal.

**What they do:** Go through setup.

**What happens:** Pikura is like a first launch.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Jobs running | The dialog warns jobs will stop. |
| Removal fails for a locked file | An error names the file and suggests closing other apps. |
| User cancels | Nothing changes. |
| Removing | Progress shows until done. |
| Reset loading defaults | A loading indicator until settings reload. |

---

## UX Notes

- Downloaded artwork is never deleted by these actions.

---

## Prototype Scope

- Reset confirmation
- Remove data confirmation
- Removal error
