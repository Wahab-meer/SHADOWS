# SHADOW Master Completion Audit

Baseline: `main` at commit `25e0ac16fcc9379ba84f5a4f31f3ce7c81bcab88` (2026-12-08).

This audit is based on the repository README, ROADMAP, architecture notes, language guide, AI-chat setup guide, and the latest Windows CI run. A checked roadmap item means implementation/configuration is present; it does not prove real-device acceptance.

## Existing implementation (preserve)

- .NET 8 WPF desktop shell, dashboard, navigation, CPU/RAM/network indicators. Dashboard side panels now collapse at tested policy breakpoints (right panel below 1220 DIP, left navigation below 1020 DIP), with a 900 DIP minimum window width; actual interactive DPI/layout acceptance remains pending.
- OpenAI-compatible streaming chat, cancellation/retry, provider settings, Credential Manager API-key storage.
- SQLite conversation history, multiple conversations, export, and explicit local memory with opt-in context injection.
- Urdu-first response policy and configurable language settings.
- Windows speech adapters, push-to-talk, microphone selection, and recognizer/voice diagnostics.
- Local file-name/content search, bounded PDF/DOCX extraction, reversible quarantine, persistent restore history.
- Allow-listed, confirmation-gated launch of Calculator, Notepad, and File Explorer; local audit history.
- Development/project tooling: capability catalogue, toolchain discovery, workspace-constrained file creation/edits, approval-gated build/test adapters for listed ecosystems, diagnostic parsing, IDE launch, and reviewed single-fix cycle.
- Skill/course library primitives and related UI.
- Soul Studio profile CRUD, local persistence, active-profile selection, chat system-instruction integration, and per-profile spoken voice selection are implemented. The shared runtime state now connects chat, tool execution, microphone capture, transcription, and voice playback to dashboard core animations. Runtime-state build/test and x64/x86 installer workflow verification passed on the prior branch head (runs `48632540615` and `48632540518`). The responsive-layout commits added after that verified head are awaiting a fresh Windows CI run. Avatar appearance remains descriptive metadata only.
- CI build and x64/x86 self-contained package/installer workflows.

## Explicit gaps documented by the repository

1. Dynamic per-profile avatar rendering from Soul Studio appearance settings; runtime activity states (idle/listening/thinking/speaking/working/error) are now connected to the dashboard core, but profile-specific avatar artwork is still preview metadata only.
2. Dedicated, verified Urdu speech-to-text and natural Urdu text-to-speech; current Windows recognizer availability depends on installed language components.
3. Wake-word activation.
4. Broad keyboard/mouse and multi-step computer automation with isolated permissions, reliable undo, and target-device tests.
5. Fully autonomous IDE-aware coding loop; current reviewed fix cycle is deliberately single-fix and approval-gated.
6. Browser automation workflows and end-to-end recovery tests.
7. Graphic design, video editing, and content-creation adapters with verified exports.
8. Offline language-model experience and measured low-memory behavior.
9. Clean-machine install/upgrade/uninstall, code signing, and real-device Windows 10/11 verification.
10. Mobile pairing/remote control and multi-device sync are planned, not implemented.

## Acceptance gates

A feature is not called complete until its relevant automated tests pass and its manual/device acceptance checks are recorded. External providers require user-supplied credentials and consent; paid services must not be silently enabled. Destructive or consequential computer/file actions remain approval-gated.

### Gate A — Release baseline
- Build the solution in CI.
- Run all smoke tests.
- Generate x64 and x86 portable/installer artifacts.
- Verify clean install, launch, upgrade, and uninstall on supported Windows devices.

### Gate B — Urdu voice
- Integrate a dedicated Urdu-capable STT/TTS provider behind explicit settings and consent.
- Test Urdu script, Roman Urdu, mixed Urdu-English, technical terms, noisy-room input, cancellation, and network/provider failure.
- Report unavailable provider/credentials honestly; never silently substitute Hindi/English.

### Gate C — Computer and browser automation
- Add scoped capabilities, per-action approval, visible task progress, cancellation, audit events, and reversible operations where possible.
- Keep shell/admin/destructive actions disabled unless separately designed and reviewed.
- Add deterministic tests for deny/approve paths and recovery.

### Gate D — Coding agent
- Extend the existing project tooling into bounded plan → inspect → propose patch → approval → build/test → review cycles.
- Enforce workspace confinement, backups, expected-content checks, time/output limits, and stop-on-failure.
- Test representative JavaScript/TypeScript, Python, C#, C/C++, and Java projects where matching toolchains exist.

### Gate E — Creative workflows
- Add provider adapters for image/design and video generation/editing only where an actual supported API or installed tool exists.
- Keep credentials user-managed; disclose cost/limits; require approval before export, overwrite, or publishing.
- Verify output files and metadata rather than claiming success from a submitted request.

### Gate F — Offline and performance
- Provide an optional local-model adapter; do not bundle a large model by default.
- Measure startup, idle RAM, model RAM, latency, and CPU use on the stated low-resource baseline.
- Make offline availability and model download size explicit.

## Current verification snapshot

- Baseline Soul Studio source commit `22cbd7c551c044c693a3f657ab16592e1e17728f`: Windows Release build and 260 smoke assertions passed (run `48630852339`).
- Current branch head is being updated with shared runtime-state integration; its fresh Windows build/test and x64/x86 package workflows must complete before this feature is marked verified.
- A current-branch x64 installer compile completed successfully in run `48631432274`, but the run was superseded before install/launch/uninstall verification and artifact upload; it is not a verified installer release.
- CI success does not establish clean-machine installation or target-PC feature acceptance.

## Working rule

Develop on a dedicated completion branch, preserve `main`, make small reviewable commits, and merge/release only after the applicable acceptance gates pass. Update this document as tests and implementations become real; do not turn planned items into checked items prematurely.
