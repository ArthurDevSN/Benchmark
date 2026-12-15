package io.github.hardwarebenchmark.java.gpu;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/**
 * An offscreen OpenGL or OpenGL ES context, current on the thread that created it and closed on that thread. Frames
 * are rendered into application-owned framebuffers: there is no window, no swap interval (VSync) and no compositor.
 * Each platform installs the factory that opens its contexts (Android: EGL; desktop: EGL, WGL or CGL).
 */
public abstract class GpuContext implements AutoCloseable {
    /** The platform's way to open contexts. */
    public interface Factory {
        /** The APIs tried, in this order, when the user leaves the choice to the app. */
        List<GpuApi> automaticOrder();

        /**
         * Opens a context of this API current on the calling thread; failed attempts (displays, versions...) are
         * added to {@code diagnostics}.
         */
        GpuContext create(GpuApi api, List<String> diagnostics) throws GpuUnavailableException;
    }

    private static final ThreadLocal<GpuContext> CURRENT = new ThreadLocal<>();
    private static volatile Factory factory;

    public final GpuApi api;

    /** Context creation path, recorded with every result ("EGL default display", "CGL"...). */
    public final String platform;

    /** The platform itself reported a software device (EGL device extensions, for example). */
    public final boolean platformReportsSoftware;

    /** Device node reported by the platform, or null. */
    public final String deviceName;

    private boolean closed;

    /** Called by the platform once the context is current on this thread. */
    protected GpuContext(GpuApi api, String platform, boolean platformReportsSoftware, String deviceName) {
        this.api = api;
        this.platform = platform;
        this.platformReportsSoftware = platformReportsSoftware;
        this.deviceName = deviceName;
        CURRENT.set(this);
    }

    /** Installs the platform's context factory (once, at start-up). */
    public static void install(Factory value) {
        factory = value;
    }

    /**
     * Opens a context current on the calling thread, of the {@code preferred} API or, when it is null, of the first
     * API of the platform's automatic order that works. An explicit API has no fallback (as in the .NET factory).
     */
    public static GpuContext create(GpuApi preferred, List<String> diagnostics) throws GpuUnavailableException {
        Factory current = factory;
        if (current == null) {
            throw new GpuUnavailableException("This platform has no OpenGL implementation.");
        }
        List<GpuApi> order = preferred != null ? Collections.singletonList(preferred) : current.automaticOrder();
        List<String> errors = new ArrayList<>();
        for (GpuApi api : order) {
            try {
                return current.create(api, diagnostics);
            } catch (GpuUnavailableException e) {
                errors.add(e.getMessage());
            } catch (UnsatisfiedLinkError | NoClassDefFoundError e) {
                errors.add(api.displayName() + ": the graphics driver library could not be loaded (" + e.getMessage() + ").");
            }
        }
        throw new GpuUnavailableException(errors.isEmpty() ? "No graphics API is available on this platform." : String.join(" ", errors));
    }

    /** API of the context current on this thread: it selects the shaders' #version line. */
    static GpuApi currentApi() {
        GpuContext context = CURRENT.get();
        return context == null ? GpuApi.OpenGLES : context.api;
    }

    /** Makes the context non-current and destroys it. Must be called on the thread that created it. */
    @Override
    public final void close() {
        if (closed) {
            return;
        }
        closed = true;
        if (CURRENT.get() == this) {
            CURRENT.remove();
        }
        release();
    }

    /** Releases the platform objects (context, surface, window...). */
    protected abstract void release();
}
