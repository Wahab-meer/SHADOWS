# SHADOW Build Progress

This log records verified repository changes and test evidence. A source change is not considered runtime acceptance until the relevant Windows build, tests, and device checks pass.

## 2026-12-11 — Branch CI and first Soul Studio vertical slice

### Implemented
- Enabled the Windows build workflow on pushes to `work/shadow-master-completion`, not only PRs targeting `main`.
- Enabled x64/x86 release packaging on pushes to the completion branch, so installer artifacts can be produced from the working branch without merging to `main`.
- Added per-branch Windows-build concurrency so newer commits supersede stale validation runs.
- Added `SoulProfileStore` with local JSON persistence, a default SHADOW profile, create/edit/activate/delete operations, duplicate-name and voice validation, atomic file replacement, and protection against deleting the final profile.
- Added a Soul Studio WPF window to create and edit a character's name, personality, response style, behaviour rules, avatar description, and spoken voice; it includes a profile preview.
- Reconnected both Soul navigation shortcuts to the real Soul Studio window.
- Injected the active profile into new chat system instructions; assistant replies use the profile name and an explicitly selected profile voice can override the Settings voice.
- Added smoke-test coverage for profile persistence, active selection, prompt generation, duplicate names, invalid voices, deletion fallback, and last-profile protection.
- Updated architecture and completion-audit documentation. Avatar appearance is still descriptive metadata; a dynamic avatar renderer is not implemented.

### Commits on `work/shadow-master-completion`
- `0b052e8` — run Windows build CI on the completion branch.
- `a52835b` — run x64/x86 package workflow on the completion branch.
- `80ff1dd` — add persistent character-profile storage.
- `cd94bcc` — add Soul Studio editor UI.
- `0dcb031` — implement Soul Studio profile editing and activation.
- `1f6b903` — connect Soul navigation buttons.
- `0b17aa0` — open Soul Studio from the desktop shell.
- `761c0dd` — apply active Soul profile to chat and spoken replies.
- `bfd6aa9` — add Soul profile persistence and validation smoke tests.
- `151c400` — document Soul profile storage and integration.
- `99fbec4` — update the completion audit.
- `4924b9e` — keep one Windows build validation run per branch.

### Verification
- GitHub Actions successfully accepted the new branch triggers and started Windows build/package runs.
- A Windows build for commit `761c0dd` reached the solution-build step; its final result was not yet available at the time of this log update.
- Older queued package runs were superseded/cancelled as newer commits arrived. No installer from the latest Soul Studio source has been verified yet.
- The latest commit still needs its own final Windows build, smoke-test, and x64/x86 packaging results.
- This session has no local Windows desktop runtime; no local WPF launch or user's-PC verification has been performed.

### Next work
1. Verify the latest branch-head Windows build and smoke tests; fix any compile or test errors.
2. Verify x64 and x86 publish/install artifacts and inspect installer contents.
3. Add dynamic avatar/runtime-state presentation and further UI responsiveness checks.
4. Audit provider/chat request behaviour, voice interruption/cancellation, skill execution, and browser workflow recovery against the acceptance gates.
5. Complete clean-machine Windows installation/launch checks before calling release acceptance complete.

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
