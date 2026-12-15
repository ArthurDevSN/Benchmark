package io.github.hardwarebenchmark.java.gpu;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

import io.github.hardwarebenchmark.java.core.DataSeries;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;

/**
 * Frame-rate metrics of a measured frame sequence:
 * <ul>
 * <li>iteration values: the frames are split into consecutive groups of equal count; each group's rate is
 * frames / Σ frame time (the per-iteration samples used for median, CV and confidence interval);</li>
 * <li>average rate: all frames / total time;</li>
 * <li>frame-time percentiles by linear interpolation between closest ranks;</li>
 * <li>1 % / 0.1 % low: the rate equivalent of the mean time of the slowest 1 % / 0.1 % of frames, reported only with
 * at least 100 / 1000 frames.</li>
 * </ul>
 */
final class FrameStatistics {
    private static final int MAX_SERIES_POINTS = 500;

    final double[] iterationRates;
    final double averageRate;
    final int frames;
    final double p50Ms;
    final double p90Ms;
    final double p95Ms;
    final double p99Ms;
    final double p999Ms;
    final double maxMs;
    final Double onePercentLow;
    final Double pointOnePercentLow;

    /** Frame times in milliseconds; above 500 frames, the slowest frame of each bucket. */
    final DataSeries frameTimeSeries;

    private FrameStatistics(double[] iterationRates, double averageRate, int frames, double[] sortedMs, DataSeries series) {
        this.iterationRates = iterationRates;
        this.averageRate = averageRate;
        this.frames = frames;
        p50Ms = percentile(sortedMs, 0.50);
        p90Ms = percentile(sortedMs, 0.90);
        p95Ms = percentile(sortedMs, 0.95);
        p99Ms = percentile(sortedMs, 0.99);
        p999Ms = percentile(sortedMs, 0.999);
        maxMs = sortedMs[sortedMs.length - 1];
        onePercentLow = sortedMs.length >= 100 ? low(sortedMs, 0.01) : null;
        pointOnePercentLow = sortedMs.length >= 1000 ? low(sortedMs, 0.001) : null;
        frameTimeSeries = series;
    }

    static FrameStatistics compute(double[] frameSeconds, int iterations) {
        if (frameSeconds.length == 0) {
            throw new IllegalArgumentException("At least one frame is required.");
        }

        int count = frameSeconds.length;
        int groups = Math.max(1, Math.min(iterations, count));
        double[] rates = new double[groups];
        for (int g = 0; g < groups; g++) {
            int start = (int) ((long) g * count / groups);
            int end = (int) ((long) (g + 1) * count / groups);
            double sum = 0;
            for (int i = start; i < end; i++) {
                sum += frameSeconds[i];
            }
            rates[g] = (end - start) / Math.max(sum, 1e-9);
        }

        double[] sorted = new double[count];
        double total = 0;
        for (int i = 0; i < count; i++) {
            sorted[i] = frameSeconds[i] * 1000;
            total += frameSeconds[i];
        }
        Arrays.sort(sorted);
        return new FrameStatistics(rates, count / Math.max(total, 1e-9), count, sorted, series(frameSeconds));
    }

    /** Linear interpolation between closest ranks (the same definition as Excel's PERCENTILE.INC). */
    static double percentile(double[] sorted, double fraction) {
        if (sorted.length == 1) {
            return sorted[0];
        }
        double position = fraction * (sorted.length - 1);
        int lower = (int) Math.floor(position);
        int upper = Math.min(lower + 1, sorted.length - 1);
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
    }

    /** Rate of the mean of the slowest {@code fraction} of frames (at least one frame). */
    static double low(double[] sortedMs, double fraction) {
        int count = Math.max(1, (int) Math.ceil(sortedMs.length * fraction));
        double sum = 0;
        for (int i = sortedMs.length - count; i < sortedMs.length; i++) {
            sum += sortedMs[i];
        }
        return 1000.0 / (sum / count);
    }

    /** Secondary metrics in frames per second and milliseconds (frame tests). */
    List<SecondaryMetric> frameMetrics() {
        List<SecondaryMetric> list = new ArrayList<>();
        list.add(new SecondaryMetric("fps.average", "Average FPS", averageRate, "FPS"));
        if (onePercentLow != null) {
            list.add(new SecondaryMetric("fps.low1", "1% low FPS", onePercentLow, "FPS"));
        }
        if (pointOnePercentLow != null) {
            list.add(new SecondaryMetric("fps.low01", "0.1% low FPS", pointOnePercentLow, "FPS"));
        }
        list.add(new SecondaryMetric("frametime.p50", "Frame time P50", p50Ms, "ms", MetricDirection.LowerIsBetter));
        list.add(new SecondaryMetric("frametime.p90", "Frame time P90", p90Ms, "ms", MetricDirection.LowerIsBetter));
        list.add(new SecondaryMetric("frametime.p95", "Frame time P95", p95Ms, "ms", MetricDirection.LowerIsBetter));
        list.add(new SecondaryMetric("frametime.p99", "Frame time P99", p99Ms, "ms", MetricDirection.LowerIsBetter));
        if (frames >= 1000) {
            list.add(new SecondaryMetric("frametime.p999", "Frame time P99.9", p999Ms, "ms", MetricDirection.LowerIsBetter));
        }
        list.add(new SecondaryMetric("frametime.max", "Slowest frame", maxMs, "ms", MetricDirection.LowerIsBetter));
        return list;
    }

    private static DataSeries series(double[] frameSeconds) {
        int bucket = Math.max(1, (int) Math.ceil(frameSeconds.length / (double) MAX_SERIES_POINTS));
        List<double[]> points = new ArrayList<>(Math.min(frameSeconds.length, MAX_SERIES_POINTS));
        for (int start = 0; start < frameSeconds.length; start += bucket) {
            int end = Math.min(start + bucket, frameSeconds.length);
            double worst = 0;
            for (int i = start; i < end; i++) {
                worst = Math.max(worst, frameSeconds[i]);
            }
            points.add(new double[] {start, worst * 1000});
        }
        String name = bucket == 1 ? "Frame time" : "Frame time (slowest of every " + bucket + " frames)";
        return new DataSeries("frametimes", name, "frame", "ms", points);
    }
}
