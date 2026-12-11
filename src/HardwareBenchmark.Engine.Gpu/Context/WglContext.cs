using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Context;

/// <summary>
/// Offscreen OpenGL context on Windows: WGL needs a device context, so a hidden 16×16 window (never shown) owns the
/// pixel format; rendering happens in framebuffer objects only. A core profile context is requested through
/// WGL_ARB_create_context; without it the legacy context is used as is.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WglContext : GpuContext
{
    private const uint ClassStyleOwnDc = 0x0020;
    private const uint WindowStyle = 0x00CF0000 | 0x04000000 | 0x02000000; // WS_OVERLAPPEDWINDOW | WS_CLIPSIBLINGS | WS_CLIPCHILDREN
    private const uint PfdDoubleBuffer = 0x1;
    private const uint PfdDrawToWindow = 0x4;
    private const uint PfdSupportOpenGL = 0x20;
    private const uint PfdGenericFormat = 0x40;
    private const uint PfdGenericAccelerated = 0x1000;
    private const int ContextMajorVersionArb = 0x2091;
    private const int ContextMinorVersionArb = 0x2092;
    private const int ContextProfileMaskArb = 0x9126;
    private const int ContextCoreProfileBitArb = 0x1;
    private const int ErrorClassAlreadyExists = 1410;

    private static readonly (int Major, int Minor)[] Versions = [(4, 6), (4, 5), (4, 4), (4, 3), (4, 2), (4, 1), (4, 0), (3, 3)];
    private static readonly Lock ClassLock = new();
    private static nint s_className;

    private readonly nint _window;
    private readonly nint _deviceContext;
    private readonly nint _context;

    private WglContext(nint window, nint deviceContext, nint context, string platform, Func<string, nint> loader)
        : base(GpuApi.OpenGL, platform)
    {
        _window = window;
        _deviceContext = deviceContext;
        _context = context;
        Gl = GL.GetApi(loader);
    }

    public static unsafe WglContext Create(ICollection<string> diagnostics)
    {
        var instance = GetModuleHandle(null);
        var className = EnsureWindowClass(instance);
        var window = CreateWindowEx(0, className, className, WindowStyle, 0, 0, 16, 16, 0, 0, instance, 0);
        if (window == 0)
        {
            throw new GpuUnavailableException($"WGL: the hidden window could not be created (error {Marshal.GetLastPInvokeError()}).");
        }

        var deviceContext = GetDC(window);
        nint legacy = 0;
        try
        {
            var descriptor = new PixelFormatDescriptor
            {
                Size = (ushort)sizeof(PixelFormatDescriptor),
                Version = 1,
                Flags = PfdDrawToWindow | PfdSupportOpenGL | PfdDoubleBuffer,
                ColorBits = 32,
                AlphaBits = 8,
                DepthBits = 24,
                StencilBits = 8,
            };
            var format = ChoosePixelFormat(deviceContext, descriptor);
            if (format == 0 || !SetPixelFormat(deviceContext, format, descriptor))
            {
                throw new GpuUnavailableException($"WGL: no OpenGL pixel format (error {Marshal.GetLastPInvokeError()}).");
            }

            _ = DescribePixelFormat(deviceContext, format, (uint)sizeof(PixelFormatDescriptor), out var actual);
            var generic = (actual.Flags & PfdGenericFormat) != 0 && (actual.Flags & PfdGenericAccelerated) == 0;

            legacy = CreateLegacyContext(deviceContext);
            if (legacy == 0 || !MakeCurrent(deviceContext, legacy))
            {
                throw new GpuUnavailableException($"WGL: wglCreateContext failed (error {Marshal.GetLastPInvokeError()}).");
            }

            var context = legacy;
            var platform = "WGL (compatibility context)";
            var createAttribs = (delegate* unmanaged[Stdcall]<nint, nint, int*, nint>)GetProcAddress("wglCreateContextAttribsARB");
            if (IsValid((nint)createAttribs))
            {
                var attributes = stackalloc int[] { ContextMajorVersionArb, 0, ContextMinorVersionArb, 0, ContextProfileMaskArb, ContextCoreProfileBitArb, 0 };
                foreach (var (major, minor) in Versions)
                {
                    attributes[1] = major;
                    attributes[3] = minor;
                    var core = createAttribs(deviceContext, 0, attributes);
                    if (core != 0)
                    {
                        context = core;
                        platform = "WGL";
                        break;
                    }
                }
            }
            else
            {
                diagnostics.Add("WGL_ARB_create_context is not available: using the legacy context.");
            }

            if (context != legacy)
            {
                MakeCurrent(deviceContext, context);
                DeleteContext(legacy);
                legacy = 0;
            }
            else
            {
                legacy = 0; // Owned by the new instance from here on.
            }

            var openGl = NativeLibrary.Load("opengl32.dll");
            nint Loader(string name)
            {
                var address = GetProcAddress(name);
                if (!IsValid(address) && !NativeLibrary.TryGetExport(openGl, name, out address))
                {
                    address = 0;
                }

                return address;
            }

            return new WglContext(window, deviceContext, context, platform, Loader) { PlatformReportsSoftware = generic };
        }
        catch
        {
            if (legacy != 0)
            {
                MakeCurrent(0, 0);
                DeleteContext(legacy);
            }

            _ = ReleaseDC(window, deviceContext);
            DestroyWindow(window);
            throw;
        }
    }

    protected override void Release()
    {
        MakeCurrent(0, 0);
        DeleteContext(_context);
        _ = ReleaseDC(_window, _deviceContext);
        DestroyWindow(_window);
        Gl.Dispose();
    }

    // wglGetProcAddress returns 0, 1, 2, 3 or -1 for functions it does not export (OpenGL 1.1 functions come from opengl32.dll).
    private static bool IsValid(nint address) => address is not (0 or 1 or 2 or 3 or -1);

    private static nint EnsureWindowClass(nint instance)
    {
        lock (ClassLock)
        {
            if (s_className != 0)
            {
                return s_className;
            }

            var name = Marshal.StringToHGlobalUni("HardwareBenchmarkOffscreenGL");
            var user32 = NativeLibrary.Load("user32.dll");
            var windowClass = new WindowClassEx
            {
                Size = (uint)Marshal.SizeOf<WindowClassEx>(),
                Style = ClassStyleOwnDc,
                WindowProcedure = NativeLibrary.GetExport(user32, "DefWindowProcW"),
                Instance = instance,
                ClassName = name,
            };
            if (RegisterClassEx(windowClass) == 0 && Marshal.GetLastPInvokeError() != ErrorClassAlreadyExists)
            {
                Marshal.FreeHGlobal(name);
                throw new GpuUnavailableException($"WGL: the window class could not be registered (error {Marshal.GetLastPInvokeError()}).");
            }

            // Kept for the lifetime of the process (the class stays registered).
            s_className = name;
            return name;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClassEx
    {
        public uint Size;
        public uint Style;
        public nint WindowProcedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public nint MenuName;
        public nint ClassName;
        public nint IconSmall;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelFormatDescriptor
    {
        public ushort Size;
        public ushort Version;
        public uint Flags;
        public byte PixelType;
        public byte ColorBits;
        public byte RedBits;
        public byte RedShift;
        public byte GreenBits;
        public byte GreenShift;
        public byte BlueBits;
        public byte BlueShift;
        public byte AlphaBits;
        public byte AlphaShift;
        public byte AccumBits;
        public byte AccumRedBits;
        public byte AccumGreenBits;
        public byte AccumBlueBits;
        public byte AccumAlphaBits;
        public byte DepthBits;
        public byte StencilBits;
        public byte AuxBuffers;
        public byte LayerType;
        public byte Reserved;
        public uint LayerMask;
        public uint VisibleMask;
        public uint DamageMask;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string? moduleName);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    private static partial ushort RegisterClassEx(in WindowClassEx windowClass);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true)]
    private static partial nint CreateWindowEx(uint exStyle, nint className, nint windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll", EntryPoint = "DestroyWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetDC")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll", EntryPoint = "ReleaseDC")]
    private static partial int ReleaseDC(nint window, nint deviceContext);

    [LibraryImport("gdi32.dll", EntryPoint = "ChoosePixelFormat", SetLastError = true)]
    private static partial int ChoosePixelFormat(nint deviceContext, in PixelFormatDescriptor descriptor);

    [LibraryImport("gdi32.dll", EntryPoint = "SetPixelFormat", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPixelFormat(nint deviceContext, int format, in PixelFormatDescriptor descriptor);

    [LibraryImport("gdi32.dll", EntryPoint = "DescribePixelFormat")]
    private static partial int DescribePixelFormat(nint deviceContext, int format, uint size, out PixelFormatDescriptor descriptor);

    [LibraryImport("opengl32.dll", EntryPoint = "wglCreateContext", SetLastError = true)]
    private static partial nint CreateLegacyContext(nint deviceContext);

    [LibraryImport("opengl32.dll", EntryPoint = "wglMakeCurrent", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MakeCurrent(nint deviceContext, nint context);

    [LibraryImport("opengl32.dll", EntryPoint = "wglDeleteContext")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteContext(nint context);

    [LibraryImport("opengl32.dll", EntryPoint = "wglGetProcAddress", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetProcAddress(string name);
}
