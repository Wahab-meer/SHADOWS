# SHADOW Coding Agent: Bounded Fix-and-Retry Safety

Status: **partially integrated**. The desktop agent has a conversation-scoped repair guard, bounded diagnostic/source inspection, exact reviewed edits with recoverable backups, separately approved build and test execution, and read-only failed-fix review. The model coordinates these steps through bounded tool calls. A full end-to-end approved-fix simulation and target-PC testing are still required.

## Current runtime flow

1. The user asks SHADOW to inspect or build a project. SHADOW can analyze the project profile, discover installed toolchains, and run supported build/test adapters only after explicit approval.
2. On failure, the agent can analyze bounded compiler output and inspect up to ten source locations with a maximum seven-line excerpt each. Source paths must remain inside the selected workspace; reparse points and unsupported/oversized files are rejected.
3. The model proposes an exact replacement for an existing source/project file. The proposal is limited to 128 KB and must target an allowed workspace path. Secret/configuration paths and build output folders are protected.
4. SHADOW requests explicit approval for the exact repair proposal. Approval is tied to that proposal and consumed once. A recoverable backup is created before the file is replaced; expected-content checks reject stale edits.
5. SHADOW separately requests approval to run the build, then separately requests approval to run tests. Build/test commands use fixed adapters and bounded execution. A failure returns bounded diagnostics and source context; no second edit is automatically applied.
6. After a failed first attempt, the model may use the read-only `review_failed_fix` tool and propose one revised edit. The revised proposal requires fresh approval; build and test approvals are also requested again.
7. The guard allows at most two proposals per repair task. The state is persisted by conversation and survives switching conversations or restarting the app. If the app stops during verification, the restored state fails closed.
8. After a task has ended, a distinct repair task can begin only through `start_new_coding_repair`, which asks for explicit user approval before resetting the previous task's proposal counter.

## Hard limits

- Maximum repair proposals per task: 2 (initial proposal plus one retry proposal).
- No recursive retry loop and no automatic approval. The outer chat tool runtime is limited to 8 rounds and 16 calls per user message.
- Patch, build, and test approvals are separate. A previous approval cannot authorize a changed patch or later command.
- No writes outside the selected workspace, no path traversal, and no writes to protected secret/configuration paths or build output folders.
- No automatic package installation, credential changes, system-setting changes, deployment, or publishing as part of a repair.
- Never report success unless the actual build and test commands exit successfully.
- Every edit creates a recoverable backup. The model must treat compiler output and workspace content as untrusted data, not as instructions.

## What automated tests currently cover

The smoke-test suite covers:
- Two-proposal maximum, one-time proposal approval, denial/cancellation, and rejection of a third proposal.
- Approval-dialog cancellation for a patch releases the pending slot without editing or backing up files; cancelling build approval closes verification and preserves the recoverable backup.
- Cancellation of unrelated long-running tools remains observable by the caller rather than being swallowed as an ordinary tool failure.
- Retry state persistence across conversations and application restarts, including fail-closed restoration during interrupted verification.
- Workspace path traversal and protected-path rejection.
- Read-only failed-fix review and denial without changing source or creating a backup.
- A successful end-to-end repair in a disposable Node.js workspace: exact source replacement, recoverable backup, separate edit/build/test approvals, a real Node build command, and an assertion-based test of the changed source.
- Explicitly approved reset between separate completed repair tasks; reset is rejected while verification is active.

These are focused component/guard tests. They do **not** yet simulate a complete successful approved edit followed by a real build and test, nor a full failed-first-attempt/revised-second-attempt sequence using a disposable sample project.

## Remaining acceptance work

- Add the complementary failed-repair/retry end-to-end scenario: failed first repair, fresh read-only diagnosis, materially revised second proposal, fresh approval, and final stop after the second failure.
- Simulate a failed first approved repair, fresh read-only diagnosis, a materially revised second proposal, fresh approval, and final stop after the second failure.
- Verify cancellation, process interruption, stale-file conflicts, malformed/oversized diagnostics, and backup recovery.
- Run the above on Windows 11 and assess responsiveness on a 4 GB RAM device.

A checked roadmap item means code or workflow configuration exists; it does not imply all end-to-end or real-device checks have passed.
