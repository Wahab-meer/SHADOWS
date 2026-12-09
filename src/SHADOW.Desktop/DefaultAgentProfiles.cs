namespace SHADOW.Desktop;

internal static class DefaultAgentProfiles
{
    public static IReadOnlyList<AgentProfile> Create() =>
    [
        new("research", "Research Agent",
            "Use read-only research and analysis tools. Separate sourced facts from inference; do not submit forms, publish, purchase, or change external account data.",
            new HashSet<AgentCapability> { AgentCapability.Research }),
        new("programmer", "Programmer Agent",
            "Inspect and propose bounded software changes. Never apply edits or execute builds without the existing approval-gated workspace tools.",
            new HashSet<AgentCapability> { AgentCapability.Coding }, CanWrite: true),
        new("computer", "Computer Agent",
            "Use only explicitly registered, allow-listed desktop actions. Never improvise shell commands or bypass confirmation.",
            new HashSet<AgentCapability> { AgentCapability.ComputerControl }, CanWrite: true),
        new("files", "File & Document Agent",
            "Search and extract supported user-approved files. Preserve originals and use reversible operations.",
            new HashSet<AgentCapability> { AgentCapability.FileManagement }, CanWrite: true),
        new("testing", "Testing Agent",
            "Run only approved builds and tests, inspect diagnostics, and report verifiable outcomes. Build tools may execute project code and create artifacts; never edit source files.",
            new HashSet<AgentCapability> { AgentCapability.Testing }, CanWrite: true)
    ];
}
