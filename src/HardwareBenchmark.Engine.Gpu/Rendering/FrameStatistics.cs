using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Engine.Gpu.Rendering;

/// <summary>
/// Frame-rate metrics of a measured frame sequence:
/// <list type="bullet">
/// <item>iteration values: the frames are split into consecutive groups of equal count; each group's rate is
/// frames / Σ frame time (the per-iteration samples used for median, CV and confidence interval);</item>
/// <item>average rate: all frames / total time;</item>
/// <item>frame-time percentiles by linear interpolation between closest ranks;</item>
/// <item>1 % / 0.1 % low: the rate equivalent of the mean time of the slowest 1 % / 0.1 % of frames, reported only
/// with at least 100 / 1000 frames.</item>
/// </list>
/// </summary>
internal sealed class FrameStatistics
{
    private const int MaxSeriesPoints = 500;

    private FrameStatistics()
    {
    }

    public required IReadOnlyList<double> IterationRates { get; init; }
    public required double AverageRate { get; init; }
    public required int Frames { get; init; }
    public required double P50Ms { get; init; }
    public required double P90Ms { get; init; }
    public required double P95Ms { get; init; }
    public required double P99Ms { get; init; }
    public required double P999Ms { get; init; }
    public required double MaxMs { get; init; }
    public double? OnePercentLow { get; init; }
    public double? PointOnePercentLow { get; init; }

    /// <summary>Frame times in milliseconds; above <see cref="MaxSeriesPoints"/> frames, the slowest frame of each bucket.</summary>
    public required DataSeries FrameTimeSeries { get; init; }

    public static FrameStatistics Compute(IReadOnlyList<double> frameSeconds, int iterations)
    {
        ArgumentNullException.ThrowIfNull(frameSeconds);
        if (frameSeconds.Count == 0)
        {
            throw new ArgumentException("At least one frame is required.", nameof(frameSeconds));
        }

        var groups = Math.Clamp(iterations, 1, frameSeconds.Count);
        var rates = new double[groups];
        for (var g = 0; g < groups; g++)
        {
            var start = g * frameSeconds.Count / groups;
            var end = (g + 1) * frameSeconds.Count / groups;
            double sum = 0;
            for (var i = start; i < end; i++)
            {
                sum += frameSeconds[i];
            }

            rates[g] = (end - start) / Math.Max(sum, 1e-9);
        }

        var sorted = frameSeconds.Select(s => s * 1000).ToArray();
        Array.Sort(sorted);
        var total = frameSeconds.Sum();
        return new FrameStatistics
        {
            IterationRates = rates,
            AverageRate = frameSeconds.Count / Math.Max(total, 1e-9),
            Frames = frameSeconds.Count,
            P50Ms = Percentile(sorted, 0.50),
            P90Ms = Percentile(sorted, 0.90),
            P95Ms = Percentile(sorted, 0.95),
            P99Ms = Percentile(sorted, 0.99),
            P999Ms = Percentile(sorted, 0.999),
            MaxMs = sorted[^1],
            OnePercentLow = sorted.Length >= 100 ? Low(sorted, 0.01) : null,
            PointOnePercentLow = sorted.Length >= 1000 ? Low(sorted, 0.001) : null,
            FrameTimeSeries = Series(frameSeconds),
        };
    }

    /// <summary>Linear interpolation between closest ranks (the same definition as Excel's PERCENTILE.INC).</summary>
    public static double Percentile(double[] sorted, double fraction)
    {
        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        var position = fraction * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(lower + 1, sorted.Length - 1);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }

    /// <summary>Rate of the mean of the slowest <paramref name="fraction"/> of frames (at least one frame).</summary>
    public static double Low(double[] sortedMs, double fraction)
    {
        var count = Math.Max(1, (int)Math.Ceiling(sortedMs.Length * fraction));
        double sum = 0;
        for (var i = sortedMs.Length - count; i < sortedMs.Length; i++)
        {
            sum += sortedMs[i];
        }

        return 1000.0 / (sum / count);
    }

    /// <summary>Secondary metrics in frames per second and milliseconds (frame tests).</summary>
    public IReadOnlyList<SecondaryMetric> FrameMetrics()
    {
        var list = new List<SecondaryMetric>
        {
            new("fps.average", "Average FPS", AverageRate, "FPS"),
        };
        if (OnePercentLow is { } low)
        {
            list.Add(new SecondaryMetric("fps.low1", "1% low FPS", low, "FPS"));
        }

        if (PointOnePercentLow is { } lower)
        {
            list.Add(new SecondaryMetric("fps.low01", "0.1% low FPS", lower, "FPS"));
        }

        list.Add(new SecondaryMetric("frametime.p50", "Frame time P50", P50Ms, "ms", MetricDirection.LowerIsBetter));
        list.Add(new SecondaryMetric("frametime.p90", "Frame time P90", P90Ms, "ms", MetricDirection.LowerIsBetter));
        list.Add(new SecondaryMetric("frametime.p95", "Frame time P95", P95Ms, "ms", MetricDirection.LowerIsBetter));
        list.Add(new SecondaryMetric("frametime.p99", "Frame time P99", P99Ms, "ms", MetricDirection.LowerIsBetter));
        if (Frames >= 1000)
        {
            list.Add(new SecondaryMetric("frametime.p999", "Frame time P99.9", P999Ms, "ms", MetricDirection.LowerIsBetter));
        }

        list.Add(new SecondaryMetric("frametime.max", "Slowest frame", MaxMs, "ms", MetricDirection.LowerIsBetter));
        return list;
    }

    private static DataSeries Series(IReadOnlyList<double> frameSeconds)
    {
        var bucket = Math.Max(1, (int)Math.Ceiling(frameSeconds.Count / (double)MaxSeriesPoints));
        var points = new List<DataPoint>(Math.Min(frameSeconds.Count, MaxSeriesPoints));
        for (var start = 0; start < frameSeconds.Count; start += bucket)
        {
            var end = Math.Min(start + bucket, frameSeconds.Count);
            var worst = 0.0;
            for (var i = start; i < end; i++)
            {
                worst = Math.Max(worst, frameSeconds[i]);
            }

            points.Add(new DataPoint(start, worst * 1000));
        }

        return new DataSeries
        {
            Key = "frametimes",
            Name = bucket == 1 ? "Frame time" : $"Frame time (slowest of every {bucket} frames)",
            XUnit = "frame",
            YUnit = "ms",
            Points = points,
        };
    }
}
