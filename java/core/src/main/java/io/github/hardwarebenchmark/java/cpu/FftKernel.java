package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.util.Locale;

/** Radix-2 complex FFT, forward and inverse, double precision (5·N·log2N flops each way). */
public final class FftKernel extends ComputeKernel {
    public static final int SIZE = 16 * 1024;
    private static final int LOG2_SIZE = 14;
    private static final int[] PROBE_BINS = {0, 1, 777, SIZE / 2};

    private final double[] inputRe = new double[SIZE];
    private final double[] inputIm = new double[SIZE];
    private final double[] re = new double[SIZE];
    private final double[] im = new double[SIZE];
    private final double[] cos = new double[SIZE / 2];
    private final double[] sin = new double[SIZE / 2];
    private final int[] bitReverse = new int[SIZE];
    private final double[] spectrumRe = new double[4];
    private final double[] spectrumIm = new double[4];

    public FftKernel() {
        DeterministicRandom random = new DeterministicRandom(0xFF7);
        for (int i = 0; i < SIZE; i++) {
            inputRe[i] = (random.nextDouble() * 2) - 1;
            inputIm[i] = (random.nextDouble() * 2) - 1;
        }
        for (int k = 0; k < SIZE / 2; k++) {
            double angle = -2.0 * Math.PI * k / SIZE;
            cos[k] = Math.cos(angle);
            sin[k] = Math.sin(angle);
        }
        for (int i = 0; i < SIZE; i++) {
            int r = 0;
            for (int b = 0; b < LOG2_SIZE; b++) {
                r |= ((i >> b) & 1) << (LOG2_SIZE - 1 - b);
            }
            bitReverse[i] = r;
        }
    }

    @Override
    public double workPerRepetition() {
        return 2.0 * 5.0 * SIZE * LOG2_SIZE;
    }

    @Override
    protected long runOnce() {
        System.arraycopy(inputRe, 0, re, 0, SIZE);
        System.arraycopy(inputIm, 0, im, 0, SIZE);
        transform(false);
        for (int p = 0; p < PROBE_BINS.length; p++) {
            spectrumRe[p] = re[PROBE_BINS[p]];
            spectrumIm[p] = im[PROBE_BINS[p]];
        }
        transform(true);
        double scale = 1.0 / SIZE;
        for (int i = 0; i < SIZE; i++) {
            re[i] *= scale;
            im[i] *= scale;
        }
        return Hashing.fnv(re, 0, SIZE, Hashing.FNV_OFFSET_BASIS) ^ Hashing.fnv(im, 0, SIZE, Hashing.FNV_OFFSET_BASIS);
    }

    private void transform(boolean inverse) {
        double[] re = this.re;
        double[] im = this.im;
        int[] rev = bitReverse;
        for (int i = 0; i < SIZE; i++) {
            int j = rev[i];
            if (j > i) {
                double t = re[i];
                re[i] = re[j];
                re[j] = t;
                t = im[i];
                im[i] = im[j];
                im[j] = t;
            }
        }
        double sign = inverse ? -1.0 : 1.0;
        double[] cos = this.cos;
        double[] sin = this.sin;
        for (int length = 2; length <= SIZE; length <<= 1) {
            int half = length >> 1;
            int step = SIZE / length;
            for (int start = 0; start < SIZE; start += length) {
                for (int k = 0; k < half; k++) {
                    double wr = cos[k * step];
                    double wi = sign * sin[k * step];
                    int a = start + k;
                    int b = a + half;
                    double tr = (re[b] * wr) - (im[b] * wi);
                    double ti = (re[b] * wi) + (im[b] * wr);
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }

    @Override
    public KernelValidation validateOutput() {
        double maxError = 0;
        for (int i = 0; i < SIZE; i++) {
            maxError = Math.max(maxError, Math.abs(re[i] - inputRe[i]));
            maxError = Math.max(maxError, Math.abs(im[i] - inputIm[i]));
        }
        if (maxError > 1e-9) {
            return KernelValidation.failed(String.format(Locale.ROOT, "FFT round-trip error %.2E exceeds tolerance.", maxError));
        }
        for (int p = 0; p < PROBE_BINS.length; p++) {
            int bin = PROBE_BINS[p];
            double sumRe = 0;
            double sumIm = 0;
            for (int n = 0; n < SIZE; n++) {
                double angle = -2.0 * Math.PI * ((long) bin * n % SIZE) / SIZE;
                double c = Math.cos(angle);
                double s = Math.sin(angle);
                sumRe += (inputRe[n] * c) - (inputIm[n] * s);
                sumIm += (inputRe[n] * s) + (inputIm[n] * c);
            }
            double error = Math.abs(sumRe - spectrumRe[p]) + Math.abs(sumIm - spectrumIm[p]);
            if (error > 1e-6) {
                return KernelValidation.failed(String.format(Locale.ROOT, "FFT bin %d differs from the direct DFT by %.2E.", bin, error));
            }
        }
        return KernelValidation.PASSED;
    }
}
