package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;

/** The current context's driver information, shared by the workloads of one test. */
final class GpuDevice {
    final GpuApiInfo info;

    GpuDevice(GpuApiInfo info) {
        this.info = info;
    }

    /** Throws when the driver recorded an error (out of memory, invalid operation...). */
    void checkError(String operation) {
        int error = GLES20.glGetError();
        if (error == GLES20.GL_NO_ERROR) {
            return;
        }

        // Drain any further errors so they are not attributed to the next operation.
        while (GLES20.glGetError() != GLES20.GL_NO_ERROR) {
            // Drain.
        }

        throw error == GLES20.GL_OUT_OF_MEMORY
                ? new GpuWorkloadException(operation + ": the driver ran out of graphics memory.")
                : new GpuWorkloadException(operation + ": OpenGL error " + GlNames.of(error) + " (" + GlNames.hex4(error) + ").");
    }
}
