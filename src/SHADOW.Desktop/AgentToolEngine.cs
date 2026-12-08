using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SHADOW.Desktop;

/// <summary>
/// A deliberately small, permission-gated tool registry for SHADOW's agent runtime.
/// Model output is treated as untrusted data; every invocation is validated locally.
/// </summary>
internal sealed class AgentToolEngine
{
    private readonly Func<string, string, bool> _requestApproval;

    public AgentToolEngine(Func<string, string, bool> requestApproval)
    {
        _requestApproval = requestApproval ?? throw new ArgumentNullException(nameof(requestApproval));
    }

    public IReadOnlyList<AgentToolDefinition> GetTools() =>
    [
        new("open_browser", "Open a validated HTTPS website in the default browser.",
            """{"type":"object","properties":{"url":{"type":"string","description":"HTTPS URL to open"}},"required":["url"],"additionalProperties":false}"""),
        new("launch_app", "Launch one of SHADOW's explicitly allow-listed Windows applications.",
            """{"type":"object","properties":{"app":{"type":"string","enum":["calc.exe","notepad.exe","explorer.exe"]}},"required":["app"],"additionalProperties":false}""")
    ];

    public AgentToolResult Execute(string toolName, string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(toolName) || string.IsNullOrWhiteSpace(argumentsJson))
            return AgentToolResult.Failure("Tool name and arguments are required.");

        try
        {
            using var document = JsonDocument.Parse(argumentsJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return AgentToolResult.Failure("Tool arguments must be a JSON object.");

            return toolName switch
            {
                "open_browser" => OpenBrowser(ReadRequiredString(root, "url")),
                "launch_app" => LaunchApp(ReadRequiredString(root, "app")),
                _ => AgentToolResult.Failure("This tool is not registered.")
            };
        }
        catch (JsonException)
        {
            return AgentToolResult.Failure("Tool arguments are not valid JSON.");
        }
        catch (ArgumentException ex)
        {
            return AgentToolResult.Failure(ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or
                                   UnauthorizedAccessException or IOException)
        {
            AppLog.Error("agent.tool.failed", ex);
            return AgentToolResult.Failure("The requested action failed: " + Limit(ex.Message, 240));
        }
    }

    private AgentToolResult OpenBrowser(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            return AgentToolResult.Failure("Only valid HTTPS URLs without embedded credentials can be opened.");

        var display = uri.GetLeftPart(UriPartial.Authority);
        if (!_requestApproval("Open website", uri.AbsoluteUri))
        {
            WriteAudit("denied", "open_browser", display);
            return AgentToolResult.Failure("The user denied permission.");
        }

        if (!WriteAudit("approved", "open_browser", display))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        WriteAudit("launched", "open_browser", display);
        return AgentToolResult.Success("The website was opened in the default browser.");
    }

    private AgentToolResult LaunchApp(string executable)
    {
        if (!ComputerControlPolicy.TryResolveExecutable(executable, out var displayName, out var path))
            return AgentToolResult.Failure("The requested application is not on SHADOW's approved application list.");

        if (!_requestApproval("Launch application", displayName))
        {
            WriteAudit("denied", "launch_app", displayName);
            return AgentToolResult.Failure("The user denied permission.");
        }

        if (!WriteAudit("approved", "launch_app", displayName))
            return AgentToolResult.Failure("Action blocked because the audit log could not be written.");

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        WriteAudit("launched", "launch_app", displayName);
        return AgentToolResult.Success(displayName + " launch was requested.");
    }

    private static string ReadRequiredString(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Missing required string argument: " + property);
        var result = value.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(result) || result.Length > 2048)
            throw new ArgumentException("Invalid argument: " + property);
        return result;
    }

    private static bool WriteAudit(string result, string tool, string target)
    {
        try
        {
            var path = ComputerControlWindow.AuditPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.UtcNow:O}\t{result}\t{tool}\t{Limit(target, 300)}{Environment.NewLine}");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warning("agent.audit_write.failed", ex);
            return false;
        }
    }

    private static string Limit(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}

internal sealed record AgentToolDefinition(string Name, string Description, string ParametersJson);
internal sealed record AgentToolResult(bool IsSuccess, string Message)
{
    public static AgentToolResult Success(string message) => new(true, message);
    public static AgentToolResult Failure(string message) => new(false, message);
}
