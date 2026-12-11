using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Cpu.Kernels;

/// <summary>Known answers of integer-exact kernels (checksums identical on every platform by construction).</summary>
internal static class KnownAnswers
{
    // Integer arithmetic is exact on every platform: a mismatch is a real computation error.
    public static ulong? Integer => 0xCC8ED865CA53E39AUL;
    public static ulong? Compression => 0x8EB8555973DD6753UL;
    public static ulong? Sort => 0xA34264D24A4E854BUL;
    public static ulong? Image => 0xAD79A3C08A17AAEFUL;
    public static ulong? NQueens => 0xA0BDEEB98394F4E4UL;

    /// <summary>
    /// Reference image hash of the ray tracer (IEEE-754 single precision without FP contraction). A mismatch is
    /// reported as unverified, not failed, because AOT compilers may legally contract multiply-add operations.
    /// </summary>
    public static ulong? RayTracer => 0xFE7F300CC91601F0UL;
}

internal static class WordHash
{
    /// <summary>Fast 64-bit hash over 8-byte words (tail bytes folded in).</summary>
    public static ulong Hash(ReadOnlySpan<byte> data)
    {
        var words = MemoryMarshal.Cast<byte, ulong>(data);
        var hash = 0x9E3779B97F4A7C15UL ^ (ulong)data.Length;
        foreach (var word in words)
        {
            hash = unchecked((hash ^ word) * 0xFF51AFD7ED558CCDUL);
            hash ^= hash >> 29;
        }

        for (var i = words.Length * 8; i < data.Length; i++)
        {
            hash = unchecked((hash ^ data[i]) * 0xC4CEB9FE1A85EC53UL);
        }

        return hash;
    }
}

/// <summary>LZ77 block codec (LZ4-style token format) used by the compression workload.</summary>
internal static class LzCodec
{
    private const int MinMatch = 4;
    private const int HashLog = 16;
    private const int MaxOffset = 65535;
    private const int LastLiterals = 5;

    public static int MaxCompressedSize(int length) => length + (length / 255) + 16;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static int Compress(ReadOnlySpan<byte> src, Span<byte> dst, Span<int> table)
    {
        table.Clear();
        int ip = 0, anchor = 0, op = 0;
        var limit = src.Length - 12;
        while (ip < limit)
        {
            var sequence = BinaryPrimitives.ReadUInt32LittleEndian(src[ip..]);
            var h = (int)((sequence * 2654435761u) >> (32 - HashLog));
            var candidate = table[h] - 1;
            table[h] = ip + 1;
            if (candidate >= 0 && ip - candidate <= MaxOffset && BinaryPrimitives.ReadUInt32LittleEndian(src[candidate..]) == sequence)
            {
                var matchLength = MinMatch;
                var maxLength = src.Length - LastLiterals - ip;
                while (matchLength < maxLength && src[candidate + matchLength] == src[ip + matchLength])
                {
                    matchLength++;
                }

                op = EmitSequence(dst, op, src[anchor..ip], ip - candidate, matchLength);
                ip += matchLength;
                anchor = ip;
            }
            else
            {
                ip++;
            }
        }

        return EmitLastLiterals(dst, op, src[anchor..]);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static int Decompress(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        int ip = 0, op = 0;
        while (ip < src.Length)
        {
            int token = src[ip++];
            var literalLength = token >> 4;
            if (literalLength == 15)
            {
                int b;
                do
                {
                    b = src[ip++];
                    literalLength += b;
                }
                while (b == 255);
            }

            src.Slice(ip, literalLength).CopyTo(dst[op..]);
            ip += literalLength;
            op += literalLength;
            if (ip >= src.Length)
            {
                break;
            }

            var offset = src[ip] | (src[ip + 1] << 8);
            ip += 2;
            var matchLength = token & 15;
            if (matchLength == 15)
            {
                int b;
                do
                {
                    b = src[ip++];
                    matchLength += b;
                }
                while (b == 255);
            }

            matchLength += MinMatch;
            var from = op - offset;
            if (offset >= matchLength)
            {
                dst.Slice(from, matchLength).CopyTo(dst[op..]);
            }
            else
            {
                for (var k = 0; k < matchLength; k++)
                {
                    dst[op + k] = dst[from + k];
                }
            }

            op += matchLength;
        }

        return op;
    }

    private static int EmitSequence(Span<byte> dst, int op, ReadOnlySpan<byte> literals, int offset, int matchLength)
    {
        var lengthCode = matchLength - MinMatch;
        var token = op++;
        dst[token] = (byte)((Math.Min(literals.Length, 15) << 4) | Math.Min(lengthCode, 15));
        op = WriteLength(dst, op, literals.Length);
        literals.CopyTo(dst[op..]);
        op += literals.Length;
        dst[op++] = (byte)offset;
        dst[op++] = (byte)(offset >> 8);
        if (lengthCode >= 15)
        {
            op = WriteExtra(dst, op, lengthCode - 15);
        }

        return op;
    }

    private static int EmitLastLiterals(Span<byte> dst, int op, ReadOnlySpan<byte> literals)
    {
        dst[op++] = (byte)(Math.Min(literals.Length, 15) << 4);
        op = WriteLength(dst, op, literals.Length);
        literals.CopyTo(dst[op..]);
        return op + literals.Length;
    }

    private static int WriteLength(Span<byte> dst, int op, int length) => length >= 15 ? WriteExtra(dst, op, length - 15) : op;

    private static int WriteExtra(Span<byte> dst, int op, int remaining)
    {
        while (remaining >= 255)
        {
            dst[op++] = 255;
            remaining -= 255;
        }

        dst[op++] = (byte)remaining;
        return op;
    }

    /// <summary>Deterministic text-like corpus (words with a skewed frequency distribution, numbers, punctuation).</summary>
    public static byte[] BuildCorpus(int length, ulong seed)
    {
        var random = new DeterministicRandom(seed);
        string[] syllables = ["ka", "lo", "mer", "tan", "zi", "por", "ne", "qua", "dri", "vel", "sun", "tor", "ax", "bel", "chi", "dom", "fen", "gar"];
        var vocabulary = new string[512];
        for (var i = 0; i < vocabulary.Length; i++)
        {
            var count = 1 + random.NextInt(4);
            var sb = new StringBuilder();
            for (var s = 0; s < count; s++)
            {
                sb.Append(syllables[random.NextInt(syllables.Length)]);
            }

            vocabulary[i] = sb.ToString();
        }

        var output = new byte[length];
        var position = 0;
        var wordsInSentence = 0;
        while (position < length)
        {
            var r = random.NextDouble();
            var word = vocabulary[(int)(r * r * r * vocabulary.Length)];
            if (random.NextInt(40) == 0)
            {
                word = random.NextInt(100_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            foreach (var ch in word)
            {
                if (position >= length)
                {
                    break;
                }

                output[position++] = (byte)(wordsInSentence == 0 ? char.ToUpperInvariant(ch) : ch);
                wordsInSentence = Math.Max(wordsInSentence, 1);
            }

            if (position >= length)
            {
                break;
            }

            if (++wordsInSentence > 6 + random.NextInt(10))
            {
                output[position++] = (byte)(random.NextInt(8) == 0 ? '\n' : '.');
                wordsInSentence = 0;
            }
            else
            {
                output[position++] = (byte)(random.NextInt(12) == 0 ? ',' : ' ');
            }
        }

        return output;
    }
}

/// <summary>Compress + decompress round trip of a 1 MiB text-like corpus with the LZ77 codec.</summary>
internal sealed class CompressionKernel : ComputeKernel
{
    public const int CorpusSize = 1 << 20;
    private readonly byte[] _input;
    private readonly byte[] _compressed;
    private readonly byte[] _restored;
    private readonly int[] _table = new int[1 << 16];
    private int _lastCompressedSize;

    public CompressionKernel()
    {
        _input = LzCodec.BuildCorpus(CorpusSize, 0xC0A9);
        _compressed = new byte[LzCodec.MaxCompressedSize(CorpusSize)];
        _restored = new byte[CorpusSize];
        KnownAnswer = KnownAnswers.Compression;
    }

    public override double WorkPerRepetition => CorpusSize;

    public double CompressionRatio => _lastCompressedSize > 0 ? (double)CorpusSize / _lastCompressedSize : 0;

    protected override ulong RunOnce()
    {
        var size = LzCodec.Compress(_input, _compressed, _table);
        var restored = LzCodec.Decompress(_compressed.AsSpan(0, size), _restored);
        _lastCompressedSize = size;
        return Mix(Mix((ulong)size, (ulong)restored), WordHash.Hash(_compressed.AsSpan(0, Math.Min(size, 4096))));
    }

    public override KernelValidation ValidateOutput() =>
        _restored.AsSpan().SequenceEqual(_input)
            ? KernelValidation.Passed
            : KernelValidation.Failed("Decompressed data differs from the original corpus.");
}

/// <summary>Introsort (median-of-3 quicksort, insertion sort, heapsort fallback) of 256K 64-bit keys.</summary>
internal sealed class SortKernel : ComputeKernel
{
    public const int Keys = 256 * 1024;
    private readonly ulong[] _input = new ulong[Keys];
    private readonly ulong[] _work = new ulong[Keys];
    private readonly ulong _inputSum;
    private readonly ulong _inputXor;

    public SortKernel()
    {
        var random = new DeterministicRandom(0x5027);
        for (var i = 0; i < Keys; i++)
        {
            _input[i] = random.NextUInt64();
            _inputSum = unchecked(_inputSum + _input[i]);
            _inputXor ^= _input[i];
        }

        KnownAnswer = KnownAnswers.Sort;
    }

    public override double WorkPerRepetition => Keys;

    protected override ulong RunOnce()
    {
        _input.AsSpan().CopyTo(_work);
        IntroSort(_work, 2 * (int)Math.Log2(Keys));
        return Mix(Mix(Mix(_work[0], _work[Keys / 3]), _work[Keys / 2]), _work[Keys - 1]);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void IntroSort(Span<ulong> a, int depthLimit)
    {
        while (a.Length > 16)
        {
            if (depthLimit == 0)
            {
                HeapSort(a);
                return;
            }

            depthLimit--;
            var p = Partition(a);
            var left = a[..(p + 1)];
            var right = a[(p + 1)..];
            if (left.Length < right.Length)
            {
                IntroSort(left, depthLimit);
                a = right;
            }
            else
            {
                IntroSort(right, depthLimit);
                a = left;
            }
        }

        for (var i = 1; i < a.Length; i++)
        {
            var key = a[i];
            var j = i - 1;
            while (j >= 0 && a[j] > key)
            {
                a[j + 1] = a[j];
                j--;
            }

            a[j + 1] = key;
        }
    }

    private static int Partition(Span<ulong> a)
    {
        var mid = a.Length / 2;
        var hi = a.Length - 1;
        if (a[mid] < a[0])
        {
            (a[0], a[mid]) = (a[mid], a[0]);
        }

        if (a[hi] < a[0])
        {
            (a[0], a[hi]) = (a[hi], a[0]);
        }

        if (a[hi] < a[mid])
        {
            (a[mid], a[hi]) = (a[hi], a[mid]);
        }

        var pivot = a[mid];
        var i = -1;
        var j = a.Length;
        while (true)
        {
            do
            {
                i++;
            }
            while (a[i] < pivot);

            do
            {
                j--;
            }
            while (a[j] > pivot);

            if (i >= j)
            {
                return j;
            }

            (a[i], a[j]) = (a[j], a[i]);
        }
    }

    private static void HeapSort(Span<ulong> a)
    {
        for (var i = (a.Length / 2) - 1; i >= 0; i--)
        {
            SiftDown(a, i, a.Length);
        }

        for (var end = a.Length - 1; end > 0; end--)
        {
            (a[0], a[end]) = (a[end], a[0]);
            SiftDown(a, 0, end);
        }
    }

    private static void SiftDown(Span<ulong> a, int root, int length)
    {
        while (true)
        {
            var child = (2 * root) + 1;
            if (child >= length)
            {
                return;
            }

            if (child + 1 < length && a[child + 1] > a[child])
            {
                child++;
            }

            if (a[root] >= a[child])
            {
                return;
            }

            (a[root], a[child]) = (a[child], a[root]);
            root = child;
        }
    }

    public override KernelValidation ValidateOutput()
    {
        ulong sum = 0, xor = 0;
        for (var i = 0; i < Keys; i++)
        {
            if (i > 0 && _work[i - 1] > _work[i])
            {
                return KernelValidation.Failed($"Output is not sorted at index {i}.");
            }

            sum = unchecked(sum + _work[i]);
            xor ^= _work[i];
        }

        return sum == _inputSum && xor == _inputXor
            ? KernelValidation.Passed
            : KernelValidation.Failed("Sorted output is not a permutation of the input.");
    }
}

/// <summary>Image pipeline on a 1024×512 RGBA image: separable 5-tap Gaussian blur (fixed point) + Sobel edges.</summary>
internal sealed class ImageKernel : ComputeKernel
{
    public const int Width = 1024;
    public const int Height = 512;
    private readonly byte[] _source = new byte[Width * Height * 4];
    private readonly ushort[] _horizontal = new ushort[Width * Height * 4];
    private readonly byte[] _blurred = new byte[Width * Height * 4];
    private readonly byte[] _luma = new byte[Width * Height];
    private readonly byte[] _edges = new byte[Width * Height];

    public ImageKernel()
    {
        var random = new DeterministicRandom(0x1AA6E);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var i = ((y * Width) + x) * 4;
                var noise = random.NextInt(48);
                _source[i] = (byte)Math.Min(255, ((x * 255) / Width) + noise);
                _source[i + 1] = (byte)Math.Min(255, ((y * 255) / Height) + noise);
                _source[i + 2] = (byte)((((x / 32) + (y / 32)) & 1) * 200 + (noise / 2));
                _source[i + 3] = 255;
            }
        }

        KnownAnswer = KnownAnswers.Image;
    }

    public override double WorkPerRepetition => (double)Width * Height;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected override ulong RunOnce()
    {
        const int stride = Width * 4;
        var src = _source;
        var h = _horizontal;
        for (var y = 0; y < Height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < stride; x++)
            {
                var x0 = Math.Max(x - 8, x & 3);
                var x1 = Math.Max(x - 4, x & 3);
                var x3 = Math.Min(x + 4, stride - 4 + (x & 3));
                var x4 = Math.Min(x + 8, stride - 4 + (x & 3));
                h[row + x] = (ushort)(src[row + x0] + (4 * src[row + x1]) + (6 * src[row + x]) + (4 * src[row + x3]) + src[row + x4]);
            }
        }

        var b = _blurred;
        for (var y = 0; y < Height; y++)
        {
            var r0 = Math.Max(y - 2, 0) * stride;
            var r1 = Math.Max(y - 1, 0) * stride;
            var r2 = y * stride;
            var r3 = Math.Min(y + 1, Height - 1) * stride;
            var r4 = Math.Min(y + 2, Height - 1) * stride;
            for (var x = 0; x < stride; x++)
            {
                b[r2 + x] = (byte)((h[r0 + x] + (4 * h[r1 + x]) + (6 * h[r2 + x]) + (4 * h[r3 + x]) + h[r4 + x] + 128) >> 8);
            }
        }

        var luma = _luma;
        for (var p = 0; p < Width * Height; p++)
        {
            luma[p] = (byte)(((b[4 * p] * 77) + (b[(4 * p) + 1] * 150) + (b[(4 * p) + 2] * 29)) >> 8);
        }

        var edges = _edges;
        for (var y = 1; y < Height - 1; y++)
        {
            for (var x = 1; x < Width - 1; x++)
            {
                var c = (y * Width) + x;
                var gx = luma[c - Width + 1] + (2 * luma[c + 1]) + luma[c + Width + 1] - luma[c - Width - 1] - (2 * luma[c - 1]) - luma[c + Width - 1];
                var gy = luma[c + Width - 1] + (2 * luma[c + Width]) + luma[c + Width + 1] - luma[c - Width - 1] - (2 * luma[c - Width]) - luma[c - Width + 1];
                edges[c] = (byte)Math.Min(255, (Math.Abs(gx) + Math.Abs(gy)) >> 2);
            }
        }

        return Mix(WordHash.Hash(edges), WordHash.Hash(b));
    }
}

/// <summary>N-Queens (N = 11) bitboard backtracking split into ~90 subproblems; multi-threaded runs use the TPL scheduler.</summary>
internal sealed class NQueensKernel : ComputeKernel
{
    public const int N = 11;
    public const int ExpectedSolutions = 2680;
    private readonly (uint Cols, uint Ld, uint Rd)[] _subproblems;
    private readonly long _prefixNodes;
    private readonly int _threads;
    private readonly ParallelOptions _options;
    private long _lastSolutions;
    private long _lastNodes;

    public NQueensKernel(int threads)
    {
        _threads = threads;
        _options = new ParallelOptions { MaxDegreeOfParallelism = threads };
        if (threads > 1)
        {
            ThreadPool.GetMinThreads(out var worker, out var io);
            if (worker < threads)
            {
                ThreadPool.SetMinThreads(threads, io);
            }
        }

        const uint all = (1u << N) - 1;
        var list = new List<(uint, uint, uint)>();
        long prefix = 0;
        for (var c0 = 0; c0 < N; c0++)
        {
            var b0 = 1u << c0;
            prefix++;
            uint cols = b0, ld = b0 << 1, rd = b0 >> 1;
            var avail = ~(cols | ld | rd) & all;
            while (avail != 0)
            {
                var b1 = avail & (0u - avail);
                avail ^= b1;
                prefix++;
                list.Add((cols | b1, ((ld | b1) << 1) & all, (rd | b1) >> 1));
            }
        }

        _subproblems = [.. list];
        _prefixNodes = prefix;
        KnownAnswer = KnownAnswers.NQueens;
        WorkPerRepetitionValue = CountNodes();
    }

    private double WorkPerRepetitionValue { get; }

    public override double WorkPerRepetition => WorkPerRepetitionValue;

    private double CountNodes()
    {
        long nodes = _prefixNodes;
        foreach (var (cols, ld, rd) in _subproblems)
        {
            Count(cols, ld, rd, ref nodes);
        }

        return nodes;
    }

    protected override ulong RunOnce()
    {
        long solutions = 0;
        long nodes = _prefixNodes;
        if (_threads == 1)
        {
            foreach (var (cols, ld, rd) in _subproblems)
            {
                solutions += Count(cols, ld, rd, ref nodes);
            }
        }
        else
        {
            Parallel.For(0, _subproblems.Length, _options, i =>
            {
                long localNodes = 0;
                var (cols, ld, rd) = _subproblems[i];
                var found = Count(cols, ld, rd, ref localNodes);
                Interlocked.Add(ref solutions, found);
                Interlocked.Add(ref nodes, localNodes);
            });
        }

        _lastSolutions = solutions;
        _lastNodes = nodes;
        return Mix((ulong)solutions, (ulong)nodes);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long Count(uint cols, uint ld, uint rd, ref long nodes)
    {
        const uint all = (1u << N) - 1;
        if (cols == all)
        {
            return 1;
        }

        long count = 0;
        var avail = ~(cols | ld | rd) & all;
        while (avail != 0)
        {
            var bit = avail & (0u - avail);
            avail ^= bit;
            nodes++;
            count += Count(cols | bit, ((ld | bit) << 1) & all, (rd | bit) >> 1, ref nodes);
        }

        return count;
    }

    public override KernelValidation ValidateOutput() =>
        _lastSolutions == ExpectedSolutions && _lastNodes == (long)WorkPerRepetitionValue
            ? KernelValidation.Passed
            : KernelValidation.Failed($"N-Queens({N}) found {_lastSolutions} solutions (expected {ExpectedSolutions}).");
}
