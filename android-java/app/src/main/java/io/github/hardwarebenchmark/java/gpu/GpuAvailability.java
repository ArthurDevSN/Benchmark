package io.github.hardwarebenchmark.java.gpu;

import io.github.hardwarebenchmark.java.core.Availability;

/** Decides from what the driver reported whether a GPU workload can run, and explains why not (the .NET messages). */
final class GpuAvailability {
    private GpuAvailability() {
    }

    /** @param frame width and height of the rendered frames, or null for workloads without frames. */
    static Availability check(GpuProbe.Result probe, GpuTestOptions options, GpuFeature feature, int[] frame) {
        GpuApiInfo info = probe.info;
        if (info == null) {
            return Availability.unsupported("No OpenGL or OpenGL ES driver could create a context: " + probe.error);
        }
        if (!info.meetsBaseline()) {
            return Availability.unsupported("The driver provides " + info.versionLabel() + "; OpenGL 3.3 or OpenGL ES 3.0 is required.");
        }
        if (info.isSoftware() && !options.allowSoftwareRenderer) {
            return Availability.unsupported("Only a software renderer is available (" + info.renderer
                    + "): it runs on the CPU, so GPU workloads run only when software rendering is explicitly allowed (results are then labelled and not scored).");
        }
        if (feature == GpuFeature.TESSELLATION && !info.supportsTessellation()) {
            return Availability.unsupported("Tessellation shaders need OpenGL 4.0 or OpenGL ES 3.2; the driver provides " + info.versionLabel() + ".");
        }
        if (feature == GpuFeature.COMPUTE && !info.supportsCompute()) {
            return Availability.unsupported("Compute shaders need OpenGL 4.3 or OpenGL ES 3.1; the driver provides " + info.versionLabel() + ".");
        }
        if (frame != null) {
            int max = Math.min(info.maxTextureSize, info.maxRenderbufferSize);
            if (frame[0] > max || frame[1] > max) {
                return Availability.unsupported(frame[0] + "×" + frame[1] + " exceeds the largest render target of this driver (" + max + " pixels).");
            }
        }
        return Availability.SUPPORTED;
    }
}
