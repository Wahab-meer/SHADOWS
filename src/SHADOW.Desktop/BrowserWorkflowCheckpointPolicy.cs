namespace SHADOW.Desktop;

/// <summary>
/// A browser workflow must stop before its next step when the completed-step audit
/// checkpoint cannot be persisted.
/// </summary>
internal static class BrowserWorkflowCheckpointPolicy
{
    public static bool ShouldContinue(bool checkpointRecorded) => checkpointRecorded;
}

/// <summary>
/// Reuse a browser page only while its page, browser process, and context are all alive.
/// </summary>
internal static class BrowserSessionRecoveryPolicy
{
    public static bool CanReuseSession(bool pageOpen, bool browserConnected, bool contextAvailable) =>
        pageOpen && browserConnected && contextAvailable;
}
