# Heart Throw Interact Implementation Plan

> **For agentic workers:** REQUIRED SKILL: Use implement to execute this plan task-by-task. Respect the handed-off git_state: inherit prepared, otherwise prepare; use git-workflow for checkpoint/finalize. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add pink heart throw (snowball-like arc) with heart stamp + expanding pink ripple on impact.

**Scope Source:** `docs/scope/2026-12-02-heart-throw-interact.md`

**Architecture:** Follow throw-interact guide: heart shape + JSON bake, HeartInteractAction, Catalog row, OverlayInteractFx.Heart partial, Update/OnDestroy hooks. No cost this round.

**Tech Stack:** Node bake.cjs, Unity Overlay Interact Fx

**Verification:** `node bake.cjs heart --check`; static wiring review; manual Play smoke.

---

### Task 1: Art pipeline

- [x] Add `heart` shape to `render.cjs`
- [x] Add `heart.json`; bake PNG under Resources
- [x] Run bake `--check`

### Task 2: Action + Fx

- [x] `HeartInteractAction` + Catalog
- [x] `OverlayInteractFx.Heart.cs` + Update/OnDestroy
- [x] Finalize commit/push
