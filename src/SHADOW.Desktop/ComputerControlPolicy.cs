using System.IO;

namespace SHADOW.Desktop;

internal static class ComputerControlPolicy
{
    private static readonly IReadOnlyDictionary<string, string> AllowedApps =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["calc.exe"] = "Calculator",
            ["notepad.exe"] = "Notepad",
            ["explorer.exe"] = "File Explorer"
        };

    public static bool TryResolveExecutable(string token, out string displayName, out string fullPath)
    {
        displayName = string.Empty;
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(token) ||
            !AllowedApps.TryGetValue(token.Trim(), out var resolvedName))
            return false;

        displayName = resolvedName;

        // Resolve only from the Windows system directory; never search the current
        // directory or PATH for an executable with an allowed-looking filename.
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (string.IsNullOrWhiteSpace(systemDirectory))
            return false;

        var candidate = Path.GetFullPath(Path.Combine(systemDirectory, token.Trim()));
        if (!string.Equals(Path.GetDirectoryName(candidate), Path.GetFullPath(systemDirectory),
                StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            return false;

        fullPath = candidate;
        return true;
    }
}
