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
- [x] Optional cloud transcription with explicit upload consent and automatic detection for Urdu, Roman Urdu, English, and mixed speech (provider-dependent)
- [x] Settings diagnostics show whether the selected Windows speech recognizer and spoken voice are actually installed
- [x] Automatic spoken-voice choice distinguishes Urdu script from English text and respects explicit language selection
- [ ] Dedicated Urdu-capable online/offline speech-to-text engine and verified Urdu text-to-speech voice; Windows built-in recognizer availability varies by installed language components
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
- [x] Verify x64 and x86 package generation in GitHub Actions at commit d09f54e (release run 574)
- [x] Rebuild and verify x64/x86 installers against the latest coding-agent repair, cancellation-safety, and end-to-end test changes (commit `6622068`; release run `48319605279`, both architectures and smoke tests successful)
- [ ] Test clean install, upgrade, launch, and uninstall on clean Windows machines
- [ ] Code signing
- [ ] Low-memory performance testing
- [x] Windows x64/x86 installer download, installation, upgrade, and uninstall guide
- [ ] Final release notes and remaining user documentation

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
- [x] Bounded artifact discovery and file-existence verification for Node, Flutter APK, generic Gradle APK/bundles, native Android APK/AAB, Python distributions, Cargo outputs, Unity Windows players, and Unreal Windows packages (only after successful build; no artifact means explicitly reported)

## Milestone 9 — Browser and platform integrations (planned)
- [x] Chat-integrated tool/function calling with bounded 8-round / 16-call runtime and per-action approvals
- [ ] Full IDE-aware coding agent: autonomous diagnostic analysis, propose targeted fixes, and bounded verified retry loop
- [x] Approval-gated single-fix verification cycle: apply exact reviewed edit with backup, separately approve build and test, stop on failure, and return bounded diagnostics/source context; no autonomous second edit
- [x] Explicitly approval-gated start of a separate repair task after the prior two-proposal repair task has ended
- [x] Safe cancellation of repair proposal/build/test approval prompts; pending proposal slots are released, applied edits retain backups, and unrelated tool cancellation still propagates
- [x] Read-only failed-fix review: compare the previous change summary with fresh bounded diagnostics/source context and prepare a revised proposal; no automatic edits or commands
- [ ] Browser automation with user handoff for CAPTCHA, OTP, and payments
- [x] Approval-gated project launch in installed Visual Studio, VS Code, or Android Studio (workspace-confined folder/solution target; launches the IDE only)
- [x] Approval-gated exact source-file edits with expected-content conflict checks and automatic recoverable backups
- [x] Multi-language source/configuration file reading for IDE project analysis
- [x] Bounded .NET/MSBuild, MSVC, TypeScript, GCC/Clang, Dart, and Rust diagnostic parser with source locations and code-specific investigation guidance (analysis only; no automatic edits)
- [x] Targeted MSVC C/C++ guidance for undeclared identifiers, syntax errors, conversions, overload/template mismatches, and missing include files (analysis only; no automatic edits)
- [x] Safe diagnostic source inspection: bounded 7-line excerpts around reported locations, workspace confinement, reparse-point rejection, and file-size/type limits
- [ ] YouTube and Meta platform workflows using supported APIs
- [x] Successful end-to-end coding-repair simulation in a disposable Node.js workspace (exact edit, backup, separate approvals, real build, and assertion test)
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
- [ ] User-approved skill capture from lessons and practical demonstrations
- [ ] Skill retrieval in task planning and cross-session application
- [x] Append-only skill practice records with success/partial/failed outcome, 1–5 rating, bounded feedback, and skill ownership validation
- [x] Approval-gated practice feedback recording and read-only review history tools
- [x] Skill Library practice-history UI with task, outcome, 1–5 rating, feedback capture, and per-skill history
- [x] Guided practice plan generation with bounded success criteria, reversible task framing, and explicit human review guidance
- [ ] Guided practice tasks, explicit quality criteria, and reviewed skill version updates
- [ ] Graphic design, video editing, and content creation adapters with export verification
- [ ] Supported YouTube/Meta publishing workflows with final confirmation and status checks

## Platform support
- [x] Document current .NET 8 platform boundary
- [ ] Verify Windows 10 x64/x86 and Windows 11 x64 on real devices
- [ ] Evaluate a separate legacy branch only if XP/Vista/7/8 support remains a requirement

A checked item means code or workflow configuration exists; it does not mean a downloadable installer or real-device test is verified. GitHub CI is not a substitute for testing on the user's own computers.
