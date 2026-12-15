package io.github.hardwarebenchmark.java.desktop.gpu;

import io.github.hardwarebenchmark.java.gpu.GlNames;
import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuContext;
import io.github.hardwarebenchmark.java.gpu.GpuUnavailableException;

import org.lwjgl.BufferUtils;
import org.lwjgl.PointerBuffer;
import org.lwjgl.egl.EGL;
import org.lwjgl.egl.EGL10;
import org.lwjgl.egl.EGL12;
import org.lwjgl.egl.EGLCapabilities;
import org.lwjgl.egl.EXTDeviceEnumeration;
import org.lwjgl.egl.EXTDeviceQuery;
import org.lwjgl.opengl.GL;
import org.lwjgl.opengles.GLES;
import org.lwjgl.system.JNI;

import java.util.ArrayList;
import java.util.List;

/**
 * Offscreen context through EGL (Linux and other EGL platforms), as the .NET EglContext. Display selection order:
 * hardware devices of EGL_EXT_platform_device, software devices (EGL_MESA_device_software), the Mesa surfaceless
 * platform, then the default display. No window system is needed, so the benchmark also runs on headless machines.
 */
final class EglContext extends GpuContext {
    private static final int[][] DESKTOP_VERSIONS = {{4, 6}, {4, 5}, {4, 4}, {4, 3}, {4, 2}, {4, 1}, {4, 0}, {3, 3}};
    private static final int[][] ES_VERSIONS = {{3, 2}, {3, 1}, {3, 0}};

    private static final int EGL_EXTENSIONS = 0x3055;
    private static final int EGL_NONE = 0x3038;
    private static final int EGL_SURFACE_TYPE = 0x3033;
    private static final int EGL_PBUFFER_BIT = 0x0001;
    private static final int EGL_RENDERABLE_TYPE = 0x3040;
    private static final int EGL_RED_SIZE = 0x3024;
    private static final int EGL_GREEN_SIZE = 0x3023;
    private static final int EGL_BLUE_SIZE = 0x3022;
    private static final int EGL_DONT_CARE = -1;
    private static final int EGL_WIDTH = 0x3057;
    private static final int EGL_HEIGHT = 0x3056;
    private static final int EGL_OPENGL_API = 0x30A2;
    private static final int EGL_OPENGL_ES_API = 0x30A0;
    private static final int EGL_OPENGL_BIT = 0x0008;
    private static final int EGL_OPENGL_ES2_BIT = 0x0004;
    private static final int EGL_OPENGL_ES3_BIT = 0x0040;
    private static final int EGL_CONTEXT_MAJOR_VERSION = 0x3098;
    private static final int EGL_CONTEXT_MINOR_VERSION = 0x30FB;
    private static final int EGL_CONTEXT_OPENGL_PROFILE_MASK = 0x30FD;
    private static final int EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT = 0x0001;
    private static final int EGL_PLATFORM_DEVICE_EXT = 0x313F;
    private static final int EGL_PLATFORM_SURFACELESS_MESA = 0x31DD;
    private static final int EGL_DRM_DEVICE_FILE_EXT = 0x3233;
    private static final int EGL_DRM_RENDER_NODE_FILE_EXT = 0x3377;

    private final long display;
    private final long context;
    private final long surface;

    private EglContext(GpuApi api, String platform, boolean software, String deviceName, long display, long context, long surface) {
        super(api, platform, software, deviceName);
        this.display = display;
        this.context = context;
        this.surface = surface;
    }

    /** A display to try: its description is recorded with the results ("EGL device (/dev/dri/renderD128)"). */
    private interface Opener {
        long open();
    }

    private static final class Candidate {
        final Opener open;
        final String description;
        final boolean software;
        final String node;

        Candidate(Opener open, String description, boolean software, String node) {
            this.open = open;
            this.description = description;
            this.software = software;
            this.node = node;
        }
    }

    static EglContext open(GpuApi api, List<String> diagnostics) throws GpuUnavailableException {
        DesktopGpu.requireEgl();
        EGLCapabilities client = EGL.getCapabilities();
        String clientExtensions = EGL10.eglQueryString(0L, EGL_EXTENSIONS);
        if (clientExtensions == null) {
            clientExtensions = "";
            EGL10.eglGetError(); // EGL 1.4 without client extensions reports EGL_BAD_DISPLAY: not an error here
        }
        for (Candidate candidate : candidates(client, clientExtensions)) {
            long display = candidate.open.open();
            if (display == 0) {
                diagnostics.add(candidate.description + ": no display (" + GlNames.egl(EGL10.eglGetError()) + ").");
                continue;
            }
            EglContext context = tryCreate(api, display, candidate, clientExtensions, diagnostics);
            if (context != null) {
                return context;
            }
        }
        throw new GpuUnavailableException("No EGL display could create an " + api.displayName() + " context.");
    }

    @Override
    protected void release() {
        if (api == GpuApi.OpenGL) {
            GL.setCapabilities(null);
        } else {
            GLES.setCapabilities(null);
        }
        ContextGlBackend.unbind();
        EGL10.eglMakeCurrent(display, 0L, 0L, 0L);
        if (surface != 0) {
            EGL10.eglDestroySurface(display, surface);
        }
        EGL10.eglDestroyContext(display, context);
        // The display is deliberately not terminated: EGL displays are process-wide and may be shared with the UI toolkit.
        EGL12.eglReleaseThread();
    }

    private static List<Candidate> candidates(EGLCapabilities client, String clientExtensions) {
        boolean platformDisplay = client.eglGetPlatformDisplayEXT != 0 || client.eglGetPlatformDisplay != 0;
        List<Candidate> hardware = new ArrayList<>();
        List<Candidate> software = new ArrayList<>();
        boolean enumerate = client.eglQueryDevicesEXT != 0 && client.eglQueryDeviceStringEXT != 0 && platformDisplay
                && DesktopGpu.containsToken(clientExtensions, "EGL_EXT_platform_device");
        if (enumerate) {
            for (long device : queryDevices()) {
                String extensions = EXTDeviceQuery.eglQueryDeviceStringEXT(device, EGL_EXTENSIONS);
                boolean isSoftware = DesktopGpu.containsToken(extensions, "EGL_MESA_device_software");
                String node = null;
                if (DesktopGpu.containsToken(extensions, "EGL_EXT_device_drm_render_node")) {
                    node = EXTDeviceQuery.eglQueryDeviceStringEXT(device, EGL_DRM_RENDER_NODE_FILE_EXT);
                }
                if (node == null && DesktopGpu.containsToken(extensions, "EGL_EXT_device_drm")) {
                    node = EXTDeviceQuery.eglQueryDeviceStringEXT(device, EGL_DRM_DEVICE_FILE_EXT);
                }
                String description = isSoftware ? "EGL software device" : node == null ? "EGL device" : "EGL device (" + node + ")";
                Candidate candidate = new Candidate(() -> platformDisplay(client, EGL_PLATFORM_DEVICE_EXT, device), description, isSoftware, node);
                // Hardware devices first; the order between devices of the same kind is the driver's.
                (isSoftware ? software : hardware).add(candidate);
            }
        }
        List<Candidate> list = new ArrayList<>(hardware);
        list.addAll(software);
        if (platformDisplay && DesktopGpu.containsToken(clientExtensions, "EGL_MESA_platform_surfaceless")) {
            list.add(new Candidate(() -> platformDisplay(client, EGL_PLATFORM_SURFACELESS_MESA, 0L), "EGL surfaceless platform", false, null));
        }
        list.add(new Candidate(() -> EGL10.eglGetDisplay(0L), "EGL default display", false, null));
        return list;
    }

    private static long[] queryDevices() {
        int[] count = new int[1];
        if (!EXTDeviceEnumeration.eglQueryDevicesEXT(null, count) || count[0] <= 0) {
            return new long[0];
        }
        PointerBuffer devices = BufferUtils.createPointerBuffer(count[0]);
        if (!EXTDeviceEnumeration.eglQueryDevicesEXT(devices, count)) {
            return new long[0];
        }
        long[] result = new long[Math.min(count[0], devices.capacity())];
        for (int i = 0; i < result.length; i++) {
            result[i] = devices.get(i);
        }
        return result;
    }

    /**
     * eglGetPlatformDisplayEXT when exported (as the .NET loader), otherwise EGL 1.5's eglGetPlatformDisplay. Called
     * through the function pointer: LWJGL's wrappers reject the null native display that the surfaceless platform
     * takes.
     */
    private static long platformDisplay(EGLCapabilities client, int platform, long nativeDisplay) {
        long function = client.eglGetPlatformDisplayEXT != 0 ? client.eglGetPlatformDisplayEXT : client.eglGetPlatformDisplay;
        return JNI.callPPP(platform, nativeDisplay, 0L, function);
    }

    private static EglContext tryCreate(GpuApi api, long display, Candidate candidate, String clientExtensions, List<String> diagnostics) {
        int[] major = new int[1];
        int[] minor = new int[1];
        if (!EGL10.eglInitialize(display, major, minor)) {
            diagnostics.add(candidate.description + ": eglInitialize failed (" + GlNames.egl(EGL10.eglGetError()) + ").");
            return null;
        }

        String extensions = EGL10.eglQueryString(display, EGL_EXTENSIONS);
        boolean egl15 = major[0] > 1 || (major[0] == 1 && minor[0] >= 5);
        boolean createContext = egl15 || DesktopGpu.containsToken(extensions, "EGL_KHR_create_context");
        if (!EGL12.eglBindAPI(api == GpuApi.OpenGL ? EGL_OPENGL_API : EGL_OPENGL_ES_API)) {
            diagnostics.add(candidate.description + ": the " + api.displayName() + " API is not supported (" + GlNames.egl(EGL10.eglGetError()) + ").");
            return null;
        }

        int renderable = api == GpuApi.OpenGL ? EGL_OPENGL_BIT : createContext ? EGL_OPENGL_ES3_BIT : EGL_OPENGL_ES2_BIT;
        boolean surfaceless = DesktopGpu.containsToken(extensions, "EGL_KHR_surfaceless_context");
        long config = chooseConfig(display, new int[] {EGL_SURFACE_TYPE, EGL_PBUFFER_BIT, EGL_RENDERABLE_TYPE, renderable,
                EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8, EGL_NONE});
        if (config == 0 && surfaceless) {
            config = chooseConfig(display, new int[] {EGL_SURFACE_TYPE, EGL_DONT_CARE, EGL_RENDERABLE_TYPE, renderable, EGL_NONE});
        }
        if (config == 0) {
            diagnostics.add(candidate.description + ": no " + api.displayName() + " configuration (" + GlNames.egl(EGL10.eglGetError()) + ").");
            return null;
        }

        long context = 0;
        if (createContext) {
            for (int[] version : api == GpuApi.OpenGL ? DESKTOP_VERSIONS : ES_VERSIONS) {
                int[] attributes = api == GpuApi.OpenGL
                        ? new int[] {EGL_CONTEXT_MAJOR_VERSION, version[0], EGL_CONTEXT_MINOR_VERSION, version[1],
                            EGL_CONTEXT_OPENGL_PROFILE_MASK, EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT, EGL_NONE}
                        : new int[] {EGL_CONTEXT_MAJOR_VERSION, version[0], EGL_CONTEXT_MINOR_VERSION, version[1], EGL_NONE};
                context = EGL10.eglCreateContext(display, config, 0L, attributes);
                if (context != 0) {
                    break;
                }
            }
        } else {
            // EGL 1.4 without EGL_KHR_create_context: only the client version can be requested (EGL_CONTEXT_CLIENT_VERSION).
            context = EGL10.eglCreateContext(display, config, 0L, api == GpuApi.OpenGL
                    ? new int[] {EGL_NONE} : new int[] {EGL_CONTEXT_MAJOR_VERSION, 3, EGL_NONE});
        }
        if (context == 0) {
            diagnostics.add(candidate.description + ": " + api.displayName() + " context creation failed (" + GlNames.egl(EGL10.eglGetError()) + ").");
            return null;
        }

        long surface = 0;
        if (!surfaceless) {
            surface = EGL10.eglCreatePbufferSurface(display, config, new int[] {EGL_WIDTH, 16, EGL_HEIGHT, 16, EGL_NONE});
            if (surface == 0) {
                diagnostics.add(candidate.description + ": pbuffer creation failed (" + GlNames.egl(EGL10.eglGetError()) + ").");
                EGL10.eglDestroyContext(display, context);
                return null;
            }
        }

        if (!EGL10.eglMakeCurrent(display, surface, surface, context)) {
            diagnostics.add(candidate.description + ": eglMakeCurrent failed (" + GlNames.egl(EGL10.eglGetError()) + ").");
            destroy(display, context, surface);
            return null;
        }

        boolean allProcAddresses = egl15 || DesktopGpu.containsToken(clientExtensions, "EGL_KHR_client_get_all_proc_addresses")
                || DesktopGpu.containsToken(extensions, "EGL_KHR_get_all_proc_addresses");
        try {
            DesktopGpu.requireEglClient(api, allProcAddresses);
            if (api == GpuApi.OpenGL) {
                GL.createCapabilities();
            } else {
                GLES.createCapabilities();
            }
        } catch (RuntimeException | LinkageError e) {
            diagnostics.add(candidate.description + ": the " + api.displayName() + " functions could not be loaded (" + e.getMessage() + ").");
            EGL10.eglMakeCurrent(display, 0L, 0L, 0L);
            destroy(display, context, surface);
            return null;
        }
        ContextGlBackend.bind(api == GpuApi.OpenGL ? DesktopGpu.OPENGL : DesktopGpu.OPENGL_ES);
        String platform = candidate.description + (surfaceless ? "" : ", pbuffer");
        return new EglContext(api, platform, candidate.software, candidate.node, display, context, surface);
    }

    private static long chooseConfig(long display, int[] attributes) {
        PointerBuffer configs = BufferUtils.createPointerBuffer(1);
        int[] count = new int[1];
        if (!EGL10.eglChooseConfig(display, attributes, configs, count) || count[0] < 1) {
            return 0;
        }
        return configs.get(0);
    }

    private static void destroy(long display, long context, long surface) {
        if (surface != 0) {
            EGL10.eglDestroySurface(display, surface);
        }
        EGL10.eglDestroyContext(display, context);
    }
}
