package io.github.hardwarebenchmark.java.core;

import java.util.Map;
import java.util.function.Function;

/** A test made of one kernel (one copy per thread, or one shared kernel), measured by {@link KernelRunner}. */
public final class KernelTest implements BenchmarkTest {
    private final TestDefinition definition;
    private final KernelSpec spec;
    private final Function<EngineEnvironment, Availability> availability;
    private final double nominalSecondsPerRepetition;

    public KernelTest(TestDefinition definition, KernelSpec spec, Function<EngineEnvironment, Availability> availability,
            double nominalSecondsPerRepetition) {
        this.definition = definition;
        this.spec = spec;
        this.availability = availability;
        this.nominalSecondsPerRepetition = nominalSecondsPerRepetition;
    }

    public KernelTest(TestDefinition definition, KernelSpec spec) {
        this(definition, spec, null, 0.005);
    }

    @Override
    public TestDefinition definition() {
        return definition;
    }

    @Override
    public Availability checkAvailability(EngineEnvironment environment) {
        return availability != null ? availability.apply(environment) : Availability.SUPPORTED;
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        return profile.warmUpSeconds + (profile.targetIterationSeconds * profile.iterations) + (nominalSecondsPerRepetition * 4);
    }

    @Override
    public TestResult run(TestContext context) {
        long start = System.nanoTime();
        int threads = definition.threading == ThreadingMode.SingleThread ? 1 : Math.max(1, context.threadCount);
        KernelRunner.Measurement measurement = KernelRunner.measure(spec, threads, context.profile, context.progress,
                context.log, context.token);
        TestResult result = new TestResult(definition);
        result.threads = measurement.threads;
        result.setSamples(measurement.iterationValues);
        result.setValidation(measurement.validation);
        result.warnings.addAll(spec.warnings);
        result.warnings.addAll(measurement.warnings);
        addConsistencyWarnings(result, context.profile);
        result.info.put("repetitionsPerIteration", Integer.toString(measurement.repetitions));
        result.info.put("secondsPerRepetition", Fmt.g6(measurement.secondsPerRepetition));
        result.info.put("warmUpSeconds", Fmt.f(measurement.warmUpSeconds, 3));
        result.info.put("preparationSeconds", Fmt.f(measurement.preparationSeconds, 3));
        result.info.put("pinnedThreads", "0");
        result.info.put("parallelism", spec.parallelism.name());
        result.info.put("gcCollections", measurement.gcCollections >= 0 ? Long.toString(measurement.gcCollections) : "unknown");
        for (Map.Entry<String, String> pair : spec.info.entrySet()) {
            result.info.put(pair.getKey(), pair.getValue());
        }
        result.parameters.putAll(spec.parameters);
        result.durationSeconds = (System.nanoTime() - start) / 1e9;
        return result;
    }

    /** The coefficient-of-variation and outlier warnings every measured test adds. */
    public static void addConsistencyWarnings(TestResult result, ExecutionProfile profile) {
        SampleStatistics statistics = result.statistics;
        if (!statistics.isConsistent(profile.maxCoefficientOfVariation)) {
            result.warnings.add("Inconsistent result: coefficient of variation " + Fmt.percent(statistics.coefficientOfVariation, 1)
                    + " exceeds " + Fmt.percent(profile.maxCoefficientOfVariation, 0) + ".");
        }
        if (statistics.outlierCount > 0) {
            result.warnings.add(statistics.outlierCount + " outlier iteration(s) detected (median is used for scoring).");
        }
    }
}
