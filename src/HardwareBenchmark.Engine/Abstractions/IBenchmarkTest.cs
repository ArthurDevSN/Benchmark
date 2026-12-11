using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Engine.Abstractions;

/// <summary>A runnable measurement. Implementations are UI independent and thread safe to construct.</summary>
public interface IBenchmarkTest
{
    TestDefinition Definition { get; }

    /// <summary>Checks ISA, API, memory and platform requirements. Must be cheap and side-effect free.</summary>
    TestAvailability CheckAvailability(EngineEnvironment environment);

    /// <summary>Rough wall-clock estimate used for progress / ETA (never used for scoring).</summary>
    TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment);

    /// <summary>Runs the test. Preparation is excluded from the measured time. Honors cancellation promptly.</summary>
    Task<TestResult> RunAsync(TestExecutionContext context);
}

/// <summary>Everything a test needs to run.</summary>
public sealed class TestExecutionContext
{
    public required ExecutionProfile Profile { get; init; }
    public required EngineEnvironment Environment { get; init; }

    /// <summary>Worker threads for multi-threaded tests (defaults to the logical processor count).</summary>
    public int ThreadCount { get; init; } = global::System.Environment.ProcessorCount;

    /// <summary>Pin worker threads to logical processors when the OS allows it.</summary>
    public bool PinThreads { get; init; }

    public IProgress<double>? Progress { get; init; }
    public CancellationToken CancellationToken { get; init; }
    public StorageTestOptions Storage { get; init; } = new();

    public GpuTestOptions Gpu { get; init; } = new();

    /// <summary>Receives human readable diagnostics (logged by the host).</summary>
    public Action<string>? Log { get; init; }
}

/// <summary>Storage benchmark configuration. Only files created by the application are ever touched.</summary>
public sealed class StorageTestOptions
{
    /// <summary>Directory where the application creates its own temporary folder. Null = the application's local data folder.</summary>
    public string? TargetDirectory { get; init; }

    /// <summary>Size of the test file. Null = mode default.</summary>
    public long? FileSizeBytes { get; init; }

    /// <summary>Upper bound of bytes written by one storage run. Null = mode default.</summary>
    public long? WriteBudgetBytes { get; init; }

    /// <summary>Bypass the OS page cache when the platform allows it.</summary>
    public bool UseDirectIo { get; init; } = true;
}
