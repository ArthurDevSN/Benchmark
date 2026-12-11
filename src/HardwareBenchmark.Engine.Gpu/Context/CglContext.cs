using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Context;

/// <summary>
/// Offscreen OpenGL context on macOS through CGL (no window). macOS stops at OpenGL 4.1 core: compute shaders and
/// shader storage buffers are not available there, so the compute tests report "unsupported" until a Metal backend
/// exists. Only accelerated renderers are accepted (kCGLPFAAccelerated), never the Apple software renderer.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed partial class CglContext : GpuContext
{
    private const string OpenGLFramework = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
    private const int ColorSize = 8;
    private const int AlphaSize = 11;
    private const int DepthSize = 12;
    private const int Accelerated = 73;
    private const int AllowOfflineRenderers = 96;
    private const int OpenGLProfile = 99;
    private const int ProfileGL4Core = 0x4100;
    private const int Profile32Core = 0x3200;

    private readonly nint _context;

    private CglContext(nint context, Func<string, nint> loader)
        : base(GpuApi.OpenGL, "CGL")
    {
        _context = context;
        Gl = GL.GetApi(loader);
    }

    public static unsafe CglContext Create(ICollection<string> diagnostics)
    {
        nint pixelFormat = 0;
        var attributes = stackalloc int[] { OpenGLProfile, 0, Accelerated, ColorSize, 24, AlphaSize, 8, DepthSize, 24, AllowOfflineRenderers, 0 };
        foreach (var profile in new[] { ProfileGL4Core, Profile32Core })
        {
            attributes[1] = profile;
            var error = ChoosePixelFormat(attributes, out pixelFormat, out var count);
            if (error == 0 && pixelFormat != 0 && count > 0)
            {
                break;
            }

            diagnostics.Add($"CGL: no accelerated pixel format for profile 0x{profile:X4} (error {error}).");
            pixelFormat = 0;
        }

        if (pixelFormat == 0)
        {
            throw new GpuUnavailableException("CGL: no accelerated OpenGL renderer is available.");
        }

        try
        {
            var error = CreateContext(pixelFormat, 0, out var context);
            if (error != 0 || context == 0)
            {
                throw new GpuUnavailableException($"CGL: CGLCreateContext failed (error {error}).");
            }

            error = SetCurrentContext(context);
            if (error != 0)
            {
                _ = DestroyContext(context);
                throw new GpuUnavailableException($"CGL: CGLSetCurrentContext failed (error {error}).");
            }

            var framework = NativeLibrary.Load(OpenGLFramework);
            return new CglContext(context, name => NativeLibrary.TryGetExport(framework, name, out var address) ? address : 0);
        }
        finally
        {
            _ = DestroyPixelFormat(pixelFormat);
        }
    }

    protected override void Release()
    {
        _ = SetCurrentContext(0);
        _ = DestroyContext(_context);
        Gl.Dispose();
    }

    [LibraryImport(OpenGLFramework, EntryPoint = "CGLChoosePixelFormat")]
    private static unsafe partial int ChoosePixelFormat(int* attributes, out nint pixelFormat, out int count);

    [LibraryImport(OpenGLFramework, EntryPoint = "CGLCreateContext")]
    private static partial int CreateContext(nint pixelFormat, nint share, out nint context);

    [LibraryImport(OpenGLFramework, EntryPoint = "CGLSetCurrentContext")]
    private static partial int SetCurrentContext(nint context);

    [LibraryImport(OpenGLFramework, EntryPoint = "CGLDestroyContext")]
    private static partial int DestroyContext(nint context);

    [LibraryImport(OpenGLFramework, EntryPoint = "CGLDestroyPixelFormat")]
    private static partial int DestroyPixelFormat(nint pixelFormat);
}
