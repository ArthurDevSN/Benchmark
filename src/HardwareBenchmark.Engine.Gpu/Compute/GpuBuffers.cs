using System.Runtime.InteropServices;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Compute;

/// <summary>Buffer helpers valid on OpenGL 3.0+ and OpenGL ES 3.0+ (glGetBufferSubData does not exist on OpenGL ES).</summary>
internal static class GpuBuffers
{
    public static unsafe uint Create(GL gl, long bytes, BufferUsageARB usage, ReadOnlySpan<byte> data = default)
    {
        var buffer = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, buffer);
        fixed (byte* pointer = data)
        {
            gl.BufferData(BufferTargetARB.CopyWriteBuffer, (nuint)bytes, data.IsEmpty ? null : pointer, usage);
        }

        gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, 0);
        return buffer;
    }

    public static unsafe void Upload(GL gl, uint buffer, long offset, ReadOnlySpan<byte> data)
    {
        gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, buffer);
        fixed (byte* pointer = data)
        {
            gl.BufferSubData(BufferTargetARB.CopyWriteBuffer, (nint)offset, (nuint)data.Length, pointer);
        }

        gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, 0);
    }

    /// <summary>Copies <paramref name="destination"/>.Length bytes from the buffer into host memory (maps the range for reading).</summary>
    public static unsafe void Read(GL gl, uint buffer, long offset, Span<byte> destination)
    {
        gl.BindBuffer(BufferTargetARB.CopyReadBuffer, buffer);
        var mapped = gl.MapBufferRange(BufferTargetARB.CopyReadBuffer, (nint)offset, (nuint)destination.Length, MapBufferAccessMask.ReadBit);
        if (mapped == null)
        {
            gl.BindBuffer(BufferTargetARB.CopyReadBuffer, 0);
            throw new Rendering.GpuWorkloadException($"Mapping {destination.Length} bytes of a GPU buffer for reading failed ({gl.GetError()}).");
        }

        try
        {
            new ReadOnlySpan<byte>(mapped, destination.Length).CopyTo(destination);
        }
        finally
        {
            gl.UnmapBuffer(BufferTargetARB.CopyReadBuffer);
            gl.BindBuffer(BufferTargetARB.CopyReadBuffer, 0);
        }
    }

    public static T[] Read<T>(GL gl, uint buffer, int count)
        where T : unmanaged
    {
        var result = new T[count];
        Read(gl, buffer, 0, MemoryMarshal.AsBytes(result.AsSpan()));
        return result;
    }

    /// <summary>The integer hash of common.glsl (hb_hash), bit for bit.</summary>
    public static uint Hash(uint x)
    {
        x ^= x >> 16;
        x *= 0x7feb352d;
        x ^= x >> 15;
        x *= 0x846ca68b;
        x ^= x >> 16;
        return x;
    }
}
