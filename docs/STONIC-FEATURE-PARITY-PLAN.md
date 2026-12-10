# SHADOW — Stonic-Inspired Product Specification and Completion Plan

Last reviewed: 2026-12-11  
Target repository: `Wahab-meer/SHADOWS`  
Working branch: `work/shadow-master-completion`

## User-approved direction

The user has asked to convert SHADOW into a complete Windows desktop AI assistant with feature and experience parity to the publicly observable Stonic AI product. This means more than a dashboard reskin: all advertised controls must perform real work and share one assistant runtime.

The user explicitly asked that the final brand colours and logo be left undecided until they provide them. Do not finalize branding, logo, or colour palette without asking. Use a neutral temporary design-token palette while implementing structure and behaviour.

Do not make further unrequested edits to the existing dashboard merely to experiment. Work from an audited, isolated implementation plan; preserve working functionality and make small, reviewable commits. Before replacing any existing UI, inspect its XAML, view-model, navigation route, service dependencies, and tests.

This is a behaviour/experience reference. Do not copy Stonic proprietary source code, private models, paid backend, branding, or protected artwork. Implement SHADOW's own code and identity with comparable user-visible capability.

## Product principles

1. One integrated assistant: Chat, Voice, Memory, Skills, Character, Computer Agent, and history use shared services and context.
2. Real functionality only: no dead/demo buttons, misleading status labels, fake live data, or pages that only look implemented.
3. Honest capability labels: **Available** only after implementation and relevant tests; **Partial** when limited; **Planned** when absent.
4. User control: explicit permissions, visible progress, cancellation/Stop, privacy controls, and reversible actions.
5. Urdu-first quality: support Urdu, Roman Urdu, English, and mixed speech without silently substituting Hindi or English.
6. Free-first operation: no silent subscriptions, paid API usage, or required cloud plan. Explain optional provider costs; support local models when technically feasible.
7. Quality before breadth: finish, test, and polish each module before marking it complete.

## Full feature inventory and implementation requirements

### 1. Main dashboard and visual system
- Central animated assistant/character core.
- Distinct idle, listening, thinking, speaking, working, paused, error, and offline states.
- Animation responds to actual microphone/audio/runtime state; never fake listening or speaking.
- Left and right information panels; collapsible panels and responsive workspace.
- Navigation/workspace areas for Chat, Your World, Memory, Soul/Character, Skills, Visual Hub, Sub-agents, Computer Agent, Notes, Tasks, Logs, and Settings.
- Activity feed, system metrics, connection/provider status, task status and meaningful empty states.
- Consistent typography hierarchy, iconography, spacing tokens, grid, alignment, focus, hover, pressed, disabled, loading and error states.
- Window resizing, minimum-size behaviour, DPI/display scaling and keyboard navigation.
- Optional compact/floating assistant and optional desktop presence as separate features.
- Do not finalize colour palette, logo, or branding until user supplies preferences.

### 2. Character / Soul studio
- Built-in starter personas and create/edit/duplicate/delete custom persona profiles.
- User-defined name, description, system behaviour/instructions, tone, response length, language preferences and boundaries.
- Character/avatar selection and appearance configuration with user-owned or properly licensed assets.
- Voice selection, preview and per-character voice settings where provider supports it.
- Switch active character without losing conversation history; clearly define shared versus character-specific memory.
- Import/export persona configuration and restore defaults.
- Validate unsafe/conflicting instructions and show which profile is active.

### 3. Unified conversation runtime
- One conversation service shared by text chat, voice chat, floating assistant and computer-agent requests.
- New chat, history, search, rename, archive/delete, continue conversation and context management.
- Streaming responses, cancellation, retry, copy, attachments and clear error messages.
- File/image/PDF ingestion only when supported; communicate unsupported formats honestly.
- Provider/model selection, connection test, key storage in Windows Credential Manager, timeout and offline states.
- Local OpenAI-compatible endpoint support; no claim of offline intelligence until a local model is installed and verified.
- Provider abstraction so the app is not locked to one API.

### 4. Voice, wake word and language
- Push-to-talk and configurable global hotkey; clear microphone-active indicator.
- Optional wake word with explicit opt-in, visible listening state, mute/pause and privacy explanation.
- Device selection and microphone/speaker test.
- Speech-to-text and text-to-speech adapters; selectable voice and speed where supported.
- Urdu Pakistan, Roman Urdu, English and mixed-language test corpus.
- No silent language substitution; expose detected/transcribed language and allow correction.
- Graceful fallback to typing when speech provider/model is unavailable.
- Local/offline speech model support where distributable and hardware-appropriate; disclose downloads and resource requirements.

### 5. Memory and visual memories
- User-controlled memory capture, review, edit, pin, unpin, delete, pause/resume and clear-all flow.
- Search and semantic/keyword recall shared across Chat and Voice, subject to active persona rules.
- Explain what is stored and why; distinguish conversation history from long-term memory.
- Optional visual memories: user-selected image, editable caption/tags, local storage and deletion.
- Import/export and backup/restore with privacy safeguards.
- Never store credentials, secrets or sensitive information by default.

### 6. Skills library
- Browse/search/filter skills; inspect description, permissions, inputs, steps and examples.
- Enable/disable, install/import, create/edit/duplicate/export and delete.
- Skill invocation from natural-language intent through planner, not only manual buttons.
- Input validation, bounded permissions, timeout, cancellation, result verification and audit log.
- Versioning and practice/test runs; show actual outcomes.
- No skill may bypass computer-agent approvals or security policy.

### 7. Computer Agent
- Natural-language task request and transparent task plan.
- Observe/plan/ask approval/act/observe/verify loop.
- App launching, window interaction, keyboard/mouse and browser automation only through explicit, scoped capabilities.
- Progress timeline, current action, pause/Stop and recovery.
- Confirm before destructive file operations, account changes, payments, administrator commands or external submissions.
- Prefer reversible actions and provide undo/recovery when possible.
- Never claim a task succeeded without checking the resulting application/system state.
- Keep allow-list and least-privilege defaults; log actions without capturing unnecessary private content.

### 8. Sub-agents
- Bounded specialist roles (e.g. research, files, coding, planning) delegated by the main assistant.
- Explicit task scope, available tools, budget/time limits, cancellation and audit trail.
- Main assistant reviews and summarizes sub-agent outputs; no uncontrolled agent loops.
- User can inspect active/completed/failed delegations.

### 9. Visual Hub
- Create useful visual workspaces from prompts: charts, diagrams, dashboards and structured visual reports.
- Preview, revise, explain selected elements and export supported formats.
- Show source data and provenance where applicable.
- No fake generation: if no rendering engine is configured, explain what is missing.

### 10. Your World and Awareness
- User-selected interests and optional personalized briefing.
- Daily picks/research with source links and concise summaries when web provider is configured.
- Optional reminders/proactive prompts with schedule, quiet hours, pause and opt-out.
- Weather/location features only with explicit location permission and a configured provider.
- No background monitoring or unsolicited data collection by default.

### 11. Floating desktop assistant and presence
- Optional always-on-top compact character with drag/reposition, remembered placement and compact controls.
- Start voice/chat, mute, stop and reopen main window.
- Respect full-screen apps, focus, accessibility and low-resource idle behaviour.
- Optional animated wallpaper/desktop presence is separate and off by default.

### 12. Notes, tasks, logs and files
- Notes create/edit/search/archive/delete.
- Tasks and reminders with due date, status, completion and history.
- Unified activity/audit logs with filters and export.
- Local file search/preview only where useful; explicit confirmation for moves/deletes.
- Chat/task/agent references link to relevant records.

### 13. Remote/mobile companion
- Deferred until desktop core is stable.
- Secure pairing, strong authentication, encrypted transport, revocation and device list.
- Remote chat/voice/task status and explicitly approved computer actions.
- Threat model and security tests before enabling remote computer control.

### 14. Settings, privacy, diagnostics and updates
- AI provider/model, local endpoint, voice, language, devices, hotkeys, wake word and startup.
- Permission centre for microphone, camera, screen, files, browser and remote access.
- Privacy/data retention, export/delete, telemetry opt-in and backup controls.
- Diagnostics, logs, dependency/provider health and actionable errors.
- Update channel, version, release notes and rollback/recovery plan.

## Repository audit baseline (do not assume newer state without re-reading source)

The existing feature-parity audit records:
- WPF/.NET desktop foundation and central dashboard are present.
- Chat/history, SQLite memory primitives, skill store/practice records, bounded tool engine and audit/security primitives exist in partial form.
- Current computer control is limited compared with a full natural-language observe/act/verify agent.
- Voice exists in partial form; Urdu speech still depends on a compatible provider/model or Windows speech components.
- Character studio, Your World, Visual Hub, floating assistant, Living Wallpaper, Awareness, Visual Memories and remote companion are not yet complete.
- Existing settings include provider/model and speech options, but a source setting does not prove runtime functionality.
- Navigation routes and visible controls require an explicit audit; previously observed route/tag mismatches must be checked and fixed.
- The initial installed build did not open visibly on the user's PC. Clean install/launch diagnostics remain a release blocker.
- These are audit notes, not proof of current runtime correctness. Re-check repository code and CI before changing status.

## Delivery roadmap

### Phase 0 — Baseline and safe development setup
- Inspect repository tree, branch head, project files, solution, CI, tests, existing docs and all current changes.
- Identify build entry points, target frameworks, package dependencies, services, view models, navigation routes and app startup.
- Preserve user work; do not force-push, overwrite unrelated changes or edit the user's final branding choices.
- Record baseline build/test status and reproduce known startup issue from available CI/build logs.
- Create a feature-to-code map and a dependency graph.

### Phase 1 — UI foundation and design-system quality
- Build reusable layout primitives and design tokens (temporary neutral palette only).
- Establish responsive grid, spacing scale, typography, control sizing, panel boundaries and navigation model.
- Implement dashboard state model tied to actual assistant runtime events.
- Add automated layout/navigation checks where possible and manual screenshots at common DPI/scales.
- Acceptance: no clipping/overlap, no controls intruding into other controls, no hidden labels, no dead routes, keyboard focus visible, resize/DPI stable.

### Phase 2 — Unified assistant core
- Consolidate chat/voice request pipeline, conversation context, cancellation, streaming, provider abstraction and event bus.
- Make every workspace use the same active conversation/persona and status.
- Acceptance: text and voice share history/context; cancellation stops work; errors are visible and recoverable.

### Phase 3 — Character, Memory and Skills
- Deliver persona editor and switching.
- Connect user-controlled memory CRUD/recall to the unified runtime.
- Connect Skills retrieval/execution to planner with permissions and audit.
- Acceptance: create/edit/switch persona; save/retrieve/delete memory; run and disable a skill; tests prove each.

### Phase 4 — Voice quality and desktop hotkeys
- Provider-backed Urdu STT/TTS, mixed-language tests, device setup, global push-to-talk and optional wake word.
- Acceptance: recorded test cases pass; no silent language substitution; clear consent and mute state.

### Phase 5 — Computer Agent and sub-agents
- Plan/approve/act/observe/verify/stop; bounded delegation; action log and recovery.
- Acceptance: safe tasks complete and are verified; sensitive actions are blocked or confirmation-gated; Stop is responsive.

### Phase 6 — Visual Hub, Your World and Awareness
- Implement only with actual rendering/research/scheduling providers; show provenance and honest provider status.
- Acceptance: generated output is viewable/exportable; briefing sources are inspectable; proactive actions are opt-in.

### Phase 7 — Floating presence and remote
- Floating assistant first; mobile remote only after authentication, encryption, revocation and threat-model review.
- Acceptance: overlay respects focus/full-screen; remote pairing can be revoked; remote actions require scoped approval.

### Phase 8 — Release hardening
- CI build, unit/integration tests, static analysis, UI/navigation tests, packaging, clean Windows 10/11 install/launch/uninstall.
- Test non-admin launch, first-run with no API key, offline mode, provider failure, mic unavailable, display scaling, low memory and upgrade path.
- Acceptance: installer launches a visible window; no unhandled startup exception; no dead controls; all feature statuses accurately reflect tests.

## UI and interaction acceptance checklist (must be run for every page)
- No clipped/truncated text at supported window sizes or Windows scaling factors.
- No overlapping controls, sliders, cards, labels, icons or scrollbars.
- Consistent spacing tokens and aligned edges/baselines.
- Controls have clear labels, accessible names, tooltips where needed, focus/hover/pressed/disabled/loading/error states.
- Buttons execute a real command or are visibly disabled with an explanation.
- Navigation maps to the correct page and preserves expected state.
- Scroll areas have correct bounds and do not hide final controls.
- Empty/loading/error/success states are designed and tested.
- Motion is purposeful, state-driven, reduced when idle, and respects reduced-motion/accessibility settings.
- Window resize and DPI scaling are checked at 100%, 125%, 150% and narrow window dimensions.
- Keyboard-only navigation and readable contrast are checked.

## Engineering workflow and continuation protocol
For each feature:
1. Re-read relevant files and current branch state before editing.
2. Identify exact source files, service boundaries, dependencies and acceptance tests.
3. Implement the smallest coherent slice; avoid broad unreviewed rewrites.
4. Add/update automated tests and run them.
5. Run build and report exact command/result; never imply Windows-device validation if only CI was run.
6. Inspect UI at multiple sizes/scales when UI changes.
7. Commit with a focused message and update this document's status/evidence.
8. Report what changed, what passed, what remains, and the next concrete step.

When the user says "continue", resume from the latest verified phase and repository state. Do not ask them to repeat this specification. Do not claim a feature, commit, installer or test exists unless verified in the repository/tool output.

## Current immediate next task

Start Phase 0: inspect the current branch tree and source (including solution/project files, app startup, MainWindow, navigation, view models, services, tests and CI). Produce a verified code map and baseline build/test result before changing application UI. Then begin Phase 1 in isolated, reviewable slices. Do not change the final logo or colour palette until the user provides them.

## Definition of done

SHADOW is complete only when the required modules are implemented, connected to the unified assistant runtime, their controls work, acceptance tests pass, UI quality checks pass, and a clean Windows installer has been tested to install, launch visibly, update and uninstall. A feature inventory, attractive mock-up, or successful compile alone is not completion.
