package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.DataSeries;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.SampleStatistics;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import java.util.List;
import java.util.Map;

/** Common plumbing of the storage tests (the .NET StorageTestBase): write budget claims and result assembly. */
abstract class StorageTestBase implements BenchmarkTest {
    private static final long MINIMUM_GRANT_BYTES = 16L << 20;

    protected final TestDefinition definition;
    protected final StorageSession session;
    /** Share of the write budget (after the test file) this test may use. 0 for read-only tests. */
    protected final double budgetShare;

    /** A measurement and the granted bytes it actually wrote. */
    static final class Outcome {
        final TestResult result;
        final long bytesWritten;

        Outcome(TestResult result, long bytesWritten) {
            this.result = result;
            this.bytesWritten = bytesWritten;
        }
    }

    StorageTestBase(TestDefinition definition, StorageSession session, double budgetShare) {
        this.definition = definition;
        this.session = session;
        this.budgetShare = budgetShare;
    }

    @Override
    public TestDefinition definition() {
        return definition;
    }

    @Override
    public Availability checkAvailability(EngineEnvironment environment) {
        return session.availability();
    }

    @Override
    public TestResult run(TestContext context) throws Exception {
        long begin = System.nanoTime();
        long grant = 0;
        try {
            if (budgetShare > 0) {
                long wanted = (long) (budgetShare * Math.max(0, session.writeBudgetBytes - session.fileSizeBytes));
                grant = session.claimBudget(wanted);
                if (grant < MINIMUM_GRANT_BYTES) {
                    session.releaseBudget(grant);
                    grant = 0;
                    return TestResult.notExecuted(definition, TestOutcome.Skipped,
                            "The storage write budget is exhausted (" + (session.writeBudgetBytes >> 20) + " MiB per run).");
                }
            }
            Outcome outcome = measure(context, grant);
            session.releaseBudget(grant - outcome.bytesWritten);
            grant = 0;
            outcome.result.durationSeconds = (System.nanoTime() - begin) / 1e9;
            return outcome.result;
        } finally {
            session.releaseBudget(grant);
        }
    }

    /** Runs the measurement. Returns the result and the number of granted bytes actually written. */
    protected abstract Outcome measure(TestContext context, long writeGrant) throws Exception;

    protected TestResult build(double[] samples, KernelValidation validation, List<SecondaryMetric> metrics, Map<String, String> parameters,
            Map<String, String> info, List<String> warnings, boolean scorable, int threads, List<DataSeries> series) {
        info.put("fileSystem", session.fileSystem != null ? session.fileSystem : "unknown");
        info.put("driveType", session.driveType != null ? session.driveType : "unknown");
        info.put("customTarget", "false");
        warnings.addAll(0, session.warnings);
        TestResult result = new TestResult(definition);
        result.scoreKindSuppressed = !(scorable && !session.ramBacked);
        result.threads = threads;
        result.setSamples(samples);
        result.setValidation(validation);
        result.secondaryMetrics.addAll(metrics);
        if (series != null) {
            result.series.addAll(series);
        }
        result.parameters.putAll(parameters);
        result.info.putAll(info);
        result.warnings.addAll(warnings);
        return result;
    }

    /** Seed of a test's offset streams: FNV-1a over its id, as in the .NET engine. */
    protected static long seedOf(String id) {
        return Hashing.fnvChars(id);
    }

    static double median(List<Double> values) {
        return values.isEmpty() ? 0 : SampleStatistics.compute(values).median;
    }

    static double[] toArray(List<Double> values) {
        double[] array = new double[values.size()];
        for (int i = 0; i < array.length; i++) {
            array[i] = values.get(i);
        }
        return array;
    }
}
