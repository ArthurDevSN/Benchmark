package io.github.hardwarebenchmark.java.core;

/**
 * xoshiro256** seeded with SplitMix64: the same sequence as the .NET engine's DeterministicRandom, bit for bit, so that
 * every workload is generated from identical data.
 */
public final class DeterministicRandom {
    private long s0;
    private long s1;
    private long s2;
    private long s3;
    private long seedState;

    public DeterministicRandom(long seed) {
        seedState = seed;
        s0 = splitMix();
        s1 = splitMix();
        s2 = splitMix();
        s3 = splitMix();
    }

    public long nextLong() {
        long result = Long.rotateLeft(s1 * 5, 7) * 9;
        long t = s1 << 17;
        s2 ^= s0;
        s3 ^= s1;
        s1 ^= s2;
        s0 ^= s3;
        s2 ^= t;
        s3 = Long.rotateLeft(s3, 45);
        return result;
    }

    /** The high 32 bits as an unsigned value (0 .. 2^32 - 1). */
    public long nextUInt32() {
        return nextLong() >>> 32;
    }

    /** Uniform integer in [0, maxExclusive) by multiply-shift (Lemire), as in .NET. */
    public int nextInt(int maxExclusive) {
        if (maxExclusive <= 0) {
            throw new IllegalArgumentException("maxExclusive must be positive");
        }
        return (int) (((nextLong() >>> 32) * maxExclusive) >>> 32);
    }

    public double nextDouble() {
        return (double) (nextLong() >>> 11) * 0x1.0p-53;
    }

    public float nextFloat() {
        return (float) (nextLong() >>> 40) * (1.0f / 16777216f);
    }

    /** Fills the buffer with little-endian 64-bit values (the tail takes the low bytes of one more value). */
    public void fill(byte[] buffer, int offset, int length) {
        int i = 0;
        for (; i + 8 <= length; i += 8) {
            long value = nextLong();
            int p = offset + i;
            buffer[p] = (byte) value;
            buffer[p + 1] = (byte) (value >>> 8);
            buffer[p + 2] = (byte) (value >>> 16);
            buffer[p + 3] = (byte) (value >>> 24);
            buffer[p + 4] = (byte) (value >>> 32);
            buffer[p + 5] = (byte) (value >>> 40);
            buffer[p + 6] = (byte) (value >>> 48);
            buffer[p + 7] = (byte) (value >>> 56);
        }
        if (i < length) {
            long last = nextLong();
            for (; i < length; i++) {
                buffer[offset + i] = (byte) last;
                last >>>= 8;
            }
        }
    }

    private long splitMix() {
        long z = seedState += 0x9E3779B97F4A7C15L;
        z = (z ^ (z >>> 30)) * 0xBF58476D1CE4E5B9L;
        z = (z ^ (z >>> 27)) * 0x94D049BB133111EBL;
        return z ^ (z >>> 31);
    }
}
