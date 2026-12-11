using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Application.Benchmarking;

public sealed record BenchmarkRequest
{
    /// <summary>Categories to run. Order does not matter: they always run CPU, GPU, memory, storage.</summary>
    public required IReadOnlyCollection<BenchmarkCategory> Categories { get; init; }

    public BenchmarkMode Mode { get; init; } = BenchmarkMode.Standard;
    public StorageTestOptions Storage { get; init; } = new();
    public GpuTestOptions Gpu { get; init; } = new();

    /// <summary>Worker threads of multi-threaded tests. Null = every logical processor.</summary>
    public int? Threads { get; init; }

    public bool PinThreads { get; init; }

    /// <summary>Samples sensors during the run (reduced set) and stores the trace with the result.</summary>
    public bool CollectTelemetry { get; init; } = true;

    public TimeSpan TelemetryInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Only tests whose id starts with one of these prefixes run (null = all).</summary>
    public IReadOnlyCollection<string>? TestFilter { get; init; }

    public string? Notes { get; init; }

    public static IReadOnlyList<BenchmarkCategory> AllCategories { get; } = [BenchmarkCategory.Cpu, BenchmarkCategory.Gpu, BenchmarkCategory.Memory, BenchmarkCategory.Storage];
}

public enum BenchmarkPhase
{
    Preparing,
    Running,
    Finishing,
    Completed,
}

/// <summary>Progress of a run. <see cref="OverallFraction"/> and <see cref="EstimatedRemaining"/> are based on test estimates corrected by the measured pace.</summary>
public sealed record BenchmarkProgress
{
    public BenchmarkPhase Phase { get; init; }
    public string? Message { get; init; }
    public string? CurrentTestId { get; init; }
    public string? CurrentTestName { get; init; }
    public BenchmarkCategory? CurrentCategory { get; init; }

    /// <summary>1-based index of the current test among the runnable tests.</summary>
    public int TestIndex { get; init; }

    public int TestCount { get; init; }
    public double TestFraction { get; init; }
    public double OverallFraction { get; init; }
    public TimeSpan Elapsed { get; init; }
    public TimeSpan? EstimatedRemaining { get; init; }

    /// <summary>Set when a test has just finished.</summary>
    public TestResult? CompletedTest { get; init; }
}
