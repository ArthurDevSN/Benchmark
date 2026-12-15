package io.github.hardwarebenchmark.java.gpu;

import android.opengl.EGL14;
import android.opengl.EGLConfig;
import android.opengl.EGLContext;
import android.opengl.EGLDisplay;
import android.opengl.EGLSurface;

import java.util.Collections;
import java.util.List;

/**
 * Offscreen OpenGL ES context through EGL on the default display, current on the thread that created it. Same choices
 * as the .NET engine on Android: OpenGL ES 3.2, then 3.1, then 3.0; surfaceless when the driver supports
 * EGL_KHR_surfaceless_context, otherwise a 16×16 pbuffer.
 */
public final class EglContext extends GpuContext {
    private static final String DESCRIPTION = "EGL default display";
    private static final int EGL_OPENGL_ES3_BIT = 0x40;
    private static final int EGL_DONT_CARE = -1;
    private static final int EGL_CONTEXT_MAJOR_VERSION = 0x3098;
    private static final int EGL_CONTEXT_MINOR_VERSION = 0x30FB;
    private static final int[][] ES_VERSIONS = {{3, 2}, {3, 1}, {3, 0}};

    private final EGLDisplay display;
    private final EGLContext context;
    private final EGLSurface surface;
    private EglContext(String platform, EGLDisplay display, EGLContext context, EGLSurface surface) {
        // Android's default display never reports a software device, nor a device node.
        super(GpuApi.OpenGLES, platform, false, null);
        this.display = display;
        this.context = context;
        this.surface = surface;
    }

    /** Android's contexts: OpenGL ES only, as the .NET engine on Android. */
    public static final GpuContext.Factory FACTORY = new GpuContext.Factory() {
        @Override
        public List<GpuApi> automaticOrder() {
            return Collections.singletonList(GpuApi.OpenGLES);
        }

        @Override
        public GpuContext create(GpuApi api, List<String> diagnostics) throws GpuUnavailableException {
            if (api != GpuApi.OpenGLES) {
                throw new GpuUnavailableException("Android drivers provide OpenGL ES only; use OpenGL ES.");
            }
            return EglContext.create(diagnostics);
        }
    };

    public static EglContext create(List<String> diagnostics) throws GpuUnavailableException {
        EGLDisplay display = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY);
        if (display == null || display == EGL14.EGL_NO_DISPLAY) {
            diagnostics.add(DESCRIPTION + ": no display (" + GlNames.egl(EGL14.eglGetError()) + ").");
            throw unavailable();
        }

        int[] version = new int[2];
        if (!EGL14.eglInitialize(display, version, 0, version, 1)) {
            diagnostics.add(DESCRIPTION + ": eglInitialize failed (" + GlNames.egl(EGL14.eglGetError()) + ").");
            throw unavailable();
        }

        String extensions = EGL14.eglQueryString(display, EGL14.EGL_EXTENSIONS);
        boolean egl15 = version[0] > 1 || (version[0] == 1 && version[1] >= 5);
        boolean createContext = egl15 || containsToken(extensions, "EGL_KHR_create_context");
        if (!EGL14.eglBindAPI(EGL14.EGL_OPENGL_ES_API)) {
            diagnostics.add(DESCRIPTION + ": the OpenGL ES API is not supported (" + GlNames.egl(EGL14.eglGetError()) + ").");
            throw unavailable();
        }

        int renderable = createContext ? EGL_OPENGL_ES3_BIT : EGL14.EGL_OPENGL_ES2_BIT;
        boolean surfaceless = containsToken(extensions, "EGL_KHR_surfaceless_context");
        EGLConfig config = chooseConfig(display, new int[] {
                EGL14.EGL_SURFACE_TYPE, EGL14.EGL_PBUFFER_BIT, EGL14.EGL_RENDERABLE_TYPE, renderable,
                EGL14.EGL_RED_SIZE, 8, EGL14.EGL_GREEN_SIZE, 8, EGL14.EGL_BLUE_SIZE, 8, EGL14.EGL_NONE});
        if (config == null && surfaceless) {
            config = chooseConfig(display, new int[] {
                    EGL14.EGL_SURFACE_TYPE, EGL_DONT_CARE, EGL14.EGL_RENDERABLE_TYPE, renderable, EGL14.EGL_NONE});
        }

        if (config == null) {
            diagnostics.add(DESCRIPTION + ": no OpenGL ES configuration (" + GlNames.egl(EGL14.eglGetError()) + ").");
            throw unavailable();
        }

        EGLContext context = EGL14.EGL_NO_CONTEXT;
        if (createContext) {
            for (int[] candidate : ES_VERSIONS) {
                context = EGL14.eglCreateContext(display, config, EGL14.EGL_NO_CONTEXT, new int[] {
                        EGL_CONTEXT_MAJOR_VERSION, candidate[0], EGL_CONTEXT_MINOR_VERSION, candidate[1], EGL14.EGL_NONE}, 0);
                if (context != null && context != EGL14.EGL_NO_CONTEXT) {
                    break;
                }
            }
        } else {
            // EGL 1.4 without EGL_KHR_create_context: only the client version can be requested.
            context = EGL14.eglCreateContext(display, config, EGL14.EGL_NO_CONTEXT,
                    new int[] {EGL_CONTEXT_MAJOR_VERSION, 3, EGL14.EGL_NONE}, 0);
        }

        if (context == null || context == EGL14.EGL_NO_CONTEXT) {
            diagnostics.add(DESCRIPTION + ": OpenGL ES context creation failed (" + GlNames.egl(EGL14.eglGetError()) + ").");
            throw unavailable();
        }

        EGLSurface surface = EGL14.EGL_NO_SURFACE;
        if (!surfaceless) {
            surface = EGL14.eglCreatePbufferSurface(display, config,
                    new int[] {EGL14.EGL_WIDTH, 16, EGL14.EGL_HEIGHT, 16, EGL14.EGL_NONE}, 0);
            if (surface == null || surface == EGL14.EGL_NO_SURFACE) {
                diagnostics.add(DESCRIPTION + ": pbuffer creation failed (" + GlNames.egl(EGL14.eglGetError()) + ").");
                EGL14.eglDestroyContext(display, context);
                throw unavailable();
            }
        }

        if (!EGL14.eglMakeCurrent(display, surface, surface, context)) {
            diagnostics.add(DESCRIPTION + ": eglMakeCurrent failed (" + GlNames.egl(EGL14.eglGetError()) + ").");
            if (surface != EGL14.EGL_NO_SURFACE) {
                EGL14.eglDestroySurface(display, surface);
            }
            EGL14.eglDestroyContext(display, context);
            throw unavailable();
        }

        return new EglContext(DESCRIPTION + (surfaceless ? "" : ", pbuffer"), display, context, surface);
    }

    @Override
    protected void release() {
        EGL14.eglMakeCurrent(display, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT);
        if (surface != EGL14.EGL_NO_SURFACE) {
            EGL14.eglDestroySurface(display, surface);
        }
        EGL14.eglDestroyContext(display, context);

        // The display is deliberately not terminated: it is process-wide and shared with the UI renderer.
        EGL14.eglReleaseThread();
    }

    private static EGLConfig chooseConfig(EGLDisplay display, int[] attributes) {
        EGLConfig[] configs = new EGLConfig[1];
        int[] count = new int[1];
        if (!EGL14.eglChooseConfig(display, attributes, 0, configs, 0, 1, count, 0) || count[0] == 0) {
            return null;
        }
        return configs[0];
    }

    static boolean containsToken(String list, String token) {
        if (list == null) {
            return false;
        }
        for (String part : list.split(" ")) {
            if (part.equals(token)) {
                return true;
            }
        }
        return false;
    }

    private static GpuUnavailableException unavailable() {
        return new GpuUnavailableException("No EGL display could create an OpenGL ES context.");
    }
}
