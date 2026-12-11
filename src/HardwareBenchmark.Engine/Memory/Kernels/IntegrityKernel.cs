using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Memory.Kernels;

public enum IntegrityPattern
{
    /// <summary>Unique value per word (index × odd constant): detects address / aliasing faults.</summary>
    Address,
    AddressInverted,

    /// <summary>Alternating 1010… / 0101… words: adjacent bit coupling.</summary>
    Checkerboard,
    CheckerboardInverted,

    /// <summary>A single set bit that moves with the word index.</summary>
    WalkingOnes,

    /// <summary>A single cleared bit that moves with the word index.</summary>
    WalkingZeros,

    /// <summary>Bit-scrambled index: dense, pseudo-random data.</summary>
    Scrambled,
}

/// <summary>
/// Writes test patterns to memory allocated by the application and reads them back, counting every corrupted
/// 64-bit word. It only covers the physical pages that back this process's buffer: it does not replace an
/// offline tester such as MemTest86, which checks all installed memory outside the operating system.
/// </summary>
public sealed unsafe class MemoryIntegrityKernel : IComputeKernel
{
    /// <summary>Granularity of the progress callback of <see cref="RunPattern"/>.</summary>
    public const long ProgressChunkBytes = 64L << 20;

    private static readonly IntegrityPattern[] AllPatterns = Enum.GetValues<IntegrityPattern>();

    private readonly NativeBuffer _buffer;
    private readonly long _words;
    private long _totalErrors;
    private long _firstErrorWord = -1;
    private IntegrityPattern _firstErrorPattern;

    public MemoryIntegrityKernel(long bytes, CancellationToken cancellationToken = default)
    {
        bytes = WordPattern.AlignBytes(bytes);
        _buffer = new NativeBuffer(bytes);
        _buffer.Touch(cancellationToken);
        _words = bytes / sizeof(ulong);
        WorkPerRepetition = 2.0 * bytes * AllPatterns.Length;
    }

    /// <summary>Bytes written plus bytes verified by one repetition (all patterns).</summary>
    public double WorkPerRepetition { get; }

    public long BytesTested => _words * sizeof(ulong);

    public long TotalErrors => Interlocked.Read(ref _totalErrors);

    public static int PatternCount => AllPatterns.Length;

    /// <summary>Runs every pattern <paramref name="repetitions"/> times and returns the number of corrupted words.</summary>
    public ulong Execute(int repetitions, CancellationToken cancellationToken)
    {
        ulong errors = 0;
        for (var r = 0; r < repetitions; r++)
        {
            foreach (var pattern in AllPatterns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                errors += (ulong)RunPattern(pattern);
            }
        }

        return errors;
    }

    /// <summary>
    /// Writes the whole buffer with one pattern, then verifies the whole buffer (the distance between writing and
    /// reading a word is the buffer size, so data is read back from memory, not from the caches). Returns the number
    /// of corrupted words. <paramref name="progress"/> receives the bytes written or verified, every
    /// <see cref="ProgressChunkBytes"/> (the stress test uses it for a smooth throughput curve).
    /// </summary>
    public long RunPattern(IntegrityPattern pattern, Action<long>? progress = null)
    {
        var p = (Vector<ulong>*)_buffer.Pointer;
        var vectors = _words / Vector<ulong>.Count;
        long mismatchedVector;
        long errors;
        switch (pattern)
        {
            case IntegrityPattern.Address:
                errors = RunSequence<Identity>(p, vectors, progress, out mismatchedVector);
                break;
            case IntegrityPattern.AddressInverted:
                errors = RunSequence<Invert>(p, vectors, progress, out mismatchedVector);
                break;
            case IntegrityPattern.Scrambled:
                errors = RunSequence<Scramble>(p, vectors, progress, out mismatchedVector);
                break;
            default:
                errors = RunPeriodic(p, vectors, PeriodicTable(pattern), progress, out mismatchedVector);
                break;
        }

        if (errors > 0)
        {
            Interlocked.Add(ref _totalErrors, errors);
            if (Interlocked.CompareExchange(ref _firstErrorWord, mismatchedVector * Vector<ulong>.Count, -1) == -1)
            {
                _firstErrorPattern = pattern;
            }
        }

        return errors;
    }

    public KernelValidation ValidateChecksum(ulong checksum, int repetitions) =>
        checksum == 0
            ? KernelValidation.Passed
            : KernelValidation.Failed(string.Create(CultureInfo.InvariantCulture, $"{checksum} corrupted 64-bit word(s) detected."));

    public KernelValidation ValidateOutput() =>
        TotalErrors == 0
            ? KernelValidation.Passed
            : KernelValidation.Failed(string.Create(CultureInfo.InvariantCulture,
                $"{TotalErrors} corrupted 64-bit word(s); first at byte offset {_firstErrorWord * sizeof(ulong)} with pattern {_firstErrorPattern}."));

    public void Dispose() => _buffer.Dispose();

    private interface ITransform
    {
        static abstract Vector<ulong> Apply(Vector<ulong> v);
    }

    private readonly struct Identity : ITransform
    {
        public static Vector<ulong> Apply(Vector<ulong> v) => v;
    }

    private readonly struct Invert : ITransform
    {
        public static Vector<ulong> Apply(Vector<ulong> v) => ~v;
    }

    private readonly struct Scramble : ITransform
    {
        public static Vector<ulong> Apply(Vector<ulong> v) => v ^ Vector.ShiftRightLogical(v, 29) ^ Vector.ShiftLeft(v, 17);
    }

    /// <summary>Pattern derived from the word index (index × K, then transformed).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long RunSequence<T>(Vector<ulong>* p, long vectors, Action<long>? progress, out long firstMismatch)
        where T : struct, ITransform
    {
        var lanes = Vector<ulong>.Count;
        Span<ulong> init = stackalloc ulong[lanes];
        for (var l = 0; l < lanes; l++)
        {
            init[l] = unchecked((ulong)l * WordPattern.K);
        }

        var start = new Vector<ulong>(init);
        var step = new Vector<ulong>(unchecked((ulong)lanes * WordPattern.K));
        var chunk = ProgressChunkBytes / Vector<byte>.Count;

        var index = start;
        for (long begin = 0; begin < vectors; begin += chunk)
        {
            var end = Math.Min(vectors, begin + chunk);
            for (var i = begin; i < end; i++)
            {
                p[i] = T.Apply(index);
                index += step;
            }

            progress?.Invoke((end - begin) * Vector<byte>.Count);
        }

        firstMismatch = -1;
        long errors = 0;
        index = start;
        for (long begin = 0; begin < vectors; begin += chunk)
        {
            var end = Math.Min(vectors, begin + chunk);
            for (var i = begin; i < end; i++)
            {
                var expected = T.Apply(index);
                var actual = p[i];
                if (actual != expected)
                {
                    errors += CountMismatches(actual, expected);
                    if (firstMismatch < 0)
                    {
                        firstMismatch = i;
                    }
                }

                index += step;
            }

            progress?.Invoke((end - begin) * Vector<byte>.Count);
        }

        return errors;
    }

    /// <summary>Pattern that repeats every <c>table.Length</c> vectors.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long RunPeriodic(Vector<ulong>* p, long vectors, Vector<ulong>[] table, Action<long>? progress, out long firstMismatch)
    {
        var mask = table.Length - 1;
        var chunk = ProgressChunkBytes / Vector<byte>.Count;
        for (long begin = 0; begin < vectors; begin += chunk)
        {
            var end = Math.Min(vectors, begin + chunk);
            for (var i = begin; i < end; i++)
            {
                p[i] = table[(int)(i & mask)];
            }

            progress?.Invoke((end - begin) * Vector<byte>.Count);
        }

        firstMismatch = -1;
        long errors = 0;
        for (long begin = 0; begin < vectors; begin += chunk)
        {
            var end = Math.Min(vectors, begin + chunk);
            for (var i = begin; i < end; i++)
            {
                var expected = table[(int)(i & mask)];
                var actual = p[i];
                if (actual != expected)
                {
                    errors += CountMismatches(actual, expected);
                    if (firstMismatch < 0)
                    {
                        firstMismatch = i;
                    }
                }
            }

            progress?.Invoke((end - begin) * Vector<byte>.Count);
        }

        return errors;
    }

    private static int CountMismatches(Vector<ulong> actual, Vector<ulong> expected)
    {
        var count = 0;
        for (var l = 0; l < Vector<ulong>.Count; l++)
        {
            if (actual[l] != expected[l])
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Precomputed vectors of a periodic pattern (period of 64 words, a power-of-two number of vectors).</summary>
    private static Vector<ulong>[] PeriodicTable(IntegrityPattern pattern)
    {
        const int PeriodWords = 64;
        var lanes = Vector<ulong>.Count;
        var words = new ulong[PeriodWords];
        for (var w = 0; w < PeriodWords; w++)
        {
            words[w] = pattern switch
            {
                IntegrityPattern.Checkerboard => (w & 1) == 0 ? 0xAAAAAAAAAAAAAAAAUL : 0x5555555555555555UL,
                IntegrityPattern.CheckerboardInverted => (w & 1) == 0 ? 0x5555555555555555UL : 0xAAAAAAAAAAAAAAAAUL,
                IntegrityPattern.WalkingOnes => 1UL << w,
                IntegrityPattern.WalkingZeros => ~(1UL << w),
                _ => throw new ArgumentOutOfRangeException(nameof(pattern), pattern, null),
            };
        }

        var table = new Vector<ulong>[PeriodWords / lanes];
        for (var v = 0; v < table.Length; v++)
        {
            table[v] = new Vector<ulong>(words, v * lanes);
        }

        return table;
    }
}
