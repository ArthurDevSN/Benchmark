package io.github.hardwarebenchmark.java.core;

import java.util.function.LongSupplier;

/** Platform services the portable core cannot reach by itself (the Android app installs them at start-up). */
public final class RuntimeHooks {
    /** Number of garbage collections so far, or -1 when unknown. */
    public static volatile LongSupplier gcCount = () -> -1;

    private RuntimeHooks() {
    }

    public static long gcCount() {
        return gcCount.getAsLong();
    }
}
