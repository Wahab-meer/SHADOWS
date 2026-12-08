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

    public static (string Path, string BackupPath) ReplaceFile(string root, string relativePath, string expectedContent, string replacementContent)
    {
        var workspace = ResolveRoot(root);
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathFullyQualified(relativePath))
            throw new ArgumentException("A relative file path inside the workspace is required.");
        if (expectedContent.Length > 128 * 1024 || replacementContent.Length > 128 * 1024)
            throw new ArgumentException("File edit content exceeds the 128 KB limit.");
        var fullPath = Path.GetFullPath(Path.Combine(workspace, relativePath));
        EnsureInside(workspace, fullPath);
        if (!WritableExtensions.Contains(Path.GetExtension(fullPath)) || !File.Exists(fullPath))
            throw new ArgumentException("Only an existing approved source or project file can be edited.");
        EnsureNoReparseComponents(workspace, fullPath);
        var info = new FileInfo(fullPath);
        if (info.Length > 128 * 1024)
            throw new ArgumentException("The existing file exceeds the 128 KB edit limit.");
        var current = File.ReadAllText(fullPath);
        if (!string.Equals(current, expectedContent, StringComparison.Ordinal))
            throw new IOException("The file changed since it was reviewed. Re-read it before applying an edit.");
        if (string.Equals(current, replacementContent, StringComparison.Ordinal))
            throw new ArgumentException("The proposed edit does not change the file.");
        var backupDirectory = Path.Combine(workspace, ".shadow-backups");
        Directory.CreateDirectory(backupDirectory);
        EnsureNoReparseComponents(workspace, backupDirectory);
        var backupPath = Path.Combine(backupDirectory, Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".bak");
        File.Copy(fullPath, backupPath, overwrite: false);
        var tempPath = Path.Combine(Path.GetDirectoryName(fullPath)!, "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(tempPath, replacementContent, new UTF8Encoding(false));
            EnsureNoReparseComponents(workspace, tempPath);
            if (!string.Equals(File.ReadAllText(fullPath), expectedContent, StringComparison.Ordinal))
                throw new IOException("The file changed during the edit operation; the original was not overwritten.");
            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
        return (fullPath, backupPath);
    }

    public static bool TryRestoreBackup(string root, string relativePath, string expectedCurrentContent, string backupPath, out string message)
    {
        message = "Rollback was not performed.";
        var workspace = ResolveRoot(root);
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathFullyQualified(relativePath))
            throw new ArgumentException("A relative file path inside the workspace is required.");
        if (expectedCurrentContent.Length > 128 * 1024)
            throw new ArgumentException("Expected current content exceeds the 128 KB rollback limit.");

        var target = Path.GetFullPath(Path.Combine(workspace, relativePath));
        EnsureInside(workspace, target);
        if (!WritableExtensions.Contains(Path.GetExtension(target)) || !File.Exists(target))
            throw new ArgumentException("Rollback target must be an existing approved source or project file.");
        EnsureNoReparseComponents(workspace, target);

        var backupRoot = Path.GetFullPath(Path.Combine(workspace, ".shadow-backups"));
        var backup = Path.GetFullPath(backupPath);
        EnsureInside(workspace, backup);
        if (!backup.StartsWith(backupRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(backup) || new FileInfo(backup).Length > 128 * 1024)
            throw new ArgumentException("Backup must be a small existing file inside the workspace .shadow-backups folder.");
        EnsureNoReparseComponents(workspace, backup);

        var current = File.ReadAllText(target);
        if (!string.Equals(current, expectedCurrentContent, StringComparison.Ordinal))
        {
            message = "Rollback skipped: the source file changed after verification began; newer content was preserved.";
            return false;
        }

        var restoredBytes = File.ReadAllBytes(backup);
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".rollback");
        try
        {
            // Restore the backup as bytes so its original BOM and encoding are preserved exactly.
            File.WriteAllBytes(temporary, restoredBytes);
            EnsureNoReparseComponents(workspace, temporary);
            if (!string.Equals(File.ReadAllText(target), expectedCurrentContent, StringComparison.Ordinal))
            {
                message = "Rollback skipped: the source file changed during recovery; newer content was preserved.";
                return false;
            }
            File.Move(temporary, target, overwrite: true);
            message = "Rollback succeeded: the failed edit was replaced with its verified pre-edit backup.";
            return true;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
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
            if (cancellationToken.IsCancellationRequested)
                throw;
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
