using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Scoring;

namespace HardwareBenchmark.Application.Comparison;

public enum ChangeSeverity
{
    /// <summary>Change beyond the noise threshold but below 10 %.</summary>
    Minor,

    /// <summary>Change of 10 % or more.</summary>
    Major,
}

/// <param name="ChangePercent">Performance change (positive = better), direction aware.</param>
public sealed record PerformanceChange(
    string Key,
    string Name,
    string Unit,
    double Baseline,
    double Current,
    double ChangePercent,
    double ThresholdPercent,
    ChangeSeverity Severity,
    int BaselineRuns,
    bool IsScore)
{
    public bool IsRegression => ChangePercent < 0;
}

/// <summary>
/// Compares a run with earlier runs of the same device. Only results with identical comparability keys (same test
/// version, parameters, mode and scoring model) are compared. The baseline is the median of up to
/// <see cref="MaxBaselineRuns"/> earlier runs; a change is reported when it exceeds both the minimum threshold and
/// three times the measured run-to-run noise (coefficient of variation).
/// </summary>
public static class RegressionDetector
{
    public const int MaxBaselineRuns = 5;
    public const double DefaultMinimumChangePercent = 5;

    /// <summary>Compares <paramref name="current"/> with the earlier benchmark runs of the same device and mode stored in the history.</summary>
    public static async Task<IReadOnlyList<PerformanceChange>> DetectAsync(IRunRepository repository, BenchmarkRun current, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(current);
        var earlier = await repository.QueryAsync(
            new RunQuery
            {
                Kind = RunKind.Benchmark,
                DeviceFingerprint = current.Device.Fingerprint,
                Mode = current.Mode,
                To = current.StartedAt.AddTicks(-1),
                Take = 20,
            },
            cancellationToken).ConfigureAwait(false);
        var history = new List<BenchmarkRun>();
        foreach (var summary in earlier.Where(s => s.Id != current.Id))
        {
            if (await repository.GetAsync(summary.Id, cancellationToken).ConfigureAwait(false) is { } previous)
            {
                history.Add(previous);
            }
        }

        return Detect(current, history);
    }

    public static IReadOnlyList<PerformanceChange> Detect(BenchmarkRun current, IEnumerable<BenchmarkRun> history, double minimumChangePercent = DefaultMinimumChangePercent)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(history);
        var baseline = history
            .Where(r => r.Id != current.Id
                && r.Kind == RunKind.Benchmark
                && r.Status is RunStatus.Completed or RunStatus.Partial
                && r.Device.Fingerprint == current.Device.Fingerprint
                && r.StartedAt < current.StartedAt)
            .OrderByDescending(r => r.StartedAt)
            .ToList();

        var changes = new List<PerformanceChange>();
        foreach (var score in current.Scores)
        {
            var previous = baseline.Select(r => r.GetScore(score.Kind)).Where(s => s is not null && s.ComparabilityKey == score.ComparabilityKey).Take(MaxBaselineRuns).Select(s => s!.Value).ToList();
            if (previous.Count == 0)
            {
                continue;
            }

            var noise = Cv(previous);
            AddChange(changes, score.Kind.ToString(), score.Kind.ToString(), "points", Median(previous), score.Value, MetricDirection.HigherIsBetter, noise, minimumChangePercent, previous.Count, isScore: true);
        }

        foreach (var test in current.Tests.Where(t => t.Outcome == TestOutcome.Completed && t.Statistics.Count > 0 && t.Validation != ValidationStatus.Failed))
        {
            var key = ScoringModel.TestComparabilityKey(test);
            var previous = baseline
                .Select(r => r.Tests.FirstOrDefault(t => t.TestId == test.TestId && t.Outcome == TestOutcome.Completed && t.Statistics.Count > 0 && ScoringModel.TestComparabilityKey(t) == key))
                .Where(t => t is not null)
                .Take(MaxBaselineRuns)
                .Select(t => t!)
                .ToList();
            if (previous.Count == 0)
            {
                continue;
            }

            var noise = Math.Max(test.Statistics.CoefficientOfVariation, Median(previous.Select(p => p.Statistics.CoefficientOfVariation).ToList()));
            if (previous.Count >= 3)
            {
                noise = Math.Max(noise, Cv(previous.Select(p => p.Value).ToList()));
            }

            AddChange(changes, key, test.Name, test.Unit, Median(previous.Select(p => p.Value).ToList()), test.Value, test.Direction, noise, minimumChangePercent, previous.Count, isScore: false);
        }

        return changes.OrderBy(c => c.ChangePercent).ToList();
    }

    private static void AddChange(List<PerformanceChange> changes, string key, string name, string unit, double baseline, double current, MetricDirection direction, double noise, double minimum, int runs, bool isScore)
    {
        if (baseline <= 0 || current <= 0)
        {
            return;
        }

        var relative = direction == MetricDirection.HigherIsBetter ? current / baseline : baseline / current;
        var change = (relative - 1) * 100;
        var threshold = Math.Max(minimum, noise * 300);
        if (Math.Abs(change) < threshold)
        {
            return;
        }

        changes.Add(new PerformanceChange(key, name, unit, baseline, current, Math.Round(change, 2), Math.Round(threshold, 2),
            Math.Abs(change) >= 10 ? ChangeSeverity.Major : ChangeSeverity.Minor, runs, isScore));
    }

    private static double Median(IReadOnlyList<double> values)
    {
        var sorted = values.Order().ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    private static double Cv(IReadOnlyList<double> values)
    {
        if (values.Count < 2)
        {
            return 0;
        }

        var mean = values.Average();
        if (mean <= 0)
        {
            return 0;
        }

        var variance = values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1);
        return Math.Sqrt(variance) / mean;
    }
}
