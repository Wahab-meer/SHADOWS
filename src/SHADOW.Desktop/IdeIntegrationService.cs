using System.Diagnostics;
using System.IO;

namespace SHADOW.Desktop;

internal static class IdeIntegrationService
{
    private static readonly Dictionary<string, string[]> ExecutableNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["visual-studio"] = ["devenv.exe"],
        ["vs-code"] = ["Code.exe"],
        ["android-studio"] = ["studio64.exe"]
    };

    internal static string? FindExecutable(string ideId, IEnumerable<string> searchDirectories)
    {
        if (!ExecutableNames.TryGetValue(ideId, out var names))
            throw new ArgumentException("Unsupported IDE identifier.");
        foreach (var directory in searchDirectories)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) continue;
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                try
                {
                    if (File.Exists(candidate) && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) == 0)
                        return Path.GetFullPath(candidate);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
            }
        }
        return null;
    }

    internal static string? ResolveExecutable(string ideId)
    {
        var roots = new List<string>();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (ideId.Equals("visual-studio", StringComparison.OrdinalIgnoreCase))
        {
            roots.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            roots.Add(Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Community", "Common7", "IDE"));
            roots.Add(Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Professional", "Common7", "IDE"));
            roots.Add(Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Enterprise", "Common7", "IDE"));
            roots.Add(Path.Combine(programFiles, "Microsoft Visual Studio", "2022", "Community", "Common7", "IDE"));
        }
        else if (ideId.Equals("vs-code", StringComparison.OrdinalIgnoreCase))
        {
            roots.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            roots.Add(Path.Combine(programFiles, "Microsoft VS Code"));
            roots.Add(Path.Combine(local, "Programs", "Microsoft VS Code"));
        }
        else if (ideId.Equals("android-studio", StringComparison.OrdinalIgnoreCase))
        {
            roots.Add(Path.Combine(programFiles, "Android", "Android Studio", "bin"));
            roots.Add(Path.Combine(programFilesX86, "Android", "Android Studio", "bin"));
            roots.Add(Path.Combine(local, "Programs", "Android Studio", "bin"));
        }
        else
        {
            throw new ArgumentException("Unsupported IDE identifier.");
        }
        return FindExecutable(ideId, roots);
    }

    internal static string ValidateProjectTarget(string workspace, string relativePath)
    {
        var root = AgentWorkspaceService.ResolveRoot(workspace);
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathFullyQualified(relativePath))
            throw new ArgumentException("Provide a relative project folder or solution path.");
        var target = Path.GetFullPath(Path.Combine(root, relativePath));
        var rel = Path.GetRelativePath(root, target);
        if (rel == ".." || rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(rel))
            throw new ArgumentException("The IDE target must remain inside the selected workspace.");
        if (!Directory.Exists(target) && !File.Exists(target))
            throw new ArgumentException("The selected project folder or solution file does not exist.");
        var current = root;
        foreach (var part in rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("IDE integration cannot follow symbolic links or junctions.");
        }
        return target;
    }

    internal static string Launch(string ideId, string target)
    {
        var executable = ResolveExecutable(ideId);
        if (executable is null)
            return "The selected IDE was not found. Install it or add its executable directory to PATH.";
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(target) ?? Environment.CurrentDirectory
        };
        if (ideId.Equals("vs-code", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add("--new-window");
        start.ArgumentList.Add(target);
        using var process = Process.Start(start);
        return process is null ? "The IDE process could not be started." :
            "Started " + ideId + " for: " + target + ". SHADOW does not control editor UI or claim that the IDE loaded successfully.";
    }
}
