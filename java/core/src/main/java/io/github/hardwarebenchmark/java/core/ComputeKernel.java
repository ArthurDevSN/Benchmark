package io.github.hardwarebenchmark.java.core;

/**
 * Base of the deterministic kernels: the checksum of one repetition is a known answer (verified against the .NET
 * engine), or else the first observed value becomes the determinism reference.
 */
public abstract class ComputeKernel implements Kernel {
    private Long observedPerRepetition;

    /** The checksum of one repetition when it is known in advance (integer-exact kernels); null otherwise. */
    protected Long knownAnswer;

    protected abstract long runOnce();

    @Override
    public long execute(int repetitions, CancellationToken token) {
        long sum = 0;
        for (int i = 0; i < repetitions; i++) {
            token.throwIfCancellationRequested();
            sum += runOnce();
        }
        return sum;
    }

    @Override
    public KernelValidation validateChecksum(long checksum, int repetitions) {
        if (knownAnswer != null) {
            long expected = knownAnswer * repetitions;
            return checksum == expected
                    ? KernelValidation.PASSED
                    : KernelValidation.failed("Checksum mismatch: expected " + Hashing.hex16(expected) + ", got " + Hashing.hex16(checksum) + ".");
        }
        if (observedPerRepetition == null) {
            if (repetitions == 1) {
                observedPerRepetition = checksum;
            }
            return KernelValidation.UNVERIFIED;
        }
        return checksum == observedPerRepetition * repetitions
                ? KernelValidation.UNVERIFIED
                : KernelValidation.failed("Non-deterministic result between repetitions (possible hardware instability).");
    }

    @Override
    public KernelValidation validateOutput() {
        return knownAnswer == null ? KernelValidation.UNVERIFIED : KernelValidation.PASSED;
    }

    protected static long mix(long hash, long value) {
        return Hashing.mix(hash, value);
    }
}
