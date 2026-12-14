package io.github.hardwarebenchmark.java.core;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Everything a test reports. The primary value is the median of the iteration values. */
public final class TestResult {
    public final TestDefinition definition;
    public TestOutcome outcome = TestOutcome.Completed;
    public String outcomeMessage;
    /** Worker threads that executed the workload (1 for tests that did not run, as in the .NET model). */
    public int threads = 1;
    public double[] samples = new double[0];
    public SampleStatistics statistics = SampleStatistics.EMPTY;
    public ValidationStatus validation = ValidationStatus.NotRun;
    public String validationMessage;
    public final Map<String, String> parameters = new LinkedHashMap<>();
    public final Map<String, String> info = new LinkedHashMap<>();
    public final List<SecondaryMetric> secondaryMetrics = new ArrayList<>();
    public final List<DataSeries> series = new ArrayList<>();
    public final List<String> warnings = new ArrayList<>();
    public double durationSeconds;
    /** Score against the HBS-1 reference (1000 = reference system); null when not scorable. */
    public Double score;
    /** Overrides the definition's score group (null = not scored), for example on a RAM-backed storage target. */
    public boolean scoreKindSuppressed;

    public TestResult(TestDefinition definition) {
        this.definition = definition;
    }

    public static TestResult notExecuted(TestDefinition definition, TestOutcome outcome, String message) {
        TestResult result = new TestResult(definition);
        result.outcome = outcome;
        result.outcomeMessage = message;
        return result;
    }

    public void setSamples(double[] values) {
        samples = values.clone();
        statistics = SampleStatistics.compute(values);
    }

    public void setValidation(KernelValidation value) {
        validation = value.status;
        validationMessage = value.message;
    }

    public double value() {
        return statistics.median;
    }

    public ScoreKind scoreKind() {
        return scoreKindSuppressed ? null : definition.scoreKind;
    }

    public boolean isScorable() {
        return outcome == TestOutcome.Completed
                && scoreKind() != null
                && definition.workloadClass == WorkloadClass.Portable
                && (validation == ValidationStatus.Passed || validation == ValidationStatus.Unverified)
                && statistics.count > 0
                && value() > 0;
    }
}
