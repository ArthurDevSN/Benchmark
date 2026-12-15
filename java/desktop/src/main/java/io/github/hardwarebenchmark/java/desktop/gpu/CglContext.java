package io.github.hardwarebenchmark.java.desktop.gpu;

import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuContext;
import io.github.hardwarebenchmark.java.gpu.GpuUnavailableException;

import org.lwjgl.BufferUtils;
import org.lwjgl.PointerBuffer;
import org.lwjgl.opengl.CGL;
import org.lwjgl.opengl.GL;

import java.util.List;
import java.util.Locale;

/**
 * Offscreen OpenGL context on macOS through CGL (no window), as the .NET CglContext. macOS stops at OpenGL 4.1 core:
 * compute shaders and shader storage buffers are not available there, so the compute tests report "unsupported" until
 * a Metal backend exists. Only accelerated renderers are accepted (kCGLPFAAccelerated), never the Apple software
 * renderer.
 */
final class CglContext extends GpuContext {
    private static final int COLOR_SIZE = 8;
    private static final int ALPHA_SIZE = 11;
    private static final int DEPTH_SIZE = 12;
    private static final int ACCELERATED = 73;
    private static final int ALLOW_OFFLINE_RENDERERS = 96;
    private static final int OPENGL_PROFILE = 99;
    private static final int PROFILE_GL4_CORE = 0x4100;
    private static final int PROFILE_32_CORE = 0x3200;

    private final long context;

    private CglContext(long context) {
        super(GpuApi.OpenGL, "CGL", false, null);
        this.context = context;
    }

    static CglContext open(List<String> diagnostics) throws GpuUnavailableException {
        int[] attributes = {OPENGL_PROFILE, 0, ACCELERATED, COLOR_SIZE, 24, ALPHA_SIZE, 8, DEPTH_SIZE, 24, ALLOW_OFFLINE_RENDERERS, 0};
        PointerBuffer result = BufferUtils.createPointerBuffer(1);
        int[] count = new int[1];
        long pixelFormat = 0;
        for (int profile : new int[] {PROFILE_GL4_CORE, PROFILE_32_CORE}) {
            attributes[1] = profile;
            int error = CGL.CGLChoosePixelFormat(attributes, result, count);
            if (error == 0 && result.get(0) != 0 && count[0] > 0) {
                pixelFormat = result.get(0);
                break;
            }
            diagnostics.add(String.format(Locale.ROOT, "CGL: no accelerated pixel format for profile 0x%04X (error %d).", profile, error));
        }
        if (pixelFormat == 0) {
            throw new GpuUnavailableException("CGL: no accelerated OpenGL renderer is available.");
        }

        try {
            PointerBuffer created = BufferUtils.createPointerBuffer(1);
            int error = CGL.CGLCreateContext(pixelFormat, 0L, created);
            long context = created.get(0);
            if (error != 0 || context == 0) {
                throw new GpuUnavailableException("CGL: CGLCreateContext failed (error " + error + ").");
            }
            error = CGL.CGLSetCurrentContext(context);
            if (error != 0) {
                CGL.CGLDestroyContext(context);
                throw new GpuUnavailableException("CGL: CGLSetCurrentContext failed (error " + error + ").");
            }
            try {
                GL.createCapabilities();
            } catch (RuntimeException | LinkageError e) {
                CGL.CGLSetCurrentContext(0L);
                CGL.CGLDestroyContext(context);
                throw new GpuUnavailableException("CGL: the OpenGL functions could not be loaded (" + e.getMessage() + ").", e);
            }
            ContextGlBackend.bind(DesktopGpu.OPENGL);
            return new CglContext(context);
        } finally {
            CGL.CGLDestroyPixelFormat(pixelFormat);
        }
    }

    @Override
    protected void release() {
        GL.setCapabilities(null);
        ContextGlBackend.unbind();
        CGL.CGLSetCurrentContext(0L);
        CGL.CGLDestroyContext(context);
    }
}
