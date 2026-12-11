using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Compute;

/// <summary>
/// All-pairs N-body gravity step in FP32 with a compute shader (shared-memory tiles of 128 bodies). The work per step
/// is fixed (N² interactions). Validation: after one step from the initial state, the accelerations implied by the GPU
/// velocities are compared with an FP64 CPU computation for 256 sampled bodies.
/// </summary>
internal sealed class NBodyWorkload : IGpuComputeWorkload
{
    public const int Bodies = 16_384;
    private const int GroupSize = 128;
    private const float TimeStep = 0.0005f;
    private const float Softening2 = 0.01f;
    private const int CheckedBodies = 256;
    private const double Tolerance = 1e-3;
    private const double FlopsPerInteraction = 20;

    private readonly Vector4[] _initialPositions = new Vector4[Bodies];
    private readonly Vector4[] _initialVelocities = new Vector4[Bodies];
    private readonly uint[] _positions = new uint[2];
    private readonly uint[] _velocities = new uint[2];
    private GL _gl = null!;
    private ShaderProgram? _program;
    private int _current;

    public NBodyWorkload()
    {
        // Deterministic initial state: bodies uniformly distributed in a unit sphere, total mass 1, slow rotation.
        var state = 0x5DEECE66DUL;
        for (var i = 0; i < Bodies; i++)
        {
            Vector3 p;
            do
            {
                p = new Vector3(Next(ref state), Next(ref state), Next(ref state)) * 2f - Vector3.One;
            }
            while (p.LengthSquared() > 1f);

            _initialPositions[i] = new Vector4(p, 1f / Bodies);
            _initialVelocities[i] = new Vector4(-p.Z * 0.2f, 0f, p.X * 0.2f, 0f);
        }

        Info = new Dictionary<string, string>
        {
            ["bodies"] = Bodies.ToString(CultureInfo.InvariantCulture),
            ["workGroup"] = GroupSize.ToString(CultureInfo.InvariantCulture),
            ["interactionsPerStep"] = ((long)Bodies * Bodies).ToString(CultureInfo.InvariantCulture),
            ["precision"] = "FP32, inversesqrt",
            ["softening2"] = Softening2.ToString(CultureInfo.InvariantCulture),
            ["validation"] = string.Create(CultureInfo.InvariantCulture, $"{CheckedBodies} bodies against an FP64 CPU computation, relative tolerance {Tolerance:G}"),
        };
        Parameters = new Dictionary<string, string> { ["bodies"] = Bodies.ToString(CultureInfo.InvariantCulture) };
    }

    public IReadOnlyDictionary<string, string> Info { get; }
    public IReadOnlyDictionary<string, string> Parameters { get; }
    public double WorkPerStep => (double)Bodies * Bodies;
    public double UnitDivisor => 1e9;

    public void Initialize(GpuDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _gl = device.Gl;
        _program = ShaderProgram.Create(device, ShaderLevel.Compute, (ShaderType.ComputeShader, "nbody.comp.glsl"));
        var bytes = Bodies * 16L;
        for (var i = 0; i < 2; i++)
        {
            _positions[i] = GpuBuffers.Create(_gl, bytes, BufferUsageARB.DynamicCopy);
            _velocities[i] = GpuBuffers.Create(_gl, bytes, BufferUsageARB.DynamicCopy);
        }

        device.CheckError("Allocating the N-body buffers");
        Reset();
    }

    public void Reset()
    {
        GpuBuffers.Upload(_gl, _positions[0], 0, MemoryMarshal.AsBytes(_initialPositions.AsSpan()));
        GpuBuffers.Upload(_gl, _velocities[0], 0, MemoryMarshal.AsBytes(_initialVelocities.AsSpan()));
        _current = 0;
    }

    public void Step()
    {
        var next = 1 - _current;
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 0, _positions[_current]);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 1, _velocities[_current]);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 2, _positions[next]);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 3, _velocities[next]);
        _program!.Use();
        _program.Set("uCount", (uint)Bodies);
        _program.Set("uDt", TimeStep);
        _program.Set("uSoftening2", Softening2);
        _gl.DispatchCompute(Bodies / GroupSize, 1, 1);
        _gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit | MemoryBarrierMask.BufferUpdateBarrierBit);
        _current = next;
    }

    public ComputeCheck Validate()
    {
        var positions = GpuBuffers.Read<Vector4>(_gl, _positions[_current], Bodies);
        var velocities = GpuBuffers.Read<Vector4>(_gl, _velocities[_current], Bodies);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(MemoryMarshal.AsBytes(positions.AsSpan()));
        sha.AppendData(MemoryMarshal.AsBytes(velocities.AsSpan()));
        var hash = Convert.ToHexString(sha.GetHashAndReset())[..16].ToLowerInvariant();

        var expected = new Vector3d[CheckedBodies];
        var actual = new Vector3d[CheckedBodies];
        double sumSquares = 0;
        for (var k = 0; k < CheckedBodies; k++)
        {
            var i = k * (Bodies / CheckedBodies);
            expected[k] = ReferenceAcceleration(i);
            var v0 = _initialVelocities[i];
            var v1 = velocities[i];
            actual[k] = new Vector3d((v1.X - (double)v0.X) / TimeStep, (v1.Y - (double)v0.Y) / TimeStep, (v1.Z - (double)v0.Z) / TimeStep);
            sumSquares += expected[k].LengthSquared;
        }

        var scale = Math.Sqrt(sumSquares / CheckedBodies);
        var worst = 0.0;
        var failures = 0;
        for (var k = 0; k < CheckedBodies; k++)
        {
            var error = (actual[k] - expected[k]).Length / scale;
            if (!(error <= Tolerance))
            {
                failures++;
            }

            worst = double.IsNaN(error) ? double.PositiveInfinity : Math.Max(worst, error);
        }

        var message = string.Create(CultureInfo.InvariantCulture, $"{CheckedBodies - failures}/{CheckedBodies} sampled accelerations match the FP64 reference (largest relative error {worst:E2}).");
        return new ComputeCheck(failures == 0 ? ValidationStatus.Passed : ValidationStatus.Failed, message, hash);
    }

    public IReadOnlyList<SecondaryMetric> ExtraMetrics(double primaryValue, CancellationToken cancellationToken) =>
        [new SecondaryMetric("gflops", "FP32 throughput (20 FLOP per interaction)", primaryValue * FlopsPerInteraction, "GFLOPS")];

    public void Dispose()
    {
        _program?.Dispose();
        foreach (var buffer in _positions.Concat(_velocities).Where(b => b != 0))
        {
            _gl.DeleteBuffer(buffer);
        }
    }

    private Vector3d ReferenceAcceleration(int index)
    {
        var self = _initialPositions[index];
        double ax = 0, ay = 0, az = 0;
        for (var j = 0; j < Bodies; j++)
        {
            var other = _initialPositions[j];
            var dx = (double)other.X - self.X;
            var dy = (double)other.Y - self.Y;
            var dz = (double)other.Z - self.Z;
            var r2 = (dx * dx) + (dy * dy) + (dz * dz) + Softening2;
            var factor = other.W / (r2 * Math.Sqrt(r2));
            ax += dx * factor;
            ay += dy * factor;
            az += dz * factor;
        }

        return new Vector3d(ax, ay, az);
    }

    private static float Next(ref ulong state)
    {
        // SplitMix64 → 24-bit float in [0, 1).
        state += 0x9E3779B97F4A7C15UL;
        var z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 40) / 16777216f;
    }

    private readonly record struct Vector3d(double X, double Y, double Z)
    {
        public double LengthSquared => (X * X) + (Y * Y) + (Z * Z);
        public double Length => Math.Sqrt(LengthSquared);

        public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    }
}
