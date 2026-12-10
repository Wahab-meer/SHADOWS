# SHADOW Roadmap

## Milestone 1 — Desktop foundation
- [x] Repository structure and project documentation
- [x] WPF dashboard shell and navigation
- [x] Separate AI Chat window
- [x] OpenAI-compatible chat request path
- [x] Windows CI build and automated smoke tests
- [ ] User-side build and smoke test
- [x] Dashboard CPU, physical RAM, and network availability metrics

## Milestone 2 — Core application
- [x] Provider settings and Windows Credential Manager API-key storage
- [x] SQLite chat history, per-conversation clear, and legacy JSON migration
- [x] Multiple conversations: create, select, rename, delete, and auto-title
- [x] Rotating diagnostic logs with secret-safe event details

## Milestone 3 — AI chat
- [x] Provider-compatible chat requests
- [x] Streaming responses and cancellation
- [x] Export current conversation to Markdown or text
- [x] Bounded retry for HTTP 429 and 5xx responses

## Milestone 4 — Voice
- [x] Urdu-first response policy: Urdu (Pakistan) in Urdu script by default; understand Urdu, Roman Urdu, and mixed Urdu-English commands; configurable English or automatic response language
- [x] Configurable speech-recognition language with exact installed Windows recognizer selection and no silent Hindi/English fallback
- [x] Settings diagnostics show whether the selected Windows speech recognizer and spoken voice are actually installed
- [x] Automatic spoken-voice choice distinguishes Urdu script from English text and respects explicit language selection
- [x] Optional cloud speech-to-text for user-confirmed WAV recordings using HTTPS, configured credentials, a 24 MB recording-time hard cap (below the provider's 25 MB upload ceiling), sample-aligned PCM truncation, and a language hint derived from the selected culture (including Urdu, English, and Chinese)
- [x] Allow users to discard an online voice recording locally without uploading it; the recorder also enforces a single stop path when manual stop and automatic size-limit stop race
- [x] Configurable cloud speech synthesis for chat replies with model and voice selection; smoke tests verify an Urdu-text request, while actual voice quality depends on the chosen provider voice
- [ ] Offline Urdu recognition and target-device verification of natural Urdu speech quality
- [x] Local Windows speech-to-text and text-to-speech adapters
- [x] Push-to-talk start/stop controls
- [x] Microphone device selection with explicit input device selection and refresh
- [x] Clearer OS-level microphone permission diagnostics (direct Windows privacy-settings shortcut and troubleshooting guidance)
- [ ] Wake-word support, only after idle-resource and false-activation testing

## Milestone 5 — Local tools, memory, and control
- [x] Read-only local file-name and text-content search
- [x] Bounded PDF and DOCX text extraction
- [x] Local SQLite memory manager with add/list/search/confirmed delete
- [x] Memory search by category or content with parameterized, plain-text matching
- [x] Optional, user-controlled memory inclusion in AI chat (off by default)
- [x] Strict allow-list computer control for Calculator, Notepad, and File Explorer
- [x] One-time, per-action scoped approval (no persistent grants) and local UTC audit log
- [x] In-app read-only audit history viewer with refresh and bounded recent-entry display
- [x] System-directory executable resolution
- [x] Automated smoke tests for memory CRUD/search, validation, and computer-control path checks
- [x] Confirmation-gated reversible file quarantine with one-step Undo while the Files window remains open; restore refuses overwrite
- [x] Persistent JSON quarantine history and restart-safe restore across nested folders (reparse points skipped; no overwrite)
- [x] Recovery history window to list all nested quarantined files and restore a selected item
- [x] Reversible file-operation rollback through selected-item restore; app launches remain one-shot actions
- [ ] Broader computer automation (keyboard/mouse, multi-step workflows, and app-specific control) — intentionally disabled until isolated permissions, reliable undo, and target-device testing exist
- [ ] User-side practical verification on target PCs

## Milestone 6 — Packaging and release
- [x] Add Inno Setup installer definition
- [x] Add CI workflow for self-contained x64 and x86 packages/installers
- [x] Verify initial x64 and x86 package generation in GitHub Actions; repeat against the final release commit
- [x] CI install/reinstall/uninstall smoke tests for x86 and x64 installers on clean hosted Windows runners (temporary folders; GUI launch is not tested)
- [ ] Target-PC upgrade, application launch, and performance verification
- [ ] Code signing
- [ ] Low-memory performance testing
- [x] Initial user installation documentation and pre-release notes (target-device acceptance and production release remain separate gates)

## Milestone 7 — Mobile and multi-device access (planned; not implemented)
- [ ] Secure device identity, QR/one-time pairing, device list, and revocation
- [ ] Authenticated TLS remote API and safe outbound relay
- [ ] Android-friendly remote dashboard/client with paired-PC selection
- [ ] Remote chat, task status, notifications, and approval prompts
- [ ] Per-device permissions, short-lived sessions, audit, and reconnect handling
- [ ] Optional encrypted sync; local data remains private by default
- [ ] Multi-PC routing and conflict handling
- [ ] Security and real-device network tests

## Milestone 8 — Browser, development, and platform agents
- [x] Universal project capability catalog: Android, iOS, cross-platform mobile, web, Windows desktop, cross-platform desktop, Unity/Unreal games, backend APIs, AI/data, and database projects
- [x] Deterministic project-request analyzer tool with bounded input and explicit platform constraints
- [x] Read-only toolchain discovery for .NET, Java, Node/npm, Python/pip, Gradle, Flutter/Dart, Android adb, MSBuild, Unity/Unreal, Rust, CMake, Docker, Git, and Xcode (host-aware; no command execution or installation)
- [x] Unity Hub, Epic Games Launcher, and default per-user Android SDK installation-path discovery; report resolved executable paths (existence checks only)
- [x] Build preflight resolves required executables and reports missing toolchains before requesting execution approval (no automatic installation)
- [ ] Safe, user-approved toolchain installation checks per project profile
- [x] Multi-language workspace file creation for common mobile, web, backend, systems, and data languages (bounded text; no overwrite; workspace confinement)
- [x] Approval-gated, fixed-command build/test adapters for Node/npm, Flutter APK, generic Gradle wrapper, native Android Gradle, Python, Rust/Cargo, Go modules (`go build ./...` / `go test ./...`), and .NET (bounded runtime/output; project scripts may execute code)
- [x] Non-zero build exit codes fail the tool result; successful builds report only verified, workspace-confined artifact paths
- [x] Approval-gated Unity Windows x64 player build adapter (batch mode; requires installed Editor and valid Unity project)
- [x] Approval-gated Unreal Windows x64 packaging adapter (RunUAT BuildCookRun; requires installed engine and valid .uproject)
- [x] Approval-gated iOS/macOS Xcode build handoff document generator (documents inspection, simulator build/test, archive/export, signing prerequisites, and explicit host limitations; does not claim to run a remote Mac build)
- [x] Bounded artifact discovery and file-existence verification for .NET outputs, Node, Flutter APK, generic Gradle APK/bundles, native Android APK/AAB, Python distributions, Cargo outputs, Unity Windows players, and Unreal Windows packages (only after successful build; no artifact means explicitly reported)

## Milestone 9 — Browser and platform integrations (planned)
- [x] Chat-integrated tool/function calling with bounded 8-round / 16-call runtime and per-action approvals
- [ ] Full IDE-aware coding agent: autonomous diagnostic analysis, propose targeted fixes, and bounded verified retry loop
- [x] Approval-gated single-fix verification cycle: apply exact reviewed edit with backup, separately approve build and test, stop on failure, and return bounded diagnostics/source context; no autonomous second edit
- [x] Read-only failed-fix review: compare the previous change summary with fresh bounded diagnostics/source context and prepare a revised proposal; no automatic edits or commands
- [x] Explicit visible-browser user handoff for CAPTCHA, one-time codes, and payment confirmation; SHADOW pauses and does not read, fill, click, or submit sensitive values
- [x] Approval-gated project launch in installed Visual Studio, VS Code, or Android Studio (workspace-confined folder/solution target; launches the IDE only)
- [x] Approval-gated exact source-file edits with expected-content conflict checks and automatic recoverable backups
- [x] Multi-language source/configuration file reading for IDE project analysis
- [x] Bounded .NET/MSBuild, MSVC, TypeScript, GCC/Clang, Dart, and Rust diagnostic parser with source locations and code-specific investigation guidance (analysis only; no automatic edits)
- [x] Targeted MSVC C/C++ guidance for undeclared identifiers, syntax errors, conversions, overload/template mismatches, and missing include files (analysis only; no automatic edits)
- [x] Safe diagnostic source inspection: bounded 7-line excerpts around reported locations, workspace confinement, reparse-point rejection, and file-size/type limits
- [ ] YouTube and Meta platform workflows using supported APIs
- [ ] End-to-end workflow tests with verification and recovery

## Milestone 10 — Teachable skills and creative agent (in progress)
- [x] Persistent SQLite skill library primitive with bounded fields, source attribution, search, timestamps, and delete
- [x] Approval-gated chat tools to save, search, and delete learned skills
- [x] Task-aware retrieval of relevant saved skills into chat context (bounded; treated as untrusted reference notes)
- [x] Skill create/review/search UI and guided lesson review
- [x] Course library UI for searching courses and lesson excerpts, opening HTTPS sources, and saving resumable checkpoints
- [x] Local course notebook for user-supplied transcript/caption excerpts with HTTPS source attribution, section, time ranges, bounded notes, search, and persistent storage
- [x] Course Library imports user-provided SRT/WebVTT caption files locally, splits them into bounded timestamped excerpts, and stores them in the searchable lesson notebook
- [x] Resumable course checkpoints with source deduplication, saved position/status, searchable progress, and no-backwards checkpoint updates
- [ ] Automated course/video intake with transcript or captions, chunked analysis, source/time references, and resumable progress
- [x] Approval-gated saving of reviewed course transcript excerpts into the local lesson notebook
- [x] Approval-gated reusable skill capture from an exact saved lesson excerpt; previews transcript, notes, proposal, URL, and time range, and preserves source attribution without model-weight changes
- [x] Task-aware saved-skill retrieval in chat and across conversations (bounded, user-approved skills, untrusted context)
- [x] Append-only skill practice records with success/partial/failed outcome, 1–5 rating, bounded feedback, and skill ownership validation
- [x] Approval-gated practice feedback recording and read-only review history tools
- [x] Skill Library practice-history UI with task, outcome, 1–5 rating, feedback capture, and per-skill history
- [x] Guided practice plan generation with bounded success criteria, reversible task framing, and explicit human review guidance
- [x] Approval-gated offline SVG vector design creation with script/external-resource validation and workspace-confined no-overwrite export
- [x] Guided practice tasks, explicit quality criteria, and reviewed skill version updates
- [ ] Graphic design, video editing, and content creation adapters with export verification
- [ ] Supported YouTube/Meta publishing workflows with final confirmation and status checks

## Platform support
- [x] Document current .NET 8 platform boundary
- [ ] Verify Windows 10 x64/x86 and Windows 11 x64 on real devices
- [ ] Evaluate a separate legacy branch only if XP/Vista/7/8 support remains a requirement

A checked item means code or workflow configuration exists; it does not mean a downloadable installer or real-device test is verified. GitHub CI is not a substitute for testing on the user's own computers.


## Milestone 11 — Multi-Agent SHADOW (initial tool-backed delegation implemented)
- [x] Define typed agent profile, capability, task, result, structured-input, and handoff contracts
- [x] Add a bounded coordinator with per-task approval, maximum five tasks per request, two concurrent read-only tasks, exclusive write-capable execution, cancellation, timeouts, and bounded outputs
- [x] Connect five focused roles to selected existing SHADOW tools through the chat tool `delegate_specialist_tasks`, with per-role allow-lists and existing per-action approvals
- [x] Add smoke coverage for each specialist role, allowed/denied delegation, tool allow-lists, browser handoff isolation, cancellation, timeout, read concurrency, write exclusivity, and output limits
- [x] Persist specialist task lifecycle and plan metadata (plan ID, task key, prerequisite IDs) in the existing local SQLite database; cap history at 500 records, migrate earlier task-store schemas safely, and mark unfinished tasks as interrupted on process restart (raw tool arguments, task prompts, and tool outputs are not persisted)
- [x] Add dependency-aware multi-step plans with unique task IDs, cycle/unknown-dependency validation, dependency-ready execution waves, and automatic cancellation when a prerequisite fails or is denied
- [x] Add explicit, bounded result handoff from a successful direct prerequisite into an existing string argument of a dependent specialist tool; cap mappings and input size, treat transferred output as untrusted text, and keep outputs transient
- [x] Add Sub Agents / task monitor with five specialist role cards, status counters, filters, and SQLite history showing plan IDs, prerequisite links, and lifecycle states
- [x] Add graphical dependency view with task cards, prerequisite arrows, status colors, saved-plan selection, and execution-stage labels derived from actual lifecycle state
- [x] Add committed task-state change notifications and a modeless Sub Agents monitor that auto-refreshes alongside an active chat
- [x] Add guarded individual cancellation only for an explicit allow-list of active, pure read-only Research tools; browser navigation, toolchain discovery, and write-capable tasks are excluded
- [x] Adapt specialist read-only concurrency to the .NET runtime memory limit: one slot at or below 6 GiB (including the 4 GB target PC), two slots above it
- [x] Show truthful execution-stage labels in task history and dependency cards; do not invent percentage completion while tools lack measured progress callbacks
- [x] Forward transient, task-correlated build/.NET progress notices into the matching Sub Agents history row and live activity label; process output is bounded, raw lines are never sent to the monitor or persisted, and no percentage is invented; smoke tests verify task ID correlation and the 120-character message bound
- [ ] Add percentage progress stages and safe, operation-aware cancellation for write-capable work
- [ ] Add creative/video/graphic specialist adapters only when supported providers/tools and output verification exist
- [ ] Measure CPU/RAM impact on the 4 GB target PC; do not run a separate local LLM per specialist

See [Multi-Agent Architecture](docs/MULTI-AGENT-ARCHITECTURE.md) for the current tool-backed delegation model, safety boundaries, and remaining acceptance gates. This is an initial constrained delegation runtime: the main SHADOW model plans tool-backed specialist tasks, but separate specialist LLMs and the Visual Hub/cancellation controls are not implemented yet. Durable history stores lifecycle and dependency metadata only; task prompts, tool arguments, and tool outputs remain transient for privacy.
