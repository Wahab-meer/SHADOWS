using System.Text.RegularExpressions;

namespace SHADOW.Desktop;

internal static class BuildDiagnosticAnalyzer
{
    private static readonly Regex LocatedDiagnostic = new(
        @"^(?<file>.+?)\((?<line>\d+),(?<column>\d+)\):\s*(?<severity>error|warning)\s+(?<code>[A-Z]+\d+):\s*(?<message>.+?)(?:\s+\[.*\])?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex GeneralDiagnostic = new(
        @"^(?<severity>error|warning)\s+(?<code>(?:CS|MSB|NU|NETSDK)\d+):\s*(?<message>.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    public static string Analyze(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
            throw new ArgumentException("Build output is required.");
        if (output.Length > 12000)
            throw new ArgumentException("Build output exceeds the 12 KB analysis limit.");

        var matches = LocatedDiagnostic.Matches(output);
        var diagnostics = matches.Cast<Match>().ToList();
        if (diagnostics.Count == 0)
            diagnostics = GeneralDiagnostic.Matches(output).Cast<Match>().ToList();

        if (diagnostics.Count == 0)
            return "No structured .NET/MSBuild diagnostic was recognized. Share the complete error section (up to 12 KB), including the first error and its surrounding lines. This analyzer does not infer a fix from an unstructured log.";

        var errors = diagnostics.Count(x => x.Groups["severity"].Value.Equals("error", StringComparison.OrdinalIgnoreCase));
        var warnings = diagnostics.Count - errors;
        var report = new List<string>
        {
            $"Recognized diagnostics: {diagnostics.Count} (errors: {errors}, warnings: {warnings})."
        };

        foreach (var item in diagnostics.Take(30))
        {
            var code = item.Groups["code"].Value.ToUpperInvariant();
            var location = item.Groups["file"].Success
                ? $"{item.Groups["file"].Value}({item.Groups["line"].Value},{item.Groups["column"].Value})"
                : "Location not included in output";
            report.Add($"- {item.Groups["severity"].Value.ToUpperInvariant()} {code} at {location}: {item.Groups["message"].Value.Trim()}");
            var advice = GetAdvice(code);
            if (advice is not null)
                report.Add($"  Suggested investigation: {advice}");
        }

        if (diagnostics.Count > 30)
            report.Add($"- {diagnostics.Count - 30} additional diagnostics omitted from this bounded report.");
        report.Add("This is diagnosis only: no source files were changed and no commands were run. Review the proposed cause before using apply_workspace_edit.");
        return string.Join(Environment.NewLine, report);
    }

    private static string? GetAdvice(string code)
    {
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
        if (code.StartsWith("MSB", StringComparison.Ordinal))
            return "Inspect the MSBuild target, project configuration, imported props/targets, and referenced file paths.";
        if (code.StartsWith("NU", StringComparison.Ordinal))
            return "Check package ID/version, NuGet sources, network access, and target-framework compatibility.";
        if (code.StartsWith("NETSDK", StringComparison.Ordinal))
            return "Check the installed .NET SDK, target framework, and global.json SDK pin.";
        return null;
    }
}
