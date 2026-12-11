using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using HardwareBenchmark.Engine.Runtime;
using ArmAes = System.Runtime.Intrinsics.Arm.Aes;
using X86Aes = System.Runtime.Intrinsics.X86.Aes;

namespace HardwareBenchmark.Engine.Cpu.Kernels;

/// <summary>AES-256 primitives (FIPS-197): S-box generation, key expansion and T-table round function.</summary>
internal static class Aes256
{
    public const int Rounds = 14;
    public static readonly byte[] SBox = BuildSBox();
    public static readonly uint[] Te0 = new uint[256];
    public static readonly uint[] Te1 = new uint[256];
    public static readonly uint[] Te2 = new uint[256];
    public static readonly uint[] Te3 = new uint[256];

    static Aes256()
    {
        for (var i = 0; i < 256; i++)
        {
            uint s = SBox[i];
            var s2 = XTime(s);
            var s3 = s2 ^ s;
            var word = (s2 << 24) | (s << 16) | (s << 8) | s3;
            Te0[i] = word;
            Te1[i] = uint.RotateRight(word, 8);
            Te2[i] = uint.RotateRight(word, 16);
            Te3[i] = uint.RotateRight(word, 24);
        }
    }

    /// <summary>FIPS-197 Appendix C.3 key 000102...1f.</summary>
    public static byte[] TestKey { get; } = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

    private static uint XTime(uint b) => ((b << 1) ^ ((b & 0x80) != 0 ? 0x1Bu : 0u)) & 0xFF;

    private static byte[] BuildSBox()
    {
        var sbox = new byte[256];
        byte p = 1, q = 1;
        do
        {
            p = (byte)(p ^ (p << 1) ^ ((p & 0x80) != 0 ? 0x1B : 0));
            q ^= (byte)(q << 1);
            q ^= (byte)(q << 2);
            q ^= (byte)(q << 4);
            if ((q & 0x80) != 0)
            {
                q ^= 0x09;
            }

            var x = (byte)(q ^ byte.RotateLeft(q, 1) ^ byte.RotateLeft(q, 2) ^ byte.RotateLeft(q, 3) ^ byte.RotateLeft(q, 4));
            sbox[p] = (byte)(x ^ 0x63);
        }
        while (p != 1);

        sbox[0] = 0x63;
        return sbox;
    }

    /// <summary>Expands a 256-bit key into 60 big-endian round key words.</summary>
    public static uint[] ExpandKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != 32)
        {
            throw new ArgumentException("AES-256 requires a 32-byte key.", nameof(key));
        }

        var rk = new uint[4 * (Rounds + 1)];
        for (var i = 0; i < 8; i++)
        {
            rk[i] = BinaryPrimitives.ReadUInt32BigEndian(key[(4 * i)..]);
        }

        uint rcon = 0x01;
        for (var i = 8; i < rk.Length; i++)
        {
            var temp = rk[i - 1];
            if (i % 8 == 0)
            {
                temp = SubWord(uint.RotateLeft(temp, 8)) ^ (rcon << 24);
                rcon = XTime(rcon);
            }
            else if (i % 8 == 4)
            {
                temp = SubWord(temp);
            }

            rk[i] = rk[i - 8] ^ temp;
        }

        return rk;
    }

    private static uint SubWord(uint w) =>
        ((uint)SBox[w >> 24] << 24) | ((uint)SBox[(w >> 16) & 0xFF] << 16) | ((uint)SBox[(w >> 8) & 0xFF] << 8) | SBox[w & 0xFF];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EncryptBlock(uint[] rk, ReadOnlySpan<byte> input, Span<byte> output)
    {
        var s0 = BinaryPrimitives.ReadUInt32BigEndian(input) ^ rk[0];
        var s1 = BinaryPrimitives.ReadUInt32BigEndian(input[4..]) ^ rk[1];
        var s2 = BinaryPrimitives.ReadUInt32BigEndian(input[8..]) ^ rk[2];
        var s3 = BinaryPrimitives.ReadUInt32BigEndian(input[12..]) ^ rk[3];
        var te0 = Te0;
        var te1 = Te1;
        var te2 = Te2;
        var te3 = Te3;
        for (var r = 1; r < Rounds; r++)
        {
            var k = 4 * r;
            var t0 = te0[s0 >> 24] ^ te1[(s1 >> 16) & 0xFF] ^ te2[(s2 >> 8) & 0xFF] ^ te3[s3 & 0xFF] ^ rk[k];
            var t1 = te0[s1 >> 24] ^ te1[(s2 >> 16) & 0xFF] ^ te2[(s3 >> 8) & 0xFF] ^ te3[s0 & 0xFF] ^ rk[k + 1];
            var t2 = te0[s2 >> 24] ^ te1[(s3 >> 16) & 0xFF] ^ te2[(s0 >> 8) & 0xFF] ^ te3[s1 & 0xFF] ^ rk[k + 2];
            var t3 = te0[s3 >> 24] ^ te1[(s0 >> 16) & 0xFF] ^ te2[(s1 >> 8) & 0xFF] ^ te3[s2 & 0xFF] ^ rk[k + 3];
            s0 = t0;
            s1 = t1;
            s2 = t2;
            s3 = t3;
        }

        var sbox = SBox;
        var f = 4 * Rounds;
        var o0 = ((uint)sbox[s0 >> 24] << 24) ^ ((uint)sbox[(s1 >> 16) & 0xFF] << 16) ^ ((uint)sbox[(s2 >> 8) & 0xFF] << 8) ^ sbox[s3 & 0xFF] ^ rk[f];
        var o1 = ((uint)sbox[s1 >> 24] << 24) ^ ((uint)sbox[(s2 >> 16) & 0xFF] << 16) ^ ((uint)sbox[(s3 >> 8) & 0xFF] << 8) ^ sbox[s0 & 0xFF] ^ rk[f + 1];
        var o2 = ((uint)sbox[s2 >> 24] << 24) ^ ((uint)sbox[(s3 >> 16) & 0xFF] << 16) ^ ((uint)sbox[(s0 >> 8) & 0xFF] << 8) ^ sbox[s1 & 0xFF] ^ rk[f + 2];
        var o3 = ((uint)sbox[s3 >> 24] << 24) ^ ((uint)sbox[(s0 >> 16) & 0xFF] << 16) ^ ((uint)sbox[(s1 >> 8) & 0xFF] << 8) ^ sbox[s2 & 0xFF] ^ rk[f + 3];
        BinaryPrimitives.WriteUInt32BigEndian(output, o0);
        BinaryPrimitives.WriteUInt32BigEndian(output[4..], o1);
        BinaryPrimitives.WriteUInt32BigEndian(output[8..], o2);
        BinaryPrimitives.WriteUInt32BigEndian(output[12..], o3);
    }

    /// <summary>FIPS-197 C.3 known answer test for the software implementation.</summary>
    public static bool SelfTest()
    {
        var rk = ExpandKey(TestKey);
        var plain = Convert.FromHexString("00112233445566778899aabbccddeeff");
        var expected = Convert.FromHexString("8ea2b7ca516745bfeafc49904b496089");
        Span<byte> output = stackalloc byte[16];
        EncryptBlock(rk, plain, output);
        return output.SequenceEqual(expected);
    }

    /// <summary>Counter block i: 12-byte nonce followed by a 32-bit big-endian counter.</summary>
    public static void CounterBlock(ReadOnlySpan<byte> nonce, uint counter, Span<byte> block)
    {
        nonce[..12].CopyTo(block);
        BinaryPrimitives.WriteUInt32BigEndian(block[12..], counter);
    }

    /// <summary>Reference CTR keystream computed with the platform AES (independent implementation).</summary>
    public static byte[] PlatformCtrReference(byte[] key, byte[] nonce, byte[] input, int length)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key;
        var blocks = length / 16;
        var counters = new byte[blocks * 16];
        for (var b = 0; b < blocks; b++)
        {
            CounterBlock(nonce, (uint)b, counters.AsSpan(b * 16, 16));
        }

        var keystream = aes.EncryptEcb(counters, PaddingMode.None);
        var output = new byte[length];
        for (var i = 0; i < length; i++)
        {
            output[i] = (byte)(input[i] ^ keystream[i]);
        }

        return output;
    }
}

/// <summary>Portable AES-256-CTR (T-tables, pure managed code). Same code on every architecture.</summary>
internal sealed class AesSoftwareKernel : ComputeKernel
{
    public const int BufferSize = 128 * 1024;
    private readonly uint[] _roundKeys;
    private readonly byte[] _nonce;
    private readonly byte[] _input;
    private readonly byte[] _output;

    public AesSoftwareKernel()
    {
        if (!Aes256.SelfTest())
        {
            throw new InvalidOperationException("AES-256 software implementation failed the FIPS-197 known answer test.");
        }

        var random = new DeterministicRandom(0xAE5_256);
        var key = new byte[32];
        random.Fill(key);
        _nonce = new byte[12];
        random.Fill(_nonce);
        _input = new byte[BufferSize];
        random.Fill(_input);
        _output = new byte[BufferSize];
        _roundKeys = Aes256.ExpandKey(key);
        Key = key;
    }

    public byte[] Key { get; }

    public override double WorkPerRepetition => BufferSize;

    protected override ulong RunOnce()
    {
        Span<byte> counter = stackalloc byte[16];
        Span<byte> keystream = stackalloc byte[16];
        var input = _input.AsSpan();
        var output = _output.AsSpan();
        for (var block = 0; block < BufferSize / 16; block++)
        {
            Aes256.CounterBlock(_nonce, (uint)block, counter);
            Aes256.EncryptBlock(_roundKeys, counter, keystream);
            var offset = block * 16;
            var inBlock = input.Slice(offset, 16);
            var outBlock = output.Slice(offset, 16);
            for (var i = 0; i < 16; i++)
            {
                outBlock[i] = (byte)(inBlock[i] ^ keystream[i]);
            }
        }

        return Fnv.Hash(output[..64]) ^ BinaryPrimitives.ReadUInt64LittleEndian(output[^8..]);
    }

    public override KernelValidation ValidateOutput()
    {
        var reference = Aes256.PlatformCtrReference(Key, _nonce, _input, 4096);
        return _output.AsSpan(0, 4096).SequenceEqual(reference)
            ? KernelValidation.Passed
            : KernelValidation.Failed("AES-CTR output differs from the platform AES implementation.");
    }
}

/// <summary>Hardware AES-256-CTR using AES-NI (x86) or ARMv8 Cryptography Extensions, 4 blocks in flight.</summary>
internal sealed class AesHardwareKernel : ComputeKernel
{
    private readonly Vector128<byte>[] _keys;
    private readonly byte[] _nonce;
    private readonly byte[] _input;
    private readonly byte[] _output;
    private readonly byte[] _key;

    public AesHardwareKernel()
    {
        if (!IsSupported)
        {
            throw new PlatformNotSupportedException("Hardware AES instructions are not available.");
        }

        var random = new DeterministicRandom(0xAE5_256);
        _key = new byte[32];
        random.Fill(_key);
        _nonce = new byte[12];
        random.Fill(_nonce);
        _input = new byte[AesSoftwareKernel.BufferSize];
        random.Fill(_input);
        _output = new byte[AesSoftwareKernel.BufferSize];
        var words = Aes256.ExpandKey(_key);
        _keys = new Vector128<byte>[Aes256.Rounds + 1];
        Span<byte> bytes = stackalloc byte[16];
        for (var r = 0; r <= Aes256.Rounds; r++)
        {
            for (var w = 0; w < 4; w++)
            {
                BinaryPrimitives.WriteUInt32BigEndian(bytes[(4 * w)..], words[(4 * r) + w]);
            }

            _keys[r] = Vector128.Create((ReadOnlySpan<byte>)bytes);
        }
    }

    public static bool IsSupported => X86Aes.IsSupported || ArmAes.IsSupported;

    public static string VariantName => X86Aes.IsSupported ? "AES-NI" : ArmAes.IsSupported ? "ARMv8 AES" : "n/a";

    public override double WorkPerRepetition => AesSoftwareKernel.BufferSize;

    protected override ulong RunOnce()
    {
        var input = _input.AsSpan();
        var output = _output.AsSpan();
        Span<byte> counterBytes = stackalloc byte[64];
        for (var block = 0; block < AesSoftwareKernel.BufferSize / 16; block += 4)
        {
            for (var j = 0; j < 4; j++)
            {
                Aes256.CounterBlock(_nonce, (uint)(block + j), counterBytes.Slice(16 * j, 16));
            }

            var c0 = Vector128.Create((ReadOnlySpan<byte>)counterBytes[..16]);
            var c1 = Vector128.Create((ReadOnlySpan<byte>)counterBytes.Slice(16, 16));
            var c2 = Vector128.Create((ReadOnlySpan<byte>)counterBytes.Slice(32, 16));
            var c3 = Vector128.Create((ReadOnlySpan<byte>)counterBytes.Slice(48, 16));
            Encrypt4(ref c0, ref c1, ref c2, ref c3);
            var offset = block * 16;
            (Vector128.Create((ReadOnlySpan<byte>)input.Slice(offset, 16)) ^ c0).CopyTo(output.Slice(offset, 16));
            (Vector128.Create((ReadOnlySpan<byte>)input.Slice(offset + 16, 16)) ^ c1).CopyTo(output.Slice(offset + 16, 16));
            (Vector128.Create((ReadOnlySpan<byte>)input.Slice(offset + 32, 16)) ^ c2).CopyTo(output.Slice(offset + 32, 16));
            (Vector128.Create((ReadOnlySpan<byte>)input.Slice(offset + 48, 16)) ^ c3).CopyTo(output.Slice(offset + 48, 16));
        }

        return Fnv.Hash(output[..64]) ^ BinaryPrimitives.ReadUInt64LittleEndian(output[^8..]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Encrypt4(ref Vector128<byte> b0, ref Vector128<byte> b1, ref Vector128<byte> b2, ref Vector128<byte> b3)
    {
        var keys = _keys;
        if (X86Aes.IsSupported)
        {
            b0 ^= keys[0];
            b1 ^= keys[0];
            b2 ^= keys[0];
            b3 ^= keys[0];
            for (var r = 1; r < Aes256.Rounds; r++)
            {
                var k = keys[r];
                b0 = X86Aes.Encrypt(b0, k);
                b1 = X86Aes.Encrypt(b1, k);
                b2 = X86Aes.Encrypt(b2, k);
                b3 = X86Aes.Encrypt(b3, k);
            }

            var last = keys[Aes256.Rounds];
            b0 = X86Aes.EncryptLast(b0, last);
            b1 = X86Aes.EncryptLast(b1, last);
            b2 = X86Aes.EncryptLast(b2, last);
            b3 = X86Aes.EncryptLast(b3, last);
        }
        else if (ArmAes.IsSupported)
        {
            for (var r = 0; r < Aes256.Rounds - 1; r++)
            {
                var k = keys[r];
                b0 = ArmAes.MixColumns(ArmAes.Encrypt(b0, k));
                b1 = ArmAes.MixColumns(ArmAes.Encrypt(b1, k));
                b2 = ArmAes.MixColumns(ArmAes.Encrypt(b2, k));
                b3 = ArmAes.MixColumns(ArmAes.Encrypt(b3, k));
            }

            var penultimate = keys[Aes256.Rounds - 1];
            var final = keys[Aes256.Rounds];
            b0 = ArmAes.Encrypt(b0, penultimate) ^ final;
            b1 = ArmAes.Encrypt(b1, penultimate) ^ final;
            b2 = ArmAes.Encrypt(b2, penultimate) ^ final;
            b3 = ArmAes.Encrypt(b3, penultimate) ^ final;
        }
        else
        {
            throw new PlatformNotSupportedException();
        }
    }

    public override KernelValidation ValidateOutput()
    {
        var reference = Aes256.PlatformCtrReference(_key, _nonce, _input, 4096);
        return _output.AsSpan(0, 4096).SequenceEqual(reference)
            ? KernelValidation.Passed
            : KernelValidation.Failed("Hardware AES-CTR output differs from the platform AES implementation.");
    }
}
