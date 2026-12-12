## 2026-12-12 — Automatic microphone device change detection

### Implemented
- The Voice window now monitors the microphone inventory every three seconds while idle.
- Newly connected or removed microphone devices refresh the selection and availability controls without requiring the user to press Refresh.
- Device polling pauses during local capture, online recording, and cloud transcription so it does not interfere with an active audio operation.
- The monitor is stopped and detached when the Voice window closes.
- Device signatures include the displayed device label so an unchanged device list does not trigger repeated refreshes.

### Verification status
- Source change committed to `work/shadow-master-completion`.
- Windows build, smoke tests, and x64/x86 installer lifecycle checks are pending for this exact source change. No test pass is claimed yet.
- Hosted CI cannot prove physical microphone hot-plug behaviour across all audio drivers; this requires a local PC acceptance check.

### Next
1. Run Windows build and smoke tests against the exact source head.
2. Inspect any warnings or failures and fix before release packaging.
3. Continue cloud recording failure recovery and browser task checkpoint coverage.

---

## 2026-12-12 — Cloud speech output status clarity and verified release

### Implemented
- Settings now reports local Windows speech output separately from configured cloud speech output.
- The cloud status shows the configured synthesis model and voice, and explains that provider/voice compatibility is confirmed when the user actually speaks a transcript. This avoids presenting a missing local Windows voice as proof that cloud TTS is unavailable.

### Verification — exact source commit
- Commit: `19fe7694dfb268b87392cae71adc43a3407f5338`.
- Windows Build #935: success.
- Windows Release Packages #741: success.
- Both x64 and x86 jobs passed solution build, smoke tests, self-contained publish, installer build, and scripted install/reinstall/launch/uninstall checks.
- Four artifacts were uploaded and are associated with the exact commit above: `SHADOW-Setup-x64`, `SHADOW-Setup-x86`, `SHADOW-win-x64-portable`, and `SHADOW-win-x86-portable`.
- These hosted checks do not prove real microphone/speaker operation, Urdu recognition quality, display scaling, or performance on the user's physical PC.

### Next
1. Continue reviewing the Voice window for device hot-plug, unavailable recognizer, cloud-provider failure, and cancellation recovery.
2. Continue browser workflow checkpoint/recovery coverage and visible task progress.
3. Keep the user's local-PC acceptance checks separate from hosted CI claims.

---

## 2026-12-12 — Browser session crash recovery hardening

### Implemented
- Browser automation now reuses a page only when the page is open, the browser process is connected, and its context still exists.
- A Playwright protocol/runtime failure invalidates and closes the stale temporary browser session instead of leaving SHADOW to reuse a disconnected browser object.
- The next retry can create a clean browser session; the user receives a clear retry message.
- Added deterministic smoke assertions for live-session reuse and recovery after page closure, browser disconnection, or missing context.

### Verification
- Source and smoke-test changes committed to work/shadow-master-completion.
- Fresh Windows build, smoke tests, and x64/x86 installer lifecycle workflows are required for this change. No result is claimed until those runs complete.
- Hosted CI cannot simulate every real browser crash, installed-browser variant, or the user's local browser profile.

### Next
1. Inspect the fresh Windows build and smoke-test results for this exact source head.
2. Verify x64/x86 installer lifecycle and artifact provenance.
3. Continue browser workflow recovery/checkpoint verification and voice interruption/device recovery.

---
## 2026-12-11 — Microphone-optional voice window fallback

### Implemented
- Made the transcript editor explicitly usable as a typed/pasted command surface when no microphone exists or Windows cannot enumerate audio devices.
- The no-device state now explains that voice capture is unavailable while typed commands can still be sent to the existing AI Chat pipeline.
- Online recording is disabled unless a microphone is present, cloud speech is enabled in Settings, and no cloud recording/transcription is active. This prevents a misleading enabled recording action on PCs without input hardware.
- Added smoke assertions for the cloud-capture availability policy and the microphone-free typed fallback copy. No microphone, speaker, or GPU is made a startup requirement.

### Verification
- The parent command-first commit `cc442c5` passed Windows build #929 and Release #735 for both x64 and x86, including installer build, install/reinstall, launch, uninstall, and artifact upload.
- These new voice-fallback changes require their own fresh Windows build, smoke tests, and release package verification before they are considered tested.
- This UI fallback supports text commands without a microphone; it does not claim that voice recognition works without audio hardware.

---

## 2026-12-11 — Dashboard command-first task entry

### Implemented
- Replaced the dashboard's two equally prominent Start voice / Open chat action buttons with one natural-language task field. The field is the primary entry point; Enter submits the command, while Voice remains available as an optional input route in the Voice tools.
- Dashboard commands now open the existing unified chat/task pipeline with the submitted prompt prefilled and automatically dispatched after local conversation history loads.
- This reuses existing offline local-command handling, configured provider chat, bounded tool execution, and existing approval gates; it does not introduce a parallel or fake command engine.
- Updated the dashboard greeting to describe task delegation rather than button navigation.

### Verification status
- Source changes are prepared on top of `0b6e4aa`; Windows build, smoke tests, and x64/x86 release workflows must run against the resulting commit before this slice is marked verified.
- The parent commit's Windows build #928 passed. Release workflow #734 has x64 install/launch/uninstall and artifact upload passed; x86 installer lifecycle is still in progress. No installer is being distributed from this in-progress run.

### Next
1. Verify the command-entry XAML and auto-dispatch path in Windows build/smoke CI.
2. Verify x86 installer lifecycle and retain exact-SHA artifact provenance.
3. Continue voice hands-free/wake-word capability and task progress visibility without making buttons the primary interaction.

---

## 2026-12-11 — Ordinary-PC compatibility audit and CI re-verification queued

### Source audit
- Re-read the branch's master prompt, compatibility policy, Windows support policy, WPF startup path, adaptive performance policy, dashboard, installer configuration, and smoke-test project.
- Confirmed that microphone, speaker, GPU, and local-model availability are not required by the desktop shell startup path; voice remains an optional capability with its own device/engine handling.
- Confirmed the adaptive policy selects Efficiency, Balanced, and Full experience profiles from RAM/CPU measurements, with a conservative Efficiency fallback if hardware detection fails.
- Confirmed smoke assertions cover low-resource (4 GB / 2 CPU), balanced (8 GB / 4 CPU), high-performance (16 GB / 8 CPU), low-memory, and invalid-measurement cases.
- Confirmed the Inno Setup installer uses per-user installation (`PrivilegesRequired=lowest`) and the release workflow builds self-contained x64 and x86 packages with scripted install/reinstall/launch/uninstall checks.

### Verification status
- This is a source/configuration audit only; it is not a Windows build result or proof of physical-device compatibility.
- A documentation-only commit is being used to trigger fresh Windows build/smoke and x64/x86 package lifecycle workflows against the current branch state. Results must be inspected before marking this compatibility slice verified.
- Hosted CI cannot verify the user's actual microphone, display/DPI, 4 GB PC performance, or local launch behaviour.

### Next
1. Inspect the exact CI run results and logs for this commit; fix any failure before sharing an installer.
2. Confirm both architecture artifacts match the verified commit SHA.
3. Keep the final local-PC launch, GUI/DPI, and audio-device checks as explicit user-side acceptance gates.

---

## 2026-12-11 — Cloud recording finalization and cleanup hardening

### Implemented
- Cloud recorder shutdown now finalizes the WAV writer and disposes the capture device from a guaranteed cleanup path, including when stop, flush, writer disposal, or the stop wait fails.
- The first actionable microphone/finalization error is preserved and returned as a clear failure; a partial recording is not returned for upload.
- Cancellation now tears down the capture and writer before propagating cancellation, while the existing Voice window cleanup removes the temporary WAV file.
- This closes a resource-leak path where an exception during stop/finalization could leave the audio capture device undisposed.

### Verification
- Source change committed to `work/shadow-master-completion`.
- The previous source head `c6ebc396e35ef2e1fe315000c2dea1de7136dc71` passed Windows build/smoke and x64/x86 installer lifecycle CI (run `48733768813`). This new recorder change still requires a fresh Windows build, smoke run, and x64/x86 package lifecycle run.
- Microphone hardware disconnect and cancellation behaviour still require testing with a real Windows audio device.

### Next
1. Verify the new cleanup path compiles and both architecture package workflows pass.
2. Continue reviewing voice device lifecycle and target-PC startup/audio diagnostics.
3. Keep final artifacts tied to the exact latest tested source commit.

---

## 2026-12-11 — Hold-to-talk and streaming CI verification

### Implemented
- Added a local microphone Hold to talk button. Holding the button starts the configured Windows speech recognizer; releasing it (or losing mouse capture) stops recognition.
- The control requires successful mouse capture before starting the microphone, is disabled when no microphone is available, and does not silently start while online recording is active.
- Existing Start/Stop local listening controls remain available for continuous dictation.

### Streaming verification
- Commit `5ee90dc0211169b1ff4bd65a5c9c2d214fda0ade`: Windows Release build #854 **success**, 0 warnings / 0 errors.
- Windows smoke suite: **271 PASS / 0 FAIL**, including live SSE text delivery, fragmented tool-call reconstruction, JSON fallback, and cancellation.
- Release workflow #660: x64 and x86 both built, passed smoke tests, published self-contained applications, built installers, and passed install/reinstall/launch/uninstall checks.
- Both architectures' installer and portable artifacts were uploaded for that intermediate commit. They are not the final SHADOW release and must not be sent as the user's requested final installer.

### Current verification boundary
- The Hold-to-talk changes in commits `42f7af8`, `433b5f8`, and `5ec232a` were made after run #854/#660 and still require their own Windows build, smoke, and package validation.
- The hosted install/launch check proves the installed process remained alive for eight seconds on GitHub's Windows runner; it does not prove microphone hardware, Urdu recognizer availability, or the user's own PC behaviour.
- Final release artifacts must be uniquely labelled with the exact source commit so an older installer cannot be mistaken for the latest one.

### Next
1. Verify the Hold-to-talk XAML event wiring and microphone state lifecycle in Windows CI.
2. Continue wake-word, voice interruption/device recovery, and other incomplete product requirements.
3. Before final delivery, make installer filenames and artifact labels commit-specific, then verify both architectures on the final tested source head.

## 2026-12-11 — Live chat streaming and tool-call assembly

### Implemented
- Changed chat-completion requests to request server-sent-event streaming.
- Added an SSE parser that displays text deltas as they arrive and assembles fragmented tool-call IDs, function names, and JSON arguments by tool index.
- Preserved the existing bounded agent loop (maximum 8 rounds / 16 calls), approval gate, retry handling, and cancellation token.
- Partial streamed text is retained and saved when the user stops generation; the active Soul profile name is shown on the live response bubble.
- Added a compatibility path for providers that ignore streaming and return a standard chat-completion JSON response.
- Added smoke coverage for ordered text deltas, fragmented tool-call reconstruction, JSON fallback, and cancellation.

### Verification
- Source edits and smoke tests are committed on `work/shadow-master-completion`.
- These new parser tests have not yet run in Windows CI. A fresh build, smoke-test run, and x64/x86 installer lifecycle run are required before this change is considered verified.
- Previous successful runs `48699279964` (Windows build) and `48699280000` (x64/x86 release packages) belong to earlier commit `139b39b02ee5de2090771901d1760c21234757b7`; their installer artifacts are explicitly not the new streaming build.
- Do not distribute the earlier artifacts as the current release. Wait for artifacts whose workflow head SHA matches the final tested source commit.

### Next
1. Inspect the new CI build and smoke-test output; fix any compiler or parser regression.
2. Verify x64 and x86 installer install/launch/uninstall jobs and artifacts on the exact tested commit.
3. Continue the remaining voice, Visual Hub, Sub-Agent, floating assistant, awareness, and remote acceptance work.
4. Keep the user's own PC installation, GUI/DPI, microphone, and provider test as the final user-side gate.

## 2026-12-11 — Chat response status wording

### Implemented
- Corrected the AI Chat header so it no longer promises streaming: the current request pipeline sends non-streaming chat-completion requests and reads the completed response body before displaying it.
- This is a documentation/UX accuracy correction only; true token streaming remains an incomplete chat acceptance item.

### Verification
- Source review confirmed the request payload currently sets `stream = false` and parses the completed JSON response.
- A fresh Windows CI run is required for this XAML change; no build result is claimed yet.

### Next
1. Implement and test streaming response parsing, including streamed tool-call assembly, without regressing cancellation and bounded tool execution.
2. Continue voice interruption/device lifecycle and responsive layout verification.
3. Obtain user-PC checks for actual WPF rendering, microphone devices, and installed-app launch.

# SHADOW Build Progress

This log records verified repository changes and test evidence. A source change is not considered runtime acceptance until the relevant Windows build, tests, and device checks pass.

## 2026-12-11 — Responsive dashboard shell

### Implemented
- Reduced the dashboard minimum width from 1120 to 900 device-independent pixels and minimum height from 700 to 620.
- Added live width breakpoints: the contextual right panel collapses below 1220px; the left navigation collapses below 1020px. The main workspace remains visible.
- Added a pure layout policy and smoke assertions for wide, medium, minimum-width, and exact breakpoint-boundary cases.

### Commits
- `cc0345c` — responsive shell XAML and window sizing.
- `154161a` — responsive panel visibility and column sizing.
- `7b0ca38` — breakpoint regression tests.

### Verification
- Source and test changes are committed on `work/shadow-master-completion`.
- CI for this new head has not yet been observed; do not treat these changes as build-verified until the Windows workflow completes.
- Earlier branch-head Windows runtime build/smoke and x64/x86 installer workflows succeeded on the previous source head (runs `48632540615` and `48632540518`).
- Actual WPF resizing/DPI behaviour and the user's PC remain unverified.

### Next
1. Verify this responsive change in the Windows build workflow; inspect logs and fix any XAML/compiler/test failures.
2. Continue P1 navigation/DPI and chat/voice lifecycle review.
3. Finish profile-specific avatar rendering and the remaining acceptance gates.

## 2026-12-11 — Shared assistant runtime state and animated core

### Implemented in source
- Added `AssistantRuntime`, a shared state publisher with six explicit states: Idle, Listening, Thinking, Speaking, Working, and Error. Duplicate state notifications are suppressed.
- Removed the dashboard's unconditional always-on animation trigger. The assistant core now starts/stops its storyboards according to the actual shared runtime state and changes its status label/accent accordingly.
- Connected chat request processing to Thinking, tool execution to Working, spoken response playback to Speaking, provider/runtime failures to Error, and cancellation/completion to Idle.
- Connected local microphone listening and cloud recording to Listening; online transcription uses Thinking; voice playback uses Speaking; stopping/closing the voice window returns to Idle.
- Added smoke tests for state transitions, current-state access, and duplicate-notification suppression.
- Updated architecture and completion audit. Per-profile avatar artwork remains unimplemented; the current core is a state-responsive animated visual, not a custom avatar renderer.

### Commits
- `5550898` — place the shared runtime-state model in the existing desktop source file on the requested completion branch.
- `929fb31` — prepare dashboard core for state-driven animation.
- `0e68463` — connect dashboard animations to runtime state.
- `29853de` — connect chat thinking/working/speaking/error transitions.
- `548927c` — connect microphone and voice playback states.
- `f08092a` — add runtime state transition smoke tests.
- `cd875e1` — harden storyboard lifecycle and dispatcher callback.
- `3271911` — document runtime state architecture.
- `d4a473e` — update acceptance gaps and verification snapshot.

### Verification status
- Prior baseline commit `b4d8deda50363e88af54c030776e2fbf3888ccb0` passed the Windows Release build.
- Earlier baseline Soul profile smoke suite passed with 260 PASS / 0 FAIL on run `48630852339`.
- A release workflow on `b4d8deda` compiled the x64 installer, but was superseded before its install/launch/uninstall step and artifact upload; x86 packaging was also not completed. No installer release is claimed from that run.
- The first runtime-state CI attempt failed with two `CS0246` errors because a new-file operation had landed on `main` rather than the requested working branch. The unintended file was immediately removed from `main`; no net application-source change remains there. The state model was then placed in the existing `MainWindow.xaml.cs` file on the completion branch. The corrected branch-head build/tests and x64/x86 installer checks are pending.
- No local WPF GUI, physical microphone, or user's own Windows PC has been tested in this environment.

### Next
1. Continue P1 layout/DPI and navigation review, including the dashboard's fixed minimum width and responsive behaviour.
2. Audit streaming chat cancellation/retry, speech cancellation and device failure handling, skills, and browser workflow recovery; implement the next complete tested slice.
3. Finish profile-specific avatar rendering and the remaining acceptance gates before release.
4. Obtain the user's real Windows PC check for installation, first launch, microphone permission, and provider configuration.

## 2026-12-11 — CI verification and installer launch gate

### Verified results
- Windows build workflow run `48630852339` on source commit `22cbd7c551c044c693a3f657ab16592e1e17728f`: **success**.
- `dotnet build SHADOW.sln --configuration Release`: succeeded.
- Smoke-test command: succeeded with **260 PASS, 0 FAIL**. This includes the new Soul profile persistence/validation tests, existing memory/file/computer/browser/coding-agent checks, and Urdu speech request/response checks.
- Earlier Soul Studio source commits `0dcb031` and `1f6b903` also passed Windows build and smoke tests.
- An intermediate commit `cd94bcc` briefly failed because the XAML file had landed before its code-behind handlers; the next commit added the code-behind and the following Windows run passed. No unresolved handler errors remain in the verified source commit.

### Installer verification work
- Added an x64/x86 release-workflow step to silently install, reinstall, launch the installed `SHADOW.exe`, require it to remain alive for eight seconds, then uninstall and verify the executable is removed.
- Installer/uninstaller subprocesses have a 120-second timeout; early application exit prints the latest diagnostic log tail.
- Release-package workflow run `48631225518` on commit `214bf9a` was still building x64/x86 packages at the time of this update. The new install/launch/uninstall step had not yet been reached; no current-branch installer artifact is claimed.
- An older package run successfully built and uploaded the x64 installer, but its x86 installer job remained stuck at the installer-compile step; that run predates the new installation smoke test and is not release acceptance.

### Current verification boundary
- The verified code/test commit is `22cbd7c`. Subsequent commits in this session changed only GitHub Actions workflow configuration, not application source.
- The latest branch head is newer than the verified code commit; a fresh build is pending for the workflow-only changes.
- No interactive GUI, real microphone, target-PC performance, or user's local install/upgrade/uninstall has been verified.

### Next work
1. Complete the current x64/x86 package workflow and inspect both installer artifacts.
2. Fix any install/launch/uninstall smoke-test failure from the hosted Windows runner.
3. Add dynamic avatar/runtime-state presentation; Soul Studio's avatar description is still preview metadata only.
4. Continue auditing streaming chat, voice interruption, skill execution, and browser recovery.
5. Perform the final clean-machine Windows 10/11 and target-PC checks before release acceptance.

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


## 2026-12-11 — Latest branch-head Windows and installer verification

### Verified source
- Branch: `work/shadow-master-completion`
- Tested source commit: `3c705509bd33cd6ca11947fd99b8e7ba113411e1`
- Windows build run `48701417331`: succeeded. The Release solution build and memory/computer-control smoke-test step both completed successfully.
- Release package run `48701417342`: both matrix jobs succeeded on the exact same source commit.

### x64 and x86 installer lifecycle evidence
For each architecture, CI successfully:
- Built the self-contained Windows app and Inno Setup installer.
- Installed the app silently.
- Reinstalled over the existing installation.
- Launched the installed `SHADOW.exe` and verified it remained running for the full 8-second startup check.
- Uninstalled the app and verified `SHADOW.exe` was removed.
- Uploaded the portable package and installer artifacts.

Artifacts from run `48701417342`:
- `SHADOW-Setup-x64` (artifact `16481163197`)
- `SHADOW-Setup-x86` (artifact `16480189272`)
- `SHADOW-win-x64-portable` (artifact `16481913298`)
- `SHADOW-win-x86-portable` (artifact `16482141071`)

All four artifacts identify the tested head SHA above and were unexpired when checked. They are temporary GitHub Actions artifacts, not a permanent signed public release.

### Remaining acceptance boundary
- This is hosted Windows CI evidence, not a test on the user's own PC. Actual desktop appearance, DPI scaling, microphone/device behaviour, provider credentials, and local upgrade experience still need target-PC confirmation.
- The full SHADOW product is not complete: remaining documented gaps include dynamic per-profile avatar rendering, wake word, dedicated real-device Urdu voice validation, broader computer/browser automation recovery, offline model/performance work, and mobile/remote support.
- Do not distribute artifacts from older workflow runs as current. Use only artifacts whose run head SHA matches the source being tested.


## 2026-12-11 — Active Soul avatar appearance integration

### Implemented
- Added `AvatarAppearancePolicy` to map the active Soul profile's appearance description to a deterministic dashboard accent palette (cyan/blue, violet, emerald, warm gold, crimson; safe cyan fallback).
- Dashboard avatar now displays the active profile name and appearance description.
- Dashboard idle avatar styling now follows the active Soul profile's selected appearance accent; listening/thinking/speaking/working/error states retain their explicit runtime-state colours and animation behaviour.
- Refreshes the dashboard avatar identity when Soul Studio closes, after reading the newly active persisted profile.
- Added smoke-test assertions for each supported appearance mapping and unknown-style fallback.

### Commits
- `e1251c5` — add avatar appearance accent policy.
- `a1663ba` — show active Soul identity in dashboard avatar.
- `9e73825` — apply active Soul appearance styling and refresh profile.
- `06828d1` — test avatar appearance mapping.

### Verification
- Source changes were committed to `work/shadow-master-completion`.
- A new Windows CI run is required for this final code state; no build or smoke-test result for these commits is claimed yet.
- Hosted Windows CI is not a substitute for the user's actual desktop, DPI, audio-device, or microphone validation.

### Remaining
- Avatar appearance is currently a tested style-to-accent mapping, not arbitrary image generation or a 3D character renderer.
- Continue with real chat/voice state integration, voice interruption reliability, provider behaviour, skill execution and browser recovery.

## 2026-12-11 — Voice lifecycle and browser action safety

### Implemented
- Added a shared voice-operation policy so microphone capture cannot begin while speech playback is active, and speech playback cannot start while local listening, cloud recording, or cloud transcription is active.
- Protected replacement speech playback from the cancelled predecessor resetting the shared assistant runtime state to Idle.
- Added a conservative browser click safety policy. Generic browser clicks now block submit buttons and controls/links whose visible labels, accessible labels, titles, or target URLs indicate payment, purchase, destructive, account, transfer, publishing, booking, or external submission actions.
- Added smoke assertions for allowed ordinary clicks and blocked high-impact actions.

### Verification
- The preceding voice-only source commit `c703c75` passed Windows Release build and both x64/x86 installer lifecycle workflows. The package workflow uploaded artifacts from that exact commit.
- Browser click safety changes are committed but their Windows build, smoke suite, and installer lifecycle checks are pending. They are not yet release-verified.
- The new browser guard is deliberately conservative; it is not a substitute for a full semantic browser-agent planner or user confirmation workflow for every high-impact action.

### Next
1. Verify the browser safety guard compiles and its smoke assertions pass in Windows CI.
2. Continue strengthening browser workflow verification/recovery and Computer Agent plan/execute boundaries.
3. Keep final installer artifacts tied to the exact latest verified source commit; user's own PC, actual WPF UI/DPI, microphone hardware, and provider setup remain user-side checks.

- Follow-up hardening: click safety now inspects the nearest clickable ancestor as well as the selected child element, preventing a harmless-looking nested span/icon selector from bypassing a risky parent button or link's label and destination.

## 2026-12-11 — Browser workflow audit fail-closed

- Browser workflows now stop immediately after a completed step if its audit checkpoint cannot be persisted; subsequent steps are not executed without a durable record.
- Added a small policy seam and regression assertions for continue-on-success / stop-on-audit-failure.
- Verified on branch-head commit `e6fbc98173a934aea64eaaeb60d60c61e5fde4de`: Windows build run `48709200083` and x64/x86 installer run `48709200016` both succeeded, including the release smoke tests and installer lifecycle checks.

## 2026-12-11 — Skill library deletion integrity

- Deleting a saved skill now removes its dependent practice-review rows in the same SQLite transaction, preventing orphaned practice history from remaining searchable after the parent skill is deleted.
- Skill and practice tables are initialized together by the skill store so deletion works even when the practice store has never previously been opened.
- Added a smoke assertion that deleting a skill also removes its practice records.
- Verified on branch-head commit `e6fbc98173a934aea64eaaeb60d60c61e5fde4de`: Windows build run `48709200083` and x64/x86 installer run `48709200016` both succeeded.

## 2026-12-11 — Skill deletion integrity: Windows CI and installer verification

### Verified source and CI
- Branch head: `e6fbc98173a934aea64eaaeb60d60c61e5fde4de`.
- Windows build run `48709200083` (#880): **success**. Release solution build and the memory/computer-control smoke-test step both passed.
- Windows release package run `48709200016` (#686): **success** for both x64 and x86.
- For each architecture, CI completed the Release build, smoke tests, self-contained publish, Inno Setup installer build, install/reinstall/launch/uninstall smoke test, and artifact upload.

### Artifacts from this exact source commit
- `SHADOW-Setup-x64` — artifact `16483689746`.
- `SHADOW-Setup-x86` — artifact `16484929723`.
- `SHADOW-win-x64-portable` — artifact `16485061601`.
- `SHADOW-win-x86-portable` — artifact `16484428942`.
- All four artifacts report head SHA `e6fbc98173a934aea64eaaeb60d60c61e5fde4de`; they were unexpired when checked and have the normal 14-day Actions-artifact retention.

### Verification boundary and next work
- This closes the pending hosted-CI verification for the skill deletion integrity change and the preceding branch changes.
- The hosted runner's install/launch test is not a substitute for the user's own PC, interactive WPF/DPI, microphone, Urdu speech-engine, or provider-credential checks.
- Do not use artifacts from earlier workflow runs as the current installer; only the four artifacts above match this verified branch head.
- Continue with the next incomplete product slice: wake-word feasibility/idle-resource tests, voice interruption/device recovery, and remaining skill/agent workflow gaps. Keep wake word disabled until false-activation and resource behaviour are actually tested.

## 2026-12-11 — Explicit stop control for natural voice playback

### Implemented
- Added a dedicated **Stop speaking** control beside the transcript speech action.
- The control becomes enabled while cloud speech is being synthesized or played and is disabled again when the active playback session finishes.
- Pressing it cancels the active synthesis/playback token; playback unwinds through the existing disposal scope so the audio output is released.
- The stop request is logged without recording transcript text or credentials.
- Existing replacement-playback ownership logic remains in place so an older cancelled playback cannot reset the newer session's runtime state.

### Verification
- XAML and code-behind edits are committed on `work/shadow-master-completion`.
- Windows build run #884 and release-package run #690 were triggered for source commit `814e4f8689ee61bb6ad1cd7d03547b7d2e277453`; their results are pending at the time of this entry.
- No claim is made yet that the new control has passed Windows compilation, smoke tests, or x64/x86 installer lifecycle checks.
- Physical speaker interruption and microphone/device recovery still require target-PC testing.

### Next
1. Inspect run #884 and #690; fix any compile, smoke, or packaging failure before distributing anything.
2. Add voice lifecycle tests for unexpected capture-device termination and stop/recovery transitions.
3. Keep wake-word disabled until idle resource use and false activation are measured.


## 2026-12-11 — Microphone callback failure containment

### Implemented
- Cloud microphone recording now catches WAV write/flush failures inside the NAudio callback, preserves the first failure, notifies the UI safely, and stops capture rather than allowing an exception to escape the device callback thread.
- Recording-failure notifications invoke subscribers independently; one faulty observer cannot prevent later observers from being notified. Observer failures are recorded through the sanitized diagnostic logger.
- Local microphone streaming now preserves the first capture/buffer failure, completes the input stream so speech recognition can unwind, and safely signals readers during device-disposal races.
- Added deterministic smoke coverage for first-error preservation and observer isolation. Hardware disconnect behaviour still requires a real microphone test.

### Commits
- 73ee3e6 — contain cloud microphone callback failures.
- 57cd4c3 — preserve local microphone callback failures.
- 472525a — add microphone failure policy.
- 9804032 — log isolated observer failures.
- b67eaa4 — test observer isolation.
- 1b11eb6 — tolerate microphone callback disposal races.

### Verification
- Source and smoke-test changes are committed on work/shadow-master-completion.
- Fresh Windows build, smoke tests, and x64/x86 installer lifecycle tests are required for this source head; no result is claimed yet.
- The previous verified installer artifacts belong to commit 9977e2ad482f74c284a6a2fda90a93fb5dc8cf03, not this newer microphone-hardening source head. Do not distribute those as the current build.

### Next
1. Verify the new microphone failure-policy tests and both recorder code paths in Windows CI.
2. Inspect any compiler/test/packaging failures and fix them before sharing the new installer.
3. Continue voice interruption/device recovery, then return to the remaining product acceptance gaps. Actual microphone hardware and the user's PC remain user-side verification gates.

## 2026-12-11 — Cloud microphone disposal cleanup resilience

### Implemented
- Hardened CloudSpeechRecorder.Dispose() so a capture-stop, writer-dispose, event-detach, capture-dispose, or temporary-file-delete failure cannot prevent later cleanup attempts.
- Added a disposal-start guard so concurrent disposal calls do not independently dispose the same NAudio resources.
- Added a reusable cleanup policy that attempts every cleanup action, preserves the first exception, and records sanitized diagnostics.
- Added a deterministic smoke test proving cleanup continues after multiple failures and preserves the first failure.

### Verification
- Previous branch-head commit fa4b18950e44bbcbd223b20d0700d9d73a5907fa passed Windows build/smoke tests and both x64/x86 installer lifecycle jobs. This new cleanup change requires its own fresh CI run.
- Hosted CI verified the installers can install, launch, and uninstall on its Windows runner; it does not verify physical microphone hardware or the user's PC.



## 2026-12-11 — Local microphone stream lifecycle hardening

### Implemented
- Serialized microphone start/complete/dispose transitions so a start cannot race with disposal and a completed stream cannot be restarted.
- Made completion and disposal idempotent, and made cleanup attempt event detachment, capture disposal, and reader-signal disposal independently.
- Fixed zero-length Stream.Read calls so they return immediately instead of waiting for microphone data.
- Hardened read-range validation against integer overflow and made readers exit safely if the wait handle is disposed during shutdown.
- Added smoke coverage for zero-length reads and invalid destination ranges.

### Verification
- Source, smoke tests, and this progress entry are committed together. A fresh Windows CI build, smoke run, and x64/x86 installer lifecycle run are required before this source state can be treated as release-verified.
- These deterministic tests do not open a microphone device; real device disconnect/recovery and target-PC behaviour remain unverified.


## 2026-12-11 — Local voice stop-failure recovery

### Implemented
- Centralized local listening shutdown into an idempotent reset path shared by normal recognition completion and stop-failure recovery.
- If completing the microphone stream or cancelling recognition throws, SHADOW now returns the runtime to Idle, cleans up recognition resources, re-enables the microphone controls, and disables Stop instead of leaving the UI stuck in Listening.
- Replaced the silent microphone-stream completion catch during cleanup with a sanitized warning log.

### Verification
- Source change committed as `150a42a5c5350ea1e2f92ec25b231398331fa3ef` on `work/shadow-master-completion`.
- The previous hosted Windows build and x64/x86 installer run passed on parent commit `94911e870ae756060fc4208f0f1f43822b4b9d33`; this voice-window recovery change still needs its own Windows build, smoke tests, and package lifecycle run.
- No physical microphone test or user-PC launch test is claimed.

### Next
1. Verify this exact source commit in Windows CI and x64/x86 installer lifecycle workflows.
2. Continue P0 startup reliability investigation using the user's local diagnostic log if available.
3. Keep target-PC launch, 4 GB memory performance, and real microphone behaviour as explicit acceptance gates.


## 2026-12-11 — Voice recovery fix: Windows CI and x64/x86 installer verification

### Verified source and tests
- Branch: `work/shadow-master-completion`
- Source commit: `150a42a5c5350ea1e2f92ec25b231398331fa3ef` (voice stop-failure recovery).
- Final branch head including this verification record: `ad02c1fdd1bd7fe5253b4568b30b49fc1b645241`.
- Windows build run `48740262815`: **success**; Release solution build and memory/computer-control smoke-test step passed.
- Windows release package run `48740262924`: **success** for both x64 and x86.

### Installer lifecycle evidence
- Both architectures built self-contained packages and Inno Setup installers.
- Both passed installer install/reinstall/launch/uninstall smoke tests.
- Both uploaded installer and portable artifacts from exact source head `ad02c1fdd1bd7fe5253b4568b30b49fc1b645241`.
- x64 installer artifact: `SHADOW-Setup-x64`, artifact ID `16498038885`, SHA-256 archive digest `bf9132b8ed0050709b271cac905626f0e19d7c7c5b8ab9f382897660eef978fd`.
- x86 installer artifact: `SHADOW-Setup-x86`, artifact ID `16498713764`, SHA-256 archive digest `f47a3671769993fca36e71bfdb4139bd70ed8a37354301e73269fc1c62fbf446`.
- GitHub Actions artifacts are temporary and expire after 14 days; they are not a permanent signed public release.

### Verification boundary
- Hosted Windows CI verifies the scripted installer lifecycle on GitHub runners; it does not verify the user's own PC, interactive GUI/DPI, 4 GB RAM performance, installed Urdu speech engines, or physical microphone/speaker behaviour.
- The exact x64 installer archive was downloaded and its contents inspected; it contains `SHADOW-Setup-x64.exe` (82,404,722 bytes). Extracted installer SHA-256: `9b6f4feff9e75be769b3b2ee9136443de2ede5c09d8f2f6fc5b04f4e4db931e4`.

### Next
1. Continue P0/P1 startup diagnostics and responsive UI review; use user-side logs only if the app still fails to open.
2. Test low-memory behaviour and actual Windows UI/audio devices on target hardware.
3. Continue remaining roadmap items without claiming full product completion.


## 2026-12-11 — Voice window shutdown cleanup isolation

### Implemented
- Changed VoiceWindow shutdown to run each independent cleanup action through the existing failure-isolating cleanup policy.
- A failure while releasing mouse capture, cancelling recognition/playback, disposing the cloud recorder, or stopping/disposing the synthesizer no longer prevents later resources from being cleaned up.
- Resource fields are detached before disposal so a failed disposal does not leave the closed window retaining stale resource references.
- The first cleanup exception is retained and logged after all cleanup actions have been attempted.

### Verification
- Reuses the existing deterministic smoke assertions for cleanup ordering, continuation after multiple failures, and first-error preservation.
- A fresh Windows Release build, smoke suite, and x64/x86 installer lifecycle run are required for this new commit. No test result is claimed until those workflows complete.
- Actual microphone/speaker hardware and the user's PC remain separate verification requirements.


## 2026-12-11 — Common-PC compatibility and adaptive performance

### Implemented
- Added a deterministic hardware-adaptive performance policy using physical RAM and logical processor count.
- SHADOW now selects Efficiency, Balanced, or Full experience profiles at startup; low-resource PCs skip ambient dashboard animations and run system monitoring less frequently.
- Dashboard displays the selected profile and detected RAM/CPU counts.
- Reduced the main window minimum size to 760 × 540 so it can fit more common desktop resolutions.
- Changed the installer to per-user installation under the current user's LocalAppData profile and removed the administrator requirement.
- Added smoke coverage for low-resource, balanced, high-performance, memory-priority, and invalid hardware measurements.
- Added `docs/COMPATIBILITY.md` to define x86/x64 packages, capability fallbacks, and honest verification boundaries.

### Verification
- Source and test changes are committed to `work/shadow-master-completion`.
- A fresh Windows build, smoke-test run, and x86/x64 installer lifecycle run are required for this hardware compatibility change.
- Hardware profiles reduce SHADOW's own dashboard overhead; they do not make demanding local AI models or unavailable speech engines run on every PC.
- Actual audio-device and display/DPI combinations remain covered by defensive runtime handling and broader future hardware testing, not by the hosted CI installer smoke test.


## 2026-12-12 — microphone enumeration resilience
- Added `MicrophoneDeviceDiscovery` to isolate per-device driver failures so one unavailable or unplugged microphone does not hide healthy inputs.
- Updated the Voice window refresh and background device monitor to share the safe discovery path and preserve the selected device where possible.
- Added deterministic smoke coverage for partial device failure, no-device PCs, stable device signatures, and discovery error reporting.
- Follow-up review fixed selection fallback to use an item from the actual ComboBox source.
- Verification: source changes committed to `work/shadow-master-completion`; Windows CI for the new head is not yet available, so compilation/test status remains pending.


## 2026-12-12 — CI compile-error correction
- Reviewed Windows Build #944 logs and identified three compile errors in the microphone discovery integration: two calls passed a string to the exception-only warning logger, and cloud capture still referenced the removed microphone record type.
- Corrected both diagnostic callbacks to pass the actual exception and updated cloud capture to use `MicrophoneInputDevice`.
- The fix is committed; Windows Release build and x64/x86 packaging must rerun before any installer is considered usable.
