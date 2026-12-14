package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;

/** Hashing, rotations, 32-bit unsigned division, popcount and unpredictable branches (16 nominal ops per element). */
public final class IntegerKernel extends ComputeKernel {
    public static final int ELEMENTS = 16 * 1024;
    public static final int ROUNDS = 8;
    public static final int OPERATIONS_PER_ELEMENT = 16;

    private final long[] data = new long[ELEMENTS];

    public IntegerKernel() {
        DeterministicRandom random = new DeterministicRandom(0x1A7E6E5);
        for (int i = 0; i < data.length; i++) {
            data[i] = random.nextLong();
        }
        knownAnswer = KnownAnswers.INTEGER;
    }

    @Override
    public double workPerRepetition() {
        return (double) ELEMENTS * ROUNDS * OPERATIONS_PER_ELEMENT;
    }

    @Override
    protected long runOnce() {
        long[] data = this.data;
        long acc = 0x243F6A8885A308D3L;
        for (int round = 0; round < ROUNDS; round++) {
            long salt = (long) (round + 1) * 0x9E3779B97F4A7C15L;
            for (int i = 0; i < data.length; i++) {
                long x = data[i] ^ salt;
                x *= 0xD6E8FEB86659FD93L;
                x ^= x >>> 32;
                x = Long.rotateLeft(x, (int) (x & 31) + 1);
                long divisor = (x >>> 40) | 1;
                long quotient = (x & 0xFFFFFFFFL) / divisor;
                long bits = Long.bitCount(x);
                if ((x & 0x100) != 0) {
                    acc += quotient * bits;
                } else {
                    acc ^= quotient + Long.numberOfLeadingZeros(x | 1);
                }
                acc = (acc * 31) + x;
            }
        }
        return acc;
    }
}
