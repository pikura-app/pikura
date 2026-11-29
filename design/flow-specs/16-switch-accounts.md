# Flow Spec 16: Switch accounts and use per-account settings

**Goal:** A user with several pixiv accounts wants to switch between them and keep separate download settings.
**Covers:** R19

---

## Entry Points

- **From the account menu:** the user clicks their name in the sidebar.
- **From Settings › Accounts:** the user manages accounts.

---

## The Flow

### Step 1: Switch

**What they want:** to use another account.

**What they see:** The account menu listing accounts.

**What they do:** Pick one.

**What happens:** Screens reload for that account.

### Step 2: Add an account

**What they want:** to sign in another one.

**What they see:** Add account in Accounts.

**What they do:** Sign in.

**What happens:** The account is listed.

### Step 3: Override settings

**What they want:** to save that account's files elsewhere.

**What they see:** Per-account download folder and naming in Files & Naming.

**What they do:** Set overrides.

**What happens:** Downloads for that account use them.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Token expired | A prompt to sign in again. |
| Removing the active account | A confirmation, then the next account becomes active. |
| No accounts | The sign-in prompt from Flow Spec 09. |
| Switching | Screens show loading until reloaded. |
| Sign-in fails | An error with Retry. |
| Only one account | The menu shows it with Add account and no empty list. |

---

## UX Notes

- The active account is always visible.

---

## Prototype Scope

- Account menu
- Accounts tab
- Token expired prompt
