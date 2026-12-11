using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Cpu.Kernels;

/// <summary>
/// Integer workload: multiply/xor/shift hashing, data-dependent rotations, 32-bit division, popcount/lzcnt and
/// unpredictable branches. Integer arithmetic is exact on every platform, so the checksum is a known answer.
/// </summary>
internal sealed class IntegerKernel : ComputeKernel
{
    public const int Elements = 16 * 1024;
    public const int Rounds = 8;

    /// <summary>Nominal operations per element and round (documented in BENCHMARK_METHODOLOGY.md).</summary>
    public const int OperationsPerElement = 16;

    private readonly ulong[] _data;

    public IntegerKernel()
    {
        _data = new ulong[Elements];
        var random = new DeterministicRandom(0x1A7E6E5);
        for (var i = 0; i < _data.Length; i++)
        {
            _data[i] = random.NextUInt64();
        }

        KnownAnswer = KnownAnswers.Integer;
    }

    public override double WorkPerRepetition => (double)Elements * Rounds * OperationsPerElement;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected override ulong RunOnce()
    {
        var data = _data;
        ulong acc = 0x243F6A8885A308D3UL;
        for (var round = 0; round < Rounds; round++)
        {
            var salt = unchecked((ulong)(round + 1) * 0x9E3779B97F4A7C15UL);
            for (var i = 0; i < data.Length; i++)
            {
                var x = data[i] ^ salt;
                x *= 0xD6E8FEB86659FD93UL;
                x ^= x >> 32;
                x = BitOperations.RotateLeft(x, (int)(x & 31) + 1);
                var divisor = (uint)(x >> 40) | 1u;
                var quotient = (uint)x / divisor;
                var bits = (ulong)BitOperations.PopCount(x);
                if ((x & 0x100) != 0)
                {
                    acc += quotient * bits;
                }
                else
                {
                    acc ^= quotient + (ulong)BitOperations.LeadingZeroCount(x | 1);
                }

                acc = (acc * 31) + x;
            }
        }

        return acc;
    }
}

/// <summary>Gravitational N-body simulation in double precision (O(N²) interactions with sqrt and division).</summary>
internal sealed class NBodyKernel : ComputeKernel
{
    public const int Bodies = 256;
    public const int Steps = 2;
    private const double Dt = 0.001;
    private const double Softening2 = 0.01;
    private readonly double[] _initial;
    private readonly double[] _state;
    private readonly double[] _acc;

    public NBodyKernel()
    {
        // Layout: px, py, pz, vx, vy, vz, m (7 arrays of N).
        _initial = new double[7 * Bodies];
        _state = new double[7 * Bodies];
        _acc = new double[3 * Bodies];
        var random = new DeterministicRandom(0xB0D1E5);
        for (var i = 0; i < Bodies; i++)
        {
            _initial[i] = (random.NextDouble() * 2) - 1;
            _initial[Bodies + i] = (random.NextDouble() * 2) - 1;
            _initial[(2 * Bodies) + i] = (random.NextDouble() * 2) - 1;
            _initial[(3 * Bodies) + i] = (random.NextDouble() - 0.5) * 0.01;
            _initial[(4 * Bodies) + i] = (random.NextDouble() - 0.5) * 0.01;
            _initial[(5 * Bodies) + i] = (random.NextDouble() - 0.5) * 0.01;
            _initial[(6 * Bodies) + i] = (0.5 + random.NextDouble()) / Bodies;
        }
    }

    public override double WorkPerRepetition => (double)Bodies * Bodies * Steps;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected override ulong RunOnce()
    {
        _initial.AsSpan().CopyTo(_state);
        var s = _state.AsSpan();
        var px = s[..Bodies];
        var py = s.Slice(Bodies, Bodies);
        var pz = s.Slice(2 * Bodies, Bodies);
        var vx = s.Slice(3 * Bodies, Bodies);
        var vy = s.Slice(4 * Bodies, Bodies);
        var vz = s.Slice(5 * Bodies, Bodies);
        var m = s.Slice(6 * Bodies, Bodies);
        var a = _acc.AsSpan();
        for (var step = 0; step < Steps; step++)
        {
            for (var i = 0; i < Bodies; i++)
            {
                double ax = 0, ay = 0, az = 0;
                var xi = px[i];
                var yi = py[i];
                var zi = pz[i];
                for (var j = 0; j < Bodies; j++)
                {
                    var dx = px[j] - xi;
                    var dy = py[j] - yi;
                    var dz = pz[j] - zi;
                    var d2 = (dx * dx) + (dy * dy) + (dz * dz) + Softening2;
                    var inv = 1.0 / (d2 * Math.Sqrt(d2));
                    var f = m[j] * inv;
                    ax += dx * f;
                    ay += dy * f;
                    az += dz * f;
                }

                a[3 * i] = ax;
                a[(3 * i) + 1] = ay;
                a[(3 * i) + 2] = az;
            }

            for (var i = 0; i < Bodies; i++)
            {
                vx[i] += a[3 * i] * Dt;
                vy[i] += a[(3 * i) + 1] * Dt;
                vz[i] += a[(3 * i) + 2] * Dt;
                px[i] += vx[i] * Dt;
                py[i] += vy[i] * Dt;
                pz[i] += vz[i] * Dt;
            }
        }

        return Fnv.Hash<double>(s[..(3 * Bodies)]);
    }

    /// <summary>Total energy must be conserved by the integrator within a small tolerance.</summary>
    public override KernelValidation ValidateOutput()
    {
        var e0 = Energy(_initial);
        var e1 = Energy(_state);
        var drift = Math.Abs((e1 - e0) / e0);
        return drift < 1e-4
            ? KernelValidation.Passed
            : KernelValidation.Failed($"N-body energy drift {drift:E2} exceeds tolerance.");
    }

    private static double Energy(double[] state)
    {
        var kinetic = 0.0;
        var potential = 0.0;
        for (var i = 0; i < Bodies; i++)
        {
            var m = state[(6 * Bodies) + i];
            var v2 = Square(state[(3 * Bodies) + i]) + Square(state[(4 * Bodies) + i]) + Square(state[(5 * Bodies) + i]);
            kinetic += 0.5 * m * v2;
            for (var j = i + 1; j < Bodies; j++)
            {
                var d2 = Square(state[j] - state[i]) + Square(state[Bodies + j] - state[Bodies + i]) + Square(state[(2 * Bodies) + j] - state[(2 * Bodies) + i]) + Softening2;
                potential -= m * state[(6 * Bodies) + j] / Math.Sqrt(d2);
            }
        }

        return kinetic + potential;

        static double Square(double v) => v * v;
    }
}

/// <summary>Radix-2 complex FFT (forward + inverse) in double precision. Work counted with the 5·N·log2(N) convention.</summary>
internal sealed class FftKernel : ComputeKernel
{
    public const int Size = 16 * 1024;
    private const int Log2Size = 14;
    private readonly double[] _inputRe = new double[Size];
    private readonly double[] _inputIm = new double[Size];
    private readonly double[] _re = new double[Size];
    private readonly double[] _im = new double[Size];
    private readonly double[] _cos = new double[Size / 2];
    private readonly double[] _sin = new double[Size / 2];
    private readonly int[] _bitReverse = new int[Size];
    private readonly double[] _spectrumRe = new double[4];
    private readonly double[] _spectrumIm = new double[4];
    private static readonly int[] ProbeBins = [0, 1, 777, Size / 2];

    public FftKernel()
    {
        var random = new DeterministicRandom(0xFF7);
        for (var i = 0; i < Size; i++)
        {
            _inputRe[i] = (random.NextDouble() * 2) - 1;
            _inputIm[i] = (random.NextDouble() * 2) - 1;
        }

        for (var k = 0; k < Size / 2; k++)
        {
            var angle = -2.0 * Math.PI * k / Size;
            _cos[k] = Math.Cos(angle);
            _sin[k] = Math.Sin(angle);
        }

        for (var i = 0; i < Size; i++)
        {
            var r = 0;
            for (var b = 0; b < Log2Size; b++)
            {
                r |= ((i >> b) & 1) << (Log2Size - 1 - b);
            }

            _bitReverse[i] = r;
        }
    }

    public override double WorkPerRepetition => 2.0 * 5.0 * Size * Log2Size;

    protected override ulong RunOnce()
    {
        _inputRe.AsSpan().CopyTo(_re);
        _inputIm.AsSpan().CopyTo(_im);
        Transform(inverse: false);
        for (var p = 0; p < ProbeBins.Length; p++)
        {
            _spectrumRe[p] = _re[ProbeBins[p]];
            _spectrumIm[p] = _im[ProbeBins[p]];
        }

        Transform(inverse: true);
        var scale = 1.0 / Size;
        for (var i = 0; i < Size; i++)
        {
            _re[i] *= scale;
            _im[i] *= scale;
        }

        return Fnv.Hash<double>(_re) ^ Fnv.Hash<double>(_im);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Transform(bool inverse)
    {
        var re = _re;
        var im = _im;
        var rev = _bitReverse;
        for (var i = 0; i < Size; i++)
        {
            var j = rev[i];
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        var sign = inverse ? -1.0 : 1.0;
        for (var length = 2; length <= Size; length <<= 1)
        {
            var half = length >> 1;
            var step = Size / length;
            for (var start = 0; start < Size; start += length)
            {
                for (var k = 0; k < half; k++)
                {
                    var wr = _cos[k * step];
                    var wi = sign * _sin[k * step];
                    var a = start + k;
                    var b = a + half;
                    var tr = (re[b] * wr) - (im[b] * wi);
                    var ti = (re[b] * wi) + (im[b] * wr);
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }

    /// <summary>Round trip must restore the input, and probed bins must match a direct DFT (independent computation).</summary>
    public override KernelValidation ValidateOutput()
    {
        var maxError = 0.0;
        for (var i = 0; i < Size; i++)
        {
            maxError = Math.Max(maxError, Math.Abs(_re[i] - _inputRe[i]));
            maxError = Math.Max(maxError, Math.Abs(_im[i] - _inputIm[i]));
        }

        if (maxError > 1e-9)
        {
            return KernelValidation.Failed($"FFT round-trip error {maxError:E2} exceeds tolerance.");
        }

        for (var p = 0; p < ProbeBins.Length; p++)
        {
            var bin = ProbeBins[p];
            double sumRe = 0, sumIm = 0;
            for (var n = 0; n < Size; n++)
            {
                var angle = -2.0 * Math.PI * ((long)bin * n % Size) / Size;
                var c = Math.Cos(angle);
                var s = Math.Sin(angle);
                sumRe += (_inputRe[n] * c) - (_inputIm[n] * s);
                sumIm += (_inputRe[n] * s) + (_inputIm[n] * c);
            }

            var error = Math.Abs(sumRe - _spectrumRe[p]) + Math.Abs(sumIm - _spectrumIm[p]);
            if (error > 1e-6)
            {
                return KernelValidation.Failed($"FFT bin {bin} differs from the direct DFT by {error:E2}.");
            }
        }

        return KernelValidation.Passed;
    }
}

/// <summary>Single precision matrix multiplication C = A·B (256³) with a register-blocked portable SIMD kernel.</summary>
internal sealed class SgemmKernel : ComputeKernel
{
    public const int Size = 256;
    private const int RowBlock = 4;
    private readonly float[] _a = new float[Size * Size];
    private readonly float[] _b = new float[Size * Size];
    private readonly float[] _c = new float[Size * Size];

    public SgemmKernel()
    {
        var random = new DeterministicRandom(0x5E44);
        for (var i = 0; i < _a.Length; i++)
        {
            _a[i] = (random.NextSingle() * 2) - 1;
            _b[i] = (random.NextSingle() * 2) - 1;
        }
    }

    public override double WorkPerRepetition => 2.0 * Size * Size * Size;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected override ulong RunOnce()
    {
        var width = Vector<float>.Count;
        var a = _a.AsSpan();
        var bVectors = MemoryMarshal.Cast<float, Vector<float>>(_b.AsSpan());
        var cVectors = MemoryMarshal.Cast<float, Vector<float>>(_c.AsSpan());
        var vectorsPerRow = Size / width;
        for (var i0 = 0; i0 < Size; i0 += RowBlock)
        {
            for (var jv = 0; jv < vectorsPerRow; jv += 2)
            {
                Vector<float> c00 = default, c01 = default, c10 = default, c11 = default;
                Vector<float> c20 = default, c21 = default, c30 = default, c31 = default;
                var row0 = i0 * Size;
                for (var k = 0; k < Size; k++)
                {
                    var b0 = bVectors[(k * vectorsPerRow) + jv];
                    var b1 = bVectors[(k * vectorsPerRow) + jv + 1];
                    var a0 = new Vector<float>(a[row0 + k]);
                    var a1 = new Vector<float>(a[row0 + Size + k]);
                    var a2 = new Vector<float>(a[row0 + (2 * Size) + k]);
                    var a3 = new Vector<float>(a[row0 + (3 * Size) + k]);
                    c00 += a0 * b0;
                    c01 += a0 * b1;
                    c10 += a1 * b0;
                    c11 += a1 * b1;
                    c20 += a2 * b0;
                    c21 += a2 * b1;
                    c30 += a3 * b0;
                    c31 += a3 * b1;
                }

                var baseVector = (i0 * vectorsPerRow) + jv;
                cVectors[baseVector] = c00;
                cVectors[baseVector + 1] = c01;
                cVectors[baseVector + vectorsPerRow] = c10;
                cVectors[baseVector + vectorsPerRow + 1] = c11;
                cVectors[baseVector + (2 * vectorsPerRow)] = c20;
                cVectors[baseVector + (2 * vectorsPerRow) + 1] = c21;
                cVectors[baseVector + (3 * vectorsPerRow)] = c30;
                cVectors[baseVector + (3 * vectorsPerRow) + 1] = c31;
            }
        }

        return Fnv.Hash<float>(_c);
    }

    /// <summary>Sampled entries are recomputed in double precision.</summary>
    public override KernelValidation ValidateOutput()
    {
        var random = new DeterministicRandom(0xC0FFEE);
        for (var sample = 0; sample < 64; sample++)
        {
            var i = random.NextInt(Size);
            var j = random.NextInt(Size);
            double sum = 0, magnitude = 0;
            for (var k = 0; k < Size; k++)
            {
                var term = (double)_a[(i * Size) + k] * _b[(k * Size) + j];
                sum += term;
                magnitude += Math.Abs(term);
            }

            var error = Math.Abs(_c[(i * Size) + j] - sum);
            if (error > (1e-5 * magnitude) + 1e-6)
            {
                return KernelValidation.Failed($"SGEMM entry ({i},{j}) error {error:E2} exceeds tolerance.");
            }
        }

        return KernelValidation.Passed;
    }
}
