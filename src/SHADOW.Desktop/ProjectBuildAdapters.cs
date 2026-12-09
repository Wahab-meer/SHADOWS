using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SHADOW.Desktop;

internal static class ProjectBuildAdapters
{
    internal sealed record BuildPlan(string Executable, string[] Arguments, string Description);

    public static BuildPlan CreatePlan(string adapter, string command, string projectDirectory, string? engineExecutable = null)
    {
        if (command is not ("build" or "test"))
            throw new ArgumentException("Only build and test operations are supported.");
        if (!Directory.Exists(projectDirectory))
            throw new ArgumentException("The selected project directory does not exist.");

        return adapter switch
        {
            "dotnet" => CreateDotnetPlan(command, projectDirectory),
            "node" => CreateNodePlan(command, projectDirectory),
            "flutter" => CreateFlutterPlan(command, projectDirectory),
            "gradle" => CreateGradlePlan(command, projectDirectory),
            "android-native" => CreateAndroidNativePlan(command, projectDirectory),
            "python" => CreatePythonPlan(command, projectDirectory),
            "cargo" => CreateCargoPlan(command, projectDirectory),
            "go" => CreateGoPlan(command, projectDirectory),
            "unity" => CreateUnityPlan(command, projectDirectory, engineExecutable),
            "unreal" => CreateUnrealPlan(command, projectDirectory, engineExecutable),
            _ => throw new ArgumentException("Unsupported build adapter. Choose dotnet, node, flutter, gradle, android-native, python, cargo, go, unity, or unreal.")
        };
    }

    internal static string[] GetRequiredTools(string adapter, string command)
    {
        if (command is not ("build" or "test"))
            throw new ArgumentException("Only build and test operations are supported.");

        return adapter switch
        {
            "dotnet" => ["dotnet"],
            "node" => ["node", "npm"],
            "flutter" when command == "test" => ["flutter"],
            "flutter" => ["flutter", "java"],
            "android-native" => ["java"],
            "gradle" => ["java"],
            "python" => ["python"],
            "cargo" => ["cargo"],
            "go" => ["go"],
            "unity" or "unreal" => [],
            _ => throw new ArgumentException("Unsupported build adapter.")
        };
    }

    internal static string? ValidateToolchain(string adapter, string command)
    {
        var required = GetRequiredTools(adapter, command);
        var missing = required.Where(id => ToolchainDiscovery.FindToolExecutable(id) is null).ToArray();
        if (missing.Length > 0)
            return "Build preflight failed. Missing required tool(s): " + string.Join(", ", missing) +
                ". Install or configure the required SDK/toolchain, then retry. SHADOW does not install tools automatically.";
        if (adapter is "unity" or "unreal" && ToolchainDiscovery.FindBuildExecutable(adapter) is null)
            return adapter == "unity"
                ? "Build preflight failed: Unity Editor was not found in the standard Unity Hub installation directories."
                : "Build preflight failed: Unreal Engine RunUAT.bat was not found in the detected Epic Games installation.";
        return null;
    }

    public static Task<string> RunAsync(string workspace, string projectPath, string adapter,
        string command, CancellationToken cancellationToken) =>
        RunAsync(workspace, projectPath, adapter, command, cancellationToken, null);

    public static async Task<string> RunAsync(string workspace, string projectPath, string adapter,
        string command, CancellationToken cancellationToken, Action<string>? progress)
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
        PrepareBuildOutputDirectory(adapter, directory);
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
        timeout.CancelAfter(adapter is "unity" or "unreal" ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(5));
        var progressSent = 0;
        void OnOutput()
        {
            if (Interlocked.Exchange(ref progressSent, 1) == 0)
                progress?.Invoke("Build output received");
        }
        progress?.Invoke("Build process started");
        var stdout = ReadBoundedAsync(process.StandardOutput, 12000, OnOutput);
        var stderr = ReadBoundedAsync(process.StandardError, 12000, OnOutput);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (cancellationToken.IsCancellationRequested)
                throw;
            throw new TimeoutException(adapter is "unity" or "unreal"
                ? "The game-engine build exceeded the 30-minute limit and was stopped."
                : "The project command exceeded the five-minute limit and was stopped.");
        }

        var output = (await stdout) + Environment.NewLine + (await stderr);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{plan.Description} failed with exit code {process.ExitCode}.{Environment.NewLine}{output}");
        return $"{plan.Description} exit code: 0{Environment.NewLine}{output}";
    }

    private static BuildPlan CreateDotnetPlan(string command, string directory)
    {
        var projects = Directory.EnumerateFiles(directory, "*.csproj", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(directory, "*.sln", SearchOption.TopDirectoryOnly))
            .ToArray();
        if (projects.Length != 1)
            throw new ArgumentException("The .NET adapter requires exactly one top-level .csproj or .sln in the selected project directory.");
        if ((File.GetAttributes(projects[0]) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException(".NET project and solution files cannot be symbolic links or junctions.");
        var projectFile = Path.GetFileName(projects[0]);
        return new BuildPlan("dotnet", [command, projectFile],
            command == "build" ? "Build the selected .NET project or solution" : "Run tests for the selected .NET project or solution");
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

    private static BuildPlan CreateAndroidNativePlan(string command, string directory)
    {
        _ = RequireFile(directory, "gradlew.bat", "Native Android adapter requires the project's gradlew.bat wrapper.");
        if (!File.Exists(Path.Combine(directory, "settings.gradle")) &&
            !File.Exists(Path.Combine(directory, "settings.gradle.kts")))
            throw new ArgumentException("Native Android adapter requires settings.gradle or settings.gradle.kts.");
        var appModule = Path.Combine(directory, "app");
        var hasAndroidManifest = File.Exists(Path.Combine(appModule, "src", "main", "AndroidManifest.xml"));
        var hasAppBuildFile = File.Exists(Path.Combine(appModule, "build.gradle")) ||
            File.Exists(Path.Combine(appModule, "build.gradle.kts"));
        if (!hasAndroidManifest || !hasAppBuildFile)
            throw new ArgumentException("Native Android adapter requires an app module with AndroidManifest.xml and build.gradle(.kts).");
        var task = command == "build" ? "assembleDebug" : "testDebugUnitTest";
        var args = $"gradlew.bat {task}";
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

    private static BuildPlan CreateGoPlan(string command, string directory)
    {
        _ = RequireFile(directory, "go.mod", "Go adapter requires go.mod in the selected project directory.");
        return command == "build"
            ? new BuildPlan("go", ["build", "./..."], "go build ./...")
            : new BuildPlan("go", ["test", "./..."], "go test ./...");
    }

    private static BuildPlan CreateUnityPlan(string command, string directory, string? engineExecutable)
    {
        if (command != "build")
            throw new ArgumentException("Unity currently supports Windows player builds only; automated test execution is not enabled.");
        var versionFile = RequireFile(directory, Path.Combine("ProjectSettings", "ProjectVersion.txt"),
            "Unity adapter requires ProjectSettings/ProjectVersion.txt.");
        EnsureNoReparseComponents(directory, versionFile);
        var assetsDirectory = Path.Combine(directory, "Assets");
        if (!Directory.Exists(assetsDirectory))
            throw new ArgumentException("Unity adapter requires an Assets directory.");
        EnsureNoReparseComponents(directory, assetsDirectory);
        var unity = engineExecutable ?? ToolchainDiscovery.FindBuildExecutable("unity");
        if (string.IsNullOrWhiteSpace(unity) || !File.Exists(unity) ||
            (File.GetAttributes(unity) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("Unity Editor was not found in the standard Unity Hub installation paths. Install Unity Hub/Editor or repair the installation.");
        var output = Path.Combine(directory, "Build", "Windows", "SHADOW-Game.exe");
        return new BuildPlan(Path.GetFullPath(unity),
            ["-batchmode", "-quit", "-projectPath", directory, "-buildTarget", "StandaloneWindows64",
             "-buildWindows64Player", output],
            "Unity Windows x64 player build");
    }

    private static BuildPlan CreateUnrealPlan(string command, string directory, string? engineExecutable)
    {
        if (command != "build")
            throw new ArgumentException("Unreal currently supports Windows packaging only; automated test execution is not enabled.");
        var projects = Directory.GetFiles(directory, "*.uproject", SearchOption.TopDirectoryOnly);
        if (projects.Length != 1)
            throw new ArgumentException("Unreal adapter requires exactly one .uproject file in the selected project directory.");
        var project = projects[0];
        if ((File.GetAttributes(project) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("Unreal project files cannot be symbolic links or junctions.");
        var runUat = engineExecutable ?? ToolchainDiscovery.FindBuildExecutable("unreal");
        if (string.IsNullOrWhiteSpace(runUat) || !File.Exists(runUat) ||
            (File.GetAttributes(runUat) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("Unreal Automation Tool (RunUAT.bat) was not found in the detected Unreal Engine installation.");
        var output = Path.Combine(directory, "Build", "Packaged", "Windows");
        var fullRunUat = Path.GetFullPath(runUat);
        var fullProject = Path.GetFullPath(project);
        foreach (var pathPart in new[] { fullRunUat, fullProject, output })
        {
            if (pathPart.Contains('%') || pathPart.Contains('"') || pathPart.Contains('\r') || pathPart.Contains('\n'))
                throw new ArgumentException("Unreal build paths cannot contain command-interpreter expansion or quote characters.");
        }
        var commandLine = $"\"\"{fullRunUat}\" BuildCookRun -project=\"{fullProject}\" -noP4 -platform=Win64 -clientconfig=Development -build -cook -stage -pak -archive -archivedirectory=\"{output}\"\"";
        return new BuildPlan("cmd.exe", ["/d", "/s", "/c", commandLine], "Unreal Engine Windows x64 package");
    }

    private static void PrepareBuildOutputDirectory(string adapter, string directory)
    {
        var relative = adapter switch
        {
            "unity" => Path.Combine("Build", "Windows"),
            "unreal" => Path.Combine("Build", "Packaged", "Windows"),
            _ => null
        };
        if (relative is null) return;
        var output = Path.GetFullPath(Path.Combine(directory, relative));
        EnsureInside(directory, output);
        EnsureNoReparseComponents(directory, output);
        Directory.CreateDirectory(output);
        EnsureNoReparseComponents(directory, output);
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

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int limit, Action? onOutput = null)
    {
        var result = new StringBuilder(limit + 32);
        var buffer = new char[2048];
        var truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length))) > 0)
        {
            if (read > 0) onOutput?.Invoke();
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
