package io.github.hardwarebenchmark.java.core;

import java.io.File;

/** Environments for JVM tests (the Android-specific detection is not available off-device). */
public final class TestEnvironments {
    private TestEnvironments() {
    }

    public static EngineEnvironment mobile(Long availableBytes, CacheSizes caches, File storage) {
        return new EngineEnvironment(true, Math.max(2, Runtime.getRuntime().availableProcessors()), 8L << 30, availableBytes, caches,
                Runtime.getRuntime().maxMemory(), storage, 4096);
    }

    public static TestContext context(ExecutionProfile profile, EngineEnvironment environment) {
        return new TestContext(profile, environment, CancellationToken.NONE, environment.logicalProcessors, null, null);
    }
}
