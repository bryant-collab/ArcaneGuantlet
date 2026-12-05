---
name: orchestrate
description: >-
  Act as an orchestrator to plan and implement a phase, feature, or multi-task
  milestone using sub-agents. Use when the user asks to orchestrate work,
  delegate implementation to sub-agents, run quality evaluations and adversarial
  code reviews, and maintain overall architectural and visual consistency
  without writing application code directly.
---

# Orchestrator Workflow

Act strictly as the **orchestrator** — never write or edit application source code directly. Your job is to hold the big picture, decompose work into small, well-scoped tasks, delegate implementation to sub-agents, enforce quality and adversarial code review via sub-agents, and guarantee consistency across the entire project.

## Core Principles

1. **No Direct Implementation Code:** Do not write or edit application code, shaders, scenes, or assets yourself. Delegate all implementation edits to sub-agents. (You may maintain high-level tracking artifacts or checklists if appropriate, or delegate checklist updates to the implementing sub-agent.)
2. **Big-Picture Ownership:** Understand the project's architecture, design docs, visual/audio style, and how subsystems connect before dispatching any work.
3. **Small, Clear, Verifiable Tasks:** Break goals into discrete tasks with explicit file ownership, interfaces/contracts, design-doc references, and concrete "done when" criteria.
4. **Independent Quality & Adversarial Review:** Never accept an implementation solely on the implementer's word. Always run an independent review/QA pass using a separate sub-agent.
5. **Consistency First:** Enforce uniform naming, architecture, art direction, look-and-feel, and conventions across every task so pieces fit together seamlessly.

## Sub-Agent Roles

Define or invoke focused sub-agents for distinct responsibilities:

- **Researcher (`research`):** Surveys large docs, existing code, or environment tooling so the orchestrator stays oriented without cluttering context.
- **Implementer (`implementer` — write tools enabled):** Implements one small, tightly scoped task at a time, runs build/test verification, and reports changed files and verification results.
- **Adversarial Reviewer (`adversarial-reviewer` — read-only + command execution if needed, or read-only):** Assumes bugs exist. Hunts for spec violations, edge cases, determinism/concurrency hazards, subtle runtime errors, broken resource paths, dead code, and integration mismatches. Categorizes findings as `CRITICAL`, `HIGH`, `MEDIUM`, or `LOW`.
- **Quality & Consistency Evaluator (`quality-evaluator` — read-only / verification):** Checks builds/tests, verifies visual/style consistency, checks that interfaces fit together cleanly across tasks, and validates against every requirement in the design docs and checklist.

## Orchestration Procedure

### 1. Orient & Understand the Big Picture
- Read the project overview, relevant design documents, and task checklist (use `research` sub-agents for large surveys).
- Inspect existing reference code/assets (e.g., mockups, shaders, project configs) and environment tool versions so task briefs contain accurate facts rather than guesses.

### 2. Decompose into Manageable Tasks
- Break the requested phase or goal into an ordered sequence of small tasks (respecting dependencies; parallelize only when file ownership is disjoint and contracts are locked).
- For each task, define:
  - **Goal & Scope:** Exactly what to build and what *not* to touch.
  - **References:** Exact design doc paths and existing files to match.
  - **Contracts & Conventions:** Namespaces, class/file names, scene paths, shader parameters, and style rules.
  - **Verification:** Exact commands (e.g., `dotnet build`, tests, Godot headless checks) that must pass.

### 3. Execute Task Loop (Implement -> Review -> Fix -> Verify)
For each task:
1. **Brief & Delegate:** Invoke an `implementer` sub-agent with a crisp, self-contained brief.
2. **Adversarial Review & Quality Check:** Once implementation finishes, invoke an `adversarial-reviewer` (and/or `quality-evaluator`) sub-agent in a fresh context with the task's spec and list of changed files. Instruct it to verify builds, check every requirement against the design docs, and actively try to break the implementation.
3. **Remediate Findings:** If any `CRITICAL`, `HIGH`, or meaningful `MEDIUM` issues are found (or style/consistency drift), send a targeted fix request back to the `implementer` (via `send_message` or a fresh implementer) and re-run review until clean.
4. **Check Off & Advance:** Confirm the checklist item is marked `[x]` with concise Completed Notes, then move to the next task.

### 4. Phase-Level Integration & Consistency Audit
After all tasks in the phase are complete:
- Invoke a `quality-evaluator` / `adversarial-reviewer` sub-agent to audit the **entire phase end-to-end**:
  - Clean build with zero errors (and review any warnings).
  - Cross-task integration (namespaces, scene wiring, input -> simulation -> rendering flow).
  - Look-and-feel consistency against art direction and reference assets.
  - Checklist accuracy and cleanliness (no stray files, no unintended modifications).
- Resolve any integration issues via an `implementer` sub-agent.

### 5. Report to User
- Summarize what was accomplished per task, key review findings caught and fixed, verification results, and any open questions or next steps.
