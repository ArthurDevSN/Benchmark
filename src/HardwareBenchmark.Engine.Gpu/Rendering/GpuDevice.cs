using System.Numerics;
using HardwareBenchmark.Engine.Gpu.Context;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Rendering;

/// <summary>The current context's API and driver information, shared by the workloads of one test.</summary>
internal sealed class GpuDevice
{
    public GpuDevice(GL gl, GpuApiInfo info)
    {
        Gl = gl ?? throw new ArgumentNullException(nameof(gl));
        Info = info ?? throw new ArgumentNullException(nameof(info));
    }

    public GL Gl { get; }
    public GpuApiInfo Info { get; }

    /// <summary>Throws when the driver recorded an error (out of memory, invalid operation...).</summary>
    public void CheckError(string operation)
    {
        var error = Gl.GetError();
        if (error == GLEnum.NoError)
        {
            return;
        }

        // Drain any further errors so they are not attributed to the next operation.
        while (Gl.GetError() != GLEnum.NoError)
        {
        }

        throw error == GLEnum.OutOfMemory
            ? new GpuWorkloadException($"{operation}: the driver ran out of graphics memory.")
            : new GpuWorkloadException($"{operation}: OpenGL error {error} (0x{(int)error:X4}).");
    }
}

/// <summary>Matrices for OpenGL clip space (z in [-w, w]); System.Numerics' own projections target [0, w].</summary>
internal static class GpuMath
{
    public static Matrix4x4 Perspective(float fieldOfViewY, float aspect, float near, float far)
    {
        var f = 1f / MathF.Tan(fieldOfViewY / 2f);
        return new Matrix4x4(
            f / aspect, 0, 0, 0,
            0, f, 0, 0,
            0, 0, (far + near) / (near - far), -1,
            0, 0, 2f * far * near / (near - far), 0);
    }

    public static Matrix4x4 Orthographic(float left, float right, float bottom, float top, float near, float far) =>
        new(
            2f / (right - left), 0, 0, 0,
            0, 2f / (top - bottom), 0, 0,
            0, 0, -2f / (far - near), 0,
            -(right + left) / (right - left), -(top + bottom) / (top - bottom), -(far + near) / (far - near), 1);

    /// <summary>Animation time of a frame: animation advances by 1/60 s per frame, never by wall-clock time.</summary>
    public static float Time(int frame) => frame / 60f;
}
