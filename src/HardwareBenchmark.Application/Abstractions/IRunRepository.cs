using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Application.Abstractions;

/// <summary>Local history of runs (offline, on this device only).</summary>
public interface IRunRepository
{
    /// <summary>Inserts the run, or replaces the stored copy with the same id.</summary>
    Task SaveAsync(BenchmarkRun run, CancellationToken cancellationToken = default);

    Task<BenchmarkRun?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RunSummary>> QueryAsync(RunQuery query, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Deletes every run (and device) of the history. Returns the number of runs deleted.</summary>
    Task<int> DeleteAllAsync(CancellationToken cancellationToken = default);

    Task UpdateNotesAsync(Guid id, string? notes, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DeviceSummary>> GetDevicesAsync(CancellationToken cancellationToken = default);

    Task RenameDeviceAsync(string fingerprint, string name, CancellationToken cancellationToken = default);

    /// <summary>Values of one test over time (completed results only), oldest first.</summary>
    Task<IReadOnlyList<TestHistoryPoint>> GetTestHistoryAsync(string testId, string? deviceFingerprint = null, CancellationToken cancellationToken = default);
}

public sealed record RunQuery
{
    public RunKind? Kind { get; init; }
    public string? DeviceFingerprint { get; init; }
    public BenchmarkMode? Mode { get; init; }
    public BenchmarkCategory? Category { get; init; }
    public RunStatus? Status { get; init; }
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }

    /// <summary>Case-insensitive match on the device name, notes or CPU / GPU model.</summary>
    public string? Text { get; init; }

    public int Skip { get; init; }
    public int Take { get; init; } = 500;
}

public sealed record RunSummary
{
    public required Guid Id { get; init; }
    public required RunKind Kind { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required TimeSpan Duration { get; init; }
    public required BenchmarkMode Mode { get; init; }
    public required RunStatus Status { get; init; }
    public required string DeviceFingerprint { get; init; }
    public required string DeviceName { get; init; }
    public string Platform { get; init; } = string.Empty;
    public string? CpuModel { get; init; }
    public string? GpuModel { get; init; }
    public IReadOnlyList<BenchmarkCategory> Categories { get; init; } = [];
    public IReadOnlyDictionary<ScoreKind, double> Scores { get; init; } = new Dictionary<ScoreKind, double>();
    public string ScoringModelVersion { get; init; } = string.Empty;
    public string SuiteVersion { get; init; } = string.Empty;
    public string AppVersion { get; init; } = string.Empty;
    public bool IsImported { get; init; }
    public string? Notes { get; init; }
    public StressTestKind? StressKind { get; init; }
    public StressVerdict? StressVerdict { get; init; }
    public int TestCount { get; init; }

    public double? Score(ScoreKind kind) => Scores.TryGetValue(kind, out var value) ? value : null;
}

public sealed record DeviceSummary(string Fingerprint, string Name, string Platform, string Architecture, DateTimeOffset FirstSeen, DateTimeOffset LastSeen, int RunCount);

public sealed record TestHistoryPoint(Guid RunId, DateTimeOffset StartedAt, string TestKey, double Value, string Unit, double? Score, BenchmarkMode Mode, string DeviceFingerprint);
