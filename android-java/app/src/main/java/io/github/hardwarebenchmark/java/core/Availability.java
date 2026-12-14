package io.github.hardwarebenchmark.java.core;

public final class Availability {
    public static final Availability SUPPORTED = new Availability(true, null);

    public final boolean supported;
    public final String reason;

    private Availability(boolean supported, String reason) {
        this.supported = supported;
        this.reason = reason;
    }

    public static Availability unsupported(String reason) {
        return new Availability(false, reason);
    }
}
