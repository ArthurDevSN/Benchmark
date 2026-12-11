using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Cpu.Kernels;

/// <summary>Instruction set used by a SIMD polynomial kernel.</summary>
public enum SimdPath
{
    /// <summary><see cref="Vector{T}"/>: portable code, width chosen by the runtime, separate multiply and add.</summary>
    PortableVector,

    /// <summary>128-bit: SSE (+FMA3 when present) on x86, NEON fused multiply-add on ARM64.</summary>
    Vector128,

    /// <summary>256-bit AVX2 + FMA3.</summary>
    Avx2Fma,

    /// <summary>512-bit AVX-512F fused multiply-add.</summary>
    Avx512,
}

/// <summary>
/// Compute-bound SIMD workload: degree-15 polynomial evaluation (Horner) over an L1-resident array with eight
/// independent accumulator chains. Work is counted as 2 floating-point operations per coefficient and element.
/// </summary>
internal sealed class SimdPolynomialKernel : ComputeKernel
{
    public const int Length = 4096;
    public const int Degree = 15;
    public const int Passes = 8;
    private readonly float[] _x = new float[Length];
    private readonly float[] _y = new float[Length];
    private readonly float[] _coefficients = new float[Degree + 1];
    private readonly SimdPath _path;

    public SimdPolynomialKernel(SimdPath path)
    {
        if (!IsSupported(path))
        {
            throw new PlatformNotSupportedException($"SIMD path {path} is not supported on this processor.");
        }

        _path = path;
        var random = new DeterministicRandom(0x51D);
        for (var i = 0; i < Length; i++)
        {
            _x[i] = (random.NextSingle() * 1.8f) - 0.9f;
        }

        for (var d = 0; d <= Degree; d++)
        {
            _coefficients[d] = 1f / (d + 1);
        }

    }

    public static bool IsSupported(SimdPath path) => path switch
    {
        SimdPath.PortableVector => true,
        SimdPath.Vector128 => System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated,
        SimdPath.Avx2Fma => Avx2.IsSupported && Fma.IsSupported,
        SimdPath.Avx512 => Avx512F.IsSupported,
        _ => false,
    };

    public static string Describe(SimdPath path) => path switch
    {
        SimdPath.PortableVector => $"Vector<T> ({Vector<byte>.Count * 8}-bit)",
        SimdPath.Vector128 => AdvSimd.IsSupported ? "NEON FMA (128-bit)" : Fma.IsSupported ? "SSE + FMA3 (128-bit)" : "SSE (128-bit)",
        SimdPath.Avx2Fma => "AVX2 + FMA3 (256-bit)",
        SimdPath.Avx512 => "AVX-512F (512-bit)",
        _ => path.ToString(),
    };

    public override double WorkPerRepetition => (double)Length * Degree * 2 * Passes;

    protected override ulong RunOnce()
    {
        for (var pass = 0; pass < Passes; pass++)
        {
            switch (_path)
            {
                case SimdPath.PortableVector:
                    EvaluatePortable();
                    break;
                case SimdPath.Vector128:
                    Evaluate128();
                    break;
                case SimdPath.Avx2Fma:
                    Evaluate256();
                    break;
                case SimdPath.Avx512:
                    Evaluate512();
                    break;
            }
        }

        return WordHash.Hash(MemoryMarshal.AsBytes(_y.AsSpan()));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void EvaluatePortable()
    {
        var x = MemoryMarshal.Cast<float, Vector<float>>(_x.AsSpan());
        var y = MemoryMarshal.Cast<float, Vector<float>>(_y.AsSpan());
        var c = _coefficients;
        for (var i = 0; i + 8 <= x.Length; i += 8)
        {
            var top = new Vector<float>(c[Degree]);
            Vector<float> p0 = top, p1 = top, p2 = top, p3 = top, p4 = top, p5 = top, p6 = top, p7 = top;
            for (var d = Degree - 1; d >= 0; d--)
            {
                var k = new Vector<float>(c[d]);
                p0 = (p0 * x[i]) + k;
                p1 = (p1 * x[i + 1]) + k;
                p2 = (p2 * x[i + 2]) + k;
                p3 = (p3 * x[i + 3]) + k;
                p4 = (p4 * x[i + 4]) + k;
                p5 = (p5 * x[i + 5]) + k;
                p6 = (p6 * x[i + 6]) + k;
                p7 = (p7 * x[i + 7]) + k;
            }

            y[i] = p0;
            y[i + 1] = p1;
            y[i + 2] = p2;
            y[i + 3] = p3;
            y[i + 4] = p4;
            y[i + 5] = p5;
            y[i + 6] = p6;
            y[i + 7] = p7;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> MultiplyAdd(Vector128<float> p, Vector128<float> x, Vector128<float> k)
    {
        if (AdvSimd.IsSupported)
        {
            return AdvSimd.FusedMultiplyAdd(k, p, x);
        }

        if (Fma.IsSupported)
        {
            return Fma.MultiplyAdd(p, x, k);
        }

        return (p * x) + k;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Evaluate128()
    {
        var x = MemoryMarshal.Cast<float, Vector128<float>>(_x.AsSpan());
        var y = MemoryMarshal.Cast<float, Vector128<float>>(_y.AsSpan());
        var c = _coefficients;
        for (var i = 0; i + 8 <= x.Length; i += 8)
        {
            var top = Vector128.Create(c[Degree]);
            Vector128<float> p0 = top, p1 = top, p2 = top, p3 = top, p4 = top, p5 = top, p6 = top, p7 = top;
            for (var d = Degree - 1; d >= 0; d--)
            {
                var k = Vector128.Create(c[d]);
                p0 = MultiplyAdd(p0, x[i], k);
                p1 = MultiplyAdd(p1, x[i + 1], k);
                p2 = MultiplyAdd(p2, x[i + 2], k);
                p3 = MultiplyAdd(p3, x[i + 3], k);
                p4 = MultiplyAdd(p4, x[i + 4], k);
                p5 = MultiplyAdd(p5, x[i + 5], k);
                p6 = MultiplyAdd(p6, x[i + 6], k);
                p7 = MultiplyAdd(p7, x[i + 7], k);
            }

            y[i] = p0;
            y[i + 1] = p1;
            y[i + 2] = p2;
            y[i + 3] = p3;
            y[i + 4] = p4;
            y[i + 5] = p5;
            y[i + 6] = p6;
            y[i + 7] = p7;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Evaluate256()
    {
        var x = MemoryMarshal.Cast<float, Vector256<float>>(_x.AsSpan());
        var y = MemoryMarshal.Cast<float, Vector256<float>>(_y.AsSpan());
        var c = _coefficients;
        for (var i = 0; i + 8 <= x.Length; i += 8)
        {
            var top = Vector256.Create(c[Degree]);
            Vector256<float> p0 = top, p1 = top, p2 = top, p3 = top, p4 = top, p5 = top, p6 = top, p7 = top;
            for (var d = Degree - 1; d >= 0; d--)
            {
                var k = Vector256.Create(c[d]);
                p0 = Fma.MultiplyAdd(p0, x[i], k);
                p1 = Fma.MultiplyAdd(p1, x[i + 1], k);
                p2 = Fma.MultiplyAdd(p2, x[i + 2], k);
                p3 = Fma.MultiplyAdd(p3, x[i + 3], k);
                p4 = Fma.MultiplyAdd(p4, x[i + 4], k);
                p5 = Fma.MultiplyAdd(p5, x[i + 5], k);
                p6 = Fma.MultiplyAdd(p6, x[i + 6], k);
                p7 = Fma.MultiplyAdd(p7, x[i + 7], k);
            }

            y[i] = p0;
            y[i + 1] = p1;
            y[i + 2] = p2;
            y[i + 3] = p3;
            y[i + 4] = p4;
            y[i + 5] = p5;
            y[i + 6] = p6;
            y[i + 7] = p7;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Evaluate512()
    {
        var x = MemoryMarshal.Cast<float, Vector512<float>>(_x.AsSpan());
        var y = MemoryMarshal.Cast<float, Vector512<float>>(_y.AsSpan());
        var c = _coefficients;
        for (var i = 0; i + 8 <= x.Length; i += 8)
        {
            var top = Vector512.Create(c[Degree]);
            Vector512<float> p0 = top, p1 = top, p2 = top, p3 = top, p4 = top, p5 = top, p6 = top, p7 = top;
            for (var d = Degree - 1; d >= 0; d--)
            {
                var k = Vector512.Create(c[d]);
                p0 = Avx512F.FusedMultiplyAdd(p0, x[i], k);
                p1 = Avx512F.FusedMultiplyAdd(p1, x[i + 1], k);
                p2 = Avx512F.FusedMultiplyAdd(p2, x[i + 2], k);
                p3 = Avx512F.FusedMultiplyAdd(p3, x[i + 3], k);
                p4 = Avx512F.FusedMultiplyAdd(p4, x[i + 4], k);
                p5 = Avx512F.FusedMultiplyAdd(p5, x[i + 5], k);
                p6 = Avx512F.FusedMultiplyAdd(p6, x[i + 6], k);
                p7 = Avx512F.FusedMultiplyAdd(p7, x[i + 7], k);
            }

            y[i] = p0;
            y[i + 1] = p1;
            y[i + 2] = p2;
            y[i + 3] = p3;
            y[i + 4] = p4;
            y[i + 5] = p5;
            y[i + 6] = p6;
            y[i + 7] = p7;
        }
    }

    /// <summary>Every element is compared against a double precision Horner evaluation.</summary>
    public override KernelValidation ValidateOutput()
    {
        for (var i = 0; i < Length; i++)
        {
            double p = _coefficients[Degree];
            for (var d = Degree - 1; d >= 0; d--)
            {
                p = (p * _x[i]) + _coefficients[d];
            }

            var error = Math.Abs(_y[i] - p);
            if (error > 1e-5 * Math.Max(1.0, Math.Abs(p)))
            {
                return KernelValidation.Failed($"SIMD result {i} error {error:E2} exceeds tolerance.");
            }
        }

        return KernelValidation.Passed;
    }
}
