package io.github.hardwarebenchmark.java.core;

public interface BenchmarkTest {
    TestDefinition definition();

    Availability checkAvailability(EngineEnvironment environment);

    double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment);

    /** Runs the test on the calling thread (never the UI thread). */
    TestResult run(TestContext context) throws Exception;
}
