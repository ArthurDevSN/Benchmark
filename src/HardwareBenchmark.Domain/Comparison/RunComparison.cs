using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Scoring;

namespace HardwareBenchmark.Domain.Comparison;

/// <summary>Side-by-side comparison of two or more runs. The first run is the baseline.</summary>
public sealed class RunComparison
{
    public required IReadOnlyList<BenchmarkRun> Runs { get; init; }
    public required IReadOnlyList<ScoreComparisonRow> Scores { get; init; }
    public required IReadOnlyList<TestComparisonRow> Tests { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
}

/// <summary>
/// One compared value. <see cref="RelativePerformance"/> is "how much better than the baseline": values above 1
/// are better, regardless of the metric direction. <see cref="DifferencePercent"/> = (relative − 1) × 100.
/// </summary>
public sealed record ComparisonCell(double Value, double? Score, double RelativePerformance, double DifferencePercent, bool IsBest);

public sealed record ScoreComparisonRow(ScoreKind Kind, IReadOnlyList<ComparisonCell?> Cells, bool IsComparable, string? NotComparableReason);

public sealed record TestComparisonRow(
    string Key,
    string TestId,
    string Name,
    BenchmarkCategory Category,
    string Unit,
    MetricDirection Direction,
    WorkloadClass Class,
    IReadOnlyList<ComparisonCell?> Cells,
    bool IsComparable,
    string? NotComparableReason);

public static class ComparisonEngine
{
    public static RunComparison Compare(IReadOnlyList<BenchmarkRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        if (runs.Count < 2)
        {
            throw new ArgumentException("At least two runs are required for a comparison.", nameof(runs));
        }

        return new RunComparison
        {
            Runs = runs,
            Scores = CompareScores(runs),
            Tests = CompareTests(runs),
            Warnings = CollectWarnings(runs),
        };
    }

    private static List<ScoreComparisonRow> CompareScores(IReadOnlyList<BenchmarkRun> runs)
    {
        var rows = new List<ScoreComparisonRow>();
        foreach (var kind in Enum.GetValues<ScoreKind>())
        {
            var scores = runs.Select(r => r.GetScore(kind)).ToList();
            if (scores.All(s => s is null))
            {
                continue;
            }

            var present = scores.Where(s => s is not null).Select(s => s!).ToList();
            var comparable = present.Count == runs.Count
                && present.Select(s => s.ComparabilityKey).Distinct(StringComparer.Ordinal).Count() == 1;
            string? reason = null;
            if (present.Count != runs.Count)
            {
                reason = "Score missing in at least one run.";
            }
            else if (!comparable)
            {
                reason = present.Select(s => s.ModelVersion).Distinct(StringComparer.Ordinal).Count() > 1
                    ? "Different scoring model versions."
                    : "Different modes, presets or workload sets (comparability keys differ).";
            }

            rows.Add(new ScoreComparisonRow(kind, BuildCells(scores.Select(s => s?.Value).ToList(), MetricDirection.HigherIsBetter, scores.Select(s => s?.Value).ToList()), comparable, reason));
        }

        return rows;
    }

    private static List<TestComparisonRow> CompareTests(IReadOnlyList<BenchmarkRun> runs)
    {
        // Group by test id (not by key) so that incompatible variants are still shown, flagged as not comparable.
        var order = new List<string>();
        var byId = new Dictionary<string, TestResult?[]>(StringComparer.Ordinal);
        for (var r = 0; r < runs.Count; r++)
        {
            foreach (var test in runs[r].Tests.Where(t => t.Outcome == TestOutcome.Completed && t.Statistics.Count > 0))
            {
                if (!byId.TryGetValue(test.TestId, out var slots))
                {
                    slots = new TestResult?[runs.Count];
                    byId[test.TestId] = slots;
                    order.Add(test.TestId);
                }

                slots[r] ??= test;
            }
        }

        var rows = new List<TestComparisonRow>();
        foreach (var id in order)
        {
            var slots = byId[id];
            var first = slots.First(s => s is not null)!;
            var present = slots.Where(s => s is not null).Select(s => s!).ToList();
            var keys = present.Select(ScoringModel.TestComparabilityKey).Distinct(StringComparer.Ordinal).Count();
            var invalid = present.Any(t => t.Validation == ValidationStatus.Failed);
            var comparable = present.Count == runs.Count && keys == 1 && !invalid;
            string? reason = null;
            if (present.Count != runs.Count)
            {
                reason = "Test not executed in every run.";
            }
            else if (invalid)
            {
                reason = "At least one result failed validation.";
            }
            else if (keys != 1)
            {
                reason = present.Select(t => t.TestVersion).Distinct().Count() > 1
                    ? "Different workload versions."
                    : "Different workload parameters.";
            }

            var cells = BuildCells(slots.Select(s => s?.Value).ToList(), first.Direction, slots.Select(s => s?.Score).ToList());
            rows.Add(new TestComparisonRow(
                ScoringModel.TestComparabilityKey(first), first.TestId, first.Name, first.Category, first.Unit, first.Direction, first.Class,
                cells, comparable, reason));
        }

        return rows;
    }

    private static List<ComparisonCell?> BuildCells(IReadOnlyList<double?> values, MetricDirection direction, IReadOnlyList<double?> scores)
    {
        var cells = new List<ComparisonCell?>(values.Count);
        var baseline = values[0];
        double? best = null;
        foreach (var value in values)
        {
            if (value is not > 0)
            {
                continue;
            }

            if (best is null || (direction == MetricDirection.HigherIsBetter ? value > best : value < best))
            {
                best = value;
            }
        }

        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is not > 0 || baseline is not > 0)
            {
                cells.Add(values[i] is { } v ? new ComparisonCell(v, scores[i], double.NaN, double.NaN, false) : null);
                continue;
            }

            var value = values[i]!.Value;
            var relative = direction == MetricDirection.HigherIsBetter ? value / baseline.Value : baseline.Value / value;
            cells.Add(new ComparisonCell(value, scores[i], relative, (relative - 1) * 100, best is not null && value.Equals(best.Value)));
        }

        return cells;
    }

    private static List<string> CollectWarnings(IReadOnlyList<BenchmarkRun> runs)
    {
        var warnings = new List<string>();
        if (runs.Select(r => r.SuiteVersion).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            warnings.Add("Runs use different benchmark suite versions; only tests with identical versions are compared.");
        }

        if (runs.Select(r => r.Mode).Distinct().Count() > 1)
        {
            warnings.Add("Runs use different benchmark modes; scores are not directly comparable.");
        }

        if (runs.Select(r => r.Conditions.PowerAtStart.Source).Distinct().Count() > 1)
        {
            warnings.Add("Runs were executed on different power sources (AC vs battery).");
        }

        if (runs.Any(r => !r.Conditions.IsOptimizedBuild || r.Conditions.DebuggerAttached))
        {
            warnings.Add("At least one run was executed from a non-optimized build or with a debugger attached.");
        }

        if (runs.Select(r => r.Conditions.CodeGeneration).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            warnings.Add("Runs used different code generation modes (JIT vs AOT).");
        }

        return warnings;
    }
}
