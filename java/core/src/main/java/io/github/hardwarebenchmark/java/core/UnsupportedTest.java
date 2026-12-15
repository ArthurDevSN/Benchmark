package io.github.hardwarebenchmark.java.core;

/** A test of the .NET suite that this app cannot run on the platform; listed so the reason is reported. */
public final class UnsupportedTest implements BenchmarkTest {
    private final TestDefinition definition;
    private final String reason;

    public UnsupportedTest(TestDefinition definition, String reason) {
        this.definition = definition;
        this.reason = reason;
    }

    @Override
    public TestDefinition definition() {
        return definition;
    }

    @Override
    public Availability checkAvailability(EngineEnvironment environment) {
        return Availability.unsupported(reason);
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        return 0;
    }

    @Override
    public TestResult run(TestContext context) {
        throw new IllegalStateException(reason);
    }
}
