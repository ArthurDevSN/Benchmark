package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.KernelValidation;

/** Introsort of 256K random unsigned 64-bit keys (the same algorithm as the .NET engine, not Arrays.sort). */
public final class SortKernel extends ComputeKernel {
    public static final int KEYS = 256 * 1024;

    private final long[] input = new long[KEYS];
    private final long[] work = new long[KEYS];
    private final long inputSum;
    private final long inputXor;

    public SortKernel() {
        DeterministicRandom random = new DeterministicRandom(0x5027);
        long sum = 0;
        long xor = 0;
        for (int i = 0; i < KEYS; i++) {
            input[i] = random.nextLong();
            sum += input[i];
            xor ^= input[i];
        }
        inputSum = sum;
        inputXor = xor;
        knownAnswer = KnownAnswers.SORT;
    }

    @Override
    public double workPerRepetition() {
        return KEYS;
    }

    @Override
    protected long runOnce() {
        System.arraycopy(input, 0, work, 0, KEYS);
        introSort(work, 0, KEYS, 2 * (31 - Integer.numberOfLeadingZeros(KEYS)));
        return mix(mix(mix(work[0], work[KEYS / 3]), work[KEYS / 2]), work[KEYS - 1]);
    }

    // Unsigned comparisons: keys are ulong in the .NET engine. Flipping the sign bit maps unsigned order onto
    // signed order, which ART compiles to a single compare.
    private static boolean less(long a, long b) {
        return (a ^ Long.MIN_VALUE) < (b ^ Long.MIN_VALUE);
    }

    /** Sorts a[from, from + length). */
    private static void introSort(long[] a, int from, int length, int depthLimit) {
        while (length > 16) {
            if (depthLimit == 0) {
                heapSort(a, from, length);
                return;
            }
            depthLimit--;
            int p = partition(a, from, length);
            int leftLength = p + 1;
            int rightLength = length - leftLength;
            if (leftLength < rightLength) {
                introSort(a, from, leftLength, depthLimit);
                from += leftLength;
                length = rightLength;
            } else {
                introSort(a, from + leftLength, rightLength, depthLimit);
                length = leftLength;
            }
        }
        for (int i = 1; i < length; i++) {
            long key = a[from + i];
            int j = i - 1;
            while (j >= 0 && less(key, a[from + j])) {
                a[from + j + 1] = a[from + j];
                j--;
            }
            a[from + j + 1] = key;
        }
    }

    /** Hoare partition around the median of three; returns the last index of the left part (relative). */
    private static int partition(long[] a, int from, int length) {
        int mid = from + (length / 2);
        int hi = from + length - 1;
        if (less(a[mid], a[from])) {
            swap(a, from, mid);
        }
        if (less(a[hi], a[from])) {
            swap(a, from, hi);
        }
        if (less(a[hi], a[mid])) {
            swap(a, mid, hi);
        }
        long pivot = a[mid];
        int i = from - 1;
        int j = from + length;
        while (true) {
            do {
                i++;
            } while (less(a[i], pivot));
            do {
                j--;
            } while (less(pivot, a[j]));
            if (i >= j) {
                return j - from;
            }
            swap(a, i, j);
        }
    }

    private static void heapSort(long[] a, int from, int length) {
        for (int i = (length / 2) - 1; i >= 0; i--) {
            siftDown(a, from, i, length);
        }
        for (int end = length - 1; end > 0; end--) {
            swap(a, from, from + end);
            siftDown(a, from, 0, end);
        }
    }

    private static void siftDown(long[] a, int from, int root, int length) {
        while (true) {
            int child = (2 * root) + 1;
            if (child >= length) {
                return;
            }
            if (child + 1 < length && less(a[from + child], a[from + child + 1])) {
                child++;
            }
            if (!less(a[from + root], a[from + child])) {
                return;
            }
            swap(a, from + root, from + child);
            root = child;
        }
    }

    private static void swap(long[] a, int i, int j) {
        long t = a[i];
        a[i] = a[j];
        a[j] = t;
    }

    @Override
    public KernelValidation validateOutput() {
        long sum = 0;
        long xor = 0;
        for (int i = 0; i < KEYS; i++) {
            if (i > 0 && less(work[i], work[i - 1])) {
                return KernelValidation.failed("Output is not sorted at index " + i + ".");
            }
            sum += work[i];
            xor ^= work[i];
        }
        return sum == inputSum && xor == inputXor
                ? KernelValidation.PASSED
                : KernelValidation.failed("Sorted output is not a permutation of the input.");
    }
}
