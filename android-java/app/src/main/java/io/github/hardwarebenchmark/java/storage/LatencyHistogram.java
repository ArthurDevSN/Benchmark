package io.github.hardwarebenchmark.java.storage;

/** Log-linear latency histogram (32 sub-buckets per power of two, ≤ 3 % relative error), the .NET one. */
public final class LatencyHistogram {
    private static final int SUB_BITS = 5;
    private static final int SUB_BUCKETS = 1 << SUB_BITS;
    private static final int BUCKET_COUNT = SUB_BUCKETS + (40 * SUB_BUCKETS);

    private final long[] counts = new long[BUCKET_COUNT];
    public long count;
    public double sumNanoseconds;
    public long maxNanoseconds;
    public long minNanoseconds = Long.MAX_VALUE;

    public double meanNanoseconds() {
        return count == 0 ? 0 : sumNanoseconds / count;
    }

    public void record(long nanoseconds) {
        if (nanoseconds < 0) {
            nanoseconds = 0;
        }
        counts[index(nanoseconds)]++;
        count++;
        sumNanoseconds += nanoseconds;
        if (nanoseconds > maxNanoseconds) {
            maxNanoseconds = nanoseconds;
        }
        if (nanoseconds < minNanoseconds) {
            minNanoseconds = nanoseconds;
        }
    }

    public void add(LatencyHistogram other) {
        for (int i = 0; i < BUCKET_COUNT; i++) {
            counts[i] += other.counts[i];
        }
        count += other.count;
        sumNanoseconds += other.sumNanoseconds;
        maxNanoseconds = Math.max(maxNanoseconds, other.maxNanoseconds);
        minNanoseconds = Math.min(minNanoseconds, other.minNanoseconds);
    }

    /** Approximate percentile (0–100) in nanoseconds: midpoint of the bucket holding the rank. */
    public double percentile(double percentile) {
        if (count == 0) {
            return 0;
        }
        long rank = (long) Math.ceil(Math.max(0, Math.min(100, percentile)) / 100.0 * count);
        rank = Math.max(1, rank);
        long cumulative = 0;
        for (int i = 0; i < BUCKET_COUNT; i++) {
            cumulative += counts[i];
            if (cumulative >= rank) {
                double[] bounds = bounds(i);
                return Math.max(minNanoseconds, Math.min(maxNanoseconds, (bounds[0] + bounds[1]) / 2.0));
            }
        }
        return maxNanoseconds;
    }

    private static int index(long value) {
        if (value < SUB_BUCKETS) {
            return (int) value;
        }
        int msb = 63 - Long.numberOfLeadingZeros(value);
        int shift = msb - SUB_BITS;
        int sub = (int) (value >> shift) - SUB_BUCKETS;
        return Math.min(BUCKET_COUNT - 1, SUB_BUCKETS + (shift * SUB_BUCKETS) + sub);
    }

    private static double[] bounds(int index) {
        if (index < SUB_BUCKETS) {
            return new double[] {index, index + 1};
        }
        int shift = (index - SUB_BUCKETS) / SUB_BUCKETS;
        int sub = (index - SUB_BUCKETS) % SUB_BUCKETS;
        return new double[] {(double) (SUB_BUCKETS + sub) * (1L << shift), (double) (SUB_BUCKETS + sub + 1) * (1L << shift)};
    }
}
