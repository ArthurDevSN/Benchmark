using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Domain.Scoring;

/// <summary>
/// HardwareBenchmark Score, model <see cref="CurrentVersion"/>. Deterministic and reproducible:
/// <list type="bullet">
/// <item>Test score = 1000 × (measured / reference) for higher-is-better metrics, 1000 × (reference / measured) otherwise.</item>
/// <item>Group score (CPU single-core, CPU multi-core, GPU, GPU compute, memory, storage) = geometric mean of the test scores of the group.</item>
/// <item>CPU score = geometric mean of the single-core and multi-core scores.</item>
/// <item>Overall score = weighted geometric mean of the group scores (weights in <see cref="OverallWeights"/>).</item>
/// </list>
/// Only <see cref="WorkloadClass.Portable"/> tests with a passed (or deterministic) validation are scored.
/// </summary>
public sealed class ScoringModel
{
    public const string CurrentVersion = "HBS-1";
    public const double BaseScore = 1000.0;

    private static readonly Lazy<ScoringModel> DefaultModel = new(() => new ScoringModel(ScoringReferenceSet.LoadEmbedded(CurrentVersion)));

    /// <summary>Weights of the overall score. GPU compute is reported separately and not part of the overall score.</summary>
    public static IReadOnlyDictionary<ScoreKind, double> OverallWeights { get; } = new Dictionary<ScoreKind, double>
    {
        [ScoreKind.CpuSingleCore] = 0.20,
        [ScoreKind.CpuMultiCore] = 0.25,
        [ScoreKind.Gpu] = 0.25,
        [ScoreKind.Memory] = 0.15,
        [ScoreKind.Storage] = 0.15,
    };

    public ScoringModel(ScoringReferenceSet references)
    {
        References = references ?? throw new ArgumentNullException(nameof(references));
    }

    public static ScoringModel Default => DefaultModel.Value;

    public ScoringReferenceSet References { get; }

    public string Version => References.ModelVersion;

    /// <summary>Score of a single test, or <c>null</c> when it is not scorable (informational, invalid, or no reference).</summary>
    public double? ScoreTest(TestResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.IsScorable || !References.Tests.TryGetValue(result.VersionedId, out var reference) || reference.Value <= 0)
        {
            return null;
        }

        if (!string.Equals(reference.Unit, result.Unit, StringComparison.Ordinal))
        {
            return null;
        }

        var ratio = result.Direction == MetricDirection.HigherIsBetter
            ? result.Value / reference.Value
            : reference.Value / result.Value;
        return BaseScore * ratio;
    }

    /// <summary>Assigns <see cref="TestResult.Score"/> to every test and returns the aggregated scores.</summary>
    public List<CategoryScore> ComputeScores(IReadOnlyList<TestResult> tests, BenchmarkMode mode, IReadOnlyCollection<BenchmarkCategory> requestedCategories)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(requestedCategories);

        foreach (var test in tests)
        {
            test.Score = ScoreTest(test);
        }

        var scores = new List<CategoryScore>();
        foreach (var kind in new[] { ScoreKind.CpuSingleCore, ScoreKind.CpuMultiCore, ScoreKind.Gpu, ScoreKind.GpuCompute, ScoreKind.Memory, ScoreKind.Storage })
        {
            if (!requestedCategories.Contains(CategoryOf(kind)))
            {
                continue;
            }

            var group = ComputeGroup(kind, tests, mode);
            if (group is not null)
            {
                scores.Add(group);
            }
        }

        var st = scores.FirstOrDefault(s => s.Kind == ScoreKind.CpuSingleCore);
        var mt = scores.FirstOrDefault(s => s.Kind == ScoreKind.CpuMultiCore);
        if (st is not null && mt is not null)
        {
            scores.Add(new CategoryScore
            {
                Kind = ScoreKind.Cpu,
                Value = Math.Sqrt(st.Value * mt.Value),
                ModelVersion = Version,
                IsPartial = st.IsPartial || mt.IsPartial,
                ComponentsIncluded = 2,
                ComponentsExpected = 2,
                ComparabilityKey = BuildKey(ScoreKind.Cpu, mode, [st.ComparabilityKey, mt.ComparabilityKey]),
            });
        }

        var overall = ComputeOverall(scores, mode, requestedCategories);
        if (overall is not null)
        {
            scores.Add(overall);
        }

        return scores;
    }

    public static BenchmarkCategory CategoryOf(ScoreKind kind) => kind switch
    {
        ScoreKind.CpuSingleCore or ScoreKind.CpuMultiCore or ScoreKind.Cpu => BenchmarkCategory.Cpu,
        ScoreKind.Gpu or ScoreKind.GpuCompute => BenchmarkCategory.Gpu,
        ScoreKind.Memory => BenchmarkCategory.Memory,
        ScoreKind.Storage => BenchmarkCategory.Storage,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Composite scores have no single category."),
    };

    /// <summary>
    /// Key that identifies the exact work definition of a test result: id, version and workload parameters.
    /// Results with different keys must not be compared directly.
    /// </summary>
    public static string TestComparabilityKey(TestResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var builder = new StringBuilder(result.VersionedId);
        foreach (var pair in result.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            builder.Append('|').Append(pair.Key).Append('=').Append(pair.Value);
        }

        return builder.ToString();
    }

    private CategoryScore? ComputeGroup(ScoreKind kind, IReadOnlyList<TestResult> tests, BenchmarkMode mode)
    {
        var expected = References.Tests.Keys
            .Where(key => ExpectedKindOf(key) == kind)
            .ToHashSet(StringComparer.Ordinal);

        var included = tests
            .Where(t => t.ScoreKind == kind && t.Score is > 0)
            .OrderBy(t => t.VersionedId, StringComparer.Ordinal)
            .ToList();

        if (included.Count == 0)
        {
            return null;
        }

        var logSum = 0.0;
        foreach (var test in included)
        {
            logSum += Math.Log(test.Score!.Value);
        }

        var notes = new List<string>();
        var missing = expected.Except(included.Select(t => t.VersionedId), StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            notes.Add("Missing: " + string.Join(", ", missing));
        }

        return new CategoryScore
        {
            Kind = kind,
            Value = Math.Exp(logSum / included.Count),
            ModelVersion = Version,
            IsPartial = missing.Count > 0,
            ComponentsIncluded = included.Count,
            ComponentsExpected = Math.Max(expected.Count, included.Count),
            ComparabilityKey = BuildKey(kind, mode, included.Select(TestComparabilityKey)),
            Notes = notes,
        };
    }

    private CategoryScore? ComputeOverall(List<CategoryScore> scores, BenchmarkMode mode, IReadOnlyCollection<BenchmarkCategory> requestedCategories)
    {
        var available = scores.Where(s => OverallWeights.ContainsKey(s.Kind)).ToList();
        if (available.Count == 0)
        {
            return null;
        }

        var weightSum = available.Sum(s => OverallWeights[s.Kind]);
        var logSum = available.Sum(s => OverallWeights[s.Kind] * Math.Log(s.Value));

        var expectedKinds = OverallWeights.Keys.Where(k => requestedCategories.Contains(CategoryOf(k))).ToList();
        var allCategories = Enum.GetValues<BenchmarkCategory>();
        var missingKinds = OverallWeights.Keys.Except(available.Select(s => s.Kind)).ToList();
        var notes = new List<string>();
        if (missingKinds.Count > 0)
        {
            notes.Add("Missing groups: " + string.Join(", ", missingKinds));
        }

        return new CategoryScore
        {
            Kind = ScoreKind.Overall,
            Value = Math.Exp(logSum / weightSum),
            ModelVersion = Version,
            IsPartial = missingKinds.Count > 0 || available.Any(s => s.IsPartial) || allCategories.Any(c => !requestedCategories.Contains(c)),
            ComponentsIncluded = available.Count,
            ComponentsExpected = Math.Max(OverallWeights.Count, expectedKinds.Count),
            ComparabilityKey = BuildKey(ScoreKind.Overall, mode, available.Select(s => s.ComparabilityKey)),
            Notes = notes,
        };
    }

    private ScoreKind? ExpectedKindOf(string versionedId)
    {
        // Test ids encode their score group: cpu.st.*, cpu.mt.*, gpu.*, gpu.compute.*, mem.*, storage.*
        var id = versionedId.Split('@')[0];
        if (id.StartsWith("cpu.st.", StringComparison.Ordinal))
        {
            return ScoreKind.CpuSingleCore;
        }

        if (id.StartsWith("cpu.mt.", StringComparison.Ordinal))
        {
            return ScoreKind.CpuMultiCore;
        }

        if (id.StartsWith("gpu.compute.", StringComparison.Ordinal))
        {
            return ScoreKind.GpuCompute;
        }

        if (id.StartsWith("gpu.", StringComparison.Ordinal))
        {
            return ScoreKind.Gpu;
        }

        if (id.StartsWith("mem.", StringComparison.Ordinal))
        {
            return ScoreKind.Memory;
        }

        return id.StartsWith("storage.", StringComparison.Ordinal) ? ScoreKind.Storage : null;
    }

    private string BuildKey(ScoreKind kind, BenchmarkMode mode, IEnumerable<string> components)
    {
        var canonical = string.Join("\n", components.OrderBy(c => c, StringComparer.Ordinal));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..12].ToLowerInvariant();
        return string.Create(CultureInfo.InvariantCulture, $"{Version}/{kind}/{mode}/{hash}");
    }
}
