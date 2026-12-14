package io.github.hardwarebenchmark.java.core;

import java.util.function.Consumer;
import java.util.function.DoubleConsumer;

public final class TestContext {
    public final ExecutionProfile profile;
    public final EngineEnvironment environment;
    public final CancellationToken token;
    public final int threadCount;
    /** Fraction of the current test done, 0..1. */
    public final DoubleConsumer progress;
    public final Consumer<String> log;

    public TestContext(ExecutionProfile profile, EngineEnvironment environment, CancellationToken token, int threadCount,
            DoubleConsumer progress, Consumer<String> log) {
        this.profile = profile;
        this.environment = environment;
        this.token = token;
        this.threadCount = threadCount;
        this.progress = progress != null ? progress : value -> { };
        this.log = log != null ? log : message -> { };
    }
}
