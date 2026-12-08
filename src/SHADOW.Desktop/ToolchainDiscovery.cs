using System.IO;
using System.Runtime.InteropServices;

namespace SHADOW.Desktop;

/// <summary>
/// Read-only toolchain inventory. It checks known executable names and SDK directories;
/// it never launches programs, installs packages, or reads credential values.
/// </summary>
internal static class ToolchainDiscovery
{
    private sealed record Tool(string Id, string[] ExecutableNames, string? EnvironmentRoot = null, string[]? RootRelativePaths = null);

    private static readonly Tool[] Tools =
    [
        new("dotnet", ["dotnet", "dotnet.exe"], "DOTNET_ROOT", ["dotnet.exe", "dotnet"]),
        new("node", ["node", "node.exe"]),
        new("npm", ["npm", "npm.cmd"]),
        new("python", ["python", "python.exe", "python3", "python3.exe"]),
        new("java", ["java", "java.exe"], "JAVA_HOME", [Path.Combine("bin", "java.exe"), Path.Combine("bin", "java")]),
        new("gradle", ["gradle", "gradle.bat", "gradle.exe"]),
        new("flutter", ["flutter", "flutter.bat"], "FLUTTER_ROOT", [Path.Combine("bin", "flutter.bat"), Path.Combine("bin", "flutter")]),
        new("dart", ["dart", "dart.exe"]),
        new("adb", ["adb", "adb.exe"], "ANDROID_HOME", [Path.Combine("platform-tools", "adb.exe"), Path.Combine("platform-tools", "adb")]),
        new("msbuild", ["msbuild", "msbuild.exe"]),
        new("unity", ["Unity", "Unity.exe"]),
        new("unreal", ["UnrealEditor", "UnrealEditor.exe", "UnrealBuildTool.exe"]),
        new("python-package-manager", ["pip", "pip.exe", "pip3", "pip3.exe"]),
        new("cargo", ["cargo", "cargo.exe"]),
        new("go", ["go", "go.exe"]),
        new("cmake", ["cmake", "cmake.exe"]),
        new("docker", ["docker", "docker.exe"]),
        new("git", ["git", "git.exe"]),
        new("xcodebuild", ["xcodebuild"])
    ];

    private static readonly Dictionary<string, string[]> ProfileRequirements = new(StringComparer.OrdinalIgnoreCase)
    {
        ["android-native"] = ["java", "gradle", "adb"],
        ["ios-native"] = ["xcodebuild"],
        ["cross-platform-mobile"] = ["flutter", "dart", "adb"],
        ["web-app"] = ["node", "npm"],
        ["windows-desktop"] = ["dotnet", "msbuild"],
        ["cross-platform-desktop"] = ["node", "cargo"],
        ["unity-game"] = ["unity"],
        ["unreal-game"] = ["unreal", "msbuild"],
        ["backend-api"] = ["dotnet", "node", "python"],
        ["ai-data"] = ["python", "python-package-manager"],
        ["database-system"] = ["docker", "git"]
    };

    public static string Discover(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            profileId = "all";
        if (!profileId.Equals("all", StringComparison.OrdinalIgnoreCase) &&
            !ProfileRequirements.ContainsKey(profileId))
            throw new ArgumentException("Unknown project profile. Analyze the project request first.");

        var pathEntries = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var host = OperatingSystem.IsWindows() ? "Windows" :
            OperatingSystem.IsMacOS() ? "macOS" :
            OperatingSystem.IsLinux() ? "Linux" : RuntimeInformation.OSDescription;

        var results = Tools.Select(tool =>
        {
            var found = FindTool(tool, pathEntries);
            return (tool.Id, Path: found);
        }).ToDictionary(item => item.Id, item => item.Path, StringComparer.OrdinalIgnoreCase);

        var required = profileId.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? Tools.Select(tool => tool.Id).ToArray()
            : ProfileRequirements[profileId];

        var lines = new List<string>
        {
            "Host operating system: " + host,
            "Discovery mode: read-only executable and SDK-path existence checks; no programs were launched.",
            "Project profile: " + profileId
        };
        foreach (var id in required)
        {
            if (results.TryGetValue(id, out var found) && found is not null)
                lines.Add("[FOUND] " + id + ": " + found);
            else
                lines.Add("[MISSING] " + id);
        }

        if (profileId.Equals("ios-native", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsMacOS())
            lines.Add("[BLOCKED] Official iOS builds require macOS with Xcode; this host cannot perform that build.");
        if (profileId.Equals("cross-platform-mobile", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsMacOS())
            lines.Add("[LIMIT] Android builds may be possible here; official iOS builds require a separate macOS/Xcode build host.");
        if (profileId.Equals("android-native", StringComparison.OrdinalIgnoreCase) &&
            !(results.TryGetValue("adb", out var adbFound) && adbFound is not null))
            lines.Add("[NOTE] ANDROID_HOME may be unset or Android platform-tools may not be on PATH; SDK installation needs separate validation.");
        lines.Add("Missing tools are not installed automatically. Installation and build execution require a separate explicit approval.");
        return string.Join(Environment.NewLine, lines);
    }

    internal static string? FindBuildExecutable(string adapter)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string? Find(string root) => FindKnownInstallation(adapter, root, localAppData);

        if (adapter.Equals("unity", StringComparison.OrdinalIgnoreCase))
            return Find(programFiles) ?? Find(programFilesX86);

        if (adapter.Equals("unreal", StringComparison.OrdinalIgnoreCase))
        {
            var editor = Find(programFiles) ?? Find(programFilesX86);
            if (editor is null || !editor.EndsWith("UnrealEditor.exe", StringComparison.OrdinalIgnoreCase))
                return null;
            var engine = Directory.GetParent(Path.GetDirectoryName(editor)!)?.Parent?.FullName;
            if (engine is null) return null;
            var runUat = Path.Combine(engine, "Build", "BatchFiles", "RunUAT.bat");
            try
            {
                return File.Exists(runUat) && (File.GetAttributes(runUat) & FileAttributes.ReparsePoint) == 0
                    ? Path.GetFullPath(runUat) : null;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        throw new ArgumentException("Unknown game engine adapter.");
    }

    internal static bool IsToolPresent(string toolId, IEnumerable<string> searchDirectories)
    {
        var tool = Tools.FirstOrDefault(item => item.Id.Equals(toolId, StringComparison.OrdinalIgnoreCase));
        if (tool is null) throw new ArgumentException("Unknown tool identifier.");
        foreach (var directory in searchDirectories)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) continue;
            foreach (var name in tool.ExecutableNames)
            {
                try
                {
                    if (File.Exists(Path.Combine(directory, name))) return true;
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
            }
        }
        return false;
    }

    internal static string? FindKnownInstallation(string toolId, string programFiles, string localAppData)
    {
        var normalized = toolId?.Trim().ToLowerInvariant();
        return normalized switch
        {
            "unity" => FindVersionedExecutable(Path.Combine(programFiles, "Unity", "Hub", "Editor"),
                Path.Combine("Editor", "Unity.exe")),
            "unreal" => FindVersionedExecutable(Path.Combine(programFiles, "Epic Games"),
                Path.Combine("Engine", "Binaries", "Win64", "UnrealEditor.exe")) ??
                FindVersionedExecutable(Path.Combine(programFiles, "Epic Games"),
                    Path.Combine("Engine", "Binaries", "DotNET", "UnrealBuildTool", "UnrealBuildTool.exe")),
            "adb" => ExistingFile(Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe")),
            _ => null
        };
    }

    private static string? FindVersionedExecutable(string root, string relativeExecutable)
    {
        if (!Directory.Exists(root)) return null;
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root)
                         .OrderByDescending(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                         .Take(20))
            {
                try
                {
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
                    var candidate = Path.Combine(directory, relativeExecutable);
                    var found = ExistingFile(candidate);
                    if (found is not null) return found;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static string? ExistingFile(string path)
    {
        try
        {
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return null;
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string? FindToolExecutable(string toolId)
    {
        var tool = Tools.FirstOrDefault(item => item.Id.Equals(toolId, StringComparison.OrdinalIgnoreCase));
        if (tool is null) throw new ArgumentException("Unknown tool identifier.");
        var pathEntries = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return FindTool(tool, pathEntries);
    }

    private static string? FindTool(Tool tool, IEnumerable<string> pathEntries)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(tool.EnvironmentRoot))
        {
            var root = Environment.GetEnvironmentVariable(tool.EnvironmentRoot);
            if (!string.IsNullOrWhiteSpace(root))
            {
                if (tool.RootRelativePaths is null) candidates.Add(root);
                else candidates.AddRange(tool.RootRelativePaths.Select(relative => Path.Combine(root, relative)));
            }
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var known = FindKnownInstallation(tool.Id, programFiles, localAppData);
        if (known is not null) return known;
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.Equals(programFiles, programFilesX86, StringComparison.OrdinalIgnoreCase))
        {
            known = FindKnownInstallation(tool.Id, programFilesX86, localAppData);
            if (known is not null) return known;
        }

        foreach (var directory in pathEntries)
        {
            if (!Directory.Exists(directory)) continue;
            foreach (var name in tool.ExecutableNames)
            {
                try
                {
                    var candidate = Path.Combine(directory, name);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
            }
        }
        foreach (var candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate)) return candidate;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }
}
