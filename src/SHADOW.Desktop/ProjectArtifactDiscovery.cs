using System.IO;

namespace SHADOW.Desktop;

internal static class ProjectArtifactDiscovery
{
    private const int MaxArtifacts = 20;
    private const int MaxDepth = 3;

    public static IReadOnlyList<string> Discover(string workspace, string projectPath, string adapter)
    {
        var root = AgentWorkspaceService.ResolveRoot(workspace);
        if (string.IsNullOrWhiteSpace(projectPath) || Path.IsPathFullyQualified(projectPath))
            throw new ArgumentException("Provide a project directory relative to the workspace.");
        var project = Path.GetFullPath(Path.Combine(root, projectPath));
        EnsureInside(root, project);
        if (!Directory.Exists(project))
            throw new ArgumentException("The selected project directory does not exist.");
        EnsureNoReparseComponents(root, project);

        var candidates = adapter switch
        {
            "dotnet" => new[] { "bin" },
            "flutter" => new[] { Path.Combine("build", "app", "outputs", "flutter-apk"), Path.Combine("build", "app", "outputs", "bundle") },
            "gradle" => new[] { Path.Combine("app", "build", "outputs", "apk"), Path.Combine("app", "build", "outputs", "bundle"), Path.Combine("build", "outputs", "apk") },
            "android-native" => new[] { Path.Combine("app", "build", "outputs", "apk"), Path.Combine("app", "build", "outputs", "bundle") },
            "node" => new[] { "dist", "build", "out" },
            "python" => new[] { "dist" },
            "cargo" => new[] { Path.Combine("target", "release"), Path.Combine("target", "debug") },
            "unity" => new[] { Path.Combine("Build", "Windows") },
            "unreal" => new[] { Path.Combine("Build", "Packaged", "Windows") },
            _ => throw new ArgumentException("Unsupported artifact adapter.")
        };

        var found = new List<string>();
        foreach (var relative in candidates)
        {
            var directory = Path.GetFullPath(Path.Combine(project, relative));
            EnsureInside(project, directory);
            if (!Directory.Exists(directory) || IsReparsePoint(directory))
                continue;
            Collect(directory, 0, found);
            if (found.Count >= MaxArtifacts) break;
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxArtifacts).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void Collect(string directory, int depth, List<string> found)
    {
        if (found.Count >= MaxArtifacts || depth > MaxDepth || IsReparsePoint(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (found.Count >= MaxArtifacts) return;
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0 && info.Length > 0)
                    found.Add(info.FullName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (depth == MaxDepth) return;
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (found.Count >= MaxArtifacts) return;
            if (!IsReparsePoint(child)) Collect(child, depth + 1, found);
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static void EnsureInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            throw new ArgumentException("Artifact discovery cannot escape the selected workspace.");
    }

    private static void EnsureNoReparseComponents(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part == ".") continue;
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) && IsReparsePoint(current))
                throw new ArgumentException("Artifact discovery cannot follow symbolic links or junctions.");
        }
    }
}
