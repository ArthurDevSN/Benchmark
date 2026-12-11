using System.Runtime.InteropServices;
using HardwareBenchmark.Engine.Gpu.Native;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Context;

/// <summary>
/// Offscreen context through EGL (Linux, Android and other EGL platforms). Display selection order:
/// hardware devices of EGL_EXT_platform_device, software devices (EGL_MESA_device_software), the Mesa surfaceless
/// platform, then the default display. No window system is needed, so the benchmark also runs on headless machines.
/// </summary>
internal sealed class EglContext : GpuContext
{
    private static readonly (int Major, int Minor)[] DesktopVersions = [(4, 6), (4, 5), (4, 4), (4, 3), (4, 2), (4, 1), (4, 0), (3, 3)];
    private static readonly (int Major, int Minor)[] EsVersions = [(3, 2), (3, 1), (3, 0)];

    private readonly Egl _egl;
    private readonly nint _display;
    private readonly nint _context;
    private readonly nint _surface;

    private EglContext(GpuApi api, string platform, Egl egl, nint display, nint context, nint surface, Func<string, nint> loader)
        : base(api, platform)
    {
        _egl = egl;
        _display = display;
        _context = context;
        _surface = surface;
        Gl = GL.GetApi(loader);
    }

    public static EglContext Create(GpuApi api, ICollection<string> diagnostics)
    {
        var egl = Egl.TryLoad(out var loadError) ?? throw new GpuUnavailableException(loadError ?? "EGL is not available.");
        foreach (var candidate in Candidates(egl))
        {
            var display = candidate.Open();
            if (display == 0)
            {
                diagnostics.Add($"{candidate.Description}: no display ({Egl.ErrorName(egl.GetError())}).");
                continue;
            }

            if (TryCreate(egl, api, display, candidate, diagnostics) is { } context)
            {
                return context;
            }
        }

        throw new GpuUnavailableException($"No EGL display could create an {Describe(api)} context.");
    }

    protected override void Release()
    {
        _egl.MakeCurrent(_display, 0, 0, 0);
        if (_surface != 0)
        {
            _egl.DestroySurface(_display, _surface);
        }

        _egl.DestroyContext(_display, _context);

        // The display is deliberately not terminated: EGL displays are process-wide and may be shared with the UI toolkit.
        _egl.ReleaseThread();
        Gl.Dispose();
    }

    private static List<Candidate> Candidates(Egl egl)
    {
        var devices = new List<Candidate>();
        if (egl.CanEnumerateDevices)
        {
            foreach (var device in egl.QueryDevices())
            {
                var extensions = egl.QueryDeviceString(device, Egl.Extensions);
                var software = Egl.ContainsToken(extensions, "EGL_MESA_device_software");
                string? node = null;
                if (Egl.ContainsToken(extensions, "EGL_EXT_device_drm_render_node"))
                {
                    node = egl.QueryDeviceString(device, Egl.DrmRenderNodeFileExt);
                }

                if (node is null && Egl.ContainsToken(extensions, "EGL_EXT_device_drm"))
                {
                    node = egl.QueryDeviceString(device, Egl.DrmDeviceFileExt);
                }

                var description = software ? "EGL software device" : node is null ? "EGL device" : $"EGL device ({node})";
                devices.Add(new Candidate(() => egl.GetPlatformDisplay(Egl.PlatformDeviceExt, device), description, software, node));
            }
        }

        // Hardware devices first; the order between devices of the same kind is the driver's.
        var list = devices.OrderBy(d => d.Software).ToList();
        if (egl.SupportsSurfacelessPlatform)
        {
            list.Add(new Candidate(() => egl.GetPlatformDisplay(Egl.PlatformSurfacelessMesa, 0), "EGL surfaceless platform", false, null));
        }

        list.Add(new Candidate(() => egl.GetDisplay(0), "EGL default display", false, null));
        return list;
    }

    private static EglContext? TryCreate(Egl egl, GpuApi api, nint display, Candidate candidate, ICollection<string> diagnostics)
    {
        if (!egl.Initialize(display, out var eglMajor, out var eglMinor))
        {
            diagnostics.Add($"{candidate.Description}: eglInitialize failed ({Egl.ErrorName(egl.GetError())}).");
            return null;
        }

        var extensions = egl.QueryString(display, Egl.Extensions);
        var egl15 = eglMajor > 1 || (eglMajor == 1 && eglMinor >= 5);
        var createContext = egl15 || Egl.ContainsToken(extensions, "EGL_KHR_create_context");
        if (!egl.BindApi(api == GpuApi.OpenGL ? Egl.OpenGLApi : Egl.OpenGLESApi))
        {
            diagnostics.Add($"{candidate.Description}: the {Describe(api)} API is not supported ({Egl.ErrorName(egl.GetError())}).");
            return null;
        }

        var renderable = api == GpuApi.OpenGL ? Egl.OpenGLBit : createContext ? Egl.OpenGLES3Bit : Egl.OpenGLES2Bit;
        var surfaceless = Egl.ContainsToken(extensions, "EGL_KHR_surfaceless_context");
        var config = egl.ChooseConfig(display, [Egl.SurfaceType, Egl.PbufferBit, Egl.RenderableType, renderable, Egl.RedSize, 8, Egl.GreenSize, 8, Egl.BlueSize, 8, Egl.None]);
        if (config == 0 && surfaceless)
        {
            config = egl.ChooseConfig(display, [Egl.SurfaceType, Egl.DontCare, Egl.RenderableType, renderable, Egl.None]);
        }

        if (config == 0)
        {
            diagnostics.Add($"{candidate.Description}: no {Describe(api)} configuration ({Egl.ErrorName(egl.GetError())}).");
            return null;
        }

        nint context = 0;
        if (createContext)
        {
            foreach (var (major, minor) in api == GpuApi.OpenGL ? DesktopVersions : EsVersions)
            {
                context = api == GpuApi.OpenGL
                    ? egl.CreateContext(display, config, [Egl.ContextMajorVersion, major, Egl.ContextMinorVersion, minor, Egl.ContextOpenGLProfileMask, Egl.ContextOpenGLCoreProfileBit, Egl.None])
                    : egl.CreateContext(display, config, [Egl.ContextMajorVersion, major, Egl.ContextMinorVersion, minor, Egl.None]);
                if (context != 0)
                {
                    break;
                }
            }
        }
        else
        {
            // EGL 1.4 without EGL_KHR_create_context: only the client version can be requested (0x3098 = EGL_CONTEXT_CLIENT_VERSION).
            context = api == GpuApi.OpenGL
                ? egl.CreateContext(display, config, [Egl.None])
                : egl.CreateContext(display, config, [Egl.ContextMajorVersion, 3, Egl.None]);
        }

        if (context == 0)
        {
            diagnostics.Add($"{candidate.Description}: {Describe(api)} context creation failed ({Egl.ErrorName(egl.GetError())}).");
            return null;
        }

        nint surface = 0;
        if (!surfaceless)
        {
            surface = egl.CreatePbufferSurface(display, config, 16, 16);
            if (surface == 0)
            {
                diagnostics.Add($"{candidate.Description}: pbuffer creation failed ({Egl.ErrorName(egl.GetError())}).");
                egl.DestroyContext(display, context);
                return null;
            }
        }

        if (!egl.MakeCurrent(display, surface, surface, context))
        {
            diagnostics.Add($"{candidate.Description}: eglMakeCurrent failed ({Egl.ErrorName(egl.GetError())}).");
            if (surface != 0)
            {
                egl.DestroySurface(display, surface);
            }

            egl.DestroyContext(display, context);
            return null;
        }

        var allProcAddresses = egl15
            || egl.HasClientExtension("EGL_KHR_client_get_all_proc_addresses")
            || Egl.ContainsToken(extensions, "EGL_KHR_get_all_proc_addresses");
        var library = new Lazy<nint>(() => LoadClientLibrary(api));
        nint Loader(string name)
        {
            if (allProcAddresses && egl.GetProcAddress(name) is var address and not 0)
            {
                return address;
            }

            if (library.Value != 0 && NativeLibrary.TryGetExport(library.Value, name, out var export))
            {
                return export;
            }

            // Without EGL_KHR_get_all_proc_addresses, eglGetProcAddress is only valid for extension functions.
            return allProcAddresses ? 0 : egl.GetProcAddress(name);
        }

        var platform = candidate.Description + (surfaceless ? string.Empty : ", pbuffer");
        return new EglContext(api, platform, egl, display, context, surface, Loader)
        {
            PlatformReportsSoftware = candidate.Software,
            DeviceName = candidate.Node,
        };
    }

    private static nint LoadClientLibrary(GpuApi api)
    {
        string[] names = api switch
        {
            GpuApi.OpenGL => ["libOpenGL.so.0", "libGL.so.1"],
            _ when OperatingSystem.IsAndroid() => ["libGLESv3.so", "libGLESv2.so"],
            _ => ["libGLESv2.so.2", "libGLESv2.so"],
        };
        foreach (var name in names)
        {
            if (NativeLibrary.TryLoad(name, out var handle))
            {
                return handle;
            }
        }

        return 0;
    }

    private static string Describe(GpuApi api) => api == GpuApi.OpenGL ? "OpenGL" : "OpenGL ES";

    private sealed record Candidate(Func<nint> Open, string Description, bool Software, string? Node);
}
