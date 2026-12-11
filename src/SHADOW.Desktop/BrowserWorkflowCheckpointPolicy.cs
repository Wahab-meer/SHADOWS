namespace SHADOW.Desktop;

/// <summary>
/// A browser workflow must stop before its next step when the completed-step audit
/// checkpoint cannot be persisted.
/// </summary>
internal static class BrowserWorkflowCheckpointPolicy
{
    public static bool ShouldContinue(bool checkpointRecorded) => checkpointRecorded;
}
