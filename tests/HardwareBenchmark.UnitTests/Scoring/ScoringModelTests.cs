using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Scoring;
using TestResult = HardwareBenchmark.Domain.Results.TestResult;

namespace HardwareBenchmark.UnitTests.Scoring;

public sealed class ScoringModelTests
{
    private static readonly BenchmarkCategory[] AllCategories = Enum.GetValues<BenchmarkCategory>();

    [Fact]
    public void TestScore_IsBaseScoreAtTheReference_AndProportionalToThroughput()
    {
        var model = TestData.Model();

        Assert.Equal(ScoringModel.BaseScore, model.ScoreTest(TestData.Result("cpu.st.aes", 200)));
        Assert.Equal(2000, model.ScoreTest(TestData.Result("cpu.st.aes", 400))!.Value, 9);
        Assert.Equal(500, model.ScoreTest(TestData.Result("cpu.st.aes", 100))!.Value, 9);
    }

    [Fact]
    public void TestScore_OfLowerIsBetterMetric_IsInverselyProportional()
    {
        var model = TestData.Model();

        // Half the latency of the reference is twice as fast.
        var score = model.ScoreTest(TestData.Result("mem.latency", 50, "ns", direction: MetricDirection.LowerIsBetter));

        Assert.Equal(2000, score!.Value, 9);
    }

    [Theory]
    [InlineData(WorkloadClass.Accelerated, ValidationStatus.Passed, TestOutcome.Completed)]
    [InlineData(WorkloadClass.Portable, ValidationStatus.Failed, TestOutcome.Completed)]
    [InlineData(WorkloadClass.Portable, ValidationStatus.NotRun, TestOutcome.Completed)]
    [InlineData(WorkloadClass.Portable, ValidationStatus.Passed, TestOutcome.Failed)]
    [InlineData(WorkloadClass.Portable, ValidationStatus.Passed, TestOutcome.Cancelled)]
    public void TestScore_IsNull_ForResultsThatAreNotScorable(WorkloadClass workloadClass, ValidationStatus validation, TestOutcome outcome)
    {
        var result = TestData.Result("cpu.st.aes", 200, workloadClass: workloadClass, validation: validation, outcome: outcome);

        Assert.Null(TestData.Model().ScoreTest(result));
    }

    [Fact]
    public void TestScore_IsNull_WhenTheUnitOrVersionDiffersFromTheReference()
    {
        var model = TestData.Model();

        Assert.Null(model.ScoreTest(TestData.Result("cpu.st.aes", 200, unit: "MiB/s")));
        Assert.Null(model.ScoreTest(TestData.Result("cpu.st.aes", 200, version: 2)));
        Assert.Null(model.ScoreTest(TestData.Result("cpu.st.unknown", 200)));
    }

    [Fact]
    public void GroupScore_IsTheGeometricMeanOfTheTestScores()
    {
        var tests = new[] { TestData.Result("cpu.st.integer", 4000, "Mops/s"), TestData.Result("cpu.st.aes", 50) };

        var scores = TestData.Model().ComputeScores(tests, BenchmarkMode.Standard, [BenchmarkCategory.Cpu]);

        // Test scores 4000 and 250: geometric mean 1000.
        var single = Assert.Single(scores, s => s.Kind == ScoreKind.CpuSingleCore);
        Assert.Equal(1000, single.Value, 9);
        Assert.False(single.IsPartial);
        Assert.Equal(2, single.ComponentsIncluded);
        Assert.Equal(4000, tests[0].Score!.Value, 9);
    }

    [Fact]
    public void CpuScore_IsTheGeometricMeanOfSingleAndMultiCore()
    {
        var tests = new[]
        {
            TestData.Result("cpu.st.integer", 1000, "Mops/s"), TestData.Result("cpu.st.aes", 200),
            TestData.Result("cpu.mt.integer", 16000, "Mops/s"), TestData.Result("cpu.mt.aes", 3200),
        };

        var scores = TestData.Model().ComputeScores(tests, BenchmarkMode.Standard, [BenchmarkCategory.Cpu]);

        Assert.Equal(1000, scores.Single(s => s.Kind == ScoreKind.CpuSingleCore).Value, 9);
        Assert.Equal(4000, scores.Single(s => s.Kind == ScoreKind.CpuMultiCore).Value, 9);
        Assert.Equal(2000, scores.Single(s => s.Kind == ScoreKind.Cpu).Value, 9);
    }

    [Fact]
    public void MissingTests_MakeTheGroupPartial_AndAreListed()
    {
        var tests = new[] { TestData.Result("cpu.st.integer", 1000, "Mops/s") };

        var single = TestData.Model().ComputeScores(tests, BenchmarkMode.Standard, [BenchmarkCategory.Cpu]).Single(s => s.Kind == ScoreKind.CpuSingleCore);

        Assert.True(single.IsPartial);
        Assert.Equal(1, single.ComponentsIncluded);
        Assert.Equal(2, single.ComponentsExpected);
        Assert.Contains(single.Notes, n => n.Contains("cpu.st.aes@1", StringComparison.Ordinal));
    }

    [Fact]
    public void OverallScore_IsTheWeightedGeometricMean_RenormalizedOverAvailableGroups()
    {
        var tests = new[]
        {
            TestData.Result("cpu.st.integer", 2000, "Mops/s"), TestData.Result("cpu.st.aes", 400),
            TestData.Result("cpu.mt.integer", 8000, "Mops/s"), TestData.Result("cpu.mt.aes", 1600),
            TestData.Result("mem.read.mt", 40, "GB/s"), TestData.Result("mem.latency", 100, "ns", direction: MetricDirection.LowerIsBetter),
            TestData.Result("storage.seq.read", 1000),
        };

        var scores = TestData.Model().ComputeScores(tests, BenchmarkMode.Standard, AllCategories);
        var overall = scores.Single(s => s.Kind == ScoreKind.Overall);

        // Groups: single 2000, multi 2000, memory 1000, storage 500; GPU missing, so its weight is left out.
        var w = ScoringModel.OverallWeights;
        var logSum = (w[ScoreKind.CpuSingleCore] * Math.Log(2000)) + (w[ScoreKind.CpuMultiCore] * Math.Log(2000))
            + (w[ScoreKind.Memory] * Math.Log(1000)) + (w[ScoreKind.Storage] * Math.Log(500));
        var weightSum = w[ScoreKind.CpuSingleCore] + w[ScoreKind.CpuMultiCore] + w[ScoreKind.Memory] + w[ScoreKind.Storage];
        Assert.Equal(Math.Exp(logSum / weightSum), overall.Value, 9);
        Assert.True(overall.IsPartial);
        Assert.Contains(overall.Notes, n => n.Contains(nameof(ScoreKind.Gpu), StringComparison.Ordinal));
        Assert.Equal(4, overall.ComponentsIncluded);
    }

    [Fact]
    public void GpuCompute_IsReportedSeparately_AndNotPartOfTheOverallScore()
    {
        var withCompute = new[] { TestData.Result("mem.read.mt", 40, "GB/s"), TestData.Result("gpu.compute.nbody", 400, "GFLOPS") };
        var without = new[] { TestData.Result("mem.read.mt", 40, "GB/s") };

        var a = TestData.Model().ComputeScores(withCompute, BenchmarkMode.Standard, AllCategories);
        var b = TestData.Model().ComputeScores(without, BenchmarkMode.Standard, AllCategories);

        Assert.Equal(4000, a.Single(s => s.Kind == ScoreKind.GpuCompute).Value, 9);
        Assert.Equal(b.Single(s => s.Kind == ScoreKind.Overall).Value, a.Single(s => s.Kind == ScoreKind.Overall).Value, 12);
    }

    [Fact]
    public void Scores_AreDeterministic_AndIndependentOfTestOrder()
    {
        TestResult[] Tests() =>
        [
            TestData.Result("cpu.st.integer", 1234.5, "Mops/s", spread: 10), TestData.Result("cpu.st.aes", 222.2, spread: 3),
            TestData.Result("mem.read.mt", 41.7, "GB/s", spread: 0.5), TestData.Result("storage.seq.read", 1999.9, spread: 20),
        ];

        var first = TestData.Model().ComputeScores(Tests(), BenchmarkMode.Standard, AllCategories);
        var second = TestData.Model().ComputeScores([.. Enumerable.Reverse(Tests())], BenchmarkMode.Standard, AllCategories);

        Assert.Equal(first.Count, second.Count);
        foreach (var score in first)
        {
            var other = second.Single(s => s.Kind == score.Kind);
            Assert.Equal(score.Value, other.Value);
            Assert.Equal(score.ComparabilityKey, other.ComparabilityKey);
        }
    }

    [Fact]
    public void ComparabilityKey_ChangesWithParametersModeAndVersion()
    {
        var model = TestData.Model();
        string Key(TestResult test, BenchmarkMode mode = BenchmarkMode.Standard) =>
            model.ComputeScores([test], mode, [BenchmarkCategory.Storage]).Single(s => s.Kind == ScoreKind.Storage).ComparabilityKey;

        var baseline = Key(TestData.Result("storage.seq.read", 1000, parameters: new Dictionary<string, string> { ["fileMiB"] = "512" }));

        Assert.Equal(baseline, Key(TestData.Result("storage.seq.read", 3000, parameters: new Dictionary<string, string> { ["fileMiB"] = "512" })));
        Assert.NotEqual(baseline, Key(TestData.Result("storage.seq.read", 1000, parameters: new Dictionary<string, string> { ["fileMiB"] = "128" })));
        Assert.NotEqual(baseline, Key(TestData.Result("storage.seq.read", 1000, parameters: new Dictionary<string, string> { ["fileMiB"] = "512" }), BenchmarkMode.Quick));
        Assert.StartsWith(ScoringModel.CurrentVersion + "/", baseline, StringComparison.Ordinal);
    }

    [Fact]
    public void TestComparabilityKey_SortsParameters()
    {
        var a = TestData.Result("cpu.st.aes", 1, parameters: new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" });
        var b = TestData.Result("cpu.st.aes", 1, parameters: new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" });

        Assert.Equal("cpu.st.aes@1|a=1|b=2", ScoringModel.TestComparabilityKey(a));
        Assert.Equal(ScoringModel.TestComparabilityKey(a), ScoringModel.TestComparabilityKey(b));
    }

    [Fact]
    public void CategoriesThatWereNotRequested_ProduceNoScore()
    {
        var tests = new[] { TestData.Result("cpu.st.integer", 1000, "Mops/s"), TestData.Result("mem.read.mt", 40, "GB/s") };

        var scores = TestData.Model().ComputeScores(tests, BenchmarkMode.Standard, [BenchmarkCategory.Memory]);

        Assert.DoesNotContain(scores, s => s.Kind is ScoreKind.CpuSingleCore or ScoreKind.Cpu);
        Assert.Contains(scores, s => s.Kind == ScoreKind.Memory);
        Assert.True(scores.Single(s => s.Kind == ScoreKind.Overall).IsPartial);
    }
}
