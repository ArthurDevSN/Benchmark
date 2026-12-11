using System.Numerics;
using System.Runtime.CompilerServices;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Memory.Kernels;

/// <summary>
/// Data pattern shared by the bandwidth kernels: word <c>i</c> holds <c>i·K + add</c> (wrapping). Its sum has a
/// closed form, so loaded data can be verified without re-reading memory through the same code path.
/// </summary>
public static unsafe class WordPattern
{
    public const ulong K = 0x9E3779B97F4A7C15UL;

    /// <summary>Bytes processed by one unrolled loop step (8 vectors); buffer sizes are rounded to it.</summary>
    public static int BlockBytes => Vector<byte>.Count * 8;

    /// <summary>Σ (i·K + add) for i in [0, words), modulo 2^64.</summary>
    public static ulong ExpectedSum(long words, ulong add = 0)
    {
        var n = (UInt128)(ulong)words;
        var triangle = (ulong)(n * (n - 1) / 2);
        return unchecked((triangle * K) + ((ulong)words * add));
    }

    /// <summary>Sums <paramref name="passes"/> passes over the buffer with eight independent vector accumulators.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ulong ReadPasses(ulong* p, long words, long passes)
    {
        var v = (Vector<ulong>*)p;
        var vectors = words / Vector<ulong>.Count;
        Vector<ulong> a0 = default, a1 = default, a2 = default, a3 = default, a4 = default, a5 = default, a6 = default, a7 = default;
        for (long pass = 0; pass < passes; pass++)
        {
            for (long i = 0; i < vectors; i += 8)
            {
                a0 += v[i];
                a1 += v[i + 1];
                a2 += v[i + 2];
                a3 += v[i + 3];
                a4 += v[i + 4];
                a5 += v[i + 5];
                a6 += v[i + 6];
                a7 += v[i + 7];
            }
        }

        return Vector.Sum(((a0 + a1) + (a2 + a3)) + ((a4 + a5) + (a6 + a7)));
    }

    /// <summary>Writes the pattern with <paramref name="add"/> using eight vector stores per loop step.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void WritePass(ulong* p, long words, ulong add)
    {
        var lanes = Vector<ulong>.Count;
        Span<ulong> init = stackalloc ulong[lanes];
        for (var l = 0; l < lanes; l++)
        {
            init[l] = unchecked(((ulong)l * K) + add);
        }

        var stride = unchecked((ulong)lanes * K);
        var v0 = new Vector<ulong>(init);
        var v1 = v0 + new Vector<ulong>(unchecked(stride * 1));
        var v2 = v0 + new Vector<ulong>(unchecked(stride * 2));
        var v3 = v0 + new Vector<ulong>(unchecked(stride * 3));
        var v4 = v0 + new Vector<ulong>(unchecked(stride * 4));
        var v5 = v0 + new Vector<ulong>(unchecked(stride * 5));
        var v6 = v0 + new Vector<ulong>(unchecked(stride * 6));
        var v7 = v0 + new Vector<ulong>(unchecked(stride * 7));
        var step = new Vector<ulong>(unchecked(stride * 8));

        var v = (Vector<ulong>*)p;
        var vectors = words / lanes;
        for (long i = 0; i < vectors; i += 8)
        {
            v[i] = v0;
            v[i + 1] = v1;
            v[i + 2] = v2;
            v[i + 3] = v3;
            v[i + 4] = v4;
            v[i + 5] = v5;
            v[i + 6] = v6;
            v[i + 7] = v7;
            v0 += step;
            v1 += step;
            v2 += step;
            v3 += step;
            v4 += step;
            v5 += step;
            v6 += step;
            v7 += step;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void CopyPass(ulong* source, ulong* destination, long words)
    {
        var s = (Vector<ulong>*)source;
        var d = (Vector<ulong>*)destination;
        var vectors = words / Vector<ulong>.Count;
        for (long i = 0; i < vectors; i += 8)
        {
            var x0 = s[i];
            var x1 = s[i + 1];
            var x2 = s[i + 2];
            var x3 = s[i + 3];
            var x4 = s[i + 4];
            var x5 = s[i + 5];
            var x6 = s[i + 6];
            var x7 = s[i + 7];
            d[i] = x0;
            d[i + 1] = x1;
            d[i + 2] = x2;
            d[i + 3] = x3;
            d[i + 4] = x4;
            d[i + 5] = x5;
            d[i + 6] = x6;
            d[i + 7] = x7;
        }
    }

    /// <summary>Plain scalar sum used by validations (a different code path than <see cref="ReadPasses"/>).</summary>
    public static ulong ScalarSum(ulong* p, long words)
    {
        ulong sum = 0;
        for (long i = 0; i < words; i++)
        {
            sum = unchecked(sum + p[i]);
        }

        return sum;
    }

    /// <summary>Rounds a byte count down to whole unrolled blocks (at least one block).</summary>
    public static long AlignBytes(long bytes) => Math.Max(BlockBytes, bytes / BlockBytes * BlockBytes);
}

/// <summary>Sequential read bandwidth: vector loads with eight accumulators. Each repetition reads the whole buffer once.</summary>
public sealed unsafe class MemoryReadKernel : ComputeKernel
{
    private readonly NativeBuffer _buffer;
    private readonly long _words;

    public MemoryReadKernel(long bytes)
    {
        bytes = WordPattern.AlignBytes(bytes);
        _buffer = new NativeBuffer(bytes);
        _words = bytes / sizeof(ulong);
        WordPattern.WritePass((ulong*)_buffer.Pointer, _words, 0);
        KnownAnswer = WordPattern.ExpectedSum(_words);
        WorkPerRepetition = bytes;
    }

    public override double WorkPerRepetition { get; }

    protected override ulong RunOnce() => WordPattern.ReadPasses((ulong*)_buffer.Pointer, _words, 1);

    protected override void Dispose(bool disposing) => _buffer.Dispose();
}

/// <summary>
/// Sequential write bandwidth with regular (cacheable) vector stores. On x86 each written line is first read for
/// ownership, so the figure is the bandwidth applications observe, not the peak of non-temporal streaming stores.
/// Every repetition writes a different pattern generation; the final content is verified untimed.
/// </summary>
public sealed unsafe class MemoryWriteKernel : ComputeKernel
{
    private readonly NativeBuffer _buffer;
    private readonly long _words;
    private ulong _generation;

    public MemoryWriteKernel(long bytes)
    {
        bytes = WordPattern.AlignBytes(bytes);
        _buffer = new NativeBuffer(bytes);
        _words = bytes / sizeof(ulong);
        WordPattern.WritePass((ulong*)_buffer.Pointer, _words, 0);
        WorkPerRepetition = bytes;
    }

    public override double WorkPerRepetition { get; }

    protected override ulong RunOnce()
    {
        _generation++;
        WordPattern.WritePass((ulong*)_buffer.Pointer, _words, _generation);
        return (ulong)_words;
    }

    public override KernelValidation ValidateOutput()
    {
        var expected = WordPattern.ExpectedSum(_words, _generation);
        var actual = WordPattern.ScalarSum((ulong*)_buffer.Pointer, _words);
        return actual == expected
            ? KernelValidation.Passed
            : KernelValidation.Failed($"Written data does not match the pattern (sum 0x{actual:X16}, expected 0x{expected:X16}).");
    }

    protected override void Dispose(bool disposing) => _buffer.Dispose();
}

/// <summary>
/// Copy throughput: bytes copied per second (each byte is read once and written once, so the memory traffic is at
/// least twice the reported figure).
/// </summary>
public sealed unsafe class MemoryCopyKernel : ComputeKernel
{
    private readonly NativeBuffer _source;
    private readonly NativeBuffer _destination;
    private readonly long _words;

    /// <param name="bytesPerBuffer">Size of the source (and of the destination).</param>
    public MemoryCopyKernel(long bytesPerBuffer)
    {
        bytesPerBuffer = WordPattern.AlignBytes(bytesPerBuffer);
        _source = new NativeBuffer(bytesPerBuffer);
        _destination = new NativeBuffer(bytesPerBuffer);
        _words = bytesPerBuffer / sizeof(ulong);
        WordPattern.WritePass((ulong*)_source.Pointer, _words, 0);
        WordPattern.WritePass((ulong*)_destination.Pointer, _words, 1);
        WorkPerRepetition = bytesPerBuffer;
    }

    public override double WorkPerRepetition { get; }

    protected override ulong RunOnce()
    {
        WordPattern.CopyPass((ulong*)_source.Pointer, (ulong*)_destination.Pointer, _words);
        return (ulong)_words;
    }

    public override KernelValidation ValidateOutput()
    {
        const int Chunk = 1 << 30;
        var bytes = _words * sizeof(ulong);
        for (long offset = 0; offset < bytes; offset += Chunk)
        {
            var length = (int)Math.Min(Chunk, bytes - offset);
            var source = new ReadOnlySpan<byte>(_source.Pointer + offset, length);
            var destination = new ReadOnlySpan<byte>(_destination.Pointer + offset, length);
            if (!source.SequenceEqual(destination))
            {
                return KernelValidation.Failed($"Copied data differs from the source near offset {offset + source.CommonPrefixLength(destination)}.");
            }
        }

        return KernelValidation.Passed;
    }

    protected override void Dispose(bool disposing)
    {
        _source.Dispose();
        _destination.Dispose();
    }
}
