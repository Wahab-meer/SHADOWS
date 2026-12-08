using System.Diagnostics;
using System.IO;
using System.Text;

namespace SHADOW.Desktop;

internal static class AgentWorkspaceService
{
    private static readonly HashSet<string> WritableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".sln", ".json", ".md", ".txt", ".xaml", ".xml", ".config", ".props", ".targets",
        ".py", ".js", ".jsx", ".ts", ".tsx", ".html", ".css", ".scss", ".dart", ".kt", ".kts",
        ".java", ".swift", ".m", ".mm", ".rs", ".go", ".mod", ".sum", ".cpp", ".c", ".h", ".hpp",
        ".sql", ".yaml", ".yml", ".toml", ".ini"
    };

    public static string ResolveRoot(string root)
    {
        if (!Path.IsPathFullyQualified(root) || !Directory.Exists(root))
            throw new ArgumentException("Workspace must be an existing absolute folder.");
        var full = Path.GetFullPath(root);
        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("Workspace root cannot be a symbolic link or junction.");
        var driveRoot = Path.GetPathRoot(full);
        if (string.Equals(full, driveRoot, StringComparison.OrdinalIgnoreCase))
            return full;
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static string CreateFile(string root, string relativePath, string content)
    {
        var workspace = ResolveRoot(root);
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathFullyQualified(relativePath))
            throw new ArgumentException("A relative file path inside the workspace is required.");
        if (content.Length > 128 * 1024)
            throw new ArgumentException("New file content exceeds the 128 KB limit.");
        var fullPath = Path.GetFullPath(Path.Combine(workspace, relativePath));
        EnsureInside(workspace, fullPath);
        if (!WritableExtensions.Contains(Path.GetExtension(fullPath)))
            throw new ArgumentException("This file extension is not approved for workspace creation.");
        var parent = Path.GetDirectoryName(fullPath) ?? workspace;
        Directory.CreateDirectory(parent);
        EnsureNoReparseComponents(workspace, parent);
        if (File.Exists(fullPath) || Directory.Exists(fullPath))
            throw new IOException("The target already exists; overwrite is disabled.");
        File.WriteAllText(fullPath, content, new UTF8Encoding(false));
        return fullPath;
    }

    public static async Task<string> RunDotnetAsync(string root, string projectPath, bool test, CancellationToken cancellationToken)
    {
        var workspace = ResolveRoot(root);
        if (string.IsNullOrWhiteSpace(projectPath) || Path.IsPathFullyQualified(projectPath))
            throw new ArgumentException("Provide a project or solution path relative to the workspace.");
        var fullPath = Path.GetFullPath(Path.Combine(workspace, projectPath));
        EnsureInside(workspace, fullPath);
        var extension = Path.GetExtension(fullPath);
        if (!File.Exists(fullPath) || !(extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".sln", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Only an existing .csproj or .sln inside the workspace can be built or tested.");
        EnsureNoReparseComponents(workspace, fullPath);

        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workspace
        };
        start.ArgumentList.Add(test ? "test" : "build");
        start.ArgumentList.Add(fullPath);
        start.ArgumentList.Add("--nologo");
        start.ArgumentList.Add("--verbosity");
        start.ArgumentList.Add("minimal");

        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("The .NET CLI could not be started.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("The .NET command exceeded the three-minute limit and was stopped.");
        }
        var output = (await stdout) + Environment.NewLine + (await stderr);
        if (output.Length > 12000) output = output[..12000] + Environment.NewLine + "[output truncated]";
        return $"dotnet {(test ? "test" : "build")} exit code: {process.ExitCode}{Environment.NewLine}{output}";
    }

    private static void EnsureInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            throw new ArgumentException("The requested path escapes the selected workspace.");
    }

    private static void EnsureNoReparseComponents(string root, string path)
    {
        var current = root;
        var relative = Path.GetRelativePath(root, path);
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (!File.Exists(current) && !Directory.Exists(current)) continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Workspace operations cannot follow symbolic links or junctions.");
        }
    }
}
