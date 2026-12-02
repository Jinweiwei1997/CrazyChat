# Chat Input Draft Implementation Plan

> **For agentic workers:** REQUIRED SKILL: Use implement to execute this plan task-by-task. Respect the handed-off git_state: inherit prepared, otherwise prepare; use git-workflow for checkpoint/finalize. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Restore unsent chat composer text per friend across close/reopen within the same process.

**Scope Source:** `docs/scope/2026-12-02-chat-input-draft.md`

**Architecture:** Keep ownership in `OverlayChatUi`. Add an in-memory `Dictionary<ulong, string>` keyed by friend ID. Save current input before Hide or friend switch; restore on Open instead of clearing. Clear the key after a successful Send. Do not persist reply target or disk state.

**Tech Stack:** Unity uGUI, existing `OverlayChatUi` InputField

**Verification:** Pending user confirmation of alternative (repo has no Unity EditMode tests / no local .NET SDK). Proposed: static review of Open/Hide/Send paths + manual smoke of acceptance cases.

---

### Task 1: Draft save/restore in OverlayChatUi

**Files:**
- Modify: `Project/Assets/Scripts/Overlay/OverlayChatUi.cs`

**Acceptance:** Same-friend close/reopen restores text; cross-friend drafts isolated; successful send clears that friend's draft; reply bar still cleared on Open.

- [ ] **Step 1: Confirm alternative verification** (blocked until user confirms)

No Unity test harness / `dotnet` SDK in this workspace. Proposed substitute for RED/GREEN:
1. Implement minimal draft helpers in `OverlayChatUi`
2. Diff-review Open/Hide/Send touch points
3. Manual smoke: 同好友关开、跨好友、发送清空、回复条不恢复

- [ ] **Step 2: Add draft dictionary + Save/Restore/Clear helpers**
- [ ] **Step 3: Call Save before Hide clears `_friendId`; Save before Open switches friend; Restore on Open; Clear on successful Send**
- [ ] **Step 4: Focused regression — Open/Hide/Send still handle focus latch and empty send failure without wiping unrelated drafts**

### Task 2: Optional rules one-liner

**Files:**
- Modify (optional): `docs/game-ui-rules.md`

- [ ] If chat section lacks draft note, add one sentence: 输入草稿按好友内存暂存，发送成功或进程退出清除

### Task 3: Verify and finalize

- [ ] Acceptance checklist from spec
- [ ] `git-workflow` checkpoint / finalize on task files only
