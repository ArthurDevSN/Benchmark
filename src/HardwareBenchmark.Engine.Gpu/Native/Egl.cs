using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBenchmark.Engine.Gpu.Native;

/// <summary>
/// EGL 1.4 / 1.5 entry points, loaded at run time from the system library (libEGL.so.1 on Linux, libEGL.so on
/// Android). Only public EGL functions and registered extensions are used.
/// </summary>
internal sealed unsafe class Egl
{
    public const int Success = 0x3000;
    public const int AlphaSize = 0x3021;
    public const int BlueSize = 0x3022;
    public const int GreenSize = 0x3023;
    public const int RedSize = 0x3024;
    public const int DepthSize = 0x3025;
    public const int SurfaceType = 0x3033;
    public const int None = 0x3038;
    public const int RenderableType = 0x3040;
    public const int Vendor = 0x3053;
    public const int Version = 0x3054;
    public const int Extensions = 0x3055;
    public const int Height = 0x3056;
    public const int Width = 0x3057;
    public const int ClientApis = 0x308D;
    public const int DontCare = -1;
    public const int PbufferBit = 0x0001;
    public const int OpenGLES2Bit = 0x0004;
    public const int OpenGLBit = 0x0008;
    public const int OpenGLES3Bit = 0x0040;
    public const uint OpenGLESApi = 0x30A0;
    public const uint OpenGLApi = 0x30A2;
    public const int ContextMajorVersion = 0x3098;
    public const int ContextMinorVersion = 0x30FB;
    public const int ContextOpenGLProfileMask = 0x30FD;
    public const int ContextOpenGLCoreProfileBit = 0x0001;
    public const uint PlatformDeviceExt = 0x313F;
    public const uint PlatformSurfacelessMesa = 0x31DD;
    public const int DrmDeviceFileExt = 0x3233;
    public const int DrmRenderNodeFileExt = 0x3377;

    private readonly nint _library;
    private readonly delegate* unmanaged<int> _getError;
    private readonly delegate* unmanaged<byte*, nint> _getProcAddress;
    private readonly delegate* unmanaged<nint, int, byte*> _queryString;
    private readonly delegate* unmanaged<nint, nint> _getDisplay;
    private readonly delegate* unmanaged<nint, int*, int*, uint> _initialize;
    private readonly delegate* unmanaged<uint, uint> _bindApi;
    private readonly delegate* unmanaged<nint, int*, nint*, int, int*, uint> _chooseConfig;
    private readonly delegate* unmanaged<nint, nint, nint, int*, nint> _createContext;
    private readonly delegate* unmanaged<nint, nint, int*, nint> _createPbufferSurface;
    private readonly delegate* unmanaged<nint, nint, nint, nint, uint> _makeCurrent;
    private readonly delegate* unmanaged<nint, nint, uint> _destroyContext;
    private readonly delegate* unmanaged<nint, nint, uint> _destroySurface;
    private readonly delegate* unmanaged<uint> _releaseThread;
    private readonly delegate* unmanaged<uint, nint, nint, nint> _getPlatformDisplay;
    private readonly delegate* unmanaged<int, nint*, int*, uint> _queryDevices;
    private readonly delegate* unmanaged<nint, int, byte*> _queryDeviceString;

    private Egl(nint library, string libraryName)
    {
        _library = library;
        LibraryName = libraryName;
        _getError = (delegate* unmanaged<int>)Export("eglGetError");
        _getProcAddress = (delegate* unmanaged<byte*, nint>)Export("eglGetProcAddress");
        _queryString = (delegate* unmanaged<nint, int, byte*>)Export("eglQueryString");
        _getDisplay = (delegate* unmanaged<nint, nint>)Export("eglGetDisplay");
        _initialize = (delegate* unmanaged<nint, int*, int*, uint>)Export("eglInitialize");
        _bindApi = (delegate* unmanaged<uint, uint>)Export("eglBindAPI");
        _chooseConfig = (delegate* unmanaged<nint, int*, nint*, int, int*, uint>)Export("eglChooseConfig");
        _createContext = (delegate* unmanaged<nint, nint, nint, int*, nint>)Export("eglCreateContext");
        _createPbufferSurface = (delegate* unmanaged<nint, nint, int*, nint>)Export("eglCreatePbufferSurface");
        _makeCurrent = (delegate* unmanaged<nint, nint, nint, nint, uint>)Export("eglMakeCurrent");
        _destroyContext = (delegate* unmanaged<nint, nint, uint>)Export("eglDestroyContext");
        _destroySurface = (delegate* unmanaged<nint, nint, uint>)Export("eglDestroySurface");
        _releaseThread = (delegate* unmanaged<uint>)Export("eglReleaseThread");

        ClientExtensions = QueryString(0, Extensions) ?? string.Empty;

        // Both platform-display entry points accept a null attribute list, so their different attribute types do not matter.
        var platformDisplay = GetProcAddress("eglGetPlatformDisplayEXT");
        if (platformDisplay == 0 && NativeLibrary.TryGetExport(library, "eglGetPlatformDisplay", out var core))
        {
            platformDisplay = core;
        }

        _getPlatformDisplay = (delegate* unmanaged<uint, nint, nint, nint>)platformDisplay;
        if (HasClientExtension("EGL_EXT_device_enumeration") || HasClientExtension("EGL_EXT_device_base"))
        {
            _queryDevices = (delegate* unmanaged<int, nint*, int*, uint>)GetProcAddress("eglQueryDevicesEXT");
            _queryDeviceString = (delegate* unmanaged<nint, int, byte*>)GetProcAddress("eglQueryDeviceStringEXT");
        }
    }

    public string LibraryName { get; }

    /// <summary>Client extensions (EGL_EXT_client_extensions); empty when the implementation does not report them.</summary>
    public string ClientExtensions { get; }

    public bool CanEnumerateDevices => _queryDevices != null && _queryDeviceString != null && _getPlatformDisplay != null && HasClientExtension("EGL_EXT_platform_device");

    public bool SupportsSurfacelessPlatform => _getPlatformDisplay != null && HasClientExtension("EGL_MESA_platform_surfaceless");

    public static Egl? TryLoad(out string? error)
    {
        string[] names = OperatingSystem.IsAndroid() ? ["libEGL.so"] : ["libEGL.so.1", "libEGL.so"];
        foreach (var name in names)
        {
            if (NativeLibrary.TryLoad(name, out var handle))
            {
                try
                {
                    error = null;
                    return new Egl(handle, name);
                }
                catch (EntryPointNotFoundException ex)
                {
                    error = $"{name} is incomplete: {ex.Message}";
                    return null;
                }
            }
        }

        error = "The EGL library (libEGL) is not installed.";
        return null;
    }

    public bool HasClientExtension(string name) => ContainsToken(ClientExtensions, name);

    public static bool ContainsToken(string? list, string token) =>
        list is not null && list.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(token, StringComparer.Ordinal);

    public int GetError() => _getError();

    public nint GetProcAddress(string name)
    {
        var length = Encoding.ASCII.GetByteCount(name);
        var buffer = stackalloc byte[length + 1];
        Encoding.ASCII.GetBytes(name, new Span<byte>(buffer, length));
        buffer[length] = 0;
        return _getProcAddress(buffer);
    }

    public string? QueryString(nint display, int name)
    {
        var value = _queryString(display, name);
        if (value == null)
        {
            // Querying client extensions on an implementation without EGL_EXT_client_extensions raises EGL_BAD_DISPLAY: clear it.
            _ = _getError();
            return null;
        }

        return Marshal.PtrToStringUTF8((nint)value);
    }

    public nint GetDisplay(nint nativeDisplay) => _getDisplay(nativeDisplay);

    public nint GetPlatformDisplay(uint platform, nint nativeDisplay) =>
        _getPlatformDisplay == null ? 0 : _getPlatformDisplay(platform, nativeDisplay, 0);

    public bool Initialize(nint display, out int major, out int minor)
    {
        int ma, mi;
        var ok = _initialize(display, &ma, &mi) != 0;
        major = ma;
        minor = mi;
        return ok;
    }

    public bool BindApi(uint api) => _bindApi(api) != 0;

    public nint ChooseConfig(nint display, ReadOnlySpan<int> attributes)
    {
        fixed (int* list = attributes)
        {
            nint config;
            int count;
            return _chooseConfig(display, list, &config, 1, &count) != 0 && count > 0 ? config : 0;
        }
    }

    public nint CreateContext(nint display, nint config, ReadOnlySpan<int> attributes)
    {
        fixed (int* list = attributes)
        {
            return _createContext(display, config, 0, list);
        }
    }

    public nint CreatePbufferSurface(nint display, nint config, int width, int height)
    {
        var list = stackalloc int[] { Width, width, Height, height, None };
        return _createPbufferSurface(display, config, list);
    }

    public bool MakeCurrent(nint display, nint draw, nint read, nint context) => _makeCurrent(display, draw, read, context) != 0;

    public void DestroyContext(nint display, nint context) => _destroyContext(display, context);

    public void DestroySurface(nint display, nint surface) => _destroySurface(display, surface);

    public void ReleaseThread() => _releaseThread();

    public IReadOnlyList<nint> QueryDevices()
    {
        if (_queryDevices == null)
        {
            return [];
        }

        int count;
        if (_queryDevices(0, null, &count) == 0 || count <= 0)
        {
            return [];
        }

        var devices = new nint[count];
        fixed (nint* list = devices)
        {
            if (_queryDevices(count, list, &count) == 0)
            {
                return [];
            }
        }

        return devices.AsSpan(0, Math.Min(count, devices.Length)).ToArray();
    }

    public string? QueryDeviceString(nint device, int name)
    {
        if (_queryDeviceString == null)
        {
            return null;
        }

        var value = _queryDeviceString(device, name);
        if (value == null)
        {
            _ = _getError();
            return null;
        }

        return Marshal.PtrToStringUTF8((nint)value);
    }

    public static string ErrorName(int code) => code switch
    {
        0x3000 => "EGL_SUCCESS",
        0x3001 => "EGL_NOT_INITIALIZED",
        0x3002 => "EGL_BAD_ACCESS",
        0x3003 => "EGL_BAD_ALLOC",
        0x3004 => "EGL_BAD_ATTRIBUTE",
        0x3005 => "EGL_BAD_CONFIG",
        0x3006 => "EGL_BAD_CONTEXT",
        0x3007 => "EGL_BAD_CURRENT_SURFACE",
        0x3008 => "EGL_BAD_DISPLAY",
        0x3009 => "EGL_BAD_MATCH",
        0x300A => "EGL_BAD_NATIVE_PIXMAP",
        0x300B => "EGL_BAD_NATIVE_WINDOW",
        0x300C => "EGL_BAD_PARAMETER",
        0x300D => "EGL_BAD_SURFACE",
        0x300E => "EGL_CONTEXT_LOST",
        _ => $"0x{code:X4}",
    };

    private nint Export(string name) => NativeLibrary.GetExport(_library, name);
}
