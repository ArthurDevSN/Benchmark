package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.util.Locale;

/** Gravitational N-body step in double precision (sqrt and division per interaction). */
public final class NBodyKernel extends ComputeKernel {
    public static final int BODIES = 256;
    public static final int STEPS = 2;
    private static final double DT = 0.001;
    private static final double SOFTENING2 = 0.01;

    // Layout: px, py, pz, vx, vy, vz, m (7 arrays of N).
    private final double[] initial = new double[7 * BODIES];
    private final double[] state = new double[7 * BODIES];
    private final double[] acc = new double[3 * BODIES];

    public NBodyKernel() {
        DeterministicRandom random = new DeterministicRandom(0xB0D1E5);
        for (int i = 0; i < BODIES; i++) {
            initial[i] = (random.nextDouble() * 2) - 1;
            initial[BODIES + i] = (random.nextDouble() * 2) - 1;
            initial[(2 * BODIES) + i] = (random.nextDouble() * 2) - 1;
            initial[(3 * BODIES) + i] = (random.nextDouble() - 0.5) * 0.01;
            initial[(4 * BODIES) + i] = (random.nextDouble() - 0.5) * 0.01;
            initial[(5 * BODIES) + i] = (random.nextDouble() - 0.5) * 0.01;
            initial[(6 * BODIES) + i] = (0.5 + random.nextDouble()) / BODIES;
        }
    }

    @Override
    public double workPerRepetition() {
        return (double) BODIES * BODIES * STEPS;
    }

    @Override
    protected long runOnce() {
        double[] s = state;
        double[] a = acc;
        System.arraycopy(initial, 0, s, 0, s.length);
        final int py = BODIES;
        final int pz = 2 * BODIES;
        final int vx = 3 * BODIES;
        final int vy = 4 * BODIES;
        final int vz = 5 * BODIES;
        final int m = 6 * BODIES;
        for (int step = 0; step < STEPS; step++) {
            for (int i = 0; i < BODIES; i++) {
                double ax = 0;
                double ay = 0;
                double az = 0;
                double xi = s[i];
                double yi = s[py + i];
                double zi = s[pz + i];
                for (int j = 0; j < BODIES; j++) {
                    double dx = s[j] - xi;
                    double dy = s[py + j] - yi;
                    double dz = s[pz + j] - zi;
                    double d2 = (dx * dx) + (dy * dy) + (dz * dz) + SOFTENING2;
                    double inv = 1.0 / (d2 * Math.sqrt(d2));
                    double f = s[m + j] * inv;
                    ax += dx * f;
                    ay += dy * f;
                    az += dz * f;
                }
                a[3 * i] = ax;
                a[(3 * i) + 1] = ay;
                a[(3 * i) + 2] = az;
            }
            for (int i = 0; i < BODIES; i++) {
                s[vx + i] += a[3 * i] * DT;
                s[vy + i] += a[(3 * i) + 1] * DT;
                s[vz + i] += a[(3 * i) + 2] * DT;
                s[i] += s[vx + i] * DT;
                s[py + i] += s[vy + i] * DT;
                s[pz + i] += s[vz + i] * DT;
            }
        }
        return Hashing.fnv(s, 0, 3 * BODIES, Hashing.FNV_OFFSET_BASIS);
    }

    @Override
    public KernelValidation validateOutput() {
        double e0 = energy(initial);
        double e1 = energy(state);
        double drift = Math.abs((e1 - e0) / e0);
        return drift < 1e-4
                ? KernelValidation.PASSED
                : KernelValidation.failed(String.format(Locale.ROOT, "N-body energy drift %.2E exceeds tolerance.", drift));
    }

    private static double energy(double[] state) {
        double kinetic = 0;
        double potential = 0;
        for (int i = 0; i < BODIES; i++) {
            double m = state[(6 * BODIES) + i];
            double v2 = square(state[(3 * BODIES) + i]) + square(state[(4 * BODIES) + i]) + square(state[(5 * BODIES) + i]);
            kinetic += 0.5 * m * v2;
            for (int j = i + 1; j < BODIES; j++) {
                double d2 = square(state[j] - state[i]) + square(state[BODIES + j] - state[BODIES + i])
                        + square(state[(2 * BODIES) + j] - state[(2 * BODIES) + i]) + SOFTENING2;
                potential -= m * state[(6 * BODIES) + j] / Math.sqrt(d2);
            }
        }
        return kinetic + potential;
    }

    private static double square(double v) {
        return v * v;
    }
}
