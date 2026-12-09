using System;
using System.IO;

namespace SHADOW.Desktop;

internal sealed record CodingRepairProposal(string Id, int Attempt, string DiagnosticSummary);

/// <summary>
/// Bounds a coding-agent repair task to two user-approved proposals.
/// This class coordinates approvals; it never edits files or runs commands.
/// </summary>
internal sealed record CodingAgentRetryGuardState(int Proposals, bool VerificationPending, bool Finished);

internal sealed class CodingAgentRetryGuard
{
    internal const int MaximumProposals = 2;
    internal Action? StateChanged { get; set; }

    public CodingAgentRetryGuard(CodingAgentRetryGuardState? restoredState = null)
    {
        if (restoredState is null) return;
        _proposals = Math.Clamp(restoredState.Proposals, 0, MaximumProposals);
        // If the app stopped while a repair was being verified, fail closed:
        // do not allow an automatic retry after restart.
        _finished = restoredState.Finished || restoredState.VerificationPending ||
                    _proposals >= MaximumProposals;
    }

    public CodingAgentRetryGuardState CaptureState() =>
        new(_proposals, _verificationPending, _finished);
    private int _proposals;
    private string? _pendingId;
    private string? _approvedId;
    private bool _verificationPending;
    private bool _finished;

    public int ProposalCount => _proposals;
    public bool IsFinished => _finished;

    public bool TryCreateProposal(string diagnosticSummary, out CodingRepairProposal? proposal)
    {
        proposal = null;
        if (_finished || _verificationPending || _pendingId is not null ||
            _proposals >= MaximumProposals || string.IsNullOrWhiteSpace(diagnosticSummary))
            return false;

        var bounded = diagnosticSummary.Length > 12000
            ? diagnosticSummary[..12000]
            : diagnosticSummary;
        var id = Guid.NewGuid().ToString("N");
        _proposals++;
        _pendingId = id;
        proposal = new CodingRepairProposal(id, _proposals, bounded);
        StateChanged?.Invoke();
        return true;
    }

    public bool Approve(string proposalId)
    {
        if (_finished || _pendingId is null ||
            !string.Equals(_pendingId, proposalId, StringComparison.Ordinal))
            return false;

        _approvedId = proposalId;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Releases a proposal that was denied or could not safely start; it does not consume an attempt.</summary>
    public bool CancelPendingProposal(string proposalId)
    {
        if (_verificationPending || _pendingId is null ||
            !string.Equals(_pendingId, proposalId, StringComparison.Ordinal))
            return false;

        _pendingId = null;
        _approvedId = null;
        if (_proposals > 0)
            _proposals--;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Consumes approval exactly once, then permits a verification run.</summary>
    public bool TryConsumeApproval(string proposalId)
    {
        if (_finished || _verificationPending || _approvedId is null ||
            !string.Equals(_approvedId, proposalId, StringComparison.Ordinal) ||
            !string.Equals(_pendingId, proposalId, StringComparison.Ordinal))
            return false;

        _approvedId = null;
        _pendingId = null;
        _verificationPending = true;
        StateChanged?.Invoke();
        return true;
    }

    public bool CompleteVerification(bool succeeded)
    {
        if (_finished || !_verificationPending)
            return false;

        _verificationPending = false;
        if (succeeded || _proposals >= MaximumProposals)
            _finished = true;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Starts a distinct repair task only after the previous task has ended.
    /// An active verification cannot be reset. After restart, interrupted verification is restored as finished/fail-closed;
    /// the caller may replace that ended task only through the separately approval-gated new-task action.
    /// </summary>
    public bool TryResetForNewTask()
    {
        if (!_finished || _verificationPending || _pendingId is not null || _approvedId is not null)
            return false;

        _proposals = 0;
        _finished = false;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Rejects unsafe or protected paths before any patch writer is called.</summary>
    public static bool IsAllowedWorkspacePath(string workspaceRoot, string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || string.IsNullOrWhiteSpace(candidatePath))
            return false;

        try
        {
            var root = Path.GetFullPath(workspaceRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(candidatePath, root);
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return false;

            var relative = Path.GetRelativePath(root, full);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var segment in segments)
            {
                if (segment.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                    segment.Equals(".vs", StringComparison.OrdinalIgnoreCase) ||
                    segment.Equals("secrets", StringComparison.OrdinalIgnoreCase) ||
                    segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    segment.Equals("obj", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            var fileName = Path.GetFileName(full);
            return !fileName.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) &&
                   !fileName.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase) &&
                   !fileName.EndsWith(".user", StringComparison.OrdinalIgnoreCase) &&
                   !fileName.Equals(".env", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}
