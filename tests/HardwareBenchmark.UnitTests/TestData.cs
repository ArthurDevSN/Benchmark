using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Scoring;
using HardwareBenchmark.Domain.Statistics;
using TestResult = HardwareBenchmark.Domain.Results.TestResult;

namespace HardwareBenchmark.UnitTests;

/// <summary>Builders of domain objects with fixed values, for tests only.</summary>
internal static class TestData
{
    public static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A completed, validated test result whose iterations all measured <paramref name="value"/> (± <paramref name="spread"/>).</summary>
    public static TestResult Result(
        string id,
        double value,
        string unit = "MB/s",
        ScoreKind? kind = null,
        MetricDirection direction = MetricDirection.HigherIsBetter,
        WorkloadClass workloadClass = WorkloadClass.Portable,
        ValidationStatus validation = ValidationStatus.Passed,
        TestOutcome outcome = TestOutcome.Completed,
        double spread = 0,
        int version = 1,
        IReadOnlyDictionary<string, string>? parameters = null)
    {
        double[] samples = outcome == TestOutcome.Completed ? [value - spread, value, value + spread] : [];
        return new TestResult
        {
            TestId = id,
            TestVersion = version,
            Category = CategoryOf(id),
            Name = id,
            Unit = unit,
            Direction = direction,
            Class = workloadClass,
            ScoreKind = kind ?? KindOf(id),
            Outcome = outcome,
            Samples = samples,
            Statistics = SampleStatistics.Compute(samples),
            Validation = validation,
            Parameters = parameters ?? new Dictionary<string, string>(),
        };
    }

    /// <summary>A completed benchmark run of one device.</summary>
    public static BenchmarkRun Run(DateTimeOffset startedAt, IEnumerable<TestResult> tests, string fingerprint = "device-a", BenchmarkMode mode = BenchmarkMode.Standard)
    {
        var list = tests.ToList();
        var categories = list.Select(t => t.Category).Distinct().ToList();
        var run = new BenchmarkRun
        {
            StartedAt = startedAt,
            FinishedAt = startedAt.AddMinutes(5),
            Mode = mode,
            Categories = categories,
            SuiteVersion = "HB-SUITE-1",
            ScoringModelVersion = ScoringModel.CurrentVersion,
            AppVersion = "0.1.0",
            Device = new DeviceIdentity { Fingerprint = fingerprint, Name = "Test device", Platform = "Linux", Architecture = "X64" },
            Tests = list,
        };
        run.Scores.AddRange(Model().ComputeScores(list, mode, categories));
        return run;
    }

    /// <summary>A scoring model with round reference values, independent of the embedded calibration.</summary>
    public static ScoringModel Model() => new(new ScoringReferenceSet
    {
        ModelVersion = ScoringModel.CurrentVersion,
        SuiteVersion = "HB-SUITE-1",
        ReferenceSystem = new ReferenceSystemDescription { Id = "TEST", Description = "Unit test references" },
        Tests = new Dictionary<string, ReferenceValue>
        {
            ["cpu.st.integer@1"] = new() { Value = 1000, Unit = "Mops/s" },
            ["cpu.st.aes@1"] = new() { Value = 200, Unit = "MB/s" },
            ["cpu.mt.integer@1"] = new() { Value = 4000, Unit = "Mops/s" },
            ["cpu.mt.aes@1"] = new() { Value = 800, Unit = "MB/s" },
            ["gpu.scene.sprites@1"] = new() { Value = 500, Unit = "FPS" },
            ["gpu.compute.nbody@1"] = new() { Value = 100, Unit = "GFLOPS" },
            ["mem.read.mt@1"] = new() { Value = 40, Unit = "GB/s" },
            ["mem.latency@1"] = new() { Value = 100, Unit = "ns" },
            ["storage.seq.read@1"] = new() { Value = 2000, Unit = "MB/s" },
        },
    });

    private static BenchmarkCategory CategoryOf(string id) => id.Split('.')[0] switch
    {
        "cpu" => BenchmarkCategory.Cpu,
        "gpu" => BenchmarkCategory.Gpu,
        "mem" => BenchmarkCategory.Memory,
        _ => BenchmarkCategory.Storage,
    };

    private static ScoreKind? KindOf(string id) => id switch
    {
        _ when id.StartsWith("cpu.st.", StringComparison.Ordinal) => ScoreKind.CpuSingleCore,
        _ when id.StartsWith("cpu.mt.", StringComparison.Ordinal) => ScoreKind.CpuMultiCore,
        _ when id.StartsWith("gpu.compute.", StringComparison.Ordinal) => ScoreKind.GpuCompute,
        _ when id.StartsWith("gpu.", StringComparison.Ordinal) => ScoreKind.Gpu,
        _ when id.StartsWith("mem.", StringComparison.Ordinal) => ScoreKind.Memory,
        _ when id.StartsWith("storage.", StringComparison.Ordinal) => ScoreKind.Storage,
        _ => null,
    };
}
