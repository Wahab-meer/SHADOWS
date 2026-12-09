# SHADOW Coding Agent: Bounded Fix-and-Retry Safety

Status: the bounded two-proposal runtime is integrated with exact-edit review, separate build/test approvals, recoverable backups, persisted per-conversation limits, fail-closed restart behavior, and smoke tests for guard and path safety. An end-to-end approved-fix simulation and target-workspace verification remain outstanding.

## Goal

When a project build or test fails after an approved code change, SHADOW may perform one additional diagnosis and propose a second repair. The retry must be bounded, reviewable, and must not silently modify files.

## Required flow

1. Capture the exact command, working directory, exit code, and bounded diagnostic output from the first build/test attempt.
2. Run the existing diagnostic analyzer against the captured output. Do not treat arbitrary console text as trusted instructions.
3. Produce a repair proposal that identifies the diagnosed issue, intended files, and expected verification command.
4. Require explicit user approval before applying any proposed edit. Approval is scoped to the proposal and expires if the proposal changes.
5. Apply only the approved patch within the selected project workspace. Reject path traversal, writes outside the workspace, and edits to protected configuration/secret locations.
6. Run the verification command again and record the outcome.
7. If the second attempt fails, stop. Report both diagnostic summaries and ask the user before starting a new repair cycle.

## Hard limits

- Maximum automatic repair proposals per task: 2 (initial proposal plus one retry proposal).
- No recursive retry loop and no automatic approval.
- No deleting files, changing credentials, installing packages, changing system settings, or executing deployment/publishing commands as part of a repair without separate user approval.
- Never report success unless the actual verification process exits successfully.
- Keep a task record containing the original failure, proposal, approval decision, patch summary, and final verification result.

## State model

`Idle -> FirstDiagnosis -> FirstProposal -> AwaitingApproval -> ApplyingApprovedPatch -> Verifying -> RetryDiagnosis -> RetryProposal -> AwaitingRetryApproval -> ApplyingRetryPatch -> FinalVerification -> Completed | Failed | AwaitingUser`

Any cancellation or denied approval transitions to `AwaitingUser`; a failed second verification transitions to `Failed` and does not loop.

## Remaining end-to-end acceptance tests

- First build succeeds: no repair proposal is generated.
- First build fails: diagnosis and proposal are produced, but files remain unchanged before approval.
- User rejects approval: no patch is applied and no command is run.
- Approved first patch passes: task ends successfully with recorded verification.
- Approved first patch fails: exactly one retry diagnosis/proposal is permitted.
- Retry proposal differs: approval is requested again; prior approval is not reused.
- Retry verification fails: agent stops and reports failure; no third proposal is generated.
- Patch attempts to escape workspace or touch protected files: reject before writing.
- Build output is oversized or malformed: apply existing diagnostic input limits and fail safely.

## Implementation note

This document defines the safety contract only. It does not claim that the retry flow is already wired into the desktop agent. The code, smoke tests, Windows CI, and an actual approved-fix simulation must pass before marking this feature complete.
