using HardwareBenchmark.Application.Comparison;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Comparison;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.UnitTests.Comparison;

public sealed class ComparisonTests
{
    private static BenchmarkRun RunWith(int day, double aes, double read = 40, string fingerprint = "device-a", BenchmarkMode mode = BenchmarkMode.Standard, int aesVersion = 1) =>
        TestData.Run(
            TestData.Start.AddDays(day),
            [TestData.Result("cpu.st.aes", aes, spread: aes * 0.002, version: aesVersion), TestData.Result("mem.read.mt", read, "GB/s", spread: read * 0.002)],
            fingerprint,
            mode);

    [Fact]
    public void Compare_ComputesRelativePerformanceAgainstTheFirstRun()
    {
        var comparison = ComparisonEngine.Compare([RunWith(0, 200), RunWith(1, 300)]);

        var aes = comparison.Tests.Single(t => t.TestId == "cpu.st.aes");
        Assert.True(aes.IsComparable);
        Assert.Equal(1.0, aes.Cells[0]!.RelativePerformance, 12);
        Assert.Equal(1.5, aes.Cells[1]!.RelativePerformance, 12);
        Assert.Equal(50, aes.Cells[1]!.DifferencePercent, 9);
        Assert.True(aes.Cells[1]!.IsBest);
        Assert.False(aes.Cells[0]!.IsBest);
    }

    [Fact]
    public void Compare_FlagsDifferentWorkloadVersionsAsNotComparable()
    {
        var comparison = ComparisonEngine.Compare([RunWith(0, 200), RunWith(1, 200, aesVersion: 2)]);

        var aes = comparison.Tests.Single(t => t.TestId == "cpu.st.aes");
        Assert.False(aes.IsComparable);
        Assert.Equal("Different workload versions.", aes.NotComparableReason);

        // The version-2 result has no reference, so the single-core score is missing in the second run.
        var single = comparison.Scores.Single(s => s.Kind == ScoreKind.CpuSingleCore);
        Assert.False(single.IsComparable);
    }

    [Fact]
    public void Compare_WarnsAboutDifferentModes_AndDoesNotCompareTheirScores()
    {
        var comparison = ComparisonEngine.Compare([RunWith(0, 200), RunWith(1, 200, mode: BenchmarkMode.Quick)]);

        Assert.Contains(comparison.Warnings, w => w.Contains("modes", StringComparison.Ordinal));
        Assert.All(comparison.Scores, s => Assert.False(s.IsComparable));
    }

    [Fact]
    public void Compare_NeedsTwoRuns()
    {
        Assert.Throws<ArgumentException>(() => ComparisonEngine.Compare([RunWith(0, 200)]));
    }

    [Fact]
    public void Regression_IsReported_WhenAboveThresholdAndNoise()
    {
        var history = new[] { RunWith(0, 200), RunWith(1, 201), RunWith(2, 199) };
        var current = RunWith(3, 150);

        var changes = RegressionDetector.Detect(current, history);

        var aes = Assert.Single(changes, c => !c.IsScore && c.Key.StartsWith("cpu.st.aes@1", StringComparison.Ordinal));
        Assert.True(aes.IsRegression);
        Assert.Equal(-25, aes.ChangePercent, 1);
        Assert.Equal(ChangeSeverity.Major, aes.Severity);
        Assert.Equal(200, aes.Baseline);
        Assert.Equal(3, aes.BaselineRuns);
        Assert.Contains(changes, c => c.IsScore && c.IsRegression);
        Assert.DoesNotContain(changes, c => c.Key.StartsWith("mem.read.mt", StringComparison.Ordinal));
    }

    [Fact]
    public void Improvement_IsReportedWithPositiveChange()
    {
        var changes = RegressionDetector.Detect(RunWith(3, 260), [RunWith(0, 200), RunWith(1, 200)]);

        var aes = Assert.Single(changes, c => !c.IsScore && c.Key.StartsWith("cpu.st.aes", StringComparison.Ordinal));
        Assert.False(aes.IsRegression);
        Assert.Equal(30, aes.ChangePercent, 1);
    }

    [Fact]
    public void ChangesWithinTheNoise_AreNotReported()
    {
        // 4 % is below the 5 % minimum threshold.
        Assert.Empty(RegressionDetector.Detect(RunWith(3, 192), [RunWith(0, 200), RunWith(1, 200)]));

        // 12 % is above the minimum but within three times a 5 % run-to-run noise.
        var noisy = new[] { RunWith(0, 190), RunWith(1, 210), RunWith(2, 200) };
        Assert.DoesNotContain(RegressionDetector.Detect(RunWith(3, 176), noisy), c => c.Key.StartsWith("cpu.st.aes", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyEarlierRunsOfTheSameDeviceAndKey_FormTheBaseline()
    {
        var otherDevice = RunWith(0, 100, fingerprint: "device-b");
        var later = RunWith(9, 100);
        var otherVersion = RunWith(2, 100, aesVersion: 2);

        Assert.Empty(RegressionDetector.Detect(RunWith(5, 200), [otherDevice, later, otherVersion]));
    }

    [Fact]
    public void ScoresOfAnotherMode_AreNotABaseline_ButTheSameWorkIs()
    {
        // Modes change how long the work is measured, not the work: test results stay comparable, scores do not.
        var changes = RegressionDetector.Detect(RunWith(5, 200), [RunWith(1, 100, mode: BenchmarkMode.Quick)]);

        Assert.DoesNotContain(changes, c => c.IsScore);
        Assert.Contains(changes, c => !c.IsScore && c.Key.StartsWith("cpu.st.aes@1", StringComparison.Ordinal) && c.ChangePercent > 0);
    }

    [Fact]
    public void LowerIsBetterMetrics_AreDirectionAware()
    {
        static BenchmarkRun Latency(int day, double ns) => TestData.Run(
            TestData.Start.AddDays(day),
            [TestData.Result("mem.latency", ns, "ns", direction: MetricDirection.LowerIsBetter, spread: 0.1)]);

        var changes = RegressionDetector.Detect(Latency(3, 125), [Latency(0, 100), Latency(1, 100)]);

        var latency = Assert.Single(changes, c => !c.IsScore);
        Assert.True(latency.IsRegression);
        Assert.Equal(-20, latency.ChangePercent, 1);
    }
}
