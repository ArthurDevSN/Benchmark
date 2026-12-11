using System.Globalization;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Engine.Memory;

/// <summary>
/// Safe memory sizing. Memory tests never allocate more than <see cref="BudgetBytes"/>:
/// the smaller of a platform cap (2 GiB desktop, 512 MiB mobile) and 25 % of the available physical memory
/// (12.5 % of the total when the available amount is unknown). This keeps the process far from out-of-memory
/// conditions, the Linux OOM killer, the Android low memory killer and iOS jetsam limits.
/// </summary>
public sealed record MemoryPlan
{
    public const long DesktopCapBytes = 2L << 30;
    public const long MobileCapBytes = 512L << 20;

    /// <summary>Minimum working set of the DRAM tests, used when the cache size is unknown or small.</summary>
    public const long MinimumDramWorkingSetBytes = 256L << 20;

    /// <summary>Below this budget the memory tests do not run.</summary>
    public const long MinimumBudgetBytes = 64L << 20;

    /// <summary>The DRAM working set targets this multiple of the last-level cache.</summary>
    public const int CacheMultiple = 4;

    public required long BudgetBytes { get; init; }

    /// <summary>Working set of bandwidth, latency and random access tests.</summary>
    public required long DramWorkingSetBytes { get; init; }

    public required long SweepMaxBytes { get; init; }

    public long? LastLevelCacheBytes { get; init; }

    public bool IsSufficient => BudgetBytes >= MinimumBudgetBytes;

    /// <summary>Set when the working set cannot be made large enough to exceed the caches comfortably.</summary>
    public string? CacheWarning { get; init; }

    public string BudgetSource { get; init; } = string.Empty;

    public static MemoryPlan Create(EngineEnvironment environment, ExecutionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(profile);

        var cap = environment.IsMobile ? MobileCapBytes : DesktopCapBytes;
        long budget;
        string source;
        if (environment.AvailableMemoryBytes is { } available && available > 0)
        {
            budget = Math.Min(cap, available / 4);
            source = "25 % of available memory";
        }
        else if (environment.TotalMemoryBytes > 0)
        {
            budget = Math.Min(cap, environment.TotalMemoryBytes / 8);
            source = "12.5 % of total memory (available memory unknown)";
        }
        else
        {
            budget = Math.Min(cap, MinimumDramWorkingSetBytes);
            source = "fallback (memory size unknown)";
        }

        if (budget == cap)
        {
            source = environment.IsMobile ? "mobile cap" : "desktop cap";
        }

        budget = RoundDown(budget, 4L << 20);

        var llc = environment.Caches.LastLevelBytes;
        var target = Math.Max(MinimumDramWorkingSetBytes, (llc ?? 0) * CacheMultiple);
        var workingSet = RoundDown(Math.Min(budget, target), 4L << 20);

        string? warning = null;
        if (llc is null)
        {
            warning = "Cache sizes are unknown; the DRAM working set uses the 256 MiB default.";
        }
        else if (workingSet < llc.Value * 2)
        {
            warning = string.Create(CultureInfo.InvariantCulture,
                $"The memory budget ({workingSet >> 20} MiB) is less than twice the last-level cache ({llc.Value >> 20} MiB): results may include cache hits.");
        }

        return new MemoryPlan
        {
            BudgetBytes = budget,
            DramWorkingSetBytes = workingSet,
            SweepMaxBytes = Math.Min(profile.MemorySweepMaxBytes, budget),
            LastLevelCacheBytes = llc,
            CacheWarning = warning,
            BudgetSource = source,
        };
    }

    public string InsufficientReason => string.Create(CultureInfo.InvariantCulture,
        $"Not enough free memory to run memory tests safely (budget {BudgetBytes >> 20} MiB, minimum {MinimumBudgetBytes >> 20} MiB).");

    internal static long RoundDown(long value, long multiple) => value / multiple * multiple;
}
