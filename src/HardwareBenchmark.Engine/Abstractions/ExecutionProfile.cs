using HardwareBenchmark.Domain.Benchmarks;

namespace HardwareBenchmark.Engine.Abstractions;

/// <summary>
/// Measurement settings of a benchmark mode. Modes change how long and how often the fixed work is measured,
/// never the work itself (problem sizes are part of each test's version). The one exception is the size of the
/// storage test file, which is recorded in the parameters of every storage result (<c>fileSizeMiB</c>).
/// </summary>
public sealed record ExecutionProfile
{
    public required BenchmarkMode Mode { get; init; }

    /// <summary>Minimum warm-up time (JIT tiering, caches, CPU frequency ramp-up).</summary>
    public required TimeSpan WarmUp { get; init; }

    /// <summary>Target duration of one measured iteration; repetitions are calibrated to reach it.</summary>
    public required TimeSpan TargetIterationTime { get; init; }

    public required int Iterations { get; init; }

    /// <summary>Maximum coefficient of variation accepted before a result is flagged as inconsistent.</summary>
    public double MaxCoefficientOfVariation { get; init; } = 0.05;

    public required TimeSpan GpuWarmUp { get; init; }
    public required TimeSpan GpuTestDuration { get; init; }

    public required long StorageFileSizeBytes { get; init; }
    public required long StorageWriteBudgetBytes { get; init; }
    public required TimeSpan StorageRandomIterationTime { get; init; }
    public required int StorageIterations { get; init; }

    /// <summary>Largest buffer used by the memory latency / cache sweeps.</summary>
    public required long MemorySweepMaxBytes { get; init; }

    /// <summary>Extended-only analyses (thread scaling sweep, block size sweep...).</summary>
    public bool IncludeDeepAnalysis { get; init; }

    public static ExecutionProfile For(BenchmarkMode mode) => mode switch
    {
        BenchmarkMode.Quick => Quick,
        BenchmarkMode.Standard => Standard,
        BenchmarkMode.Extended => Extended,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static ExecutionProfile Quick { get; } = new()
    {
        Mode = BenchmarkMode.Quick,
        WarmUp = TimeSpan.FromMilliseconds(250),
        TargetIterationTime = TimeSpan.FromMilliseconds(200),
        Iterations = 3,
        MaxCoefficientOfVariation = 0.08,
        GpuWarmUp = TimeSpan.FromSeconds(1),
        GpuTestDuration = TimeSpan.FromSeconds(4),
        StorageFileSizeBytes = 128L << 20,
        StorageWriteBudgetBytes = 2L << 30,
        StorageRandomIterationTime = TimeSpan.FromMilliseconds(750),
        StorageIterations = 3,
        MemorySweepMaxBytes = 64L << 20,
    };

    public static ExecutionProfile Standard { get; } = new()
    {
        Mode = BenchmarkMode.Standard,
        WarmUp = TimeSpan.FromSeconds(1),
        TargetIterationTime = TimeSpan.FromMilliseconds(500),
        Iterations = 5,
        MaxCoefficientOfVariation = 0.05,
        GpuWarmUp = TimeSpan.FromSeconds(2),
        GpuTestDuration = TimeSpan.FromSeconds(12),
        StorageFileSizeBytes = 512L << 20,
        StorageWriteBudgetBytes = 6L << 30,
        StorageRandomIterationTime = TimeSpan.FromSeconds(2),
        StorageIterations = 5,
        MemorySweepMaxBytes = 256L << 20,
    };

    public static ExecutionProfile Extended { get; } = new()
    {
        Mode = BenchmarkMode.Extended,
        WarmUp = TimeSpan.FromSeconds(2),
        TargetIterationTime = TimeSpan.FromSeconds(1),
        Iterations = 10,
        MaxCoefficientOfVariation = 0.05,
        GpuWarmUp = TimeSpan.FromSeconds(3),
        GpuTestDuration = TimeSpan.FromSeconds(45),
        StorageFileSizeBytes = 1L << 30,
        StorageWriteBudgetBytes = 16L << 30,
        StorageRandomIterationTime = TimeSpan.FromSeconds(4),
        StorageIterations = 8,
        MemorySweepMaxBytes = 1L << 30,
        IncludeDeepAnalysis = true,
    };
}
