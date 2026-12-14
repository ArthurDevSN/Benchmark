package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;

import java.nio.ByteBuffer;
import java.nio.IntBuffer;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/**
 * Host ↔ GPU transfers through the driver: 64 MiB uploads with glBufferSubData (alternating between two buffers so
 * that an upload never waits for the previous one), then mapped readbacks. On a phone this is bound by the shared
 * system memory. Informational: not part of the GPU scores.
 */
final class TransferWorkload implements GpuComputeWorkload {
    private static final long BYTES = 64L << 20;
    private static final int READBACK_REPETITIONS = 5;

    private final int[] buffers = new int[2];
    private final Map<String, String> info = new LinkedHashMap<>();
    private final Map<String, String> parameters = new LinkedHashMap<>();
    private HostBuffer host;
    private HostBuffer scratch;
    private int next;
    private int lastWritten;

    TransferWorkload() {
        info.put("bytesPerTransfer", Long.toString(BYTES));
        info.put("upload", "glBufferSubData, two buffers used alternately");
        info.put("readback", "glMapBufferRange (read), copied to host memory, median of " + READBACK_REPETITIONS);
        parameters.put("bufferMiB", Long.toString(BYTES >> 20));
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
        return BYTES;
    }

    @Override
    public double unitDivisor() {
        return 1e9;
    }

    @Override
    public void initialize(GpuDevice device) {
        host = HostBuffer.allocate(BYTES);
        scratch = HostBuffer.allocate(BYTES);
        IntBuffer words = host.rewound().asIntBuffer();
        int[] chunk = new int[1 << 16];
        int count = (int) (BYTES / 4);
        for (int done = 0; done < count; done += chunk.length) {
            for (int i = 0; i < chunk.length; i++) {
                chunk[i] = GpuBuffers.hash(done + i);
            }
            words.put(chunk);
        }

        for (int i = 0; i < 2; i++) {
            buffers[i] = GpuBuffers.create(BYTES, GLES20.GL_STREAM_DRAW);
        }
        device.checkError("Allocating the transfer buffers");
    }

    @Override
    public void reset() {
        next = 0;
    }

    @Override
    public void step() {
        lastWritten = buffers[next];
        GpuBuffers.upload(lastWritten, 0, host.buffer);
        next ^= 1;
    }

    @Override
    public ComputeCheck validate() {
        GpuBuffers.read(lastWritten, 0, scratch.buffer);
        String hash = RenderTarget.hash(scratch.buffer);
        return equal(scratch.rewound(), host.rewound())
                ? new ComputeCheck(ValidationStatus.Passed, "The uploaded 64 MiB read back unchanged.", hash)
                : new ComputeCheck(ValidationStatus.Failed, "The data read back differs from the data uploaded.", hash);
    }

    @Override
    public List<SecondaryMetric> extraMetrics(double primaryValue, CancellationToken token) {
        List<Double> rates = new ArrayList<>(READBACK_REPETITIONS);
        for (int i = 0; i < READBACK_REPETITIONS; i++) {
            token.throwIfCancellationRequested();
            GLES20.glFinish();
            long start = System.nanoTime();
            GpuBuffers.read(buffers[i % 2], 0, scratch.buffer);
            rates.add(BYTES / ((System.nanoTime() - start) / 1e9) / 1e9);
        }
        Collections.sort(rates);
        return Collections.singletonList(new SecondaryMetric("readback", "GPU → host readback", rates.get(rates.size() / 2), "GB/s"));
    }

    @Override
    public void close() {
        for (int buffer : buffers) {
            if (buffer != 0) {
                GLES20.glDeleteBuffers(1, new int[] {buffer}, 0);
            }
        }
        if (host != null) {
            host.close();
        }
        if (scratch != null) {
            scratch.close();
        }
    }

    private static boolean equal(ByteBuffer a, ByteBuffer b) {
        java.nio.LongBuffer left = a.asLongBuffer();
        java.nio.LongBuffer right = b.asLongBuffer();
        long[] x = new long[1 << 14];
        long[] y = new long[1 << 14];
        while (left.hasRemaining()) {
            int length = Math.min(x.length, left.remaining());
            left.get(x, 0, length);
            right.get(y, 0, length);
            for (int i = 0; i < length; i++) {
                if (x[i] != y[i]) {
                    return false;
                }
            }
        }
        return true;
    }
}
