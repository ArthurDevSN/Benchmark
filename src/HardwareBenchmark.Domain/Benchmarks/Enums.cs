namespace HardwareBenchmark.Domain.Benchmarks;

/// <summary>Hardware component evaluated by a test.</summary>
public enum BenchmarkCategory
{
    Cpu,
    Gpu,
    Memory,
    Storage,
}

/// <summary>Benchmark depth. Changes warm-up, iteration count and test duration, never the work definition (except the size of the storage test file).</summary>
public enum BenchmarkMode
{
    Quick,
    Standard,
    Extended,
}

public enum ThreadingMode
{
    SingleThread,
    MultiThread,
}

/// <summary>
/// <see cref="Portable"/>: identical managed code on every architecture (used by the scores).
/// <see cref="Accelerated"/>: ISA- or platform-specific path (AVX2, AVX-512, NEON, AES-NI, OS crypto...),
/// reported separately and only compared between devices that ran the same path.
/// </summary>
public enum WorkloadClass
{
    Portable,
    Accelerated,
}

public enum MetricDirection
{
    HigherIsBetter,
    LowerIsBetter,
}

/// <summary>Outcome of the computational validation of a workload result.</summary>
public enum ValidationStatus
{
    /// <summary>Validation was not executed (for example, the test was skipped).</summary>
    NotRun,

    /// <summary>The result matched a known answer or an independent reference implementation.</summary>
    Passed,

    /// <summary>The result was deterministic across iterations but no independent reference exists.</summary>
    Unverified,

    /// <summary>The computation produced a wrong or non-deterministic result (possible instability).</summary>
    Failed,
}

/// <summary>Score aggregates. The first six are fed directly by tests; <see cref="Cpu"/> and <see cref="Overall"/> are composites.</summary>
public enum ScoreKind
{
    CpuSingleCore,
    CpuMultiCore,
    Gpu,
    GpuCompute,
    Memory,
    Storage,
    Cpu,
    Overall,
}

public enum TestOutcome
{
    Completed,
    Unsupported,
    Skipped,
    Cancelled,
    Failed,
}

public enum RunStatus
{
    Completed,
    Partial,
    Cancelled,
    Failed,
}

public enum RunKind
{
    Benchmark,
    StressTest,
}

public enum GpuQualityPreset
{
    Low,
    Medium,
    High,
    Ultra,
    Extreme,
}

public enum GpuResolution
{
    Hd720,
    FullHd1080,
    Qhd1440,
    Uhd4K,
    Uhd8K,
}

public enum StressTestKind
{
    Cpu,
    Gpu,
    Memory,
    Combined,
}

public static class GpuResolutionExtensions
{
    public static (int Width, int Height) ToSize(this GpuResolution resolution) => resolution switch
    {
        GpuResolution.Hd720 => (1280, 720),
        GpuResolution.FullHd1080 => (1920, 1080),
        GpuResolution.Qhd1440 => (2560, 1440),
        GpuResolution.Uhd4K => (3840, 2160),
        GpuResolution.Uhd8K => (7680, 4320),
        _ => throw new ArgumentOutOfRangeException(nameof(resolution), resolution, null),
    };

    public static string ToLabel(this GpuResolution resolution) => resolution switch
    {
        GpuResolution.Hd720 => "720p",
        GpuResolution.FullHd1080 => "1080p",
        GpuResolution.Qhd1440 => "1440p",
        GpuResolution.Uhd4K => "4K",
        GpuResolution.Uhd8K => "8K",
        _ => resolution.ToString(),
    };

    public static bool TryParse(string text, out GpuResolution resolution)
    {
        foreach (var value in Enum.GetValues<GpuResolution>())
        {
            if (string.Equals(value.ToLabel(), text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                resolution = value;
                return true;
            }
        }

        resolution = GpuResolution.FullHd1080;
        return false;
    }
}
