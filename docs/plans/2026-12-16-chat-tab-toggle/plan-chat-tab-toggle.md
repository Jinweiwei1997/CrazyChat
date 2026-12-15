# Chat Tab Toggle Implementation Plan

> **For agentic workers:** REQUIRED SKILL: Use implement to execute this plan task-by-task. Respect the handed-off git_state: inherit prepared, otherwise prepare; use git-workflow for checkpoint/finalize. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 聊天打开时用裸 Tab 在简易 ↔ 完整历史间切换，保留输入区内容。

**Scope Source:** `docs/scope/2026-12-16-chat-tab-toggle.md`

**Architecture:** 复用 `OverlayChatUi.ToggleHistory()`；在 `Update` 检测裸 Tab；禁止 InputField 导航吞掉 Tab。

**Tech Stack:** Unity uGUI InputField / Input

**Verification:** Unity batch 编译；手动验收 Tab / 大图 / 草稿

---

### Task 1: Tab 热键 + 文档

**Files:**
- Modify: `Project/Assets/Scripts/Overlay/OverlayChatUi.cs`
- Modify: `docs/game-ui-rules.md`
- Modify: `.cursor/rules/game-ui-rules.mdc`

**Acceptance:** 聊天打开且大图未开时裸 Tab 调用 `ToggleHistory`；输入框 Navigation 为 None；文档写明 Tab。

- [x] **Step 1:** `Update` 中 `!ViewerOpen && IsBareTabChord()` → `ToggleHistory()`；`IsBareTabChord` = Tab down 且无 Ctrl/Alt/Shift
- [x] **Step 2:** Bind 时 `_input.navigation = Navigation.Mode.None`，避免 Tab 跳焦点
- [x] **Step 3:** 文档补 Tab 规则
- [x] **Step 4:** Unity batch 冒烟编译（`CHAT_IMAGE_CHECKS PASS 21/21`）
- [x] **Step 5:** Git checkpoint / finalize
