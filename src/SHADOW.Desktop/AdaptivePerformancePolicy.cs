namespace SHADOW.Desktop;

internal enum PerformanceTier
{
    LowResource,
    Balanced,
    HighPerformance
}

internal sealed record AdaptivePerformanceProfile(
    PerformanceTier Tier,
    long DetectedMemoryBytes,
    int LogicalProcessorCount,
    TimeSpan MetricsRefreshInterval,
    bool EnableAmbientAnimations,
    string DisplayName,
    string Description);

internal static class AdaptivePerformancePolicy
{
    private const long GiB = 1024L * 1024 * 1024;

    public static AdaptivePerformanceProfile Create(long totalPhysicalMemoryBytes, int logicalProcessorCount)
    {
        if (totalPhysicalMemoryBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(totalPhysicalMemoryBytes));
        if (logicalProcessorCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(logicalProcessorCount));

        var lowResource = totalPhysicalMemoryBytes < 6 * GiB || logicalProcessorCount <= 2;
        var balanced = !lowResource && (totalPhysicalMemoryBytes < 12 * GiB || logicalProcessorCount <= 4);

        if (lowResource)
        {
            return new AdaptivePerformanceProfile(
                PerformanceTier.LowResource,
                totalPhysicalMemoryBytes,
                logicalProcessorCount,
                TimeSpan.FromSeconds(5),
                false,
                "Efficiency mode",
                "Reduced background animation and monitoring to keep SHADOW responsive on entry-level PCs.");
        }

        if (balanced)
        {
            return new AdaptivePerformanceProfile(
                PerformanceTier.Balanced,
                totalPhysicalMemoryBytes,
                logicalProcessorCount,
                TimeSpan.FromSeconds(3),
                true,
                "Balanced mode",
                "SHADOW balances visual effects and background monitoring for everyday PCs.");
        }

        return new AdaptivePerformanceProfile(
            PerformanceTier.HighPerformance,
            totalPhysicalMemoryBytes,
            logicalProcessorCount,
            TimeSpan.FromSeconds(2),
            true,
            "Full experience",
            "SHADOW enables its normal visual effects and system monitoring.");
    }
}
