namespace HardwareBenchmark.Domain.Statistics;

/// <summary>
/// Descriptive statistics of the per-iteration values of one measurement.
/// The <see cref="Median"/> is the value used for scoring because it is robust against isolated
/// interference (background processes, scheduler hiccups).
/// </summary>
public sealed record SampleStatistics
{
    public int Count { get; init; }
    public double Mean { get; init; }
    public double Median { get; init; }

    /// <summary>Sample standard deviation (n - 1).</summary>
    public double StandardDeviation { get; init; }

    public double Min { get; init; }
    public double Max { get; init; }

    /// <summary>Standard deviation divided by the mean (0..1). 0 when the mean is 0.</summary>
    public double CoefficientOfVariation { get; init; }

    /// <summary>Lower bound of the two-sided 95 % confidence interval of the mean (Student's t). Equals the mean when n &lt; 2.</summary>
    public double ConfidenceLow95 { get; init; }

    public double ConfidenceHigh95 { get; init; }

    /// <summary>
    /// Samples whose modified z-score (median absolute deviation, Iglewicz–Hoaglin) exceeds 3.5 and that also differ
    /// from the median by more than <see cref="OutlierRelativeFloor"/>. Only computed with at least
    /// <see cref="MinimumSamplesForOutliers"/> samples: the test is not meaningful for smaller sets.
    /// </summary>
    public int OutlierCount { get; init; }

    public const int MinimumSamplesForOutliers = 5;

    /// <summary>Deviations below 1 % of the median are never reported as outliers (irrelevant for benchmarking).</summary>
    public const double OutlierRelativeFloor = 0.01;

    public static SampleStatistics Empty { get; } = new();

    public bool IsConsistent(double maxCoefficientOfVariation) =>
        Count > 0 && CoefficientOfVariation <= maxCoefficientOfVariation;

    public static SampleStatistics Compute(IReadOnlyList<double> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0)
        {
            return Empty;
        }

        var sorted = new double[samples.Count];
        for (var i = 0; i < sorted.Length; i++)
        {
            var value = samples[i];
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentException("Samples must be finite numbers.", nameof(samples));
            }

            sorted[i] = value;
        }

        Array.Sort(sorted);
        var n = sorted.Length;
        var mean = 0.0;
        foreach (var value in sorted)
        {
            mean += value;
        }

        mean /= n;

        var sumSquares = 0.0;
        foreach (var value in sorted)
        {
            var d = value - mean;
            sumSquares += d * d;
        }

        var stdDev = n > 1 ? Math.Sqrt(sumSquares / (n - 1)) : 0.0;
        var median = Percentile(sorted, 50);
        var halfWidth = n > 1 ? StudentT.TwoSided95(n - 1) * stdDev / Math.Sqrt(n) : 0.0;

        return new SampleStatistics
        {
            Count = n,
            Mean = mean,
            Median = median,
            StandardDeviation = stdDev,
            Min = sorted[0],
            Max = sorted[^1],
            CoefficientOfVariation = mean != 0 ? stdDev / Math.Abs(mean) : 0.0,
            ConfidenceLow95 = mean - halfWidth,
            ConfidenceHigh95 = mean + halfWidth,
            OutlierCount = CountOutliers(sorted, median),
        };
    }

    /// <summary>Percentile with linear interpolation between closest ranks (same definition as numpy's default).</summary>
    /// <param name="sorted">Values sorted in ascending order.</param>
    /// <param name="percentile">0..100.</param>
    public static double Percentile(ReadOnlySpan<double> sorted, double percentile)
    {
        if (sorted.IsEmpty)
        {
            throw new ArgumentException("At least one value is required.", nameof(sorted));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(percentile, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percentile, 100);
        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        var rank = percentile / 100.0 * (sorted.Length - 1);
        var lower = (int)Math.Floor(rank);
        var upper = (int)Math.Ceiling(rank);
        if (lower == upper)
        {
            return sorted[lower];
        }

        var fraction = rank - lower;
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * fraction);
    }

    private static int CountOutliers(double[] sorted, double median)
    {
        if (sorted.Length < MinimumSamplesForOutliers)
        {
            return 0;
        }

        var deviations = new double[sorted.Length];
        for (var i = 0; i < sorted.Length; i++)
        {
            deviations[i] = Math.Abs(sorted[i] - median);
        }

        Array.Sort(deviations);
        var mad = Percentile(deviations, 50);
        if (mad <= 0)
        {
            return 0;
        }

        var count = 0;
        foreach (var value in sorted)
        {
            var deviation = Math.Abs(value - median);
            var modifiedZ = 0.6745 * deviation / mad;
            if (modifiedZ > 3.5 && deviation > OutlierRelativeFloor * Math.Abs(median))
            {
                count++;
            }
        }

        return count;
    }
}

/// <summary>Critical values of Student's t distribution.</summary>
public static class StudentT
{
    // Two-sided 95 % critical values for 1..30 degrees of freedom.
    private static readonly double[] Table95 =
    [
        12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228,
        2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086,
        2.080, 2.074, 2.069, 2.064, 2.060, 2.056, 2.052, 2.048, 2.045, 2.042,
    ];

    public static double TwoSided95(int degreesOfFreedom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(degreesOfFreedom, 1);
        return degreesOfFreedom switch
        {
            <= 30 => Table95[degreesOfFreedom - 1],
            <= 40 => 2.021,
            <= 60 => 2.000,
            <= 120 => 1.980,
            _ => 1.960,
        };
    }
}
