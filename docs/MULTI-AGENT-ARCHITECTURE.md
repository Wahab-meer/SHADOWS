# SHADOW Multi-Agent Architecture

Status: an initial constrained, tool-backed delegation runtime is integrated into chat with five specialist profiles, a bounded coordinator, persisted task metadata, approval gates, and a Sub Agents monitor. This is not yet a system of five independent LLM agents, and target-device acceptance remains outstanding.

## Goal

Evolve SHADOW from a single assistant with tools into a coordinated desktop assistant with one Main SHADOW orchestrator and a set of specialist agents. Preserve the existing .NET 8 WPF application, chat, explicit SQLite memory, voice, file tools, coding tools, approval flow, and low-resource design. This is an incremental extension, not a rewrite.

## Core model

- **User** — sets goals and grants or denies consequential actions.
- **Main SHADOW (orchestrator)** — understands the request, creates a bounded task plan, selects specialists, delegates work, tracks progress, handles cancellation, validates returned results, and presents one coherent response.
- **Specialist agents** — focused role profiles with instructions, declared capabilities, tool allow-lists, input/output contracts, and resource limits. They reuse the configured SHADOW model and existing tools; they are not separate model instances.
- **Shared services** — existing chat/provider client, SQLite memory, credential storage, audit log, file/workspace services, approval service, and diagnostics. Agents use these services through interfaces; they do not create their own uncontrolled copies.
- **Task coordinator** — validates plans and dependencies, limits concurrency, applies timeouts/cancellation, persists bounded lifecycle metadata, and records safe task activity.

## Initial specialist roster

Start with five roles. These are logical agent profiles, not five permanently running heavyweight models:

1. **Research Agent** — web research, source collection, evidence summaries.
2. **Programmer Agent** — inspect workspace, propose bounded edits, and use existing approved build/test/repair tools.
3. **Computer Agent** — invoke only explicitly registered desktop capabilities; broad keyboard/mouse control remains disabled until separately secured and tested.
4. **File & Document Agent** — search and extract supported local files, prepare document operations, preserve reversible file handling.
5. **Testing Agent** — run approved tests, inspect diagnostics, and report verified outcomes; it does not silently edit source files.

Add Video Editor, Graphic Designer, Voice, Browser, and Security specialists only when a concrete provider or local tool adapter exists and its outputs can be verified. A role must never claim a capability merely because its name appears in the UI.

## Delegation lifecycle

1. Receive a user request and classify its intent and risk.
2. Build a bounded plan with explicit deliverables, dependencies, and acceptance criteria.
3. Select the minimum number of specialist agents required.
4. Execute independent, read-only tasks concurrently only within a small configurable limit; sequence conflicting or write tasks.
5. Require per-action user approval before consequential actions, external publishing, overwrites, installs, or destructive changes.
6. Validate each result against its contract; treat agent output, web pages, and files as untrusted data.
7. Retry only bounded transient failures. Stop on repeated failure, missing credentials, unsafe scope, or unclear requirements.
8. Return a consolidated result with completed, failed, and awaiting-approval tasks clearly distinguished.

## Safety and reliability requirements

- No unrestricted agent-to-agent command channel. All delegation and result handoff passes through the coordinator.
- Tool allow-lists are capability-scoped per agent and per task.
- Workspace confinement, expected-content checks, backups, and rollback rules from the existing coding/file tools remain in force.
- No secrets in prompts, logs, or agent-visible context unless strictly required by an explicitly configured provider call.
- Sensitive steps (CAPTCHA, OTP, payment, publishing, account changes) remain user-controlled.
- Persist task IDs, status transitions, timestamps, agent role, tool names, approval decisions, and bounded result summaries; do not log private document contents or credentials.
- Cancellation propagates to active work; app restart must recover or safely mark interrupted tasks. Timeouts are cooperative: every handler must honor its cancellation token, and any future external-process adapter must enforce its own process termination policy.
- Enforce maximum plan steps, tool calls, retries, output sizes, wall-clock time, and concurrent agents.
- Main SHADOW must distinguish verified tool results from assumptions and must not claim success without artifact/result verification.

## Low-resource strategy

The target baseline remains Windows 11, Intel Core i3 3rd generation, 4 GB RAM, with 1 GB VRAM intentionally deprioritized. Do not run a separate local LLM per specialist. Reuse the configured online model/provider client, load specialist instructions on demand, keep only lightweight task state in memory, and default to one active write-capable agent. Parallelism should be configurable and conservative. Offline specialist models are out of scope until measured on target hardware.

## UI direction

Use the supplied Stonic AI screenshot as a visual reference, not as a source of implementation claims. Add:
- Main AI Core with listening/thinking/working/paused/error states.
- Memory, Soul, Skills, and Settings entry points.
- Sub Agents panel showing five specialist roles, status counters, filters, persisted task history, and a dependency view backed by stored plan metadata. It supports individual cancellation only for an explicit allow-list of active read-only Research tasks; write-capable and browser tasks are excluded. Smoke tests lock down both allowed and denied tool/role combinations. Activity notices are transient, task-correlated, limited to 120 characters, and never presented as percentage completion.
- A full Visual Hub is not implemented; the current dependency view is a bounded first version.
- Chats, Logs, Notes, and Tasks views.
- Your World / Media Link only when their underlying data integrations are implemented.

Every UI status must be backed by real coordinator state. Do not display decorative fake activity.

## Delivery phases

### Phase 1 — foundations (implemented in the current constrained runtime)
- Define agent profile, capability, task, result, approval, and audit contracts.
- Introduce a coordinator service behind interfaces, without changing current chat/tool behavior.
- Add deterministic tests for routing, dependency ordering, explicit prerequisite result handoff, cancellation, concurrency limits, and failure handling.

### Phase 2 — first specialists (implemented as tool-backed profiles)
- Wrap existing research/browser, coding, file, computer, and testing capabilities as specialist profiles.
- Preserve existing approval gates and tool restrictions.
- Persist task lifecycle metadata locally and mark unfinished tasks interrupted on restart; do not persist raw tool arguments, task prompts, or tool outputs.

### Phase 3 — task-monitor UI (initial implementation delivered)
- Add Sub Agents, Visual Hub, and Tasks views driven by real persisted state.
- Add Memory/Soul/Skills/Settings navigation without duplicating existing services.

### Phase 4 — expansion (not yet implemented)
- Add creative/video/graphic and remote agents only after provider adapters, user-managed credentials, cost disclosure, permission boundaries, and output verification are available.

## Acceptance gates

A phase is complete only when:
- Windows build and smoke tests pass.
- Tests cover allowed and denied delegation, approval, cancellation, timeout, retry limits, task recovery, and untrusted agent output.
- A broader real end-to-end sample task on a representative workspace demonstrates delegation and verified results (still outstanding beyond deterministic smoke coverage).
- UI reflects actual persisted task state.
- Memory/CPU impact is measured on the target PC; no claim of target-device acceptance is made from CI alone.

## Current truth

The repository includes typed specialist profile/task/result contracts, five default role profiles, and a chat-integrated `delegate_specialist_tasks` tool. The main SHADOW model plans up to five structured tasks; each specialist is restricted to one existing SHADOW tool from a role-specific allow-list. Every task requires approval before execution, and existing tool-level approvals remain in force for consequential actions. Research, Programmer, Computer, Files, and Testing roles are connected to selected existing analysis, browser, workspace, file, course/skill, and build/diagnostic tools. Read-only tasks can run concurrently (maximum two); write-capable tasks reserve all execution slots and cannot overlap readers or other writers. The coordinator accepts unique task IDs and up to four prerequisite IDs per task, validates unknown/self references and cycles before persistence, and executes dependency-ready waves: independent tasks can run together, dependents start only after every prerequisite succeeds without requiring user action, and tasks are cancelled when a prerequisite is denied, fails, or pauses for human action. Dependencies enforce execution order, and dependent tasks may now declare up to four explicit `result_inputs` mappings from a successful direct prerequisite into existing string fields in their structured tool arguments. Mapping targets must already exist as string arguments, source tasks must be direct prerequisites, and the resolved request remains bounded to 32 KB. Transferred output is treated as untrusted text; the receiving specialist still applies its tool allow-list, input validation, and existing approvals. Results remain transient in memory and are not written to durable task history. It propagates caller cancellation, closes pending tasks when approval fails or cancellation interrupts planning, requests a bounded per-task timeout, and caps retained result/error text. Hand-off state is preserved, and browser handoff/workflow tasks cannot be batched with parallel work. Specialist task lifecycle and plan metadata are persisted in the existing local SQLite database, capped at 500 records, and unfinished tasks are marked interrupted when the shared task store is initialized after application restart. Durable history stores the specialist role, lifecycle status, timestamps, plan ID, task key, prerequisite IDs, and a tool-name label where available; raw task prompts, tool arguments, private document contents, and tool outputs are not persisted. The task-store migration adds plan metadata columns without deleting earlier history. Approved build and .NET tools emit bounded, transient progress notices correlated by task ID; the monitor places each notice on the matching task row and live activity label. These are real tool-reported stages, not percentage estimates, and raw process output is not forwarded or persisted. The specialists are constrained tool executors, not separate LLM instances; no extra local models are started. Deterministic smoke tests cover each role, tool allow-lists, approval/denial, dependency ordering, failed-prerequisite cancellation, cycle rejection, browser handoff isolation, cancellation, timeout, bounded outputs, read concurrency, write exclusivity, durable history, restart recovery, and task-change notifications, explicitly allow-listed read-only task cancellation, and refusal to individually cancel unapproved read or write tasks. The latest Windows CI result must be checked for the current commit before claiming these tests pass. This remains an initial runtime: the coordinator and task monitor retain plan/prerequisite metadata, an initial graphical dependency view now renders plan task cards, prerequisite arrows, and status colors from persisted metadata, with a saved-plan selector. The task store publishes change notifications after committed status updates, and the modeless monitor auto-refreshes while it is open alongside an active chat. The monitor can individually cancel only tasks whose tool is on an explicit pure-read Research allow-list; browser navigation, toolchain discovery, and write-capable tasks are excluded. Percentage progress stages and operation-aware write cancellation are not implemented yet. The Sub Agents / task monitor also provides role cards, status counters, filters, and persisted task/dependency metadata. Video editing and mobile remote control also remain unimplemented.
