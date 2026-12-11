using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;

namespace HardwareBenchmark.Domain.Results;

/// <summary>A complete execution (benchmark suite or stress test) on one device.</summary>
public sealed class BenchmarkRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public RunKind Kind { get; init; } = RunKind.Benchmark;
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; set; }
    public BenchmarkMode Mode { get; init; }

    /// <summary>Categories requested by the user (the suite plan).</summary>
    public IReadOnlyList<BenchmarkCategory> Categories { get; init; } = [];

    public string SuiteVersion { get; init; } = string.Empty;
    public string ScoringModelVersion { get; init; } = string.Empty;
    public string AppVersion { get; init; } = string.Empty;
    public RunStatus Status { get; set; } = RunStatus.Completed;
    public string? StatusMessage { get; set; }

    public DeviceIdentity Device { get; init; } = new();
    public HardwareSnapshot Hardware { get; init; } = new();
    public ExecutionConditions Conditions { get; init; } = new();

    public List<TestResult> Tests { get; init; } = [];
    public List<CategoryScore> Scores { get; init; } = [];

    public TelemetryTrace? Telemetry { get; set; }
    public StressTestOutcome? Stress { get; set; }

    /// <summary>SHA-256 of the canonical JSON representation (excluding this field). Detects accidental modification.</summary>
    public string? IntegrityHash { get; set; }

    public bool IsImported { get; set; }
    public string? ImportSource { get; set; }
    public string? Notes { get; set; }

    public TimeSpan Duration => FinishedAt > StartedAt ? FinishedAt - StartedAt : TimeSpan.Zero;

    public CategoryScore? GetScore(ScoreKind kind) => Scores.FirstOrDefault(s => s.Kind == kind);
}

/// <summary>Stable, privacy preserving device identity (hash of hardware identifiers, never the raw identifiers).</summary>
public sealed class DeviceIdentity
{
    public string Fingerprint { get; init; } = string.Empty;

    /// <summary>User editable friendly name. Defaults to manufacturer/model or CPU model, never to the host name.</summary>
    public string Name { get; init; } = string.Empty;

    public string Platform { get; init; } = string.Empty;
    public string Architecture { get; init; } = string.Empty;
}

/// <summary>Aggregated score of a <see cref="ScoreKind"/>.</summary>
public sealed record CategoryScore
{
    public required ScoreKind Kind { get; init; }
    public required double Value { get; init; }
    public required string ModelVersion { get; init; }

    /// <summary>True when some expected component was missing (unsupported, failed or invalid).</summary>
    public bool IsPartial { get; init; }

    public int ComponentsIncluded { get; init; }
    public int ComponentsExpected { get; init; }

    /// <summary>Two scores are directly comparable only when their keys are equal.</summary>
    public required string ComparabilityKey { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>Conditions under which a run was executed. Stored with every result for reproducibility.</summary>
public sealed class ExecutionConditions
{
    public string RuntimeVersion { get; init; } = string.Empty;
    public string RuntimeIdentifier { get; init; } = string.Empty;
    public string ProcessArchitecture { get; init; } = string.Empty;

    /// <summary>"JIT (tiered, PGO)", "JIT (non-tiered)" or "Native AOT".</summary>
    public string CodeGeneration { get; init; } = string.Empty;

    public string GarbageCollector { get; init; } = string.Empty;
    public bool IsOptimizedBuild { get; init; }
    public bool DebuggerAttached { get; init; }
    public bool HighResolutionTimer { get; init; }
    public long TimerFrequencyHz { get; init; }
    public int LogicalProcessors { get; init; }
    public bool ThreadAffinity { get; init; }
    public PowerInfo PowerAtStart { get; init; } = new();
    public PowerInfo? PowerAtEnd { get; set; }
    public double? CpuTemperatureAtStartC { get; init; }
    public double? CpuTemperatureAtEndC { get; set; }

    /// <summary>System-wide CPU load measured right before the run (0..100), when the platform exposes it.</summary>
    public double? BackgroundCpuLoadPercent { get; init; }

    public double? MonitoringIntervalMs { get; init; }

    /// <summary>Device that held the storage test files (storage runs only).</summary>
    public StorageDeviceInfo? StorageTarget { get; set; }

    public List<string> Warnings { get; init; } = [];
}

/// <summary>Sensor values sampled while a run was executing.</summary>
public sealed class TelemetryTrace
{
    public double IntervalMs { get; init; }
    public List<TelemetryChannel> Channels { get; init; } = [];
}

public sealed class TelemetryChannel
{
    public required string SensorId { get; init; }
    public required string Name { get; init; }
    public required string Unit { get; init; }
    public List<DataPoint> Points { get; init; } = [];
}

public enum StressVerdict
{
    Stable,
    PerformanceDegradation,
    ThermalThrottling,
    ErrorsDetected,
    AbortedBySafety,
    Cancelled,
}

public sealed class StressTestOutcome
{
    public StressTestKind Kind { get; init; }
    public TimeSpan RequestedDuration { get; init; }
    public TimeSpan ActualDuration { get; set; }
    public StressVerdict Verdict { get; set; }
    public string? AbortReason { get; set; }

    /// <summary>Share of the logical processors loaded by the CPU workload (100 = all).</summary>
    public double IntensityPercent { get; init; } = 100;

    /// <summary>Loads that ran in parallel (one for CPU, memory and GPU tests; several for the combined test).</summary>
    public List<StressWorkloadOutcome> Workloads { get; init; } = [];

    public long ComputationErrors { get; set; }
    public long MemoryErrors { get; set; }
    public long GpuFrameMismatches { get; set; }

    public bool ThrottlingDetected { get; set; }

    /// <summary>Observations that justify the verdict (sensor readings, counters, throughput changes).</summary>
    public List<string> Evidence { get; init; } = [];

    public double? MaxTemperatureC { get; set; }
    public double? MaxGpuTemperatureC { get; set; }
    public double? MinFrequencyMHz { get; set; }
    public double? MaxFrequencyMHz { get; set; }

    /// <summary>Safety limits that applied to this run (temperature, duration, battery...).</summary>
    public List<string> SafetyLimits { get; init; } = [];
}

/// <summary>Throughput and error record of one stress workload.</summary>
public sealed class StressWorkloadOutcome
{
    public required string Component { get; init; }
    public required string Name { get; init; }
    public required string Unit { get; init; }
    public int Threads { get; init; }
    public string ErrorDescription { get; init; } = string.Empty;
    public long Errors { get; set; }

    /// <summary>Median throughput of the first measurement window (after the ramp-up).</summary>
    public double InitialThroughput { get; set; }

    /// <summary>Median throughput of the last measurement window.</summary>
    public double FinalThroughput { get; set; }

    /// <summary>Final / initial throughput × 100.</summary>
    public double RetentionPercent { get; set; }

    public double AverageThroughput { get; set; }
    public IReadOnlyDictionary<string, string> Info { get; init; } = new Dictionary<string, string>();

    /// <summary>Throughput per monitoring interval (x = seconds since start).</summary>
    public List<DataPoint> Timeline { get; init; } = [];
}
