using HardwareBenchmark.Domain.Statistics;

namespace HardwareBenchmark.UnitTests.Statistics;

public sealed class SampleStatisticsTests
{
    [Fact]
    public void Compute_MatchesHandCalculatedValues()
    {
        // Mean 5, sample variance 32/7, median of 8 values = (4 + 5) / 2.
        double[] samples = [2, 4, 4, 4, 5, 5, 7, 9];

        var stats = SampleStatistics.Compute(samples);

        var sd = Math.Sqrt(32.0 / 7);
        Assert.Equal(8, stats.Count);
        Assert.Equal(5, stats.Mean, 12);
        Assert.Equal(4.5, stats.Median, 12);
        Assert.Equal(sd, stats.StandardDeviation, 12);
        Assert.Equal(sd / 5, stats.CoefficientOfVariation, 12);
        Assert.Equal(2, stats.Min);
        Assert.Equal(9, stats.Max);

        // 95 % interval of the mean with Student's t for 7 degrees of freedom.
        var half = 2.365 * sd / Math.Sqrt(8);
        Assert.Equal(5 - half, stats.ConfidenceLow95, 12);
        Assert.Equal(5 + half, stats.ConfidenceHigh95, 12);
    }

    [Fact]
    public void Compute_DoesNotDependOnSampleOrder()
    {
        double[] samples = [3.5, 1.25, 9, 4, 4.75, 2];

        Assert.Equal(SampleStatistics.Compute(samples), SampleStatistics.Compute([.. samples.OrderDescending()]));
    }

    [Fact]
    public void SingleSample_HasNoSpread()
    {
        var stats = SampleStatistics.Compute([42.0]);

        Assert.Equal(42, stats.Median);
        Assert.Equal(0, stats.StandardDeviation);
        Assert.Equal(42, stats.ConfidenceLow95);
        Assert.Equal(42, stats.ConfidenceHigh95);
    }

    [Fact]
    public void EmptyInput_GivesEmptyStatistics()
    {
        Assert.Same(SampleStatistics.Empty, SampleStatistics.Compute([]));
        Assert.False(SampleStatistics.Empty.IsConsistent(1));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NonFiniteSamples_AreRejected(double bad)
    {
        Assert.Throws<ArgumentException>(() => SampleStatistics.Compute([1.0, bad]));
    }

    [Fact]
    public void Outliers_AreCountedWithTheModifiedZScore()
    {
        // MAD = 0.1: 20 is far beyond 3.5 robust deviations and more than 1 % of the median.
        double[] samples = [10.0, 10.1, 9.9, 10.0, 10.2, 9.8, 20.0];

        Assert.Equal(1, SampleStatistics.Compute(samples).OutlierCount);
    }

    [Fact]
    public void Outliers_AreNotCounted_WithFewSamplesOrNegligibleDeviation()
    {
        Assert.Equal(0, SampleStatistics.Compute([10.0, 10.1, 9.9, 50.0]).OutlierCount);

        // A deviation below 1 % of the median is timer noise, not an outlier.
        Assert.Equal(0, SampleStatistics.Compute([1000.0, 1000.001, 999.999, 1000.0, 1000.002, 1000.05]).OutlierCount);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(25, 2)]
    [InlineData(50, 3)]
    [InlineData(90, 4.6)]
    [InlineData(100, 5)]
    public void Percentile_InterpolatesLinearlyBetweenRanks(double percentile, double expected)
    {
        double[] sorted = [1, 2, 3, 4, 5];

        Assert.Equal(expected, SampleStatistics.Percentile(sorted, percentile), 12);
    }

    [Fact]
    public void IsConsistent_ComparesTheCoefficientOfVariation()
    {
        var stats = SampleStatistics.Compute([100.0, 102, 98]);

        Assert.True(stats.IsConsistent(0.05));
        Assert.False(stats.IsConsistent(0.01));
    }

    [Theory]
    [InlineData(1, 12.706)]
    [InlineData(30, 2.042)]
    [InlineData(35, 2.021)]
    [InlineData(1000, 1.960)]
    public void StudentT_ReturnsTabulatedCriticalValues(int degreesOfFreedom, double expected)
    {
        Assert.Equal(expected, StudentT.TwoSided95(degreesOfFreedom));
    }
}
