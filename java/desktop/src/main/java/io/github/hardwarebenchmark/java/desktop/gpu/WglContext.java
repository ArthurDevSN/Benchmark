package io.github.hardwarebenchmark.java.desktop.gpu;

import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuContext;
import io.github.hardwarebenchmark.java.gpu.GpuUnavailableException;

import org.lwjgl.opengl.GL;
import org.lwjgl.opengl.WGL;
import org.lwjgl.opengl.WGLARBCreateContext;
import org.lwjgl.opengl.WGLCapabilities;
import org.lwjgl.system.MemoryStack;
import org.lwjgl.system.MemoryUtil;
import org.lwjgl.system.windows.GDI32;
import org.lwjgl.system.windows.PIXELFORMATDESCRIPTOR;
import org.lwjgl.system.windows.User32;
import org.lwjgl.system.windows.WNDCLASSEX;
import org.lwjgl.system.windows.WindowsLibrary;

import java.nio.IntBuffer;
import java.util.List;

/**
 * Offscreen OpenGL context on Windows, as the .NET WglContext: WGL needs a device context, so a hidden 16×16 window
 * (never shown) owns the pixel format; rendering happens in framebuffer objects only. A core profile context is
 * requested through WGL_ARB_create_context; without it the legacy context is used as is. The window, its device
 * context and the OpenGL context are created and destroyed on the thread that uses them.
 */
final class WglContext extends GpuContext {
    private static final String CLASS_NAME = "HardwareBenchmarkOffscreenGL";
    private static final int CS_OWNDC = 0x0020;
    private static final int WINDOW_STYLE = 0x00CF0000 | 0x04000000 | 0x02000000; // WS_OVERLAPPEDWINDOW | WS_CLIPSIBLINGS | WS_CLIPCHILDREN
    private static final int PFD_DOUBLEBUFFER = 0x1;
    private static final int PFD_DRAW_TO_WINDOW = 0x4;
    private static final int PFD_SUPPORT_OPENGL = 0x20;
    private static final int PFD_GENERIC_FORMAT = 0x40;
    private static final int PFD_GENERIC_ACCELERATED = 0x1000;
    private static final int WGL_CONTEXT_MAJOR_VERSION_ARB = 0x2091;
    private static final int WGL_CONTEXT_MINOR_VERSION_ARB = 0x2092;
    private static final int WGL_CONTEXT_PROFILE_MASK_ARB = 0x9126;
    private static final int WGL_CONTEXT_CORE_PROFILE_BIT_ARB = 0x1;
    private static final int ERROR_CLASS_ALREADY_EXISTS = 1410;
    private static final int[][] VERSIONS = {{4, 6}, {4, 5}, {4, 4}, {4, 3}, {4, 2}, {4, 1}, {4, 0}, {3, 3}};

    private static boolean classRegistered;

    private final long window;
    private final long deviceContext;
    private final long context;

    private WglContext(String platform, boolean generic, long window, long deviceContext, long context) {
        super(GpuApi.OpenGL, platform, generic, null);
        this.window = window;
        this.deviceContext = deviceContext;
        this.context = context;
    }

    static WglContext open(List<String> diagnostics) throws GpuUnavailableException {
        ensureWindowClass();
        long window;
        try (MemoryStack stack = MemoryStack.stackPush()) {
            IntBuffer error = stack.mallocInt(1);
            window = User32.CreateWindowEx(error, 0, CLASS_NAME, CLASS_NAME, WINDOW_STYLE, 0, 0, 16, 16, 0L, 0L, WindowsLibrary.HINSTANCE, 0L);
            if (window == 0) {
                throw new GpuUnavailableException("WGL: the hidden window could not be created (error " + error.get(0) + ").");
            }
        }

        long deviceContext = User32.GetDC(window);
        long legacy = 0;
        long context = 0;
        try (MemoryStack stack = MemoryStack.stackPush()) {
            IntBuffer error = stack.mallocInt(1);
            PIXELFORMATDESCRIPTOR descriptor = PIXELFORMATDESCRIPTOR.calloc(stack)
                    .nSize((short) PIXELFORMATDESCRIPTOR.SIZEOF)
                    .nVersion((short) 1)
                    .dwFlags(PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER)
                    .cColorBits((byte) 32)
                    .cAlphaBits((byte) 8)
                    .cDepthBits((byte) 24)
                    .cStencilBits((byte) 8);
            int format = GDI32.ChoosePixelFormat(error, deviceContext, descriptor);
            if (format == 0 || !GDI32.SetPixelFormat(error, deviceContext, format, descriptor)) {
                throw new GpuUnavailableException("WGL: no OpenGL pixel format (error " + error.get(0) + ").");
            }
            PIXELFORMATDESCRIPTOR actual = PIXELFORMATDESCRIPTOR.calloc(stack);
            GDI32.DescribePixelFormat(error, deviceContext, format, actual);
            boolean generic = (actual.dwFlags() & PFD_GENERIC_FORMAT) != 0 && (actual.dwFlags() & PFD_GENERIC_ACCELERATED) == 0;

            legacy = WGL.wglCreateContext(error, deviceContext);
            if (legacy == 0 || !WGL.wglMakeCurrent(error, deviceContext, legacy)) {
                throw new GpuUnavailableException("WGL: wglCreateContext failed (error " + error.get(0) + ").");
            }

            context = legacy;
            String platform = "WGL (compatibility context)";
            // Read from the current context (the legacy one) the first time.
            WGLCapabilities wgl = GL.getCapabilitiesWGL();
            if (wgl.WGL_ARB_create_context && wgl.wglCreateContextAttribsARB != 0) {
                for (int[] version : VERSIONS) {
                    long core = WGLARBCreateContext.wglCreateContextAttribsARB(deviceContext, 0L, new int[] {
                            WGL_CONTEXT_MAJOR_VERSION_ARB, version[0], WGL_CONTEXT_MINOR_VERSION_ARB, version[1],
                            WGL_CONTEXT_PROFILE_MASK_ARB, WGL_CONTEXT_CORE_PROFILE_BIT_ARB, 0});
                    if (core != 0) {
                        context = core;
                        platform = "WGL";
                        break;
                    }
                }
            } else {
                diagnostics.add("WGL_ARB_create_context is not available: using the legacy context.");
            }

            if (context != legacy) {
                WGL.wglMakeCurrent(null, deviceContext, context);
                WGL.wglDeleteContext(null, legacy);
            }
            legacy = 0;
            GL.createCapabilities();
            ContextGlBackend.bind(DesktopGpu.OPENGL);
            return new WglContext(platform, generic, window, deviceContext, context);
        } catch (GpuUnavailableException | RuntimeException | LinkageError e) {
            WGL.wglMakeCurrent(null, 0L, 0L);
            if (legacy != 0) {
                WGL.wglDeleteContext(null, legacy);
            }
            if (context != 0 && context != legacy) {
                WGL.wglDeleteContext(null, context);
            }
            User32.ReleaseDC(window, deviceContext);
            User32.DestroyWindow(null, window);
            if (e instanceof GpuUnavailableException) {
                throw (GpuUnavailableException) e;
            }
            throw new GpuUnavailableException("WGL: " + e.getMessage(), e);
        }
    }

    @Override
    protected void release() {
        GL.setCapabilities(null);
        ContextGlBackend.unbind();
        WGL.wglMakeCurrent(null, 0L, 0L);
        WGL.wglDeleteContext(null, context);
        User32.ReleaseDC(window, deviceContext);
        User32.DestroyWindow(null, window);
    }

    /** Registers the window class once for the process (it stays registered). */
    private static synchronized void ensureWindowClass() throws GpuUnavailableException {
        if (classRegistered) {
            return;
        }
        try (MemoryStack stack = MemoryStack.stackPush()) {
            IntBuffer error = stack.mallocInt(1);
            WNDCLASSEX windowClass = WNDCLASSEX.calloc(stack)
                    .cbSize(WNDCLASSEX.SIZEOF)
                    .style(CS_OWNDC)
                    .hInstance(WindowsLibrary.HINSTANCE)
                    .lpszClassName(stack.UTF16(CLASS_NAME));
            MemoryUtil.memPutAddress(windowClass.address() + WNDCLASSEX.LPFNWNDPROC, User32.Functions.DefWindowProc);
            if (User32.RegisterClassEx(error, windowClass) == 0 && error.get(0) != ERROR_CLASS_ALREADY_EXISTS) {
                throw new GpuUnavailableException("WGL: the window class could not be registered (error " + error.get(0) + ").");
            }
        }
        classRegistered = true;
    }
}
