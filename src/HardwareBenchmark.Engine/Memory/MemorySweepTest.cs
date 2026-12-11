using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Memory.Kernels;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Memory;

public enum MemorySweepKind
{
    /// <summary>Dependent-load latency versus buffer size (pointer chase).</summary>
    Latency,

    /// <summary>Single-thread sequential read bandwidth versus buffer size.</summary>
    Bandwidth,
}

/// <summary>
/// Cache hierarchy analysis: measures latency or read bandwidth from 4 KiB up to the sweep limit (powers of two and
/// 1.5× steps). The curve shows the L1 / L2 / L3 / DRAM transitions; when the platform reports cache sizes, points
/// at half of each cache size are also reported. Informational (not scored).
/// </summary>
public sealed unsafe class MemorySweepTest : IBenchmarkTest
{
    private const int ChunksPerPoint = 3;
    private const ulong ChainSeed = 0x5EE9_0C1A_1A7E_0C1AUL;

    private readonly MemorySweepKind _kind;
    private readonly MemoryPlan _plan;
    private readonly CacheSizes _caches;

    public MemorySweepTest(MemorySweepKind kind, MemoryPlan plan, CacheSizes caches)
    {
        _kind = kind;
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _caches = caches ?? throw new ArgumentNullException(nameof(caches));
        Definition = kind == MemorySweepKind.Latency
            ? new TestDefinition
            {
                Id = "mem.sweep.latency",
                Version = 1,
                Category = BenchmarkCategory.Memory,
                Name = "Cache and memory latency sweep",
                Unit = "ns",
                Direction = MetricDirection.LowerIsBetter,
                Threading = ThreadingMode.SingleThread,
                Description = "Random pointer chase over buffers from 4 KiB to the sweep limit. Primary value: latency at the largest buffer.",
            }
            : new TestDefinition
            {
                Id = "mem.sweep.bandwidth",
                Version = 1,
                Category = BenchmarkCategory.Memory,
                Name = "Cache and memory bandwidth sweep",
                Unit = "GB/s",
                Threading = ThreadingMode.SingleThread,
                Description = "Single-thread sequential reads over buffers from 4 KiB to the sweep limit. Primary value: bandwidth at the largest buffer.",
            };
    }

    public TestDefinition Definition { get; }

    public static IReadOnlyList<long> Sizes(long maxBytes)
    {
        var sizes = new List<long>();
        for (long size = 4096; size <= maxBytes; size *= 2)
        {
            sizes.Add(size);
            if (size * 3 / 2 <= maxBytes)
            {
                sizes.Add(size * 3 / 2);
            }
        }

        return sizes;
    }

    public TestAvailability CheckAvailability(EngineEnvironment environment) =>
        _plan.IsSufficient ? TestAvailability.Supported : TestAvailability.Unsupported(_plan.InsufficientReason);

    public TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment)
    {
        var points = Sizes(_plan.SweepMaxBytes).Count;
        var chunk = ChunkTime(profile);
        return TimeSpan.FromSeconds(points * ((chunk.TotalSeconds * (ChunksPerPoint + 1)) + 0.01)) + TimeSpan.FromSeconds(_plan.SweepMaxBytes / 1e9);
    }

    public Task<TestResult> RunAsync(TestExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.Factory.StartNew(() => Run(context), context.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static TimeSpan ChunkTime(ExecutionProfile profile) => profile.TargetIterationTime / 10;

    private TestResult Run(TestExecutionContext context)
    {
        var watch = Stopwatch.StartNew();
        var sizes = Sizes(_plan.SweepMaxBytes);
        var chunk = ChunkTime(context.Profile);
        var points = new List<DataPoint>(sizes.Count);
        IReadOnlyList<double> lastSamples = [];
        var validation = KernelValidation.NotRun;

        using (var group = new WorkerGroup(1, context.PinThreads, context.Log))
        {
            for (var i = 0; i < sizes.Count; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var size = sizes[i];
                double[] samples = [];
                var pointValidation = KernelValidation.NotRun;
                group.Run(_ =>
                {
                    (samples, pointValidation) = _kind == MemorySweepKind.Latency
                        ? MeasureLatency(size, chunk, context.CancellationToken)
                        : MeasureBandwidth(size, chunk);
                    return 0;
                });

                validation = KernelValidation.Combine(validation, pointValidation);
                var median = SampleStatistics.Compute(samples).Median;
                points.Add(new DataPoint(size / 1024.0, median));
                lastSamples = samples;
                context.Progress?.Report((i + 1.0) / sizes.Count);
            }
        }

        var unit = Definition.Unit;
        var metrics = new List<SecondaryMetric>();
        foreach (var (key, label, target) in CacheLevelTargets(_caches, sizes[^1]))
        {
            var index = sizes.Count - 1;
            while (index > 0 && sizes[index] > target)
            {
                index--;
            }

            if (sizes[index] <= target)
            {
                metrics.Add(new SecondaryMetric($"level.{key}", $"{label} ({FormatSize(sizes[index])})", points[index].Y, unit, Definition.Direction));
            }
        }

        var warnings = new List<string>();
        if (_plan.LastLevelCacheBytes is { } llc && sizes[^1] < llc * 2)
        {
            warnings.Add("The sweep limit does not exceed twice the last-level cache: the largest points may still be served by caches.");
        }

        return new TestResult
        {
            TestId = Definition.Id,
            TestVersion = Definition.Version,
            Category = Definition.Category,
            Name = Definition.Name,
            Unit = unit,
            Direction = Definition.Direction,
            Class = Definition.Class,
            Threading = Definition.Threading,
            Threads = 1,
            Samples = lastSamples,
            Statistics = SampleStatistics.Compute(lastSamples),
            Validation = validation.Status,
            ValidationMessage = validation.Message,
            SecondaryMetrics = metrics,
            Series =
            [
                new DataSeries
                {
                    Key = _kind == MemorySweepKind.Latency ? "latency" : "bandwidth",
                    Name = _kind == MemorySweepKind.Latency ? "Latency vs. buffer size" : "Read bandwidth vs. buffer size",
                    XUnit = "KiB",
                    YUnit = unit,
                    Points = points,
                },
            ],
            Info = new Dictionary<string, string>
            {
                ["points"] = sizes.Count.ToString(CultureInfo.InvariantCulture),
                ["maxBytes"] = sizes[^1].ToString(CultureInfo.InvariantCulture),
                ["chunkSeconds"] = chunk.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture),
                ["vectorBits"] = (System.Numerics.Vector<byte>.Count * 8).ToString(CultureInfo.InvariantCulture),
            },
            Warnings = warnings,
            Duration = watch.Elapsed,
        };
    }

    private static (double[] Samples, KernelValidation Validation) MeasureLatency(long size, TimeSpan chunk, CancellationToken cancellationToken)
    {
        using var chain = new PointerChain(size, ChainSeed, cancellationToken);
        var position = chain.Start;

        // Warm-up: one full cycle (loads the buffer into the caches it fits in), bounded for large buffers.
        position = PointerChain.Chase(position, RoundUp16(Math.Min(chain.Slots, 1 << 20)));

        // Calibrate the hop count so that one chunk lasts about chunk time.
        long hops = 4096;
        double seconds;
        while (true)
        {
            var start = Stopwatch.GetTimestamp();
            position = PointerChain.Chase(position, hops);
            seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
            if (seconds >= chunk.TotalSeconds / 8 || hops >= 1L << 34)
            {
                break;
            }

            hops *= 4;
        }

        var chunkHops = RoundUp16((long)Math.Ceiling(hops * chunk.TotalSeconds / Math.Max(seconds, 1e-9)));
        var samples = new double[ChunksPerPoint];
        for (var c = 0; c < ChunksPerPoint; c++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = Stopwatch.GetTimestamp();
            position = PointerChain.Chase(position, chunkHops);
            samples[c] = Stopwatch.GetElapsedTime(start).TotalSeconds / chunkHops * 1e9;
        }

        return (samples, chain.Validate(position));
    }

    private static (double[] Samples, KernelValidation Validation) MeasureBandwidth(long size, TimeSpan chunk)
    {
        var bytes = WordPattern.AlignBytes(size);
        var words = bytes / sizeof(ulong);
        using var buffer = new NativeBuffer(bytes);
        var p = (ulong*)buffer.Pointer;
        WordPattern.WritePass(p, words, 0);
        var expected = WordPattern.ExpectedSum(words);
        var validation = KernelValidation.NotRun;

        void Check(ulong sum, long passes)
        {
            validation = KernelValidation.Combine(validation, sum == unchecked(expected * (ulong)passes)
                ? KernelValidation.Passed
                : KernelValidation.Failed($"Read data mismatch at buffer size {size} bytes."));
        }

        Check(WordPattern.ReadPasses(p, words, 1), 1);
        long passes = 1;
        double seconds;
        while (true)
        {
            var start = Stopwatch.GetTimestamp();
            var sum = WordPattern.ReadPasses(p, words, passes);
            seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
            Check(sum, passes);
            if (seconds >= chunk.TotalSeconds / 8 || passes >= 1L << 34)
            {
                break;
            }

            passes *= 4;
        }

        var chunkPasses = Math.Max(1, (long)Math.Ceiling(passes * chunk.TotalSeconds / Math.Max(seconds, 1e-9)));
        var samples = new double[ChunksPerPoint];
        for (var c = 0; c < ChunksPerPoint; c++)
        {
            var start = Stopwatch.GetTimestamp();
            var sum = WordPattern.ReadPasses(p, words, chunkPasses);
            var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
            Check(sum, chunkPasses);
            samples[c] = chunkPasses * (double)bytes / elapsed / 1e9;
        }

        return (samples, validation);
    }

    /// <summary>Buffer sizes that should be served by each cache level: half of the level's capacity.</summary>
    internal static IEnumerable<(string Key, string Label, long Target)> CacheLevelTargets(CacheSizes caches, long largest)
    {
        if (caches.L1DataBytes is { } l1)
        {
            yield return ("l1", "≈ L1", l1 / 2);
        }

        if (caches.L2Bytes is { } l2 && (caches.L1DataBytes is not { } l1d || l2 >= l1d * 4))
        {
            yield return ("l2", "≈ L2", l2 / 2);
        }

        if (caches.L3Bytes is { } l3 && l3 / 2 <= largest && (caches.L2Bytes is not { } l2b || l3 >= l2b * 4))
        {
            yield return ("l3", "≈ L3", l3 / 2);
        }

        if (caches.LastLevelBytes is { } llc && largest >= llc * 4)
        {
            yield return ("dram", "≈ DRAM", largest);
        }
    }

    private static long RoundUp16(long value) => (value + 15) & ~15L;

    internal static string FormatSize(long bytes) => bytes >= 1L << 20
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0.#} MiB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KiB");
}
