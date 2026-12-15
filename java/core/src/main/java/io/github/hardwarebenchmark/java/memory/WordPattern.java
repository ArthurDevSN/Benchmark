package io.github.hardwarebenchmark.java.memory;

/**
 * Data pattern shared by the bandwidth kernels (the .NET WordPattern): word {@code i} holds {@code i·K + add}
 * (wrapping). Its sum has a closed form, so loaded data can be verified without re-reading memory through the same
 * code path. Buffers are {@code long[]}: ART allocates large primitive arrays in its large object space, where the
 * garbage collector never moves or scans them (the role the .NET engine gives to native memory).
 */
public final class WordPattern {
    public static final long K = 0x9E3779B97F4A7C15L;

    /** Bytes of one unrolled loop step; the .NET engine uses 8 vectors (128 bytes with ARM's 128-bit vectors). */
    public static final int BLOCK_BYTES = 128;

    /** Width of one load or store of these kernels: ART compiles them to scalar 64-bit accesses. */
    public static final int LOAD_BITS = 64;

    private WordPattern() {
    }

    /** Σ (i·K + add) for i in [0, words), modulo 2^64. */
    public static long expectedSum(long words, long add) {
        // n(n-1)/2 exactly modulo 2^64: halve the even factor first.
        long triangle = (words & 1) == 0 ? (words >>> 1) * (words - 1) : words * ((words - 1) >>> 1);
        return (triangle * K) + (words * add);
    }

    public static long expectedSum(long words) {
        return expectedSum(words, 0);
    }

    /** Sums {@code passes} passes over the buffer with eight independent accumulators. */
    public static long readPasses(long[] d, long passes) {
        long a0 = 0;
        long a1 = 0;
        long a2 = 0;
        long a3 = 0;
        long a4 = 0;
        long a5 = 0;
        long a6 = 0;
        long a7 = 0;
        final int end = d.length - 7;
        for (long pass = 0; pass < passes; pass++) {
            for (int i = 0; i < end; i += 8) {
                a0 += d[i];
                a1 += d[i + 1];
                a2 += d[i + 2];
                a3 += d[i + 3];
                a4 += d[i + 4];
                a5 += d[i + 5];
                a6 += d[i + 6];
                a7 += d[i + 7];
            }
        }
        return ((a0 + a1) + (a2 + a3)) + ((a4 + a5) + (a6 + a7));
    }

    /** Writes the pattern with {@code add}, eight running values per loop step (no multiplication per word). */
    public static void writePass(long[] d, long add) {
        long v0 = add;
        long v1 = K + add;
        long v2 = (2 * K) + add;
        long v3 = (3 * K) + add;
        long v4 = (4 * K) + add;
        long v5 = (5 * K) + add;
        long v6 = (6 * K) + add;
        long v7 = (7 * K) + add;
        final long step = 8 * K;
        final int end = d.length - 7;
        for (int i = 0; i < end; i += 8) {
            d[i] = v0;
            d[i + 1] = v1;
            d[i + 2] = v2;
            d[i + 3] = v3;
            d[i + 4] = v4;
            d[i + 5] = v5;
            d[i + 6] = v6;
            d[i + 7] = v7;
            v0 += step;
            v1 += step;
            v2 += step;
            v3 += step;
            v4 += step;
            v5 += step;
            v6 += step;
            v7 += step;
        }
    }

    /** Element-wise copy loop (ART vectorizes this simple loop with 128-bit loads and stores). */
    public static void copyPass(long[] source, long[] destination) {
        final int n = Math.min(source.length, destination.length);
        for (int i = 0; i < n; i++) {
            destination[i] = source[i];
        }
    }

    /** Plain scalar sum used by validations (a different code path than {@link #readPasses}). */
    public static long scalarSum(long[] d) {
        long sum = 0;
        for (long value : d) {
            sum += value;
        }
        return sum;
    }

    /** Rounds a byte count down to whole unrolled blocks (at least one block). */
    public static long alignBytes(long bytes) {
        return Math.max(BLOCK_BYTES, bytes / BLOCK_BYTES * BLOCK_BYTES);
    }

    /** A word buffer of {@code bytes} (already aligned), as one Java array. */
    public static long[] allocateWords(long bytes) {
        long words = bytes / 8;
        if (words > Integer.MAX_VALUE - 8) {
            throw new IllegalArgumentException("Buffer too large for one Java array: " + bytes + " bytes.");
        }
        return new long[(int) words];
    }
}
