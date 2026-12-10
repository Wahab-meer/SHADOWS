# SHADOW Build Progress

This log records verified repository changes and test evidence. A source change is not considered runtime acceptance until the relevant Windows build, tests, and device checks pass.

## 2026-12-11 — Startup diagnostics hardening

### Implemented
- Corrected the dashboard Logs shortcut to open the existing read-only Audit Log window.
- Disabled the Visual Hub, Soul Studio, Notes, and Tasks shortcuts until their actual workspaces exist, with tooltips explaining why; they no longer open unrelated modules.
- Removed XAML `StartupUri` startup so the application controls and can report failures while creating/showing the main window.
- Added application startup logging with runtime, OS, and process architecture metadata.
- Added centralized handling/logging for WPF UI-thread, AppDomain, and unobserved task exceptions.
- On startup/UI-thread failure, SHADOW now attempts to show a clear error dialog with the local diagnostics folder and exits with a non-zero code instead of silently continuing in an unknown state.
- Extended diagnostic records with exception type, HRESULT, and a flattened stack trace. Exception messages are intentionally excluded because they may contain user input, request data, or provider details.
- Added smoke-test assertions that verify the diagnostic event/type is written and exception messages are not written.

### Commits on `work/shadow-master-completion`
- `a39061a` — remove automatic StartupUri so startup is controlled by App.
- `587c404` — add startup and unhandled-exception reporting.
- `153a5b9` — add safe stack-trace diagnostics and log-directory access.
- `503a248` — test diagnostic logging and message redaction.
- `c39b020` — route Logs to the actual audit viewer.
- `86ad8da` — stop unfinished shortcuts from routing to Files, Settings, Memory, or Computer Control.
- `63ddfcf` — record the navigation safety fixes and current verification limits.

### Verification
- Repository file contents were fetched again after each write and checked against the intended changes.
- Source review confirmed the Audit Log window exists and is read-only; the dashboard now opens that window for Logs.
- The latest previously recorded Windows build and release-package runs succeeded on earlier commits (`a2fd1e4`); they do **not** verify the startup changes above.
- No Windows build, WPF launch, or smoke-test execution has yet been performed for the new commits in this session. This GitHub-only editing session has no Windows desktop runtime.
- The user's local installation has not been tested.

### Next work
1. Obtain a fresh Windows CI run for the current branch head and fix any compile/test failures.
2. Add deterministic tests for navigation route mapping and audit-window access; inspect remaining visible controls for misleading routes.
3. Implement the missing Character/Soul profile workflow and connect persisted profile settings to actual chat behaviour.
4. Continue through provider/chat, voice, skills, and bounded computer/browser acceptance gates.
5. Verify x64/x86 packages and clean-machine installation/launch on Windows before calling the release complete.

## Current honest status
Startup diagnostics are implemented in source but await fresh CI and real Windows launch verification. The full SHADOW product, feature acceptance gates, and final installer verification are not complete.
