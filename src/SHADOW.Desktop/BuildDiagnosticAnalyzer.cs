using System.IO;
using System.Text.RegularExpressions;

namespace SHADOW.Desktop;

internal static class BuildDiagnosticAnalyzer
{
    private static readonly Regex LocatedDiagnostic = new(
        @"^(?<file>.+?)\((?<line>\d+),(?<column>\d+)\):\s*(?<severity>error|warning)\s+(?<code>[A-Z]+\d+):\s*(?<message>.+?)(?:\s+\[.*\])?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex MsvcDiagnostic = new(
        @"^(?<file>.+?)\((?<line>\d+)\):\s*(?<severity>fatal error|error|warning)\s+(?<code>[A-Z]+\d+):\s*(?<message>.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex GeneralDiagnostic = new(
        @"^(?<severity>error|warning)\s+(?<code>(?:CS|MSB|NU|NETSDK)\d+):\s*(?<message>.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex ColonDiagnostic = new(
        @"^(?<file>.+?):(?<line>\d+):(?<column>\d+):\s*(?<severity>error|warning)(?:\[(?<code>[A-Za-z][A-Za-z0-9_-]*)\])?:\s*(?<message>.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex RustDiagnostic = new(
        @"^(?<severity>error|warning)(?:\[(?<code>E\d{4})\])?:\s*(?<message>.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex RustSourceLocation = new(
        @"^\s*-->\s*(?<file>.+?):(?<line>\d+):(?<column>\d+)\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public static string Analyze(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
            throw new ArgumentException("Build output is required.");
        if (output.Length > 12000)
            throw new ArgumentException("Build output exceeds the 12 KB analysis limit.");

        var diagnostics = LocatedDiagnostic.Matches(output).Cast<Match>().ToList();
        if (diagnostics.Count == 0) diagnostics = MsvcDiagnostic.Matches(output).Cast<Match>().ToList();
        if (diagnostics.Count == 0) diagnostics = ColonDiagnostic.Matches(output).Cast<Match>().ToList();
        if (diagnostics.Count == 0) diagnostics = GeneralDiagnostic.Matches(output).Cast<Match>().ToList();
        if (diagnostics.Count == 0) diagnostics = RustDiagnostic.Matches(output).Cast<Match>().ToList();

        if (diagnostics.Count == 0)
            return "No structured compiler diagnostic was recognized. Supported formats include .NET/MSBuild, MSVC file(line), TypeScript-style file(line,column), GCC/Clang/Dart file:line:column, and Rust error codes. Share the first error and its surrounding lines (up to 12 KB). This analyzer does not infer a fix from an unstructured log.";

        var errors = diagnostics.Count(x => x.Groups["severity"].Value.Equals("error", StringComparison.OrdinalIgnoreCase) ||
            x.Groups["severity"].Value.Equals("fatal error", StringComparison.OrdinalIgnoreCase));
        var warnings = diagnostics.Count - errors;
        var report = new List<string> { $"Recognized diagnostics: {diagnostics.Count} (errors: {errors}, warnings: {warnings})." };

        var rustLocations = RustSourceLocation.Matches(output).Cast<Match>().ToList();
        var rustLocationIndex = 0;
        foreach (var item in diagnostics.Take(30))
        {
            var code = item.Groups["code"].Success ? item.Groups["code"].Value.ToUpperInvariant() : "GENERAL";
            string location;
            if (item.Groups["file"].Success)
            {
                location = item.Groups["column"].Success
                    ? $"{item.Groups["file"].Value}({item.Groups["line"].Value},{item.Groups["column"].Value})"
                    : $"{item.Groups["file"].Value}({item.Groups["line"].Value})";
            }
            else if (code.StartsWith("E", StringComparison.Ordinal) && rustLocationIndex < rustLocations.Count)
            {
                var rustLocation = rustLocations[rustLocationIndex++];
                location = $"{rustLocation.Groups["file"].Value}({rustLocation.Groups["line"].Value},{rustLocation.Groups["column"].Value})";
            }
            else
            {
                location = "Location not included in output";
            }

            report.Add($"- {item.Groups["severity"].Value.ToUpperInvariant()} {code} at {location}: {item.Groups["message"].Value.Trim()}");
            var advice = GetAdvice(code);
            if (advice is not null) report.Add($"  Suggested investigation: {advice}");
        }

        if (diagnostics.Count > 30) report.Add($"- {diagnostics.Count - 30} additional diagnostics omitted from this bounded report.");
        report.Add("This is diagnosis only: no source files were changed and no commands were run. Review the proposed cause before using apply_workspace_edit.");
        return string.Join(Environment.NewLine, report);
    }

    public static string AnalyzeWithWorkspace(string output, string workspace)
    {
        var report = Analyze(output);
        var root = AgentWorkspaceService.ResolveRoot(workspace);
        var matches = LocatedDiagnostic.Matches(output).Cast<Match>()
            .Concat(MsvcDiagnostic.Matches(output).Cast<Match>())
            .Concat(ColonDiagnostic.Matches(output).Cast<Match>())
            .Concat(RustSourceLocation.Matches(output).Cast<Match>())
            .Take(10)
            .ToList();
        if (matches.Count == 0)
            return report + Environment.NewLine + "No workspace source location in a supported MSVC file(line), file(line,column), or file:line:column format was available to inspect.";

        var snippets = new List<string>();
        foreach (Match item in matches)
        {
            var reportedPath = item.Groups["file"].Value.Trim();
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(Path.IsPathFullyQualified(reportedPath) ? reportedPath : Path.Combine(root, reportedPath));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                snippets.Add($"Source context skipped for invalid path: {reportedPath}");
                continue;
            }

            var relative = Path.GetRelativePath(root, fullPath);
            if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative))
            {
                snippets.Add($"Source context skipped because diagnostic path is outside the selected workspace: {reportedPath}");
                continue;
            }

            var extension = Path.GetExtension(fullPath);
            if (!new[] { ".cs", ".xaml", ".xml", ".csproj", ".props", ".targets", ".json", ".ts", ".tsx", ".js", ".jsx", ".py", ".java", ".kt", ".swift", ".dart", ".c", ".cc", ".cpp", ".h", ".hh", ".hpp", ".go", ".rs" }
                .Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                snippets.Add($"Source context skipped for unsupported file type: {relative}");
                continue;
            }

            if (!File.Exists(fullPath))
            {
                snippets.Add($"Source file not found in workspace: {relative}");
                continue;
            }

            var current = root;
            var safe = true;
            foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                if (!File.Exists(current) && !Directory.Exists(current)) continue;
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0) continue;
                safe = false;
                break;
            }
            if (!safe)
            {
                snippets.Add($"Source context skipped because a symbolic link or junction was encountered: {relative}");
                continue;
            }

            var info = new FileInfo(fullPath);
            if (info.Length > 64 * 1024)
            {
                snippets.Add($"Source context skipped because the file exceeds 64 KB: {relative}");
                continue;
            }

            var lines = File.ReadAllLines(fullPath);
            if (!int.TryParse(item.Groups["line"].Value, out var lineNumber) || lineNumber < 1 || lineNumber > lines.Length)
            {
                snippets.Add($"Source context skipped because line {item.Groups["line"].Value} is outside the current file: {relative}");
                continue;
            }

            var first = Math.Max(1, lineNumber - 3);
            var last = Math.Min(lines.Length, lineNumber + 3);
            var excerpt = Enumerable.Range(first, last - first + 1).Select(number => $"{number}: {lines[number - 1]}");
            snippets.Add($"Source context from {relative}, lines {first}-{last}:{Environment.NewLine}{string.Join(Environment.NewLine, excerpt)}");
        }

        return report + Environment.NewLine + Environment.NewLine +
            "Bounded workspace source inspection (up to 10 diagnostics, 7 lines each):" +
            Environment.NewLine + string.Join(Environment.NewLine + Environment.NewLine, snippets) +
            Environment.NewLine + "Source inspection only: no files were changed. Review context before proposing an edit.";
    }

    private static string? GetAdvice(string code)
    {
        if (code.StartsWith("C", StringComparison.Ordinal) && code.Length == 5 && char.IsDigit(code[1]))
            return code switch
            {
                "C2065" => "Check whether the identifier is declared, spelled correctly, visible in the current scope, and included through the correct header.",
                "C2143" or "C2059" => "Inspect the token immediately before the reported location; check missing semicolons, braces, parentheses, and macro expansion.",
                "C2440" or "C2679" => "Review the source and destination types; verify conversions, constructors, overloads, and explicit casts rather than forcing a cast blindly.",
                "C2664" or "C2784" => "Check the function argument types, overload candidates, template deduction, const/reference qualifiers, and required headers.",
                "C1083" => "Check the include or source path, file spelling, project include directories, and whether the file exists in the selected build configuration.",
                _ => "Inspect the MSVC diagnostic and nearby C/C++ declarations; confirm the type or scope mismatch before editing."
            };
        if (code.StartsWith("CS", StringComparison.Ordinal))
            return code switch
            {
                "CS0103" => "Check spelling, scope, imports, and whether the referenced member exists.",
                "CS0246" => "Check the namespace, project reference, package reference, and target framework.",
                "CS1002" or "CS1513" or "CS1022" => "Inspect nearby braces, parentheses, semicolons, and syntax around the reported line.",
                "CS1061" => "Check the receiver type and whether the expected member or extension-method namespace is available.",
                "CS8618" or "CS8600" or "CS8602" => "Review nullable-flow assumptions and initialize or validate values before use.",
                _ => "Inspect the reported source line and nearby compiler context; do not change code based on the code alone."
            };
        if (code.StartsWith("TS", StringComparison.Ordinal))
            return "Check the TypeScript type declaration, imports, tsconfig options, and the exact reported expression.";
        if (code.StartsWith("E", StringComparison.Ordinal) && code.Length == 5)
            return "Review the Rust compiler's expected-versus-found type details and the source span printed below the diagnostic.";
        if (code.StartsWith("MSB", StringComparison.Ordinal))
            return "Inspect the MSBuild target, project configuration, imported props/targets, and referenced file paths.";
        if (code.StartsWith("NU", StringComparison.Ordinal))
            return "Check package ID/version, NuGet sources, network access, and target-framework compatibility.";
        if (code.StartsWith("NETSDK", StringComparison.Ordinal))
            return "Check the installed .NET SDK, target framework, and global.json SDK pin.";
        return "Inspect the reported source location and surrounding compiler output; confirm the root cause before editing.";
    }
}
