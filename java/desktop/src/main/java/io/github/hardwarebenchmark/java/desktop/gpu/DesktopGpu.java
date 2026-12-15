package io.github.hardwarebenchmark.java.desktop.gpu;

import io.github.hardwarebenchmark.java.desktop.platform.HostOs;
import io.github.hardwarebenchmark.java.gpu.Gl;
import io.github.hardwarebenchmark.java.gpu.GlBackend;
import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuContext;
import io.github.hardwarebenchmark.java.gpu.GpuUnavailableException;

import org.lwjgl.egl.EGL;
import org.lwjgl.egl.EGL10;
import org.lwjgl.opengl.GL;
import org.lwjgl.opengles.GLES;
import org.lwjgl.system.Configuration;
import org.lwjgl.system.FunctionProvider;
import org.lwjgl.system.Library;
import org.lwjgl.system.SharedLibrary;

import java.nio.ByteBuffer;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/**
 * OpenGL on the desktop through LWJGL, with the native context API of each system as the .NET engine: EGL on Linux
 * (OpenGL, then OpenGL ES), WGL on Windows and CGL on macOS (OpenGL only).
 */
public final class DesktopGpu {
    static final GlBackend OPENGL = new LwjglGlBackend();
    static final GlBackend OPENGL_ES = new LwjglGlesBackend();

    private static boolean installed;
    private static String eglError;
    private static boolean eglLoaded;
    private static boolean openGlLoaded;
    private static boolean openGlEsLoaded;
    private static EglFunctions openGlFunctions;
    private static EglFunctions openGlEsFunctions;

    private DesktopGpu() {
    }

    /** Installs the desktop OpenGL backend and context factory. Call it before any other LWJGL class is used. */
    public static synchronized void install() {
        if (installed) {
            return;
        }
        if (HostOs.current() != HostOs.WINDOWS && HostOs.current() != HostOs.MACOS) {
            // EGL contexts load their functions through EGL: LWJGL must not pick GLX by itself (no X server is needed).
            Configuration.OPENGL_EXPLICIT_INIT.set(true);
            Configuration.OPENGLES_EXPLICIT_INIT.set(true);
            Configuration.EGL_EXPLICIT_INIT.set(true);
        }
        Gl.install(new ContextGlBackend());
        GpuContext.install(new Factory());
        installed = true;
    }

    private static final class Factory implements GpuContext.Factory {
        @Override
        public List<GpuApi> automaticOrder() {
            switch (HostOs.current()) {
                case WINDOWS:
                case MACOS:
                    return Collections.singletonList(GpuApi.OpenGL);
                default:
                    return Arrays.asList(GpuApi.OpenGL, GpuApi.OpenGLES);
            }
        }

        @Override
        public GpuContext create(GpuApi api, List<String> diagnostics) throws GpuUnavailableException {
            switch (HostOs.current()) {
                case WINDOWS:
                    if (api != GpuApi.OpenGL) {
                        throw new GpuUnavailableException("OpenGL ES is not provided by Windows drivers; use OpenGL.");
                    }
                    return WglContext.open(diagnostics);
                case MACOS:
                    if (api != GpuApi.OpenGL) {
                        throw new GpuUnavailableException("OpenGL ES is not available on macOS; use OpenGL.");
                    }
                    return CglContext.open(diagnostics);
                default:
                    return EglContext.open(api, diagnostics);
            }
        }
    }

    /** Loads libEGL once; throws when it is missing (the GPU tests are then unavailable, as in the .NET app). */
    static synchronized void requireEgl() throws GpuUnavailableException {
        if (!eglLoaded && eglError == null) {
            try {
                EGL.create();
                eglLoaded = true;
            } catch (RuntimeException | LinkageError e) {
                eglError = "The EGL library (libEGL) is not installed.";
            }
        }
        if (!eglLoaded) {
            throw new GpuUnavailableException(eglError);
        }
    }

    /**
     * Loads the OpenGL or OpenGL ES functions for EGL contexts: eglGetProcAddress first when the display allows it for
     * every function (EGL 1.5, EGL_KHR_get_all_proc_addresses), otherwise the client library's exports. LWJGL keeps
     * one of the two APIs loaded at a time, so asking for the other one unloads the first (contexts of the two APIs
     * are not used at the same time: GPU tests run one after the other).
     */
    static synchronized void requireEglClient(GpuApi api, boolean allProcAddresses) {
        if (api == GpuApi.OpenGL) {
            if (openGlEsLoaded) {
                GLES.destroy();
                openGlEsLoaded = false;
            }
            if (!openGlLoaded) {
                if (openGlFunctions == null) {
                    openGlFunctions = new EglFunctions(new String[] {"libOpenGL.so.0", "libGL.so.1"});
                }
                GL.create(openGlFunctions);
                openGlLoaded = true;
            }
            openGlFunctions.allProcAddresses = allProcAddresses;
        } else {
            if (openGlLoaded) {
                GL.destroy();
                openGlLoaded = false;
            }
            if (!openGlEsLoaded) {
                if (openGlEsFunctions == null) {
                    openGlEsFunctions = new EglFunctions(new String[] {"libGLESv2.so.2", "libGLESv2.so"});
                }
                GLES.create(openGlEsFunctions);
                openGlEsLoaded = true;
            }
            openGlEsFunctions.allProcAddresses = allProcAddresses;
        }
    }

    /** Function addresses of the client API of EGL contexts. */
    private static final class EglFunctions implements FunctionProvider {
        private final String[] libraryNames;
        private SharedLibrary library;
        private boolean libraryTried;
        volatile boolean allProcAddresses = true;

        EglFunctions(String[] libraryNames) {
            this.libraryNames = libraryNames;
        }

        @Override
        public long getFunctionAddress(ByteBuffer functionName) {
            boolean all = allProcAddresses;
            if (all) {
                long address = EGL10.eglGetProcAddress(functionName);
                if (address != 0) {
                    return address;
                }
            }
            SharedLibrary client = library();
            if (client != null) {
                long address = client.getFunctionAddress(functionName);
                if (address != 0) {
                    return address;
                }
            }
            // Without EGL_KHR_get_all_proc_addresses, eglGetProcAddress is only valid for extension functions.
            return all ? 0 : EGL10.eglGetProcAddress(functionName);
        }

        private synchronized SharedLibrary library() {
            if (!libraryTried) {
                libraryTried = true;
                for (String name : libraryNames) {
                    try {
                        library = Library.loadNative(DesktopGpu.class, "org.lwjgl.opengl", name);
                        break;
                    } catch (RuntimeException | LinkageError ignored) {
                        // try the next name
                    }
                }
            }
            return library;
        }
    }

    static boolean containsToken(String list, String token) {
        if (list == null) {
            return false;
        }
        for (String item : list.split(" ")) {
            if (item.equals(token)) {
                return true;
            }
        }
        return false;
    }
}
