# SHADOW Phase 0 — Baseline Code Map

Audit date: 2026-12-11  
Branch: `work/shadow-master-completion`  
Audited commit: `f8f50c5765a7fe8bfab41874a81c6fba8362930d`

## Scope and verification limits

This is a source-level baseline audit from the GitHub repository. No Windows desktop runtime or local .NET SDK is available in this GitHub inspection session, so no claim is made that the current branch was built, launched, or visually tested on the user's PC. The prior master audit records successful CI runs on an earlier baseline; those are historical evidence, not a fresh run for this commit.

## Solution and runtime map

- `SHADOW.sln`: one solution project, `src/SHADOW.Desktop/SHADOW.Desktop.csproj`.
- Desktop project: .NET 8 Windows WPF, nullable and implicit usings enabled; assembly name `SHADOW`.
- Dependencies: Microsoft.Data.Sqlite, System.Speech, NAudio, OpenXML, PdfPig, Playwright, ProtectedData.
- Startup: `App.xaml` uses `StartupUri="MainWindow.xaml"`; `App.xaml.cs` currently has no startup exception boundary or startup diagnostics hook.
- Main shell: `MainWindow.xaml` contains the dashboard, left navigation, center workspace, right-side panels and core pulse storyboards.
- Main shell code-behind: `MainWindow.xaml.cs` initializes component, writes app.started, refreshes provider status, starts a two-second system metrics timer after Loaded, and opens feature windows through tag-based routing.
- Smoke tests: `tests/SHADOW.SmokeTests` is a .NET 8 Windows WPF console project referencing the desktop app. Its program covers diagnostic parsing and several service/security behaviours; inspect the full test file before changing service contracts.
- CI: `.github/workflows/windows-build.yml` builds Release on Windows and runs the smoke-test console. Release packaging is separately defined in `.github/workflows/release-packages.yml`.

## Existing code areas

- Conversation: `ChatWindow.xaml(.cs)`, `ChatHistoryStore.cs`.
- Voice: `VoiceWindow.xaml(.cs)`, `MicrophoneAudioStream.cs`, `CloudSpeechRecorder.cs`, `CloudSpeechTranscriptionService.cs`, `CloudSpeechSynthesisService.cs`.
- Settings/provider: `SettingsWindow.xaml(.cs)`, `AppSettingsStore.cs`, credential-store implementation (locate by symbol before edits).
- Memory: `MemoryWindow.xaml(.cs)`, `MemoryStore.cs`.
- Skills: `SkillLibraryWindow.xaml(.cs)`, `SkillLibraryStore.cs`, `SkillPracticePlanner.cs`, `SkillPracticeStore.cs`.
- Computer and browser: `ComputerControlWindow.xaml(.cs)`, `ComputerControlPolicy.cs`, `AgentToolEngine.cs`, `BrowserAutomationService.cs`, `BrowserSessionVault.cs`.
- Files/safety: `FilesWindow.xaml(.cs)`, `FileSearchService.cs`, `SafeFileOperationService.cs`, `FileRecoveryWindow.xaml(.cs)`.
- Diagnostics/developer tooling: `BuildDiagnosticAnalyzer.cs`, `ProjectBuildAdapters.cs`, `IdeIntegrationService.cs`, `AgentWorkspaceService.cs`.
- Other existing windows include Courses and Audit Log. Their presence does not establish integration with the main assistant runtime.

## Verified navigation defects in MainWindow.xaml

The source contains two confirmed incorrect Tag mappings:
- Visible **Visual Hub** button has `Tag="Files"`, so the code-behind opens `FilesWindow` instead of a Visual Hub.
- Visible **Soul / Character** button has `Tag="Settings"`, so it opens `SettingsWindow` rather than a Character/Soul workspace.
These are source-confirmed defects. They are recorded for the planned navigation refactor; they have not been edited in this baseline step.

Other observations:
- Most navigation actions open separate modal windows via `ShowDialog()`, rather than switching integrated workspaces.
- Unknown destinations only change `PageTitle` and footer text; they do not render a corresponding page. This can create a visible but non-functional navigation item if used without a route.
- Dashboard's central visual uses pulse storyboards, but the code-behind shown in this audit does not connect those animations to real listening/thinking/speaking/task runtime states.
- The dashboard's right/left panel sizing and complete XAML still need a systematic measurement/DPI/resize audit; this source review alone does not certify pixel-perfect alignment.
- Settings code confirms local speech recognition depends on an installed Windows recognizer. The cloud speech path requires explicit enablement and a saved provider key. Therefore an Urdu option in a dropdown is not proof that Urdu speech works on the device.
- MainWindow uses native Windows system metric APIs and logs exceptions; first-run visible launch behaviour still needs clean-device reproduction because the user previously reported the installed EXE showed no window.

## Baseline status

| Area | Source evidence | Baseline state |
|---|---|---|
| WPF shell and navigation | MainWindow XAML/code-behind | Present; route defects confirmed |
| Live CPU/RAM/network | MainWindow timer and native APIs | Implemented in source; device verification pending |
| Chat/history | ChatWindow and ChatHistoryStore | Present; end-to-end provider test pending |
| Voice | VoiceWindow and speech adapters | Partial; Urdu device/provider tests pending |
| Memory | MemoryStore and MemoryWindow | Partial; unified automatic recall not established |
| Skills | Skill store/window/practice classes | Partial; planner integration requires audit |
| Computer agent | Allow-listed controls, tool engine, policy | Partial; full natural-language agent acceptance pending |
| Character/Soul | No dedicated editor found in inspected navigation/source | Not implemented/verified |
| Visual Hub | Route currently points to Files | Not implemented |
| Your World/Awareness | No module identified in current tree list | Not implemented/verified |
| Floating/Remote | No implementation identified in current tree list | Not implemented/verified |
| Windows installer and launch | workflow/installer files exist | Packaging source exists; clean-machine launch not verified |

## Immediate next engineering actions

1. Inspect complete MainWindow XAML and all route tags; build a route registry so visible navigation cannot point to the wrong module or silently fall through.
2. Inspect app startup/logging and CI history; add a reliable startup failure log/report path before attempting broad UI changes.
3. Inspect ChatWindow, VoiceWindow and agent services to map the actual shared runtime boundaries.
4. Inspect smoke tests and add route/configuration tests before navigation refactoring.
5. Build on Windows CI and run smoke tests; capture exact run ID, commit SHA and outcome.
6. Only then implement the first coherent Phase 1 UI slice in a separate focused commit. Keep user-selected final colours/logo pending.

## Continuation rule

On each "continue", resume from this audit and the latest verified repository commit. Re-read the branch head and relevant files first. Report source changes, test commands/results, and unverified device-only checks separately. Do not mark a module complete based on its page or button existing.
