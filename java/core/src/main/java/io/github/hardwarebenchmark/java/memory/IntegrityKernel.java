package io.github.hardwarebenchmark.java.memory;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.Kernel;
import io.github.hardwarebenchmark.java.core.KernelValidation;

/**
 * Writes test patterns to memory allocated by the application and reads them back, counting every corrupted 64-bit
 * word (the .NET MemoryIntegrityKernel). It only covers the pages that back this process's buffer: it does not
 * replace an offline tester, which checks all installed memory outside the operating system.
 */
public final class IntegrityKernel implements Kernel {
    public enum Pattern { Address, AddressInverted, Checkerboard, CheckerboardInverted, WalkingOnes, WalkingZeros, Scrambled }

    private static final Pattern[] ALL = Pattern.values();
    public static final int PATTERN_COUNT = ALL.length;
    private static final int PERIOD_WORDS = 64;

    private long[] data;
    private final double work;
    private long totalErrors;
    private long firstErrorWord = -1;
    private Pattern firstErrorPattern;

    public IntegrityKernel(long bytes, CancellationToken token) {
        bytes = WordPattern.alignBytes(bytes);
        data = WordPattern.allocateWords(bytes);
        // Commit every page before measuring (the arrays of ART's large object space are mapped lazily).
        for (int i = 0; i < data.length; i += 512) {
            if ((i & ((1 << 23) - 1)) == 0) {
                token.throwIfCancellationRequested();
            }
            data[i] = 0;
        }
        work = 2.0 * bytes * ALL.length;
    }

    /** Bytes written plus bytes verified by one repetition (all patterns). */
    @Override
    public double workPerRepetition() {
        return work;
    }

    public long bytesTested() {
        return data.length * 8L;
    }

    /** Runs every pattern {@code repetitions} times and returns the number of corrupted words. */
    @Override
    public long execute(int repetitions, CancellationToken token) {
        long errors = 0;
        for (int r = 0; r < repetitions; r++) {
            for (Pattern pattern : ALL) {
                token.throwIfCancellationRequested();
                errors += runPattern(pattern);
            }
        }
        return errors;
    }

    /** Writes the whole buffer with one pattern, then verifies the whole buffer; returns the corrupted words. */
    public long runPattern(Pattern pattern) {
        long[] result;
        switch (pattern) {
            case Address:
            case AddressInverted:
            case Scrambled:
                result = runSequence(data, pattern);
                break;
            default:
                result = runPeriodic(data, periodicTable(pattern));
                break;
        }
        long errors = result[0];
        if (errors > 0) {
            synchronized (this) {
                totalErrors += errors;
                if (firstErrorWord < 0) {
                    firstErrorWord = result[1];
                    firstErrorPattern = pattern;
                }
            }
        }
        return errors;
    }

    private static long transform(Pattern pattern, long v) {
        switch (pattern) {
            case AddressInverted:
                return ~v;
            case Scrambled:
                return v ^ (v >>> 29) ^ (v << 17);
            default:
                return v;
        }
    }

    /** Pattern derived from the word index (index × K, then transformed). Returns {errors, first mismatch}. */
    private static long[] runSequence(long[] d, Pattern pattern) {
        final long k = WordPattern.K;
        long index = 0;
        switch (pattern) {
            case AddressInverted:
                for (int i = 0; i < d.length; i++) {
                    d[i] = ~index;
                    index += k;
                }
                break;
            case Scrambled:
                for (int i = 0; i < d.length; i++) {
                    d[i] = index ^ (index >>> 29) ^ (index << 17);
                    index += k;
                }
                break;
            default:
                for (int i = 0; i < d.length; i++) {
                    d[i] = index;
                    index += k;
                }
                break;
        }
        long errors = 0;
        long first = -1;
        index = 0;
        for (int i = 0; i < d.length; i++) {
            if (d[i] != transform(pattern, index)) {
                errors++;
                if (first < 0) {
                    first = i;
                }
            }
            index += k;
        }
        return new long[] {errors, first};
    }

    /** Pattern that repeats every 64 words. */
    private static long[] runPeriodic(long[] d, long[] table) {
        final int mask = table.length - 1;
        for (int i = 0; i < d.length; i++) {
            d[i] = table[i & mask];
        }
        long errors = 0;
        long first = -1;
        for (int i = 0; i < d.length; i++) {
            if (d[i] != table[i & mask]) {
                errors++;
                if (first < 0) {
                    first = i;
                }
            }
        }
        return new long[] {errors, first};
    }

    private static long[] periodicTable(Pattern pattern) {
        long[] words = new long[PERIOD_WORDS];
        for (int w = 0; w < PERIOD_WORDS; w++) {
            switch (pattern) {
                case Checkerboard:
                    words[w] = (w & 1) == 0 ? 0xAAAAAAAAAAAAAAAAL : 0x5555555555555555L;
                    break;
                case CheckerboardInverted:
                    words[w] = (w & 1) == 0 ? 0x5555555555555555L : 0xAAAAAAAAAAAAAAAAL;
                    break;
                case WalkingOnes:
                    words[w] = 1L << w;
                    break;
                case WalkingZeros:
                    words[w] = ~(1L << w);
                    break;
                default:
                    throw new IllegalArgumentException(pattern.name());
            }
        }
        return words;
    }

    @Override
    public KernelValidation validateChecksum(long checksum, int repetitions) {
        return checksum == 0
                ? KernelValidation.PASSED
                : KernelValidation.failed(checksum + " corrupted 64-bit word(s) detected.");
    }

    @Override
    public synchronized KernelValidation validateOutput() {
        return totalErrors == 0
                ? KernelValidation.PASSED
                : KernelValidation.failed(totalErrors + " corrupted 64-bit word(s); first at byte offset " + (firstErrorWord * 8)
                        + " with pattern " + firstErrorPattern + ".");
    }

    public static String patternNames() {
        StringBuilder names = new StringBuilder();
        for (Pattern pattern : ALL) {
            names.append(names.length() == 0 ? "" : ",").append(pattern.name());
        }
        return names.toString();
    }

    @Override
    public void close() {
        data = null;
    }
}
