using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Statistics;

namespace HardwareBenchmark.Domain.Results;

/// <summary>Result of one measurement (one <see cref="TestDefinition"/> executed once, with several iterations).</summary>
public sealed class TestResult
{
    public required string TestId { get; init; }
    public required int TestVersion { get; init; }
    public required BenchmarkCategory Category { get; init; }
    public required string Name { get; init; }
    public required string Unit { get; init; }
    public MetricDirection Direction { get; init; }
    public WorkloadClass Class { get; init; }
    public ThreadingMode Threading { get; init; }
    public ScoreKind? ScoreKind { get; init; }
    public string? Variant { get; init; }

    public TestOutcome Outcome { get; init; } = TestOutcome.Completed;

    /// <summary>Reason for <see cref="TestOutcome.Unsupported"/>, <see cref="TestOutcome.Skipped"/> or <see cref="TestOutcome.Failed"/>.</summary>
    public string? OutcomeMessage { get; init; }

    /// <summary>Number of worker threads that executed the workload.</summary>
    public int Threads { get; init; } = 1;

    /// <summary>Per-iteration values of the primary metric (raw data).</summary>
    public IReadOnlyList<double> Samples { get; init; } = [];

    public SampleStatistics Statistics { get; init; } = SampleStatistics.Empty;

    public ValidationStatus Validation { get; init; } = ValidationStatus.NotRun;
    public string? ValidationMessage { get; init; }

    /// <summary>Per-test score assigned by the scoring model (null when not scorable).</summary>
    public double? Score { get; set; }

    /// <summary>Parameters that define the workload. They are part of the comparability key.</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    /// <summary>Recorded execution details that do not change the work definition (buffer sizes chosen adaptively, repetitions...).</summary>
    public IReadOnlyDictionary<string, string> Info { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<SecondaryMetric> SecondaryMetrics { get; init; } = [];

    public IReadOnlyList<DataSeries> Series { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Wall-clock duration of the whole test including preparation and warm-up.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Primary value used for scoring: the median of the iteration values.</summary>
    public double Value => Statistics.Median;

    public string VersionedId => $"{TestId}@{TestVersion}";

    public bool IsScorable =>
        Outcome == TestOutcome.Completed
        && ScoreKind is not null
        && Class == WorkloadClass.Portable
        && Validation is ValidationStatus.Passed or ValidationStatus.Unverified
        && Statistics.Count > 0
        && Value > 0;

    public static TestResult NotExecuted(TestDefinition definition, TestOutcome outcome, string? message) => new()
    {
        TestId = definition.Id,
        TestVersion = definition.Version,
        Category = definition.Category,
        Name = definition.Name,
        Unit = definition.Unit,
        Direction = definition.Direction,
        Class = definition.Class,
        Threading = definition.Threading,
        ScoreKind = definition.ScoreKind,
        Variant = definition.Variant,
        Outcome = outcome,
        OutcomeMessage = message,
    };
}

/// <summary>Additional metric reported by a test (IOPS, latency percentiles, 1 % low FPS...).</summary>
public sealed record SecondaryMetric(string Key, string Name, double Value, string Unit, MetricDirection Direction = MetricDirection.HigherIsBetter);

/// <summary>Curve produced by a test (latency vs. buffer size, scaling vs. threads, frame times...).</summary>
public sealed record DataSeries
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string XUnit { get; init; }
    public required string YUnit { get; init; }
    public required IReadOnlyList<DataPoint> Points { get; init; }
}

public readonly record struct DataPoint(double X, double Y);
