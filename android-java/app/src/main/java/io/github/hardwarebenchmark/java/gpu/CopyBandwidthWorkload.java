package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;
import android.opengl.GLES31;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/**
 * Device memory bandwidth: a compute shader copies one buffer into another (16-byte loads and stores). Bandwidth counts
 * the bytes read plus the bytes written. The buffers (256 MiB each, 64 MiB on mobile devices) are larger than the
 * caches of current GPUs. Validation: sampled windows of the destination must hold the source pattern.
 */
final class CopyBandwidthWorkload implements GpuComputeWorkload {
    private static final int GROUP_SIZE = 128;
    private static final int MAX_GROUPS = 65_535;
    private static final int SOURCE_SEED = 0x9E3779B9;
    private static final int RESET_SEED = 0x7F4A7C15;
    private static final int WINDOW_BYTES = 1 << 20;

    private final long bytes;
    private final Map<String, String> info = new LinkedHashMap<>();
    private final Map<String, String> parameters = new LinkedHashMap<>();
    private GpuDevice device;
    private ShaderProgram copy;
    private ShaderProgram fill;
    private int source;
    private int destination;
    private long chunk;

    CopyBandwidthWorkload(boolean mobile) {
        bytes = mobile ? 64L << 20 : 256L << 20;
        info.put("bufferBytes", Long.toString(bytes));
        info.put("accessSize", "16 bytes (uvec4)");
        info.put("counted", "bytes read + bytes written");
        info.put("validation", "4 windows of the destination compared with the source pattern");
        parameters.put("bufferMiB", Long.toString(bytes >> 20));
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
        return 2.0 * bytes;
    }

    @Override
    public double unitDivisor() {
        return 1e9;
    }

    @Override
    public void initialize(GpuDevice gpu) {
        device = gpu;

        // Bind in chunks no larger than GL_MAX_SHADER_STORAGE_BLOCK_SIZE (a power of two, at least 16 MiB by the spec).
        chunk = 1L << 20;
        while (chunk * 2 <= Math.min(gpu.info.maxShaderStorageBlockSize, bytes)) {
            chunk *= 2;
        }

        info.put("chunkBytes", Long.toString(chunk));
        copy = ShaderProgram.create(ShaderSources.Level.COMPUTE, ShaderProgram.stage(GLES31.GL_COMPUTE_SHADER, "copy.comp.glsl"));
        fill = ShaderProgram.create(ShaderSources.Level.COMPUTE, ShaderProgram.stage(GLES31.GL_COMPUTE_SHADER, "fill.comp.glsl"));
        source = GpuBuffers.create(bytes, GLES30.GL_DYNAMIC_COPY);
        destination = GpuBuffers.create(bytes, GLES30.GL_DYNAMIC_COPY);
        gpu.checkError("Allocating two " + (bytes >> 20) + " MiB buffers");
        fill(source, SOURCE_SEED);
        reset();
    }

    /** Overwrites the destination with a different pattern, so a copy that did not happen is detected. */
    @Override
    public void reset() {
        fill(destination, RESET_SEED);
    }

    @Override
    public void step() {
        copy.use();
        for (long offset = 0; offset < bytes; offset += chunk) {
            long size = Math.min(chunk, bytes - offset);
            GLES30.glBindBufferRange(GLES31.GL_SHADER_STORAGE_BUFFER, 0, source, (int) offset, (int) size);
            GLES30.glBindBufferRange(GLES31.GL_SHADER_STORAGE_BUFFER, 1, destination, (int) offset, (int) size);
            int elements = (int) (size / 16);
            copy.setUnsigned("uCount", elements);
            GLES31.glDispatchCompute(groups(elements), 1, 1);
        }
        GLES31.glMemoryBarrier(GLES31.GL_SHADER_STORAGE_BARRIER_BIT | GLES31.GL_BUFFER_UPDATE_BARRIER_BIT);
    }

    @Override
    public ComputeCheck validate() {
        int window = (int) Math.min(WINDOW_BYTES, bytes / 4);
        long[] offsets = {0, (bytes / 3) & ~15L, (2 * bytes / 3) & ~15L, bytes - window};
        ByteBuffer data = ByteBuffer.allocateDirect(window).order(ByteOrder.LITTLE_ENDIAN);
        long mismatches = 0;
        MessageDigest sha;
        try {
            sha = MessageDigest.getInstance("SHA-256");
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }
        for (long offset : offsets) {
            GpuBuffers.read(destination, offset, data);
            sha.update(data.duplicate());
            int first = (int) (offset / 4);
            int words = window / 4;
            for (int i = 0; i < words; i++) {
                if (data.getInt(i * 4) != GpuBuffers.hash(first + i + SOURCE_SEED)) {
                    mismatches++;
                }
            }
        }

        device.checkError("Reading the copy back");
        long checkedWords = offsets.length * (long) (window / 4);
        String hash = RenderTarget.hex16(sha.digest());
        return mismatches == 0
                ? new ComputeCheck(ValidationStatus.Passed, checkedWords + " sampled words of the destination match the source pattern.", hash)
                : new ComputeCheck(ValidationStatus.Failed, mismatches + " of " + checkedWords + " sampled words of the destination are wrong.", hash);
    }

    @Override
    public List<SecondaryMetric> extraMetrics(double primaryValue, CancellationToken token) {
        return Collections.emptyList();
    }

    @Override
    public void close() {
        if (copy != null) {
            copy.close();
        }
        if (fill != null) {
            fill.close();
        }
        if (source != 0) {
            GLES20.glDeleteBuffers(1, new int[] {source}, 0);
        }
        if (destination != 0) {
            GLES20.glDeleteBuffers(1, new int[] {destination}, 0);
        }
    }

    private void fill(int buffer, int seed) {
        fill.use();
        fill.setUnsigned("uSeed", seed);
        for (long offset = 0; offset < bytes; offset += chunk) {
            long size = Math.min(chunk, bytes - offset);
            GLES30.glBindBufferRange(GLES31.GL_SHADER_STORAGE_BUFFER, 0, buffer, (int) offset, (int) size);
            int elements = (int) (size / 16);
            fill.setUnsigned("uCount", elements);
            fill.setUnsigned("uFirstWord", (int) (offset / 4));
            GLES31.glDispatchCompute(groups(elements), 1, 1);
        }
        GLES31.glMemoryBarrier(GLES31.GL_SHADER_STORAGE_BARRIER_BIT | GLES31.GL_BUFFER_UPDATE_BARRIER_BIT);
    }

    private static int groups(int elements) {
        return Math.min(MAX_GROUPS, (elements + GROUP_SIZE - 1) / GROUP_SIZE);
    }
}
