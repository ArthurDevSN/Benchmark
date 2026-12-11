namespace HardwareBenchmark.Domain.Benchmarks;

/// <summary>
/// Immutable description of one measurement. The pair (<see cref="Id"/>, <see cref="Version"/>) identifies the
/// exact work definition: whenever the algorithm, the input data or the problem size changes, the version is bumped
/// and results of different versions are never treated as directly comparable.
/// </summary>
public sealed record TestDefinition
{
    public required string Id { get; init; }
    public required int Version { get; init; }
    public required BenchmarkCategory Category { get; init; }

    /// <summary>English display name. The UI localizes through <see cref="Id"/>.</summary>
    public required string Name { get; init; }

    /// <summary>Unit of the primary metric (for example "MB/s", "ns", "FPS").</summary>
    public required string Unit { get; init; }

    public MetricDirection Direction { get; init; } = MetricDirection.HigherIsBetter;
    public WorkloadClass Class { get; init; } = WorkloadClass.Portable;
    public ThreadingMode Threading { get; init; } = ThreadingMode.SingleThread;

    /// <summary>Score aggregate fed by this test, or <c>null</c> when the test is informational only.</summary>
    public ScoreKind? ScoreKind { get; init; }

    /// <summary>Short description of what is measured (English).</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>Instruction set or platform path, for <see cref="WorkloadClass.Accelerated"/> tests (for example "AVX2").</summary>
    public string? Variant { get; init; }

    public string VersionedId => $"{Id}@{Version}";
}

/// <summary>Whether a test can run on the current device, with a human readable reason when it cannot.</summary>
public readonly record struct TestAvailability(bool IsSupported, string? Reason)
{
    public static TestAvailability Supported { get; } = new(true, null);

    public static TestAvailability Unsupported(string reason) => new(false, reason);
}
