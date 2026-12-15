package io.github.hardwarebenchmark.java.gpu;


import java.util.Collections;
import java.util.HashSet;
import java.util.Locale;
import java.util.Set;

/** What the OpenGL or OpenGL ES driver reports about itself, read from a live context (never assumed). */
public final class GpuApiInfo {
    private static final String[] SOFTWARE_MARKERS = {
        "llvmpipe", "softpipe", "swrast", "software rasterizer", "lavapipe", "swiftshader",
        "Microsoft Basic Render", "GDI Generic", "Apple Software Renderer", "OSMesa",
    };

    // "Android Emulator OpenGL ES Translator (<host GPU>)" forwards to the host GPU (with SwiftShader it is software,
    // which the software markers catch first).
    private static final String[] VIRTUAL_MARKERS = {"virgl", "virtio", "SVGA3D", "VMware", "VirtualBox", "Parallels", "Android Emulator"};

    public final GpuApi api;
    public final int major;
    public final int minor;
    public final String version;
    public final String shadingLanguageVersion;
    public final String vendor;
    public final String renderer;

    /** Context creation path ("EGL default display", "EGL default display, pbuffer", "CGL"...). */
    public final String platform;

    public final String deviceName;
    public final GpuRendererClass rendererClass;

    /** Why {@link #rendererClass} was chosen (the matching evidence). */
    public final String rendererClassReason;

    public final int maxTextureSize;
    public final int maxRenderbufferSize;
    public final int maxSamples;
    public final int maxTessellationLevel;
    public final int maxComputeWorkGroupInvocations;
    public final long maxShaderStorageBlockSize;
    public final int shaderStorageOffsetAlignment;

    /** Dedicated video memory (GL_NVX_gpu_memory_info); null when not reported. */
    public final Long dedicatedMemoryBytes;

    public final Set<String> extensions;

    GpuApiInfo(GpuApi api, int major, int minor, String version, String shadingLanguageVersion, String vendor, String renderer,
            String platform, String deviceName, GpuRendererClass rendererClass, String rendererClassReason,
            int maxTextureSize, int maxRenderbufferSize, int maxSamples, int maxTessellationLevel,
            int maxComputeWorkGroupInvocations, long maxShaderStorageBlockSize, int shaderStorageOffsetAlignment,
            Long dedicatedMemoryBytes, Set<String> extensions) {
        this.api = api;
        this.major = major;
        this.minor = minor;
        this.version = version;
        this.shadingLanguageVersion = shadingLanguageVersion;
        this.vendor = vendor;
        this.renderer = renderer;
        this.platform = platform;
        this.deviceName = deviceName;
        this.rendererClass = rendererClass;
        this.rendererClassReason = rendererClassReason;
        this.maxTextureSize = maxTextureSize;
        this.maxRenderbufferSize = maxRenderbufferSize;
        this.maxSamples = maxSamples;
        this.maxTessellationLevel = maxTessellationLevel;
        this.maxComputeWorkGroupInvocations = maxComputeWorkGroupInvocations;
        this.maxShaderStorageBlockSize = maxShaderStorageBlockSize;
        this.shaderStorageOffsetAlignment = shaderStorageOffsetAlignment;
        this.dedicatedMemoryBytes = dedicatedMemoryBytes;
        this.extensions = Collections.unmodifiableSet(extensions);
    }

    public String apiName() {
        return api.displayName();
    }

    public String versionLabel() {
        return apiName() + " " + major + "." + minor;
    }

    /** OpenGL 3.3 or OpenGL ES 3.0: the baseline of every scene. */
    public boolean meetsBaseline() {
        return api == GpuApi.OpenGL ? atLeast(3, 3) : atLeast(3, 0);
    }

    /** Compute shaders and shader storage buffers (OpenGL 4.3, OpenGL ES 3.1). */
    public boolean supportsCompute() {
        return api == GpuApi.OpenGL ? atLeast(4, 3) : atLeast(3, 1);
    }

    /** Tessellation shaders (OpenGL 4.0, OpenGL ES 3.2). */
    public boolean supportsTessellation() {
        return api == GpuApi.OpenGL ? atLeast(4, 0) : atLeast(3, 2);
    }

    public boolean isSoftware() {
        return rendererClass == GpuRendererClass.Software;
    }

    public boolean atLeast(int requiredMajor, int requiredMinor) {
        return major > requiredMajor || (major == requiredMajor && minor >= requiredMinor);
    }

    /** Reads the driver strings and limits of the context current on this thread. */
    public static GpuApiInfo query(GpuContext context) {
        String version = orEmpty(Gl.glGetString(Gl.GL_VERSION));
        int[] parsed = parseVersion(version);
        String vendor = orEmpty(Gl.glGetString(Gl.GL_VENDOR));
        String renderer = orEmpty(Gl.glGetString(Gl.GL_RENDERER));
        Set<String> extensions = new HashSet<>();
        int count = integer(Gl.GL_NUM_EXTENSIONS);
        for (int i = 0; i < count; i++) {
            String name = Gl.glGetStringi(Gl.GL_EXTENSIONS, i);
            if (name != null && !name.isEmpty()) {
                extensions.add(name);
            }
        }

        String[] classification = classify(renderer, context.platformReportsSoftware);
        GpuRendererClass rendererClass = GpuRendererClass.valueOf(classification[0]);
        int major = parsed[0];
        int minor = parsed[1];
        boolean desktop = context.api == GpuApi.OpenGL;
        boolean tessellation = desktop ? major >= 4 : major > 3 || (major == 3 && minor >= 2);
        boolean compute = desktop ? major > 4 || (major == 4 && minor >= 3) : major > 3 || (major == 3 && minor >= 1);
        int maxTessellationLevel = tessellation ? integer(Gl.GL_MAX_TESS_GEN_LEVEL) : 0;
        int maxInvocations = 0;
        long maxBlock = 0;
        int alignment = 0;
        if (compute) {
            long[] block = new long[1];
            Gl.glGetInteger64v(Gl.GL_MAX_SHADER_STORAGE_BLOCK_SIZE, block, 0);
            maxBlock = block[0];
            maxInvocations = integer(Gl.GL_MAX_COMPUTE_WORK_GROUP_INVOCATIONS);
            alignment = integer(Gl.GL_SHADER_STORAGE_BUFFER_OFFSET_ALIGNMENT);
        }

        // Software renderers advertise the extension too (Mesa), but what they report is not video memory.
        Long dedicated = null;
        if (rendererClass != GpuRendererClass.Software && extensions.contains("GL_NVX_gpu_memory_info")) {
            int kib = integer(0x9047); // GL_GPU_MEMORY_INFO_DEDICATED_VIDMEM_NVX, in KiB.
            dedicated = kib > 0 ? kib * 1024L : null;
        }

        GpuApiInfo info = new GpuApiInfo(context.api, major, minor, version,
                orEmpty(Gl.glGetString(Gl.GL_SHADING_LANGUAGE_VERSION)), vendor, renderer, context.platform,
                context.deviceName, rendererClass, classification[1], integer(Gl.GL_MAX_TEXTURE_SIZE),
                integer(Gl.GL_MAX_RENDERBUFFER_SIZE), integer(Gl.GL_MAX_SAMPLES), maxTessellationLevel,
                maxInvocations, maxBlock, alignment, dedicated, extensions);

        // Leave no error behind for the tests (some drivers raise one for queries they do not know).
        while (Gl.glGetError() != Gl.GL_NO_ERROR) {
            // Drain.
        }
        return info;
    }

    /**
     * Classifies a renderer from the driver string: {class name, reason}. Software rasterizers are recognized by name;
     * virtual devices by the paravirtual driver names. Everything else is a hardware driver.
     */
    public static String[] classify(String renderer, boolean platformReportsSoftware) {
        if (platformReportsSoftware) {
            return new String[] {GpuRendererClass.Software.name(), "the platform reports a software device"};
        }

        String text = renderer == null ? "" : renderer.toLowerCase(Locale.ROOT);
        for (String marker : SOFTWARE_MARKERS) {
            if (text.contains(marker.toLowerCase(Locale.ROOT))) {
                return new String[] {GpuRendererClass.Software.name(), "software rasterizer \"" + marker + "\""};
            }
        }
        for (String marker : VIRTUAL_MARKERS) {
            if (text.contains(marker.toLowerCase(Locale.ROOT))) {
                return new String[] {GpuRendererClass.Virtual.name(), "paravirtualized device \"" + marker + "\""};
            }
        }
        return new String[] {GpuRendererClass.Hardware.name(), "hardware driver"};
    }

    private static int[] parseVersion(String version) {
        int major = integer(Gl.GL_MAJOR_VERSION);
        int minor = integer(Gl.GL_MINOR_VERSION);
        if (Gl.glGetError() == Gl.GL_NO_ERROR && major > 0) {
            return new int[] {major, minor};
        }
        return parseVersionString(version);
    }

    /** "OpenGL ES 3.2 V@0615.0 ..." or "4.6.0 NVIDIA 560.94" → {3, 2} / {4, 6}; {0, 0} when unreadable. */
    static int[] parseVersionString(String version) {
        String text = version.startsWith("OpenGL ES ") ? version.substring("OpenGL ES ".length()) : version;
        String[] parts = text.split("[. ]", 3);
        if (parts.length >= 2) {
            try {
                return new int[] {Integer.parseInt(parts[0]), Integer.parseInt(parts[1])};
            } catch (NumberFormatException ignored) {
                // Fall through.
            }
        }
        return new int[] {0, 0};
    }

    private static int integer(int name) {
        int[] value = new int[1];
        Gl.glGetIntegerv(name, value, 0);
        return value[0];
    }

    private static String orEmpty(String value) {
        return value == null ? "" : value;
    }
}
