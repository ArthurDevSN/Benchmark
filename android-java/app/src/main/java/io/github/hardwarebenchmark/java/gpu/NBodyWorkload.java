package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;
import android.opengl.GLES31;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.Fmt;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/**
 * All-pairs N-body gravity step in FP32 with a compute shader (shared-memory tiles of 128 bodies). The work per step
 * is fixed (N² interactions). Validation: after one step from the initial state, the accelerations implied by the GPU
 * velocities are compared with an FP64 CPU computation for 256 sampled bodies.
 */
final class NBodyWorkload implements GpuComputeWorkload {
    static final int BODIES = 16_384;
    private static final int GROUP_SIZE = 128;
    private static final float TIME_STEP = 0.0005f;
    private static final float SOFTENING2 = 0.01f;
    private static final int CHECKED_BODIES = 256;
    private static final double TOLERANCE = 1e-3;
    private static final double FLOPS_PER_INTERACTION = 20;

    /** Initial positions (x, y, z, mass) and velocities (x, y, z, 0), 4 floats per body. */
    final float[] initialPositions = new float[BODIES * 4];
    final float[] initialVelocities = new float[BODIES * 4];
    private final ByteBuffer positionData;
    private final ByteBuffer velocityData;
    private final int[] positions = new int[2];
    private final int[] velocities = new int[2];
    private final Map<String, String> info = new LinkedHashMap<>();
    private final Map<String, String> parameters = new LinkedHashMap<>();
    private ShaderProgram program;
    private int current;

    NBodyWorkload() {
        // Deterministic initial state: bodies uniformly distributed in a unit sphere, total mass 1, slow rotation.
        long[] state = {0x5DEECE66DL};
        for (int i = 0; i < BODIES; i++) {
            float x;
            float y;
            float z;
            do {
                x = next(state) * 2f - 1f;
                y = next(state) * 2f - 1f;
                z = next(state) * 2f - 1f;
            } while (x * x + y * y + z * z > 1f);

            initialPositions[i * 4] = x;
            initialPositions[i * 4 + 1] = y;
            initialPositions[i * 4 + 2] = z;
            initialPositions[i * 4 + 3] = 1f / BODIES;
            initialVelocities[i * 4] = -z * 0.2f;
            initialVelocities[i * 4 + 1] = 0f;
            initialVelocities[i * 4 + 2] = x * 0.2f;
            initialVelocities[i * 4 + 3] = 0f;
        }
        positionData = GpuBuffers.floats(initialPositions);
        velocityData = GpuBuffers.floats(initialVelocities);

        info.put("bodies", Integer.toString(BODIES));
        info.put("workGroup", Integer.toString(GROUP_SIZE));
        info.put("interactionsPerStep", Long.toString((long) BODIES * BODIES));
        info.put("precision", "FP32, inversesqrt");
        info.put("softening2", Float.toString(SOFTENING2));
        info.put("validation", CHECKED_BODIES + " bodies against an FP64 CPU computation, relative tolerance 0.001");
        parameters.put("bodies", Integer.toString(BODIES));
    }

    @Override
    public Map<String, String> info() {
        return info;
    }

    @Override
    public Map<String, String> parameters() {
        return parameters;
    }

    @Override
    public double workPerStep() {
        return (double) BODIES * BODIES;
    }

    @Override
    public double unitDivisor() {
        return 1e9;
    }

    @Override
    public void initialize(GpuDevice device) {
        program = ShaderProgram.create(ShaderSources.Level.COMPUTE, ShaderProgram.stage(GLES31.GL_COMPUTE_SHADER, "nbody.comp.glsl"));
        long bytes = BODIES * 16L;
        for (int i = 0; i < 2; i++) {
            positions[i] = GpuBuffers.create(bytes, GLES30.GL_DYNAMIC_COPY);
            velocities[i] = GpuBuffers.create(bytes, GLES30.GL_DYNAMIC_COPY);
        }
        device.checkError("Allocating the N-body buffers");
        reset();
    }

    @Override
    public void reset() {
        GpuBuffers.upload(positions[0], 0, positionData);
        GpuBuffers.upload(velocities[0], 0, velocityData);
        current = 0;
    }

    @Override
    public void step() {
        int next = 1 - current;
        GLES30.glBindBufferBase(GLES31.GL_SHADER_STORAGE_BUFFER, 0, positions[current]);
        GLES30.glBindBufferBase(GLES31.GL_SHADER_STORAGE_BUFFER, 1, velocities[current]);
        GLES30.glBindBufferBase(GLES31.GL_SHADER_STORAGE_BUFFER, 2, positions[next]);
        GLES30.glBindBufferBase(GLES31.GL_SHADER_STORAGE_BUFFER, 3, velocities[next]);
        program.use();
        program.setUnsigned("uCount", BODIES);
        program.set("uDt", TIME_STEP);
        program.set("uSoftening2", SOFTENING2);
        GLES31.glDispatchCompute(BODIES / GROUP_SIZE, 1, 1);
        GLES31.glMemoryBarrier(GLES31.GL_SHADER_STORAGE_BARRIER_BIT | GLES31.GL_BUFFER_UPDATE_BARRIER_BIT);
        current = next;
    }

    @Override
    public ComputeCheck validate() {
        ByteBuffer positionBytes = ByteBuffer.allocateDirect(BODIES * 16).order(ByteOrder.LITTLE_ENDIAN);
        ByteBuffer velocityBytes = ByteBuffer.allocateDirect(BODIES * 16).order(ByteOrder.LITTLE_ENDIAN);
        GpuBuffers.read(positions[current], 0, positionBytes);
        GpuBuffers.read(velocities[current], 0, velocityBytes);
        String hash;
        try {
            MessageDigest sha = MessageDigest.getInstance("SHA-256");
            sha.update(positionBytes.duplicate());
            sha.update(velocityBytes.duplicate());
            hash = RenderTarget.hex16(sha.digest());
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }

        FloatBuffer velocity = velocityBytes.asFloatBuffer();
        float[] gpuVelocities = new float[BODIES * 4];
        velocity.get(gpuVelocities);
        return check(gpuVelocities, hash);
    }

    /** Compares the accelerations implied by the velocities after one step with the FP64 reference. */
    ComputeCheck check(float[] gpuVelocities, String hash) {
        double[][] expected = new double[CHECKED_BODIES][];
        double[][] actual = new double[CHECKED_BODIES][];
        double sumSquares = 0;
        for (int k = 0; k < CHECKED_BODIES; k++) {
            int i = k * (BODIES / CHECKED_BODIES);
            expected[k] = referenceAcceleration(i);
            actual[k] = new double[] {
                (gpuVelocities[i * 4] - (double) initialVelocities[i * 4]) / TIME_STEP,
                (gpuVelocities[i * 4 + 1] - (double) initialVelocities[i * 4 + 1]) / TIME_STEP,
                (gpuVelocities[i * 4 + 2] - (double) initialVelocities[i * 4 + 2]) / TIME_STEP,
            };
            sumSquares += expected[k][0] * expected[k][0] + expected[k][1] * expected[k][1] + expected[k][2] * expected[k][2];
        }

        double scale = Math.sqrt(sumSquares / CHECKED_BODIES);
        double worst = 0;
        int failures = 0;
        for (int k = 0; k < CHECKED_BODIES; k++) {
            double dx = actual[k][0] - expected[k][0];
            double dy = actual[k][1] - expected[k][1];
            double dz = actual[k][2] - expected[k][2];
            double error = Math.sqrt(dx * dx + dy * dy + dz * dz) / scale;
            if (!(error <= TOLERANCE)) {
                failures++;
            }
            worst = Double.isNaN(error) ? Double.POSITIVE_INFINITY : Math.max(worst, error);
        }

        String message = (CHECKED_BODIES - failures) + "/" + CHECKED_BODIES
                + " sampled accelerations match the FP64 reference (largest relative error " + Fmt.e2(worst) + ").";
        return new ComputeCheck(failures == 0 ? ValidationStatus.Passed : ValidationStatus.Failed, message, hash);
    }

    @Override
    public List<SecondaryMetric> extraMetrics(double primaryValue, CancellationToken token) {
        return Collections.singletonList(new SecondaryMetric("gflops", "FP32 throughput (20 FLOP per interaction)",
                primaryValue * FLOPS_PER_INTERACTION, "GFLOPS"));
    }

    @Override
    public void close() {
        if (program != null) {
            program.close();
        }
        for (int buffer : new int[] {positions[0], positions[1], velocities[0], velocities[1]}) {
            if (buffer != 0) {
                GLES20.glDeleteBuffers(1, new int[] {buffer}, 0);
            }
        }
    }

    double[] referenceAcceleration(int index) {
        float selfX = initialPositions[index * 4];
        float selfY = initialPositions[index * 4 + 1];
        float selfZ = initialPositions[index * 4 + 2];
        double ax = 0;
        double ay = 0;
        double az = 0;
        for (int j = 0; j < BODIES; j++) {
            double dx = (double) initialPositions[j * 4] - selfX;
            double dy = (double) initialPositions[j * 4 + 1] - selfY;
            double dz = (double) initialPositions[j * 4 + 2] - selfZ;
            double r2 = dx * dx + dy * dy + dz * dz + SOFTENING2;
            double factor = initialPositions[j * 4 + 3] / (r2 * Math.sqrt(r2));
            ax += dx * factor;
            ay += dy * factor;
            az += dz * factor;
        }
        return new double[] {ax, ay, az};
    }

    /** SplitMix64 → 24-bit float in [0, 1). */
    private static float next(long[] state) {
        state[0] += 0x9E3779B97F4A7C15L;
        long z = state[0];
        z = (z ^ (z >>> 30)) * 0xBF58476D1CE4E5B9L;
        z = (z ^ (z >>> 27)) * 0x94D049BB133111EBL;
        z ^= z >>> 31;
        return (z >>> 40) / 16777216f;
    }
}
