package io.github.hardwarebenchmark.java.core;

/** Durations and sizes of a run, identical to the .NET engine's Quick / Standard / Extended profiles. */
public final class ExecutionProfile {
    public final BenchmarkMode mode;
    public final double warmUpSeconds;
    public final double targetIterationSeconds;
    public final int iterations;
    public final double maxCoefficientOfVariation;
    public final double gpuWarmUpSeconds;
    public final double gpuTestSeconds;
    public final long storageFileSizeBytes;
    public final long storageWriteBudgetBytes;
    public final double storageRandomIterationSeconds;
    public final int storageIterations;
    public final long memorySweepMaxBytes;
    public final boolean includeDeepAnalysis;

    private ExecutionProfile(BenchmarkMode mode, double warmUpSeconds, double targetIterationSeconds, int iterations,
            double maxCoefficientOfVariation, double gpuWarmUpSeconds, double gpuTestSeconds, long storageFileSizeBytes,
            long storageWriteBudgetBytes, double storageRandomIterationSeconds, int storageIterations,
            long memorySweepMaxBytes, boolean includeDeepAnalysis) {
        this.mode = mode;
        this.warmUpSeconds = warmUpSeconds;
        this.targetIterationSeconds = targetIterationSeconds;
        this.iterations = iterations;
        this.maxCoefficientOfVariation = maxCoefficientOfVariation;
        this.gpuWarmUpSeconds = gpuWarmUpSeconds;
        this.gpuTestSeconds = gpuTestSeconds;
        this.storageFileSizeBytes = storageFileSizeBytes;
        this.storageWriteBudgetBytes = storageWriteBudgetBytes;
        this.storageRandomIterationSeconds = storageRandomIterationSeconds;
        this.storageIterations = storageIterations;
        this.memorySweepMaxBytes = memorySweepMaxBytes;
        this.includeDeepAnalysis = includeDeepAnalysis;
    }

    public static final ExecutionProfile QUICK = new ExecutionProfile(BenchmarkMode.Quick, 0.25, 0.2, 3, 0.08, 1, 4,
            128L << 20, 2L << 30, 0.75, 3, 64L << 20, false);
    public static final ExecutionProfile STANDARD = new ExecutionProfile(BenchmarkMode.Standard, 1, 0.5, 5, 0.05, 2, 12,
            512L << 20, 6L << 30, 2, 5, 256L << 20, false);
    public static final ExecutionProfile EXTENDED = new ExecutionProfile(BenchmarkMode.Extended, 2, 1, 10, 0.05, 3, 45,
            1L << 30, 16L << 30, 4, 8, 1L << 30, true);

    public static ExecutionProfile of(BenchmarkMode mode) {
        switch (mode) {
            case Quick:
                return QUICK;
            case Extended:
                return EXTENDED;
            default:
                return STANDARD;
        }
    }

    /** The same profile with another iteration count (the thread scaling test uses 3). */
    public ExecutionProfile withIterations(int count) {
        return new ExecutionProfile(mode, warmUpSeconds, targetIterationSeconds, count, maxCoefficientOfVariation,
                gpuWarmUpSeconds, gpuTestSeconds, storageFileSizeBytes, storageWriteBudgetBytes,
                storageRandomIterationSeconds, storageIterations, memorySweepMaxBytes, includeDeepAnalysis);
    }

    /** A profile with shorter timings for unit tests (same structure). */
    public static ExecutionProfile forTests(int iterations) {
        return new ExecutionProfile(BenchmarkMode.Quick, 0.01, 0.01, iterations, 0.5, 0.05, 0.2,
                64L << 20, 1L << 30, 0.05, iterations, 1L << 20, false);
    }
}
