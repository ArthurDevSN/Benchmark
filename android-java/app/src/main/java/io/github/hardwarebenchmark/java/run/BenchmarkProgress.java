package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.TestResult;

/** Progress of a run. The overall fraction and the remaining time come from the test estimates corrected by the measured pace. */
public final class BenchmarkProgress {
    public enum Phase { Preparing, Running, Finishing, Completed }

    public final Phase phase;
    public final String message;
    public final String currentTestId;
    public final String currentTestName;
    public final BenchmarkCategory currentCategory;
    /** 1-based index of the current test among the runnable tests. */
    public final int testIndex;
    public final int testCount;
    public final double testFraction;
    public final double overallFraction;
    public final double elapsedSeconds;
    /** Null when unknown. */
    public final Double remainingSeconds;
    /** Set when a test has just finished. */
    public final TestResult completedTest;

    public BenchmarkProgress(Phase phase, String message, String currentTestId, String currentTestName, BenchmarkCategory currentCategory,
            int testIndex, int testCount, double testFraction, double overallFraction, double elapsedSeconds, Double remainingSeconds,
            TestResult completedTest) {
        this.phase = phase;
        this.message = message;
        this.currentTestId = currentTestId;
        this.currentTestName = currentTestName;
        this.currentCategory = currentCategory;
        this.testIndex = testIndex;
        this.testCount = testCount;
        this.testFraction = testFraction;
        this.overallFraction = overallFraction;
        this.elapsedSeconds = elapsedSeconds;
        this.remainingSeconds = remainingSeconds;
        this.completedTest = completedTest;
    }

    static BenchmarkProgress simple(Phase phase, String message, double overallFraction, double elapsedSeconds, Double remainingSeconds) {
        return new BenchmarkProgress(phase, message, null, null, null, 0, 0, 0, overallFraction, elapsedSeconds, remainingSeconds, null);
    }

    BenchmarkProgress withCompletedTest(TestResult result) {
        return new BenchmarkProgress(phase, message, currentTestId, currentTestName, currentCategory, testIndex, testCount, testFraction,
                overallFraction, elapsedSeconds, remainingSeconds, result);
    }
}
