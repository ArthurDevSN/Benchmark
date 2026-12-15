package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.util.Arrays;
import java.util.Locale;

/**
 * Single precision 256×256×256 matrix product. Java on Android has no SIMD API: the kernel is written in the form
 * ART's loop vectorizer accepts (a contiguous inner loop over the columns where every array is indexed by the same
 * variable, four rows of C per pass so that each row of B is reused from L1). Each element accumulates a[i][k]·b[k][j]
 * in increasing k, rounding the product and the sum separately, exactly as the .NET Vector&lt;T&gt; kernel does: both
 * produce the same bits.
 */
public final class SgemmKernel extends ComputeKernel {
    public static final int SIZE = 256;
    private static final int ROW_BLOCK = 4;

    private final float[] a = new float[SIZE * SIZE];
    private final float[][] bRows = new float[SIZE][SIZE];
    private final float[][] cRows = new float[SIZE][SIZE];

    public SgemmKernel() {
        DeterministicRandom random = new DeterministicRandom(0x5E44);
        for (int i = 0; i < SIZE * SIZE; i++) {
            a[i] = (random.nextFloat() * 2) - 1;
            bRows[i / SIZE][i % SIZE] = (random.nextFloat() * 2) - 1;
        }
    }

    @Override
    public double workPerRepetition() {
        return 2.0 * SIZE * SIZE * SIZE;
    }

    @Override
    protected long runOnce() {
        float[] a = this.a;
        float[][] bRows = this.bRows;
        for (int i0 = 0; i0 < SIZE; i0 += ROW_BLOCK) {
            float[] r0 = cRows[i0];
            float[] r1 = cRows[i0 + 1];
            float[] r2 = cRows[i0 + 2];
            float[] r3 = cRows[i0 + 3];
            Arrays.fill(r0, 0f);
            Arrays.fill(r1, 0f);
            Arrays.fill(r2, 0f);
            Arrays.fill(r3, 0f);
            int ai = i0 * SIZE;
            for (int k = 0; k < SIZE; k++) {
                float a0 = a[ai + k];
                float a1 = a[ai + SIZE + k];
                float a2 = a[ai + (2 * SIZE) + k];
                float a3 = a[ai + (3 * SIZE) + k];
                float[] row = bRows[k];
                for (int j = 0; j < SIZE; j++) {
                    float bv = row[j];
                    r0[j] += a0 * bv;
                    r1[j] += a1 * bv;
                    r2[j] += a2 * bv;
                    r3[j] += a3 * bv;
                }
            }
        }
        long hash = Hashing.FNV_OFFSET_BASIS;
        for (float[] row : cRows) {
            hash = Hashing.fnv(row, 0, SIZE, hash);
        }
        return hash;
    }

    @Override
    public KernelValidation validateOutput() {
        DeterministicRandom random = new DeterministicRandom(0xC0FFEE);
        for (int sample = 0; sample < 64; sample++) {
            int i = random.nextInt(SIZE);
            int j = random.nextInt(SIZE);
            double sum = 0;
            double magnitude = 0;
            for (int k = 0; k < SIZE; k++) {
                double term = (double) a[(i * SIZE) + k] * bRows[k][j];
                sum += term;
                magnitude += Math.abs(term);
            }
            double error = Math.abs(cRows[i][j] - sum);
            if (error > (1e-5 * magnitude) + 1e-6) {
                return KernelValidation.failed(String.format(Locale.ROOT, "SGEMM entry (%d,%d) error %.2E exceeds tolerance.", i, j, error));
            }
        }
        return KernelValidation.PASSED;
    }
}
