using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SHADOW.Desktop;

internal static class ProjectBuildAdapters
{
    internal sealed record BuildPlan(string Executable, string[] Arguments, string Description);

    public static BuildPlan CreatePlan(string adapter, string command, string projectDirectory)
    {
        if (command is not ("build" or "test"))
            throw new ArgumentException("Only build and test operations are supported.");
        if (!Directory.Exists(projectDirectory))
            throw new ArgumentException("The selected project directory does not exist.");

        return adapter switch
        {
            "node" => CreateNodePlan(command, projectDirectory),
            "flutter" => CreateFlutterPlan(command, projectDirectory),
            "gradle" => CreateGradlePlan(command, projectDirectory),
            "python" => CreatePythonPlan(command, projectDirectory),
            "cargo" => CreateCargoPlan(command, projectDirectory),
            _ => throw new ArgumentException("Unsupported build adapter. Choose node, flutter, gradle, python, or cargo.")
        };
    }

    public static async Task<string> RunAsync(string workspace, string projectPath, string adapter,
        string command, CancellationToken cancellationToken)
    {
        var root = AgentWorkspaceService.ResolveRoot(workspace);
        if (string.IsNullOrWhiteSpace(projectPath) || Path.IsPathFullyQualified(projectPath))
            throw new ArgumentException("Provide a project directory relative to the workspace.");
        var directory = Path.GetFullPath(Path.Combine(root, projectPath));
        EnsureInside(root, directory);
        if (!Directory.Exists(directory))
            throw new ArgumentException("The selected project directory does not exist.");
        EnsureNoReparseComponents(root, directory);

        var plan = CreatePlan(adapter, command, directory);
        var start = new ProcessStartInfo(plan.Executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = directory
        };
        foreach (var argument in plan.Arguments)
            start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        if (!process.Start())
            throw new InvalidOperationException("The selected build tool could not be started.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var stdout = ReadBoundedAsync(process.StandardOutput, 12000);
        var stderr = ReadBoundedAsync(process.StandardError, 12000);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("The project command exceeded the five-minute limit and was stopped.");
        }

        var output = (await stdout) + Environment.NewLine + (await stderr);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{plan.Description} failed with exit code {process.ExitCode}.{Environment.NewLine}{output}");
        return $"{plan.Description} exit code: 0{Environment.NewLine}{output}";
    }

    private static BuildPlan CreateNodePlan(string command, string directory)
    {
        var manifest = RequireFile(directory, "package.json", "Node adapter requires package.json in the selected project directory.");
        if (new FileInfo(manifest).Length > 1024 * 1024)
            throw new ArgumentException("package.json exceeds the 1 MB validation limit.");
        using var json = JsonDocument.Parse(File.ReadAllText(manifest));
        if (!json.RootElement.TryGetProperty("scripts", out var scripts) ||
            !scripts.TryGetProperty(command, out var script) ||
            script.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(script.GetString()))
            throw new ArgumentException($"package.json must define a non-empty '{command}' script.");
        return new BuildPlan("cmd.exe", ["/d", "/s", "/c", $"npm run {command}"], $"npm run {command}");
    }

    private static BuildPlan CreateFlutterPlan(string command, string directory)
    {
        _ = RequireFile(directory, "pubspec.yaml", "Flutter adapter requires pubspec.yaml in the selected project directory.");
        var args = command == "build" ? "flutter build apk" : "flutter test";
        return new BuildPlan("cmd.exe", ["/d", "/s", "/c", args], args);
    }

    private static BuildPlan CreateGradlePlan(string command, string directory)
    {
        _ = RequireFile(directory, "gradlew.bat", "Gradle adapter requires the project's gradlew.bat wrapper.");
        var args = command == "build" ? "gradlew.bat assembleDebug" : "gradlew.bat test";
        return new BuildPlan("cmd.exe", ["/d", "/s", "/c", args], args);
    }

    private static BuildPlan CreatePythonPlan(string command, string directory)
    {
        if (command == "build")
        {
            _ = RequireFile(directory, "pyproject.toml", "Python build requires pyproject.toml.");
            return new BuildPlan("python", ["-m", "build"], "python -m build");
        }
        return new BuildPlan("python", ["-m", "pytest"], "python -m pytest");
    }

    private static BuildPlan CreateCargoPlan(string command, string directory)
    {
        _ = RequireFile(directory, "Cargo.toml", "Rust adapter requires Cargo.toml in the selected project directory.");
        return command == "build"
            ? new BuildPlan("cargo", ["build"], "cargo build")
            : new BuildPlan("cargo", ["test"], "cargo test");
    }

    private static string RequireFile(string directory, string fileName, string error)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
            throw new ArgumentException(error);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("Build adapters cannot follow symbolic links or junctions for project manifests.");
        return path;
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int limit)
    {
        var result = new StringBuilder(limit + 32);
        var buffer = new char[2048];
        var truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length))) > 0)
        {
            var remaining = limit - result.Length;
            if (remaining > 0)
                result.Append(buffer, 0, Math.Min(remaining, read));
            if (read > remaining)
                truncated = true;
        }
        if (truncated)
            result.Append(Environment.NewLine).Append("[output truncated]");
        return result.ToString();
    }

    private static void EnsureInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            throw new ArgumentException("The requested project directory escapes the selected workspace.");
    }

    private static void EnsureNoReparseComponents(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part == ".") continue;
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Build operations cannot follow symbolic links or junctions.");
        }
    }
}
