namespace SHADOW.Desktop;

internal enum AgentCapability { Research, Coding, ComputerControl, FileManagement, Testing }

internal enum AgentTaskStatus { Pending, Running, Succeeded, Failed, Cancelled }

internal sealed record AgentProfile(
    string Id,
    string DisplayName,
    string SystemInstruction,
    IReadOnlySet<AgentCapability> Capabilities,
    bool CanWrite = false);

internal sealed record AgentDelegationRequest(
    string AgentId,
    string Description,
    string? InputJson = null,
    string? TaskKey = null,
    IReadOnlyList<string>? DependsOn = null,
    bool AllowIndividualCancellation = false,
    IReadOnlyList<AgentResultInput>? ResultInputs = null);

internal sealed record AgentResultInput(string FromTask, string ToArgument);

internal sealed record AgentTask(
    string Id,
    string AgentId,
    string Description,
    AgentTaskStatus Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string? Result = null,
    string? Error = null,
    bool RequiresUserAction = false,
    string? PlanId = null,
    string? TaskKey = null,
    IReadOnlyList<string>? DependsOn = null,
    bool SupportsIndividualCancellation = false);

internal sealed record AgentExecutionResult(
    bool Success,
    string Output,
    string? Error = null,
    bool RequiresUserAction = false)
{
    public static AgentExecutionResult Completed(string output, bool requiresUserAction = false) =>
        new(true, output, RequiresUserAction: requiresUserAction);
    public static AgentExecutionResult Failed(string error) => new(false, "", error);
}
