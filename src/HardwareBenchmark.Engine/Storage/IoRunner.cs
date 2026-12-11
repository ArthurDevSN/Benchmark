using System.Diagnostics;
using System.Numerics;
using HardwareBenchmark.Engine.Memory;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Storage;

public enum IoAccess
{
    Sequential,
    Random,
}

public enum IoDirection
{
    Read,
    Write,
}

/// <summary>An I/O workload: direction, access pattern, block size and queue depth.</summary>
public sealed record IoPattern(IoDirection Direction, IoAccess Access, int BlockSize, int QueueDepth)
{
    public bool IsWrite => Direction == IoDirection.Write;

    /// <summary>
    /// Short label, e.g. "SEQ 1MiB QD8" or "RND 4KiB QD32". The queue depth is the number of requests in flight; they
    /// are issued by as many threads doing synchronous I/O (portable on every OS), not by one thread with asynchronous I/O.
    /// </summary>
    public string Label => $"{(Access == IoAccess.Sequential ? "SEQ" : "RND")} {SizeLabel(BlockSize)} QD{QueueDepth}";

    public static string SizeLabel(long bytes) => bytes >= 1 << 20 ? $"{bytes >> 20}MiB" : $"{bytes >> 10}KiB";
}

/// <summary>
/// Log-linear latency histogram (32 sub-buckets per power of two, ≤ 3 % relative error). Recording is
/// allocation-free; one instance per I/O worker, merged afterwards.
/// </summary>
public sealed class LatencyHistogram
{
    private const int SubBits = 5;
    private const int SubBuckets = 1 << SubBits;
    private const int BucketCount = SubBuckets + (40 * SubBuckets);

    private readonly long[] _counts = new long[BucketCount];

    public long Count { get; private set; }
    public double SumNanoseconds { get; private set; }
    public long MaxNanoseconds { get; private set; }
    public long MinNanoseconds { get; private set; } = long.MaxValue;

    public double MeanNanoseconds => Count == 0 ? 0 : SumNanoseconds / Count;

    public void Record(long nanoseconds)
    {
        if (nanoseconds < 0)
        {
            nanoseconds = 0;
        }

        _counts[Index(nanoseconds)]++;
        Count++;
        SumNanoseconds += nanoseconds;
        if (nanoseconds > MaxNanoseconds)
        {
            MaxNanoseconds = nanoseconds;
        }

        if (nanoseconds < MinNanoseconds)
        {
            MinNanoseconds = nanoseconds;
        }
    }

    public void Add(LatencyHistogram other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var i = 0; i < BucketCount; i++)
        {
            _counts[i] += other._counts[i];
        }

        Count += other.Count;
        SumNanoseconds += other.SumNanoseconds;
        MaxNanoseconds = Math.Max(MaxNanoseconds, other.MaxNanoseconds);
        MinNanoseconds = Math.Min(MinNanoseconds, other.MinNanoseconds);
    }

    /// <summary>Approximate percentile (0–100) in nanoseconds: midpoint of the bucket holding the rank.</summary>
    public double Percentile(double percentile)
    {
        if (Count == 0)
        {
            return 0;
        }

        var rank = (long)Math.Ceiling(Math.Clamp(percentile, 0, 100) / 100.0 * Count);
        rank = Math.Max(1, rank);
        long cumulative = 0;
        for (var i = 0; i < BucketCount; i++)
        {
            cumulative += _counts[i];
            if (cumulative >= rank)
            {
                var (low, high) = Bounds(i);
                return Math.Clamp((low + high) / 2.0, MinNanoseconds, MaxNanoseconds);
            }
        }

        return MaxNanoseconds;
    }

    private static int Index(long value)
    {
        if (value < SubBuckets)
        {
            return (int)value;
        }

        var msb = 63 - BitOperations.LeadingZeroCount((ulong)value);
        var shift = msb - SubBits;
        var sub = (int)(value >> shift) - SubBuckets;
        return Math.Min(BucketCount - 1, SubBuckets + (shift * SubBuckets) + sub);
    }

    private static (double Low, double High) Bounds(int index)
    {
        if (index < SubBuckets)
        {
            return (index, index + 1);
        }

        var shift = (index - SubBuckets) / SubBuckets;
        var sub = (index - SubBuckets) % SubBuckets;
        return ((double)(SubBuckets + sub) * (1L << shift), (double)(SubBuckets + sub + 1) * (1L << shift));
    }
}

/// <summary>Outcome of one timed I/O run.</summary>
public sealed class IoMeasurement
{
    public required long Bytes { get; init; }
    public required long Operations { get; init; }
    public required double Seconds { get; init; }
    public required LatencyHistogram Latency { get; init; }
    public long DataErrors { get; init; }
    public bool BudgetLimited { get; init; }

    public double MegabytesPerSecond => Seconds > 0 ? Bytes / Seconds / 1e6 : 0;
    public double Iops => Seconds > 0 ? Operations / Seconds : 0;
}

/// <summary>
/// Executes an <see cref="IoPattern"/> against the session data file. The queue depth is produced by that many
/// worker threads, each with one synchronous I/O in flight (equivalent device queue depth to asynchronous
/// submission). Sequential workers share an advancing cursor; random workers use deterministic offset streams.
/// </summary>
public sealed unsafe class IoRunner : IDisposable
{
    private readonly StorageSession _session;
    private readonly StorageDataFile _file;
    private readonly IoPattern _pattern;
    private readonly WorkerGroup _group;
    private readonly NativeBuffer[] _buffers;

    public IoRunner(StorageSession session, StorageDataFile file, IoPattern pattern, Action<string>? log)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _file = file ?? throw new ArgumentNullException(nameof(file));
        _pattern = pattern ?? throw new ArgumentNullException(nameof(pattern));
        if (pattern.BlockSize % CacheBypass.Alignment != 0 || pattern.BlockSize > session.PatternBytes || file.Length < pattern.BlockSize)
        {
            throw new ArgumentException("Block size must be a multiple of 4 KiB and not larger than the data pattern or the file.", nameof(pattern));
        }

        _group = new WorkerGroup(pattern.QueueDepth, pinThreads: false, log);
        _buffers = new NativeBuffer[pattern.QueueDepth];
        for (var i = 0; i < _buffers.Length; i++)
        {
            _buffers[i] = new NativeBuffer(pattern.BlockSize);
        }
    }

    /// <summary>
    /// Runs until <paramref name="duration"/> elapses or, for writes, <paramref name="byteLimit"/> bytes are issued.
    /// For files opened without cache bypass, writes are flushed to the device inside the timed interval.
    /// </summary>
    public IoMeasurement Run(TimeSpan duration, long byteLimit, ulong seed, CancellationToken cancellationToken)
    {
        var workers = _pattern.QueueDepth;
        var histograms = new LatencyHistogram[workers];
        var bytes = new long[workers];
        var errors = new long[workers];
        for (var i = 0; i < workers; i++)
        {
            histograms[i] = new LatencyHistogram();
        }

        var pattern = _session.Pattern;
        var patternBytes = _session.PatternBytes;
        var handle = _file.Handle;
        var block = _pattern.BlockSize;
        var blocksInFile = _file.Length / block;
        var randomRange = (int)Math.Min(int.MaxValue, blocksInFile);
        var isWrite = _pattern.IsWrite;
        var sequential = _pattern.Access == IoAccess.Sequential;
        long cursor = 0;
        long issued = 0;
        var budgetLimited = 0;
        var nanosPerTick = 1e9 / Stopwatch.Frequency;
        var deadline = Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);

        var ticks = _group.Run(w =>
        {
            var buffer = new Span<byte>(_buffers[w].Pointer, block);
            var firstWord = (ulong*)_buffers[w].Pointer;
            var random = new DeterministicRandom(seed + ((ulong)w * 0x9E3779B97F4A7C15UL));
            var histogram = histograms[w];
            long done = 0;
            long failures = 0;
            while (!cancellationToken.IsCancellationRequested && Stopwatch.GetTimestamp() < deadline)
            {
                long offset;
                if (sequential)
                {
                    offset = ((Interlocked.Increment(ref cursor) - 1) % blocksInFile) * block;
                }
                else
                {
                    offset = random.NextInt(randomRange) * (long)block;
                }

                var source = pattern + (offset % patternBytes);
                if (isWrite && Interlocked.Add(ref issued, block) > byteLimit)
                {
                    Volatile.Write(ref budgetLimited, 1);
                    break;
                }

                var start = Stopwatch.GetTimestamp();
                if (isWrite)
                {
                    RandomAccess.Write(handle, new ReadOnlySpan<byte>(source, block), offset);
                }
                else if (RandomAccess.Read(handle, buffer, offset) != block || *firstWord != *(ulong*)source)
                {
                    failures++;
                }

                histogram.Record((long)((Stopwatch.GetTimestamp() - start) * nanosPerTick));
                done++;
            }

            bytes[w] = done * block;
            errors[w] = failures;
            return (ulong)done;
        });

        if (isWrite && !_file.BypassesCache)
        {
            var flushStart = Stopwatch.GetTimestamp();
            RandomAccess.FlushToDisk(handle);
            ticks += Stopwatch.GetTimestamp() - flushStart;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var merged = new LatencyHistogram();
        foreach (var histogram in histograms)
        {
            merged.Add(histogram);
        }

        return new IoMeasurement
        {
            Bytes = bytes.Sum(),
            Operations = (long)_group.Results.Aggregate(0UL, (a, b) => a + b),
            Seconds = ticks / (double)Stopwatch.Frequency,
            Latency = merged,
            DataErrors = errors.Sum(),
            BudgetLimited = budgetLimited != 0,
        };
    }

    public void Dispose()
    {
        _group.Dispose();
        foreach (var buffer in _buffers)
        {
            buffer.Dispose();
        }
    }
}
