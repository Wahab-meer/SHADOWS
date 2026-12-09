namespace SHADOW.Desktop;

internal enum AgentCapability { Research, Coding, ComputerControl, FileManagement, Testing }

internal enum AgentTaskStatus { Pending, Running, Succeeded, Failed, Cancelled }

internal sealed record AgentProfile(
    string Id,
    string DisplayName,
    string SystemInstruction,
    IReadOnlySet<AgentCapability> Capabilities,
    bool CanWrite = false);

internal sealed record AgentTask(
    string Id,
    string AgentId,
    string Description,
    AgentTaskStatus Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string? Result = null,
    string? Error = null);

internal sealed record AgentExecutionResult(bool Success, string Output, string? Error = null)
{
    public static AgentExecutionResult Completed(string output) => new(true, output);
    public static AgentExecutionResult Failed(string error) => new(false, "", error);
}
