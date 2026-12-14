package io.github.hardwarebenchmark.java.core;

import java.util.ArrayList;
import java.util.List;
import java.util.function.Consumer;
import java.util.function.DoubleConsumer;

/**
 * Measures a kernel exactly like the .NET KernelRunner: kernels are created on their worker threads, warmed up with
 * single repetitions (which also lets the JIT compile them), then timed for a fixed number of iterations whose
 * repetition count targets the profile's iteration time.
 */
public final class KernelRunner {
    private KernelRunner() {
    }

    public static final class Measurement {
        public final double[] iterationValues;
        public final int repetitions;
        public final double secondsPerRepetition;
        public final KernelValidation validation;
        public final int threads;
        public final double warmUpSeconds;
        public final double preparationSeconds;
        public final long gcCollections;
        public final List<String> warnings;

        Measurement(double[] iterationValues, int repetitions, double secondsPerRepetition, KernelValidation validation,
                int threads, double warmUpSeconds, double preparationSeconds, long gcCollections, List<String> warnings) {
            this.iterationValues = iterationValues;
            this.repetitions = repetitions;
            this.secondsPerRepetition = secondsPerRepetition;
            this.validation = validation;
            this.threads = threads;
            this.warmUpSeconds = warmUpSeconds;
            this.preparationSeconds = preparationSeconds;
            this.gcCollections = gcCollections;
            this.warnings = warnings;
        }
    }

    public static Measurement measure(KernelSpec spec, int threads, ExecutionProfile profile, DoubleConsumer progress,
            Consumer<String> log, CancellationToken token) {
        if (threads < 1) {
            throw new IllegalArgumentException("threads");
        }
        boolean shared = spec.parallelism == KernelSpec.Parallelism.SharedWork;
        int workerCount = shared ? 1 : threads;
        Kernel[] kernels = new Kernel[workerCount];
        List<String> warnings = new ArrayList<>();
        try (WorkerGroup group = new WorkerGroup(workerCount)) {
            try {
                long prepareStart = System.nanoTime();
                group.run(w -> {
                    kernels[w] = spec.factory.create(new KernelSpec.CreationContext(w, workerCount, threads, token));
                    return 0;
                });
                double preparation = (System.nanoTime() - prepareStart) / 1e9;
                collectGarbage();
                token.throwIfCancellationRequested();

                // Warm-up with single repetitions; also establishes the determinism reference of each kernel.
                KernelValidation validation = KernelValidation.NOT_RUN;
                long warmStart = System.nanoTime();
                int warmRuns = 0;
                long lastNanos;
                double warmElapsed;
                do {
                    lastNanos = group.run(w -> kernels[w].execute(1, token));
                    validation = KernelValidation.combine(validation, validateWorkers(kernels, group.results(), 1));
                    warmRuns++;
                    warmElapsed = (System.nanoTime() - warmStart) / 1e9;
                    progress.accept(Math.min(0.2, 0.2 * warmElapsed / Math.max(1e-3, profile.warmUpSeconds)));
                } while ((warmElapsed < profile.warmUpSeconds || warmRuns < 2) && warmRuns < 100_000);
                double warmUpSeconds = (System.nanoTime() - warmStart) / 1e9;

                double secondsPerRep = Math.max(lastNanos / 1e9, 1e-7);
                int repetitions = (int) Math.max(1, Math.min(10_000_000, Math.ceil(profile.targetIterationSeconds / secondsPerRep)));
                double workPerIteration = 0;
                for (Kernel kernel : kernels) {
                    workPerIteration += kernel.workPerRepetition();
                }
                workPerIteration *= repetitions;

                double[] values = new double[profile.iterations];
                long gcBefore = RuntimeHooks.gcCount();
                for (int i = 0; i < profile.iterations; i++) {
                    token.throwIfCancellationRequested();
                    long nanos = group.run(w -> kernels[w].execute(repetitions, token));
                    double seconds = nanos / 1e9;
                    values[i] = spec.timePerUnitScale != null
                            ? seconds / workPerIteration * spec.timePerUnitScale
                            : workPerIteration / seconds / spec.unitDivisor;
                    validation = KernelValidation.combine(validation, validateWorkers(kernels, group.results(), repetitions));
                    progress.accept(0.2 + (0.8 * (i + 1) / profile.iterations));
                }
                long gcAfter = RuntimeHooks.gcCount();
                long gcDuring = gcBefore >= 0 && gcAfter >= 0 ? gcAfter - gcBefore : -1;
                if (gcDuring > 0 && !spec.allocatesByDesign) {
                    warnings.add(gcDuring + " garbage collection(s) occurred during the measured iterations.");
                }
                for (Kernel kernel : kernels) {
                    validation = KernelValidation.combine(validation, kernel.validateOutput());
                }
                if (validation.status == ValidationStatus.Failed) {
                    log.accept("Validation failed: " + validation.message);
                }
                return new Measurement(values, repetitions, secondsPerRep, validation, threads, warmUpSeconds, preparation,
                        gcDuring, warnings);
            } finally {
                for (Kernel kernel : kernels) {
                    if (kernel != null) {
                        kernel.close();
                    }
                }
            }
        }
    }

    /** Full garbage collection before measuring, as the .NET engine does (GC.Collect + finalizers + GC.Collect). */
    @SuppressWarnings("deprecation")
    public static void collectGarbage() {
        System.gc();
        System.runFinalization();
        System.gc();
    }

    private static KernelValidation validateWorkers(Kernel[] kernels, long[] results, int repetitions) {
        KernelValidation validation = KernelValidation.NOT_RUN;
        for (int w = 0; w < kernels.length; w++) {
            validation = KernelValidation.combine(validation, kernels[w].validateChecksum(results[w], repetitions));
        }
        // Every worker performs the same work on identical input: results must agree.
        for (int w = 1; w < kernels.length; w++) {
            if (results[w] != results[0]) {
                return KernelValidation.failed("Worker " + w + " produced a different result than worker 0 (possible core instability).");
            }
        }
        return validation;
    }
}
