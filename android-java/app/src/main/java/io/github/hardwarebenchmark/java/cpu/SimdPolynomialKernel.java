package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.util.Locale;

/**
 * Degree-15 polynomial (Horner) over 4096 floats, 8 passes. Java has no SIMD API on Android: the loop is arranged
 * for ART's auto-vectorizer (one coefficient at a time over the whole array, same index everywhere). Each element
 * goes through the same operations in the same order as the .NET Vector&lt;T&gt; path (p = p·x + c, rounded twice).
 */
public final class SimdPolynomialKernel extends ComputeKernel {
    public static final int LENGTH = 4096;
    public static final int DEGREE = 15;
    public static final int PASSES = 8;

    private final float[] x = new float[LENGTH];
    private final float[] y = new float[LENGTH];
    private final float[] coefficients = new float[DEGREE + 1];
    private final byte[] bytes = new byte[LENGTH * 4];

    public SimdPolynomialKernel() {
        DeterministicRandom random = new DeterministicRandom(0x51D);
        for (int i = 0; i < LENGTH; i++) {
            x[i] = (random.nextFloat() * 1.8f) - 0.9f;
        }
        for (int d = 0; d <= DEGREE; d++) {
            coefficients[d] = 1f / (d + 1);
        }
    }

    @Override
    public double workPerRepetition() {
        return (double) LENGTH * DEGREE * 2 * PASSES;
    }

    @Override
    protected long runOnce() {
        for (int pass = 0; pass < PASSES; pass++) {
            evaluate();
        }
        float[] y = this.y;
        byte[] bytes = this.bytes;
        for (int i = 0; i < LENGTH; i++) {
            int bits = Float.floatToRawIntBits(y[i]);
            bytes[4 * i] = (byte) bits;
            bytes[(4 * i) + 1] = (byte) (bits >>> 8);
            bytes[(4 * i) + 2] = (byte) (bits >>> 16);
            bytes[(4 * i) + 3] = (byte) (bits >>> 24);
        }
        return Hashing.wordHash(bytes);
    }

    private void evaluate() {
        float[] x = this.x;
        float[] y = this.y;
        float top = coefficients[DEGREE];
        for (int i = 0; i < LENGTH; i++) {
            y[i] = top;
        }
        for (int d = DEGREE - 1; d >= 0; d--) {
            float k = coefficients[d];
            for (int i = 0; i < LENGTH; i++) {
                y[i] = (y[i] * x[i]) + k;
            }
        }
    }

    @Override
    public KernelValidation validateOutput() {
        for (int i = 0; i < LENGTH; i++) {
            double reference = coefficients[DEGREE];
            for (int d = DEGREE - 1; d >= 0; d--) {
                reference = (reference * x[i]) + coefficients[d];
            }
            double error = Math.abs(y[i] - reference);
            if (error > 1e-5 * Math.max(1.0, Math.abs(reference))) {
                return KernelValidation.failed(String.format(Locale.ROOT, "SIMD result %d error %.2E exceeds tolerance.", i, error));
            }
        }
        return KernelValidation.PASSED;
    }
}
