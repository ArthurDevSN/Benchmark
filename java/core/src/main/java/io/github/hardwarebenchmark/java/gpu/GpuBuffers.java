package io.github.hardwarebenchmark.java.gpu;


import java.nio.Buffer;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/** Buffer helpers valid on OpenGL ES 3.0+ (glGetBufferSubData does not exist on OpenGL ES). */
final class GpuBuffers {
    private GpuBuffers() {
    }

    static int create(long bytes, int usage) {
        int[] name = new int[1];
        Gl.glGenBuffers(1, name, 0);
        Gl.glBindBuffer(Gl.GL_COPY_WRITE_BUFFER, name[0]);
        Gl.glBufferData(Gl.GL_COPY_WRITE_BUFFER, checkedSize(bytes), null, usage);
        Gl.glBindBuffer(Gl.GL_COPY_WRITE_BUFFER, 0);
        return name[0];
    }

    /** Uploads the whole of {@code data} (from position 0) at {@code offset}. */
    static void upload(int buffer, long offset, ByteBuffer data) {
        ((Buffer) data).clear();
        Gl.glBindBuffer(Gl.GL_COPY_WRITE_BUFFER, buffer);
        Gl.glBufferSubData(Gl.GL_COPY_WRITE_BUFFER, checkedSize(offset), data.capacity(), data);
        Gl.glBindBuffer(Gl.GL_COPY_WRITE_BUFFER, 0);
    }

    /** Copies {@code destination.capacity()} bytes from the buffer into host memory (maps the range for reading). */
    static void read(int buffer, long offset, ByteBuffer destination) {
        int length = destination.capacity();
        Gl.glBindBuffer(Gl.GL_COPY_READ_BUFFER, buffer);
        Buffer mapped = Gl.glMapBufferRange(Gl.GL_COPY_READ_BUFFER, checkedSize(offset), length, Gl.GL_MAP_READ_BIT);
        if (!(mapped instanceof ByteBuffer)) {
            int error = Gl.glGetError();
            Gl.glBindBuffer(Gl.GL_COPY_READ_BUFFER, 0);
            throw new GpuWorkloadException("Mapping " + length + " bytes of a GPU buffer for reading failed (" + GlNames.of(error) + ").");
        }

        try {
            ByteBuffer source = (ByteBuffer) mapped;
            ((Buffer) source).clear();
            ((Buffer) destination).clear();
            destination.put(source);
            ((Buffer) destination).clear();
        } finally {
            Gl.glUnmapBuffer(Gl.GL_COPY_READ_BUFFER);
            Gl.glBindBuffer(Gl.GL_COPY_READ_BUFFER, 0);
        }
    }

    /** A direct little-endian buffer of {@code floats} (position 0). */
    static ByteBuffer floats(float[] values) {
        ByteBuffer buffer = ByteBuffer.allocateDirect(values.length * 4).order(ByteOrder.LITTLE_ENDIAN);
        buffer.asFloatBuffer().put(values);
        return buffer;
    }

    /** The integer hash of common.glsl (hb_hash), bit for bit (unsigned arithmetic modulo 2^32). */
    static int hash(int x) {
        x ^= x >>> 16;
        x *= 0x7feb352d;
        x ^= x >>> 15;
        x *= 0x846ca68b;
        x ^= x >>> 16;
        return x;
    }

    private static int checkedSize(long value) {
        if (value < 0 || value > Integer.MAX_VALUE) {
            throw new GpuWorkloadException("A GPU buffer range of " + value + " bytes is too large for OpenGL ES on Java.");
        }
        return (int) value;
    }
}
