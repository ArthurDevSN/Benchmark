package io.github.hardwarebenchmark.java.core;

import java.util.Arrays;
import java.util.List;

/** Summary of the iteration values: the same formulas as the .NET engine (median is the scoring value). */
public final class SampleStatistics {
    public static final int MINIMUM_SAMPLES_FOR_OUTLIERS = 5;
    public static final double OUTLIER_RELATIVE_FLOOR = 0.01;
    public static final SampleStatistics EMPTY = new SampleStatistics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    private static final double[] T95 = {
        12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228,
        2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086,
        2.080, 2.074, 2.069, 2.064, 2.060, 2.056, 2.052, 2.048, 2.045, 2.042,
    };

    public final int count;
    public final double mean;
    public final double median;
    public final double standardDeviation;
    public final double min;
    public final double max;
    public final double coefficientOfVariation;
    public final double confidenceLow95;
    public final double confidenceHigh95;
    public final int outlierCount;

    private SampleStatistics(int count, double mean, double median, double standardDeviation, double min, double max,
            double coefficientOfVariation, double confidenceLow95, double confidenceHigh95, int outlierCount) {
        this.count = count;
        this.mean = mean;
        this.median = median;
        this.standardDeviation = standardDeviation;
        this.min = min;
        this.max = max;
        this.coefficientOfVariation = coefficientOfVariation;
        this.confidenceLow95 = confidenceLow95;
        this.confidenceHigh95 = confidenceHigh95;
        this.outlierCount = outlierCount;
    }

    public boolean isConsistent(double maxCoefficientOfVariation) {
        return count > 0 && coefficientOfVariation <= maxCoefficientOfVariation;
    }

    public static SampleStatistics compute(List<Double> samples) {
        double[] values = new double[samples.size()];
        for (int i = 0; i < values.length; i++) {
            values[i] = samples.get(i);
        }
        return compute(values);
    }

    public static SampleStatistics compute(double[] samples) {
        if (samples.length == 0) {
            return EMPTY;
        }
        double[] sorted = samples.clone();
        for (double value : sorted) {
            if (Double.isNaN(value) || Double.isInfinite(value)) {
                throw new IllegalArgumentException("Samples must be finite numbers.");
            }
        }
        Arrays.sort(sorted);
        int n = sorted.length;
        double mean = 0;
        for (double value : sorted) {
            mean += value;
        }
        mean /= n;
        double sumSquares = 0;
        for (double value : sorted) {
            double d = value - mean;
            sumSquares += d * d;
        }
        double stdDev = n > 1 ? Math.sqrt(sumSquares / (n - 1)) : 0.0;
        double median = percentile(sorted, 50);
        double halfWidth = n > 1 ? twoSided95(n - 1) * stdDev / Math.sqrt(n) : 0.0;
        return new SampleStatistics(n, mean, median, stdDev, sorted[0], sorted[n - 1],
                mean != 0 ? stdDev / Math.abs(mean) : 0.0, mean - halfWidth, mean + halfWidth, countOutliers(sorted, median));
    }

    /** Linear interpolation between closest ranks (numpy's default, Excel PERCENTILE.INC). */
    public static double percentile(double[] sorted, double percentile) {
        if (sorted.length == 0) {
            throw new IllegalArgumentException("At least one value is required.");
        }
        if (percentile < 0 || percentile > 100) {
            throw new IllegalArgumentException("percentile");
        }
        if (sorted.length == 1) {
            return sorted[0];
        }
        double rank = percentile / 100.0 * (sorted.length - 1);
        int lower = (int) Math.floor(rank);
        int upper = (int) Math.ceil(rank);
        if (lower == upper) {
            return sorted[lower];
        }
        double fraction = rank - lower;
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * fraction);
    }

    public static double twoSided95(int degreesOfFreedom) {
        if (degreesOfFreedom < 1) {
            throw new IllegalArgumentException("degreesOfFreedom");
        }
        if (degreesOfFreedom <= 30) {
            return T95[degreesOfFreedom - 1];
        }
        if (degreesOfFreedom <= 40) {
            return 2.021;
        }
        if (degreesOfFreedom <= 60) {
            return 2.000;
        }
        return degreesOfFreedom <= 120 ? 1.980 : 1.960;
    }

    private static int countOutliers(double[] sorted, double median) {
        if (sorted.length < MINIMUM_SAMPLES_FOR_OUTLIERS) {
            return 0;
        }
        double[] deviations = new double[sorted.length];
        for (int i = 0; i < sorted.length; i++) {
            deviations[i] = Math.abs(sorted[i] - median);
        }
        Arrays.sort(deviations);
        double mad = percentile(deviations, 50);
        if (mad <= 0) {
            return 0;
        }
        int count = 0;
        for (double value : sorted) {
            double deviation = Math.abs(value - median);
            double modifiedZ = 0.6745 * deviation / mad;
            if (modifiedZ > 3.5 && deviation > OUTLIER_RELATIVE_FLOOR * Math.abs(median)) {
                count++;
            }
        }
        return count;
    }
}
