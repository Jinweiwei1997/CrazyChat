# Chat Input Draft Implementation Plan

> **For agentic workers:** REQUIRED SKILL: Use implement to execute this plan task-by-task. Respect the handed-off git_state: inherit prepared, otherwise prepare; use git-workflow for checkpoint/finalize. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Restore unsent chat composer text per friend across close/reopen within the same process.

**Scope Source:** `docs/scope/2026-12-02-chat-input-draft.md`

**Architecture:** Keep ownership in `OverlayChatUi`. Add an in-memory `Dictionary<ulong, string>` keyed by friend ID. Save current input before Hide or friend switch; restore on Open instead of clearing. Clear the key after a successful Send. Do not persist reply target or disk state.

**Tech Stack:** Unity uGUI, existing `OverlayChatUi` InputField

**Verification:** User-confirmed substitute (no Unity tests / no .NET SDK): static review of Open/Hide/Send + manual smoke of acceptance cases.

---

### Task 1: Draft save/restore in OverlayChatUi

**Files:**
- Modify: `Project/Assets/Scripts/Overlay/OverlayChatUi.cs`

**Acceptance:** Same-friend close/reopen restores text; cross-friend drafts isolated; successful send clears that friend's draft; reply bar still cleared on Open.

- [x] **Step 1: Confirm alternative verification** — user confirmed 2026-12-02
- [x] **Step 2: Add draft dictionary + Save/Restore/Clear helpers**
- [x] **Step 3: Call Save before Hide clears `_friendId`; Save before Open switches friend; Restore on Open; Clear on successful Send**
- [x] **Step 4: Focused regression — Open still clears reply; failed Send keeps input; Hide saves before zeroing friend**

### Task 2: Optional rules one-liner

**Files:**
- Modify: `docs/game-ui-rules.md`
- Modify: `.cursor/rules/game-ui-rules.mdc`

- [x] Added draft note to chat input rules

### Task 3: Verify and finalize

- [x] Static acceptance mapped below
- [x] `git-workflow` finalize — `7132a96` pushed to `origin/main`
