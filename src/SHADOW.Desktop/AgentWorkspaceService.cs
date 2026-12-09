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
        ".sql", ".yaml", ".yml", ".toml", ".ini", ".svg"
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
        // Inspect existing path components before creating directories: creating
        // through a junction first could otherwise leave files outside the workspace.
        EnsureNoReparseComponents(workspace, parent);
        Directory.CreateDirectory(parent);
        EnsureNoReparseComponents(workspace, parent);
        if (File.Exists(fullPath) || Directory.Exists(fullPath))
            throw new IOException("The target already exists; overwrite is disabled.");

        // CreateNew closes the check-then-write overwrite race and refuses an
        // existing file, directory, or link at the destination.
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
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
        // Check before creation as well as after it: Directory.CreateDirectory
        // follows an existing junction, so checking only afterward can already
        // have created an external directory as a side effect.
        EnsureNoReparseComponents(workspace, backupDirectory);
        Directory.CreateDirectory(backupDirectory);
        EnsureNoReparseComponents(workspace, backupDirectory);
        var backupPath = Path.Combine(backupDirectory, Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".bak");
        File.Copy(fullPath, backupPath, overwrite: false);
        var tempPath = Path.Combine(Path.GetDirectoryName(fullPath)!, "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            // Never truncate an existing temp file if a collision or pre-created
            // path is encountered; this operation must exclusively create it.
            using (var tempStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var tempWriter = new StreamWriter(tempStream, new UTF8Encoding(false)))
                tempWriter.Write(replacementContent);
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

    public static Task<string> RunDotnetAsync(string root, string projectPath, bool test, CancellationToken cancellationToken) =>
        RunDotnetAsync(root, projectPath, test, cancellationToken, null);

    public static async Task<string> RunDotnetAsync(string root, string projectPath, bool test,
        CancellationToken cancellationToken, Action<string>? progress)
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
        var progressSent = 0;
        void OnOutput()
        {
            if (Interlocked.Exchange(ref progressSent, 1) == 0)
                progress?.Invoke("Build output received");
        }
        progress?.Invoke(test ? ".NET tests started" : ".NET build started");
        var stdout = ReadBoundedOutputAsync(process.StandardOutput, 12000, OnOutput);
        var stderr = ReadBoundedOutputAsync(process.StandardError, 12000, OnOutput);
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
        progress?.Invoke(test ? ".NET tests finished" : ".NET build finished");
        return FormatDotnetResult(test, process.ExitCode, output);
    }

    internal static string FormatDotnetResult(bool test, int exitCode, string output)
    {
        var command = test ? "test" : "build";
        if (exitCode != 0)
        {
            var diagnostic = output.Length <= 1600 ? output : output[..1600] + Environment.NewLine + "[output truncated]";
            throw new InvalidOperationException($"dotnet {command} failed with exit code {exitCode}.{Environment.NewLine}{diagnostic}");
        }
        return $"dotnet {command} exit code: 0{Environment.NewLine}{output}";
    }

    private static async Task<string> ReadBoundedOutputAsync(StreamReader reader, int limit, Action? onOutput)
    {
        var result = new StringBuilder(Math.Min(limit, 4096));
        var buffer = new char[2048];
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length));
            if (read == 0) break;
            onOutput?.Invoke();
            var remaining = limit - result.Length;
            if (remaining > 0)
                result.Append(buffer, 0, Math.Min(remaining, read));
        }
        return result.ToString();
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
