using System.Security.Cryptography;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Rendering;

/// <summary>A frame read back from the GPU: RGBA8 pixels (bottom row first), their hash and the fraction of pixels drawn.</summary>
internal sealed class FrameCapture
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Pixels { get; init; }
    public required string Hash { get; init; }
    public required double Coverage { get; init; }

    /// <summary>RGB of the pixel at (x, y), y counted from the bottom row (OpenGL window coordinates).</summary>
    public (byte R, byte G, byte B) Pixel(int x, int y)
    {
        var offset = ((y * Width) + x) * 4;
        return (Pixels[offset], Pixels[offset + 1], Pixels[offset + 2]);
    }
}

/// <summary>
/// Application-owned framebuffer: RGBA8 color texture plus an optional 24-bit depth buffer. Frames are never shown,
/// so the measured time contains rendering only (no presentation, no VSync, no compositor).
/// </summary>
internal sealed class RenderTarget : IDisposable
{
    private readonly GL _gl;

    private RenderTarget(GL gl, int width, int height, uint framebuffer, uint color, uint depth)
    {
        _gl = gl;
        Width = width;
        Height = height;
        Framebuffer = framebuffer;
        ColorTexture = color;
        DepthBuffer = depth;
    }

    public int Width { get; }
    public int Height { get; }
    public uint Framebuffer { get; }
    public uint ColorTexture { get; }
    public uint DepthBuffer { get; }

    public static unsafe RenderTarget Create(GpuDevice device, int width, int height, bool depth = true)
    {
        ArgumentNullException.ThrowIfNull(device);
        var gl = device.Gl;
        var max = Math.Min(device.Info.MaxTextureSize, device.Info.MaxRenderbufferSize);
        if (width > max || height > max)
        {
            throw new GpuWorkloadException($"{width}×{height} exceeds the largest render target of this driver ({max} pixels).");
        }

        var color = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, color);
        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
        gl.BindTexture(TextureTarget.Texture2D, 0);

        uint depthBuffer = 0;
        if (depth)
        {
            depthBuffer = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depthBuffer);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
        }

        var framebuffer = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, color, 0);
        if (depth)
        {
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depthBuffer);
        }

        var target = new RenderTarget(gl, width, height, framebuffer, color, depthBuffer);
        try
        {
            device.CheckError($"Allocating a {width}×{height} render target");
            var status = gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != GLEnum.FramebufferComplete)
            {
                throw new GpuWorkloadException($"The {width}×{height} render target is incomplete ({status}).");
            }
        }
        catch
        {
            target.Dispose();
            throw;
        }

        return target;
    }

    public void Bind()
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, Framebuffer);
        _gl.Viewport(0, 0, (uint)Width, (uint)Height);
    }

    /// <summary>Reads the frame back (after the GPU finished it) and hashes it. Never part of a measured interval.</summary>
    public unsafe FrameCapture Capture()
    {
        var pixels = GC.AllocateUninitializedArray<byte>(checked(Width * Height * 4));
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, Framebuffer);
        _gl.PixelStore(PixelStoreParameter.PackAlignment, 4);
        fixed (byte* data = pixels)
        {
            _gl.ReadPixels(0, 0, (uint)Width, (uint)Height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        }

        return new FrameCapture
        {
            Width = Width,
            Height = Height,
            Pixels = pixels,
            Hash = Convert.ToHexString(SHA256.HashData(pixels))[..16].ToLowerInvariant(),
            Coverage = Coverage(pixels),
        };
    }

    public void Dispose()
    {
        _gl.DeleteFramebuffer(Framebuffer);
        _gl.DeleteTexture(ColorTexture);
        if (DepthBuffer != 0)
        {
            _gl.DeleteRenderbuffer(DepthBuffer);
        }
    }

    /// <summary>Fraction of pixels that differ from the most common value (the background).</summary>
    private static double Coverage(byte[] pixels)
    {
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels);
        if (words.Length == 0)
        {
            return 0;
        }

        // The corners are background in most scenes; take the most frequent of the four as the reference.
        uint[] corners = [words[0], words[^1], words[Math.Min(words.Length - 1, 1)], words[words.Length / 2]];
        var background = corners.GroupBy(c => c).OrderByDescending(g => g.Count()).First().Key;
        long different = 0;
        foreach (var word in words)
        {
            if (word != background)
            {
                different++;
            }
        }

        return different / (double)words.Length;
    }
}
