namespace SHADOW.Desktop;

/// <summary>
/// Deterministic first-pass project capability catalog. It plans only; it never installs
/// toolchains or executes project code. Execution remains a separately approved operation.
/// </summary>
internal static class UniversalProjectCatalog
{
    private sealed record Profile(
        string Id, string Name, string[] Keywords, string DefaultStack,
        string[] Alternatives, string[] BuildTools, string[] Outputs, string[] Constraints);

    private static readonly Profile[] Profiles =
    [
        new("android-native", "Android native application",
            ["android", "kotlin", "java", "apk", "aab"],
            "Kotlin + Android SDK + Gradle",
            ["Java + Android SDK + Gradle", "Flutter (Dart)", "React Native"],
            ["Android Studio (optional IDE)", "Android SDK Platform Tools", "Gradle"],
            ["APK", "AAB", "Android source project"],
            ["Android SDK and a compatible JDK are required; Play Store publishing also requires signing and a developer account."]),
        new("ios-native", "Apple iOS application",
            ["ios", "iphone", "ipad", "swift", "xcode"],
            "Swift + SwiftUI + Xcode",
            ["Flutter (Dart)", ".NET MAUI", "React Native"],
            ["macOS", "Xcode", "Apple SDKs"],
            ["iOS app archive / IPA where signing permits", "Xcode project"],
            ["A Mac with Xcode is required for official iOS builds and signing; Apple account and certificates may be required."]),
        new("cross-platform-mobile", "Cross-platform mobile application",
            ["mobile app", "mobile application", "android and ios", "android ios", "cross platform mobile", "flutter", "react native", "maui"],
            "Flutter + Dart (recommended default for a shared Android/iOS codebase)",
            [".NET MAUI + C#", "React Native + TypeScript", "Kotlin Multiplatform"],
            ["Flutter SDK", "Android SDK", "Xcode on macOS for iOS builds"],
            ["Android APK/AAB", "iOS archive/IPA where signing permits", "shared source project"],
            ["Android builds can run on Windows; official iOS builds require macOS and Xcode."]),
        new("web-app", "Website / web application",
            ["website", "web app", "web application", "frontend", "react", "angular", "vue", "nextjs", "next.js"],
            "TypeScript + React (Next.js when routing/server rendering is needed)",
            ["Vue", "Angular", "Svelte", "HTML/CSS/JavaScript"],
            ["Node.js", "npm/pnpm", "selected framework CLI"],
            ["Static site or production web bundle", "source project"],
            ["Hosting, domain, and external services are separate deployment requirements."]),
        new("windows-desktop", "Windows desktop application",
            ["windows app", "windows desktop", "desktop app", "desktop application", "wpf", "winui", "winforms"],
            "C# + .NET (WPF or WinUI selected by UI requirements)",
            ["C++ + Win32/Qt", "Electron + TypeScript", "Python + Qt"],
            [".NET SDK", "Windows SDK", "MSBuild"],
            ["EXE / MSIX / installer", "source project"],
            ["Windows-specific builds and packaging require a compatible Windows build environment."]),
        new("cross-platform-desktop", "Cross-platform desktop application",
            ["cross platform desktop", "mac windows linux app", "desktop for windows mac linux"],
            "Tauri + TypeScript/Rust",
            ["Electron + TypeScript", ".NET MAUI", "Qt + C++"],
            ["Node.js", "Rust toolchain", "platform SDKs"],
            ["Windows, macOS and Linux application packages where built on supported hosts", "source project"],
            ["Native packaging and signing may require a build host for each target operating system."]),
        new("unity-game", "Unity game",
            ["unity", "unity game", "2d game", "3d game", "mobile game"],
            "Unity + C#",
            ["Godot + GDScript/C#", "Unreal Engine"],
            ["Unity Hub", "Unity Editor with target modules"],
            ["Windows build", "Android/iOS build when matching modules and signing are available", "source project"],
            ["Unity Editor licensing and target modules may be required; iOS export still needs Xcode on macOS."]),
        new("unreal-game", "Unreal Engine game",
            ["unreal", "unreal engine", "ue5", "unreal game"],
            "Unreal Engine + C++ / Blueprints",
            ["Unity + C#", "Godot"],
            ["Unreal Engine", "Visual Studio Build Tools for Windows C++ targets"],
            ["Packaged game build for configured target", "source project"],
            ["Large downloads, hardware requirements, engine licensing and platform SDKs apply."]),
        new("backend-api", "Backend service / API",
            ["backend", "api", "rest api", "graphql", "server", "microservice"],
            "ASP.NET Core + C#",
            ["Node.js + TypeScript", "Python + FastAPI", "Java + Spring Boot", "Go"],
            [".NET SDK or selected runtime/toolchain", "container tooling when requested"],
            ["API service", "container image when configured", "source project"],
            ["Deployment needs hosting, secrets, database and network configuration."]),
        new("ai-data", "AI / data application",
            ["artificial intelligence", "machine learning", " ai ", "llm", "chatbot", "data science", "computer vision", "pytorch", "tensorflow"],
            "Python + a task-specific AI framework",
            ["C# + ML.NET", "TypeScript + AI SDK", "Python + PyTorch/TensorFlow"],
            ["Python", "pip/uv", "GPU drivers and CUDA only when needed"],
            ["Runnable application or model pipeline", "source project"],
            ["Model weights, GPU memory, provider API access and model licenses may impose separate requirements."]),
        new("database-system", "Database / data platform",
            ["database", "sql", "postgres", "mysql", "sqlite", "mongodb", "data warehouse"],
            "Database engine + migrations + typed data access layer",
            ["PostgreSQL", "SQL Server", "MySQL", "SQLite", "MongoDB"],
            ["Selected database server/CLI", "migration tool"],
            ["Schema and migration scripts", "seed data when requested", "source project"],
            ["A database server may need separate installation, credentials and backup configuration."])
    ];

    public static string Analyze(string request)
    {
        if (string.IsNullOrWhiteSpace(request) || request.Trim().Length > 4000)
            throw new ArgumentException("Project request must contain between 1 and 4000 characters.");

        var normalized = " " + request.Trim().ToLowerInvariant() + " ";
        var scored = Profiles
            .Select(profile => new
            {
                Profile = profile,
                Score = profile.Keywords.Sum(keyword =>
                {
                    var token = keyword.Trim().ToLowerInvariant();
                    return normalized.Contains(token, StringComparison.Ordinal) ? (token.Length <= 3 ? 2 : 3) : 0;
                })
            })
            .Where(item => item.Score > 0)
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Profile.Name, StringComparer.Ordinal)
            .ToArray();

        if (scored.Length == 0)
            return "Project type: General / not confidently classified\n" +
                   "Recommendation: ask one clarifying question about target platform and desired deliverable.\n" +
                   "No SDK installation, file changes, or commands were performed.";

        var best = scored[0];
        var ambiguous = scored.Length > 1 && scored[1].Score == best.Score;
        var p = best.Profile;
        var lines = new List<string>
        {
            "Project type: " + p.Name,
            "Profile ID: " + p.Id,
            "Recommended starting stack: " + p.DefaultStack,
            "Alternative stacks: " + string.Join("; ", p.Alternatives),
            "Build tools / SDKs: " + string.Join("; ", p.BuildTools),
            "Expected deliverables: " + string.Join("; ", p.Outputs),
            "Platform constraints: " + string.Join(" ", p.Constraints),
            ambiguous ? "Classification confidence: ambiguous; confirm the target before creating files." :
                "Classification confidence: best keyword match; confirm important platform choices before execution.",
            "Safety: analysis only. No tools were installed, no files were changed, and no build commands were run."
        };
        return string.Join(Environment.NewLine, lines);
    }
}
