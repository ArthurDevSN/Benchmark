using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Cpu.Kernels;

/// <summary>Portable SHA-256 (FIPS 180-4) in pure managed code.</summary>
internal static class ManagedSha256
{
    private static readonly uint[] K =
    [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
    ];

    public static void Hash(ReadOnlySpan<byte> data, Span<byte> digest)
    {
        Span<uint> state = stackalloc uint[8];
        state[0] = 0x6a09e667;
        state[1] = 0xbb67ae85;
        state[2] = 0x3c6ef372;
        state[3] = 0xa54ff53a;
        state[4] = 0x510e527f;
        state[5] = 0x9b05688c;
        state[6] = 0x1f83d9ab;
        state[7] = 0x5be0cd19;
        Span<uint> w = stackalloc uint[64];

        var full = data.Length / 64;
        for (var b = 0; b < full; b++)
        {
            Compress(state, w, data.Slice(b * 64, 64));
        }

        // Padding: 0x80, zeros, 64-bit big-endian bit length.
        Span<byte> tail = stackalloc byte[128];
        tail.Clear();
        var remaining = data[(full * 64)..];
        remaining.CopyTo(tail);
        tail[remaining.Length] = 0x80;
        var tailLength = remaining.Length + 9 <= 64 ? 64 : 128;
        BinaryPrimitives.WriteUInt64BigEndian(tail.Slice(tailLength - 8, 8), (ulong)data.Length * 8);
        Compress(state, w, tail[..64]);
        if (tailLength == 128)
        {
            Compress(state, w, tail.Slice(64, 64));
        }

        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(digest[(4 * i)..], state[i]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Compress(Span<uint> state, Span<uint> w, ReadOnlySpan<byte> block)
    {
        for (var t = 0; t < 16; t++)
        {
            w[t] = BinaryPrimitives.ReadUInt32BigEndian(block[(4 * t)..]);
        }

        for (var t = 16; t < 64; t++)
        {
            var s0 = uint.RotateRight(w[t - 15], 7) ^ uint.RotateRight(w[t - 15], 18) ^ (w[t - 15] >> 3);
            var s1 = uint.RotateRight(w[t - 2], 17) ^ uint.RotateRight(w[t - 2], 19) ^ (w[t - 2] >> 10);
            w[t] = w[t - 16] + s0 + w[t - 7] + s1;
        }

        uint a = state[0], b = state[1], c = state[2], d = state[3], e = state[4], f = state[5], g = state[6], h = state[7];
        var k = K;
        for (var t = 0; t < 64; t++)
        {
            var s1 = uint.RotateRight(e, 6) ^ uint.RotateRight(e, 11) ^ uint.RotateRight(e, 25);
            var ch = (e & f) ^ (~e & g);
            var temp1 = h + s1 + ch + k[t] + w[t];
            var s0 = uint.RotateRight(a, 2) ^ uint.RotateRight(a, 13) ^ uint.RotateRight(a, 22);
            var maj = (a & b) ^ (a & c) ^ (b & c);
            var temp2 = s0 + maj;
            h = g;
            g = f;
            f = e;
            e = d + temp1;
            d = c;
            c = b;
            b = a;
            a = temp1 + temp2;
        }

        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
        state[4] += e;
        state[5] += f;
        state[6] += g;
        state[7] += h;
    }

    /// <summary>NIST FIPS 180-4 examples ("abc" and the empty string).</summary>
    public static bool SelfTest()
    {
        Span<byte> digest = stackalloc byte[32];
        Hash("abc"u8, digest);
        var abc = Convert.FromHexString("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        if (!digest.SequenceEqual(abc))
        {
            return false;
        }

        Hash([], digest);
        return digest.SequenceEqual(Convert.FromHexString("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"));
    }
}

/// <summary>Portable SHA-256 throughput over a fixed buffer.</summary>
internal sealed class Sha256ManagedKernel : ComputeKernel
{
    public const int BufferSize = 256 * 1024;
    private readonly byte[] _input;
    private readonly byte[] _digest = new byte[32];

    public Sha256ManagedKernel()
    {
        if (!ManagedSha256.SelfTest())
        {
            throw new InvalidOperationException("Managed SHA-256 failed the NIST known answer test.");
        }

        _input = new byte[BufferSize];
        new DeterministicRandom(0x5A256).Fill(_input);
    }

    public override double WorkPerRepetition => BufferSize;

    protected override ulong RunOnce()
    {
        ManagedSha256.Hash(_input, _digest);
        return BinaryPrimitives.ReadUInt64LittleEndian(_digest);
    }

    public override KernelValidation ValidateOutput()
    {
        var platform = SHA256.HashData(_input);
        return platform.AsSpan().SequenceEqual(_digest)
            ? KernelValidation.Passed
            : KernelValidation.Failed("Managed SHA-256 digest differs from the platform implementation.");
    }
}

/// <summary>SHA-256 through the operating system crypto library (uses SHA-NI / ARMv8 SHA2 when available).</summary>
internal sealed class Sha256PlatformKernel : ComputeKernel
{
    private readonly byte[] _input;
    private readonly byte[] _digest = new byte[32];

    public Sha256PlatformKernel()
    {
        _input = new byte[Sha256ManagedKernel.BufferSize];
        new DeterministicRandom(0x5A256).Fill(_input);
    }

    public override double WorkPerRepetition => Sha256ManagedKernel.BufferSize;

    protected override ulong RunOnce()
    {
        SHA256.HashData(_input, _digest);
        return BinaryPrimitives.ReadUInt64LittleEndian(_digest);
    }

    public override KernelValidation ValidateOutput()
    {
        Span<byte> managed = stackalloc byte[32];
        ManagedSha256.Hash(_input, managed);
        return managed.SequenceEqual(_digest)
            ? KernelValidation.Passed
            : KernelValidation.Failed("Platform SHA-256 digest differs from the managed reference.");
    }
}
