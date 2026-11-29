# Flow Spec 14: Ask Hoshi about an artwork

**Goal:** A user wants to ask a local AI about an artwork: what it shows, its tags or similar art.
**Covers:** R17

---

## Entry Points

- **From the sidebar:** the user picks Hoshi.
- **From the viewer:** the user sends the artwork to Hoshi.

---

## The Flow

### Step 1: Start a chat

**What they want:** to ask about an image.

**What they see:** Hoshi with sessions, a chat area, an attach area and quick actions Describe, Tags, Similar Art, Similar Artists.

**What they do:** Drop or paste an image, or click a quick action.

**What happens:** The image attaches to the chat.

### Step 2: Ask

**What they want:** to get an answer.

**What they see:** A message box with Send.

**What they do:** Type and Send.

**What happens:** Hoshi streams an answer. Stop ends it.

### Step 3: Come back

**What they want:** to continue an old chat.

**What they see:** Sessions by date.

**What they do:** Pick a session.

**What happens:** The chat loads.

---

## Edge Cases

| Scenario | What the user sees |
|---|---|
| Ollama not installed or model missing | A message explains what to install, with a link to Settings › Hoshi AI & Translation. |
| Model loading | A note says the model is loading. |
| No sessions | An empty state with New. |
| Answer fails | An error in the chat with Retry. |

---

## UX Notes

- Everything runs locally; nothing is sent to a cloud AI.

---

## Prototype Scope

- Hoshi with a chat
- Hoshi model missing
- Hoshi empty
