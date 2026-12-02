# Reply Quote Ellipsize Implementation Plan

> **For agentic workers:** REQUIRED SKILL: Use implement to execute this plan task-by-task. Respect the handed-off git_state: inherit prepared, otherwise prepare; use git-workflow for checkpoint/finalize. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show reply quotes as first 5 characters + `…` in both composer bar and message bubbles.

**Scope Source:** `docs/scope/2026-12-02-reply-quote-ellipsize.md`

**Architecture:** Change display-only `Ellipsize` max from 18 to 5 at the two reply-preview call sites in `OverlayChatUi`; sync rules docs.

**Tech Stack:** Unity uGUI Overlay

**Verification:** User-confirmed substitute (no Unity test harness): static diff of call sites + manual Play smoke.

---

### Task 1: Truncate reply previews to 5

**Files:**
- Modify: `Project/Assets/Scripts/Overlay/OverlayChatUi.cs`
- Modify: `docs/game-ui-rules.md`
- Modify: `.cursor/rules/game-ui-rules.mdc`

- [x] Add named constant `ReplyPreviewMaxChars = 5`
- [x] Use it in `ReplyPreview` and `_replyQuote` text binding
- [x] Update rules text from ~18 to 5
- [x] Checkpoint / finalize
