package io.github.hardwarebenchmark.java.core;

/** Outcome of a correctness check. Failed dominates; NotRun is neutral; Passed upgrades Unverified. */
public final class KernelValidation {
    public static final KernelValidation NOT_RUN = new KernelValidation(ValidationStatus.NotRun, null);
    public static final KernelValidation PASSED = new KernelValidation(ValidationStatus.Passed, null);
    public static final KernelValidation UNVERIFIED = new KernelValidation(ValidationStatus.Unverified, null);

    public final ValidationStatus status;
    public final String message;

    public KernelValidation(ValidationStatus status, String message) {
        this.status = status;
        this.message = message;
    }

    public static KernelValidation failed(String message) {
        return new KernelValidation(ValidationStatus.Failed, message);
    }

    public static KernelValidation combine(KernelValidation a, KernelValidation b) {
        if (a.status == ValidationStatus.Failed) {
            return a;
        }
        if (b.status == ValidationStatus.Failed) {
            return b;
        }
        if (a.status == ValidationStatus.NotRun) {
            return b;
        }
        if (b.status == ValidationStatus.NotRun) {
            return a;
        }
        return a.status == ValidationStatus.Passed || b.status == ValidationStatus.Passed
                ? PASSED
                : new KernelValidation(ValidationStatus.Unverified, a.message != null ? a.message : b.message);
    }
}
