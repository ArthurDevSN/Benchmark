package io.github.hardwarebenchmark.java.gpu;

/** How the frames are produced. Software and virtual renderers are never compared with hardware results. */
public enum GpuRendererClass {
    /** A GPU driver renders the frames. */
    Hardware,
    /** The CPU rasterizes the frames (SwiftShader, llvmpipe...): the GPU is not measured. */
    Software,
    /** A paravirtualized device forwards the work to a host GPU (Android Emulator, virgl...). */
    Virtual
}
