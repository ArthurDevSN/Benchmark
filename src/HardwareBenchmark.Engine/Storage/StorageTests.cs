using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Memory;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Storage;

/// <summary>Common plumbing of the storage tests.</summary>
public abstract class StorageTestBase : IBenchmarkTest
{
    private const long MinimumGrantBytes = 16L << 20;

    protected StorageTestBase(TestDefinition definition, StorageSession session, double budgetShare)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Session = session ?? throw new ArgumentNullException(nameof(session));
        BudgetShare = budgetShare;
    }

    public TestDefinition Definition { get; }

    protected StorageSession Session { get; }

    /// <summary>Share of the write budget (after the test file) this test may use. 0 for read-only tests.</summary>
    protected double BudgetShare { get; }

    public virtual TestAvailability CheckAvailability(EngineEnvironment environment) => Session.Availability;

    public abstract TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment);

    public Task<TestResult> RunAsync(TestExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.Factory.StartNew(() =>
        {
            var watch = Stopwatch.StartNew();
            long grant = 0;
            try
            {
                if (BudgetShare > 0)
                {
                    var wanted = (long)(BudgetShare * Math.Max(0, Session.WriteBudgetBytes - Session.FileSizeBytes));
                    grant = Session.ClaimBudget(wanted);
                    if (grant < MinimumGrantBytes)
                    {
                        // Released here, so the finally block below must not release it a second time.
                        Session.ReleaseBudget(grant);
                        grant = 0;
                        return TestResult.NotExecuted(Definition, TestOutcome.Skipped,
                            string.Create(CultureInfo.InvariantCulture, $"The storage write budget is exhausted ({Session.WriteBudgetBytes >> 20} MiB per run)."));
                    }
                }

                var (result, used) = Run(context, grant);
                Session.ReleaseBudget(grant - used);
                grant = 0;
                return Finish(result, watch.Elapsed);
            }
            finally
            {
                Session.ReleaseBudget(grant);
            }
        }, context.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Runs the measurement. Returns the result and the number of granted bytes actually written.</summary>
    protected abstract (TestResult Result, long BytesWritten) Run(TestExecutionContext context, long writeGrant);

    protected TestResult Build(
        IReadOnlyList<double> samples,
        KernelValidation validation,
        IReadOnlyList<SecondaryMetric> metrics,
        IReadOnlyDictionary<string, string> parameters,
        Dictionary<string, string> info,
        List<string> warnings,
        bool scorable,
        int threads,
        IReadOnlyList<DataSeries>? series = null)
    {
        info["fileSystem"] = Session.FileSystem ?? "unknown";
        info["driveType"] = Session.DriveKind?.ToString() ?? "unknown";
        info["customTarget"] = Session.IsCustomTarget ? "true" : "false";
        warnings.InsertRange(0, Session.Warnings);
        return new TestResult
        {
            TestId = Definition.Id,
            TestVersion = Definition.Version,
            Category = Definition.Category,
            Name = Definition.Name,
            Unit = Definition.Unit,
            Direction = Definition.Direction,
            Class = Definition.Class,
            Threading = Definition.Threading,
            ScoreKind = scorable && !Session.IsRamBacked ? Definition.ScoreKind : null,
            Variant = Definition.Variant,
            Threads = threads,
            Samples = samples,
            Statistics = SampleStatistics.Compute(samples),
            Validation = validation.Status,
            ValidationMessage = validation.Message,
            SecondaryMetrics = metrics,
            Series = series ?? [],
            Parameters = parameters,
            Info = info,
            Warnings = warnings,
        };
    }

    protected static string Invariant(double value, string format = "G6") => value.ToString(format, CultureInfo.InvariantCulture);

    protected static ulong SeedOf(string id)
    {
        ulong hash = Fnv.OffsetBasis;
        foreach (var c in id)
        {
            hash = (hash ^ c) * 1099511628211UL;
        }

        return hash;
    }

    private static TestResult Finish(TestResult result, TimeSpan elapsed) => new()
    {
        TestId = result.TestId,
        TestVersion = result.TestVersion,
        Category = result.Category,
        Name = result.Name,
        Unit = result.Unit,
        Direction = result.Direction,
        Class = result.Class,
        Threading = result.Threading,
        ScoreKind = result.ScoreKind,
        Variant = result.Variant,
        Outcome = result.Outcome,
        OutcomeMessage = result.OutcomeMessage,
        Threads = result.Threads,
        Samples = result.Samples,
        Statistics = result.Statistics,
        Validation = result.Validation,
        ValidationMessage = result.ValidationMessage,
        Parameters = result.Parameters,
        Info = result.Info,
        SecondaryMetrics = result.SecondaryMetrics,
        Series = result.Series,
        Warnings = result.Warnings,
        Duration = elapsed,
    };
}

/// <summary>
/// Throughput test on the shared test file: sequential or random, read or write, fixed block size and queue
/// depth. One short warm-up run (discarded, lets the device leave power-saving states) and N timed iterations.
/// </summary>
public sealed class IoThroughputTest : StorageTestBase
{
    private readonly IoPattern _pattern;
    private readonly bool _primaryIsIops;
    private readonly bool _includesFileCreation;

    public IoThroughputTest(TestDefinition definition, StorageSession session, IoPattern pattern, double budgetShare, bool includesFileCreation)
        : base(definition, session, pattern.IsWrite ? budgetShare : 0)
    {
        _pattern = pattern;
        _primaryIsIops = definition.Unit == "IOPS";
        _includesFileCreation = includesFileCreation;
    }

    public override TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment)
    {
        var seconds = (profile.StorageIterations + 0.25) * profile.StorageRandomIterationTime.TotalSeconds;
        if (_includesFileCreation)
        {
            seconds += Session.FileSizeBytes / 400e6; // assumes ~400 MB/s while creating the test file
        }

        return TimeSpan.FromSeconds(seconds + 0.2);
    }

    protected override (TestResult Result, long BytesWritten) Run(TestExecutionContext context, long writeGrant)
    {
        var profile = context.Profile;
        var token = context.CancellationToken;
        var file = Session.GetDataFile(token);
        var iterations = profile.StorageIterations;
        var duration = profile.StorageRandomIterationTime;
        var warmUp = TimeSpan.FromSeconds(Math.Max(0.2, duration.TotalSeconds / 4));
        var perIterationLimit = _pattern.IsWrite ? (long)(writeGrant * 0.9 / iterations) : long.MaxValue;
        var warmLimit = _pattern.IsWrite ? writeGrant - (perIterationLimit * iterations) : long.MaxValue;
        var seed = SeedOf(Definition.Id);
        long written = 0;

        var samples = new List<double>(iterations);
        var secondary = new List<double>(iterations);
        var latency = new LatencyHistogram();
        long errors = 0;
        long bytes = 0;
        var budgetLimited = false;

        using (var runner = new IoRunner(Session, file, _pattern, context.Log))
        {
            if (!file.BypassesCache && !_pattern.IsWrite)
            {
                CacheBypass.TryDropCache(file.Handle);
            }

            var warm = runner.Run(warmUp, warmLimit, seed ^ 0xFFFF, token);
            written += _pattern.IsWrite ? warm.Bytes : 0;
            context.Progress?.Report(0.1);

            for (var i = 0; i < iterations; i++)
            {
                if (!file.BypassesCache && !_pattern.IsWrite)
                {
                    CacheBypass.TryDropCache(file.Handle);
                }

                var m = runner.Run(duration, perIterationLimit, seed + (ulong)i, token);
                if (m.Operations == 0)
                {
                    throw new IOException("No I/O operation completed during the measurement.");
                }

                written += _pattern.IsWrite ? m.Bytes : 0;
                samples.Add(_primaryIsIops ? m.Iops : m.MegabytesPerSecond);
                secondary.Add(_primaryIsIops ? m.MegabytesPerSecond : m.Iops);
                latency.Add(m.Latency);
                errors += m.DataErrors;
                bytes += m.Bytes;
                budgetLimited |= m.BudgetLimited;
                context.Progress?.Report(0.1 + (0.85 * (i + 1) / iterations));
            }
        }

        var validation = errors > 0
            ? KernelValidation.Failed(string.Create(CultureInfo.InvariantCulture, $"{errors} block(s) were read back with unexpected content."))
            : Session.VerifyDataFile(file, samples: 64, blockSize: CacheBypass.Alignment, seed: seed);

        var metrics = new List<SecondaryMetric>
        {
            _primaryIsIops
                ? new SecondaryMetric("throughput", "Throughput", Median(secondary), "MB/s")
                : new SecondaryMetric("iops", "IOPS", Median(secondary), "IOPS"),
            new("latency.avg", "Average latency", latency.MeanNanoseconds / 1e6, "ms", MetricDirection.LowerIsBetter),
            new("latency.p50", "Latency p50", latency.Percentile(50) / 1e6, "ms", MetricDirection.LowerIsBetter),
            new("latency.p99", "Latency p99", latency.Percentile(99) / 1e6, "ms", MetricDirection.LowerIsBetter),
            new("latency.p999", "Latency p99.9", latency.Percentile(99.9) / 1e6, "ms", MetricDirection.LowerIsBetter),
            new("latency.max", "Latency max", latency.MaxNanoseconds / 1e6, "ms", MetricDirection.LowerIsBetter),
            new("bytes", "Data transferred", bytes, "bytes"),
        };

        var warnings = new List<string>();
        if (!file.BypassesCache)
        {
            warnings.Add(_pattern.IsWrite
                ? "The OS cache could not be bypassed: writes are flushed to the device at the end of each iteration. Not scored."
                : "The OS cache could not be bypassed: results may include cached reads. Not scored.");
        }

        if (budgetLimited)
        {
            warnings.Add("The write budget ended some iterations before their full duration (throughput is still bytes / time).");
        }

        var info = new Dictionary<string, string>
        {
            ["cacheBypass"] = CacheBypass.Describe(file.Mode),
            ["fileSizeBytes"] = file.Length.ToString(CultureInfo.InvariantCulture),
            ["iterationSeconds"] = Invariant(duration.TotalSeconds, "F3"),
            ["bytesWritten"] = written.ToString(CultureInfo.InvariantCulture),
            ["operations"] = latency.Count.ToString(CultureInfo.InvariantCulture),
            ["label"] = _pattern.Label,
        };

        var parameters = new Dictionary<string, string>
        {
            ["access"] = _pattern.Access.ToString(),
            ["direction"] = _pattern.Direction.ToString(),
            ["blockBytes"] = _pattern.BlockSize.ToString(CultureInfo.InvariantCulture),
            ["queueDepth"] = _pattern.QueueDepth.ToString(CultureInfo.InvariantCulture),
            ["fileSizeMiB"] = (file.Length >> 20).ToString(CultureInfo.InvariantCulture),
        };

        var result = Build(samples, validation, metrics, parameters, info, warnings, file.BypassesCache, _pattern.QueueDepth);
        return (result, written);
    }

    internal static double Median(List<double> values) => values.Count == 0 ? 0 : SampleStatistics.Compute(values).Median;
}

/// <summary>Sequential throughput for block sizes from 4 KiB to 4 MiB at queue depth 4 (read, or write in deep analysis).</summary>
public sealed class BlockSizeSweepTest : StorageTestBase
{
    private static readonly int[] BlockSizes = [4 << 10, 16 << 10, 64 << 10, 256 << 10, 1 << 20, 4 << 20];
    private const int QueueDepth = 4;
    private readonly IoDirection _direction;

    public BlockSizeSweepTest(TestDefinition definition, StorageSession session, IoDirection direction, double budgetShare)
        : base(definition, session, direction == IoDirection.Write ? budgetShare : 0)
    {
        _direction = direction;
    }

    public override TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment) =>
        TimeSpan.FromSeconds(BlockSizes.Length * ((profile.StorageRandomIterationTime.TotalSeconds * 0.75) + 0.15));

    protected override (TestResult Result, long BytesWritten) Run(TestExecutionContext context, long writeGrant)
    {
        var token = context.CancellationToken;
        var file = Session.GetDataFile(token);
        var chunk = TimeSpan.FromSeconds(context.Profile.StorageRandomIterationTime.TotalSeconds / 4);
        var perSizeLimit = _direction == IoDirection.Write ? writeGrant / BlockSizes.Length : long.MaxValue;
        var points = new List<DataPoint>();
        var metrics = new List<SecondaryMetric>();
        var validation = KernelValidation.NotRun;
        long written = 0;
        double[] lastChunk = [];
        var seed = SeedOf(Definition.Id);

        for (var s = 0; s < BlockSizes.Length; s++)
        {
            var block = BlockSizes[s];
            if (block > file.Length || block > Session.PatternBytes)
            {
                continue;
            }

            using var runner = new IoRunner(Session, file, new IoPattern(_direction, IoAccess.Sequential, block, QueueDepth), context.Log);
            var chunkLimit = perSizeLimit == long.MaxValue ? long.MaxValue : perSizeLimit / 4;
            if (!file.BypassesCache && _direction == IoDirection.Read)
            {
                CacheBypass.TryDropCache(file.Handle);
            }

            var warm = runner.Run(TimeSpan.FromSeconds(0.1), chunkLimit, seed, token);
            written += _direction == IoDirection.Write ? warm.Bytes : 0;
            var values = new double[3];
            for (var c = 0; c < values.Length; c++)
            {
                var m = runner.Run(chunk, chunkLimit, seed + (ulong)c, token);
                written += _direction == IoDirection.Write ? m.Bytes : 0;
                values[c] = m.MegabytesPerSecond;
                if (m.DataErrors > 0)
                {
                    validation = KernelValidation.Combine(validation, KernelValidation.Failed($"Unexpected data read back with {IoPattern.SizeLabel(block)} blocks."));
                }
            }

            var median = SampleStatistics.Compute(values).Median;
            points.Add(new DataPoint(block / 1024.0, median));
            metrics.Add(new SecondaryMetric($"block.{block >> 10}k", $"{IoPattern.SizeLabel(block)} blocks", median, "MB/s"));
            lastChunk = values;
            context.Progress?.Report((s + 1.0) / BlockSizes.Length);
        }

        validation = KernelValidation.Combine(validation, Session.VerifyDataFile(file, 32, CacheBypass.Alignment, seed));
        var peak = points.Count == 0 ? 0 : points.Max(p => p.Y);
        var warnings = new List<string>();
        if (!file.BypassesCache)
        {
            warnings.Add("The OS cache could not be bypassed: results may include cached data.");
        }

        var info = new Dictionary<string, string>
        {
            ["cacheBypass"] = CacheBypass.Describe(file.Mode),
            ["fileSizeBytes"] = file.Length.ToString(CultureInfo.InvariantCulture),
            ["bytesWritten"] = written.ToString(CultureInfo.InvariantCulture),
            ["peakBlockKiB"] = points.Count == 0 ? "0" : Invariant(points.MaxBy(p => p.Y).X, "F0"),
            ["lastBlockSamples"] = string.Join(";", lastChunk.Select(v => Invariant(v, "F1"))),
        };

        var parameters = new Dictionary<string, string>
        {
            ["direction"] = _direction.ToString(),
            ["queueDepth"] = QueueDepth.ToString(CultureInfo.InvariantCulture),
            ["blockSizes"] = string.Join(",", BlockSizes.Select(b => (b >> 10).ToString(CultureInfo.InvariantCulture))),
            ["fileSizeMiB"] = (file.Length >> 20).ToString(CultureInfo.InvariantCulture),
        };

        var series = new[]
        {
            new DataSeries { Key = "blocksweep", Name = "Throughput vs. block size", XUnit = "KiB", YUnit = "MB/s", Points = points },
        };
        return (Build([peak], validation, metrics, parameters, info, warnings, scorable: false, QueueDepth, series), written);
    }
}

/// <summary>
/// Shows the influence of the operating system cache: reads the test file through the normal (buffered) path,
/// first after dropping the cache where possible ("cold"), then again ("warm", usually served from RAM).
/// The primary value is the warm figure: it measures the OS cache, not the storage device.
/// </summary>
public sealed unsafe class CacheInfluenceTest : StorageTestBase
{
    private const int Block = 1 << 20;

    public CacheInfluenceTest(TestDefinition definition, StorageSession session)
        : base(definition, session, 0)
    {
    }

    public override TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment) =>
        TimeSpan.FromSeconds((Session.FileSizeBytes / 500e6) + (3 * Session.FileSizeBytes / 5e9) + 0.2);

    protected override (TestResult Result, long BytesWritten) Run(TestExecutionContext context, long writeGrant)
    {
        var token = context.CancellationToken;
        var file = Session.GetDataFile(token);
        using var buffer = new NativeBuffer(Block);
        using var handle = File.OpenHandle(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, FileOptions.SequentialScan);
        var dropped = CacheBypass.TryDropCache(handle);

        double Pass()
        {
            var span = new Span<byte>(buffer.Pointer, Block);
            var start = Stopwatch.GetTimestamp();
            long total = 0;
            for (long offset = 0; offset < file.Length; offset += Block)
            {
                token.ThrowIfCancellationRequested();
                total += RandomAccess.Read(handle, span, offset);
            }

            return total / Stopwatch.GetElapsedTime(start).TotalSeconds / 1e6;
        }

        var cold = Pass();
        context.Progress?.Report(0.4);
        var warm = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            warm.Add(Pass());
            context.Progress?.Report(0.4 + (0.2 * (i + 1)));
        }

        // Leave nothing cached behind for the following tests.
        CacheBypass.TryDropCache(handle);
        var validation = Session.VerifyDataFile(file, 16, CacheBypass.Alignment, SeedOf(Definition.Id));
        var warmMedian = IoThroughputTest.Median(warm);
        var metrics = new List<SecondaryMetric>
        {
            new("cold", "First read (cache dropped where possible)", cold, "MB/s"),
            new("ratio", "Cached / first read", cold > 0 ? warmMedian / cold : 0, "×"),
        };

        var warnings = new List<string>
        {
            "Informational: the warm figure measures the operating system cache in RAM, not the storage device.",
        };
        if (!dropped && !OperatingSystem.IsWindows() && file.Mode != CacheBypassMode.AppleNoCache)
        {
            warnings.Add("The cache could not be dropped before the first read: it may already be partially cached.");
        }

        var info = new Dictionary<string, string>
        {
            ["cacheDropped"] = dropped ? "true" : "false",
            ["fileSizeBytes"] = file.Length.ToString(CultureInfo.InvariantCulture),
        };
        var parameters = new Dictionary<string, string>
        {
            ["blockBytes"] = Block.ToString(CultureInfo.InvariantCulture),
            ["fileSizeMiB"] = (file.Length >> 20).ToString(CultureInfo.InvariantCulture),
        };
        return (Build(warm, validation, metrics, parameters, info, warnings, scorable: false, 1), 0);
    }
}

/// <summary>
/// Small file workload: creates 4 KiB files with write-through (durable), reads them back bypassing the cache where
/// possible, then deletes them. Primary value: durable file creations per second.
/// </summary>
public sealed unsafe class SmallFilesTest : StorageTestBase
{
    public const int FileBytes = 4096;
    public const int MaxFilesPerIteration = 2000;

    public SmallFilesTest(TestDefinition definition, StorageSession session, double budgetShare)
        : base(definition, session, budgetShare)
    {
    }

    public override TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment) =>
        TimeSpan.FromSeconds(profile.StorageIterations * profile.StorageRandomIterationTime.TotalSeconds * 1.3);

    protected override (TestResult Result, long BytesWritten) Run(TestExecutionContext context, long writeGrant)
    {
        var token = context.CancellationToken;
        var profile = context.Profile;
        var iterations = profile.StorageIterations;
        var maxFiles = (int)Math.Clamp(writeGrant / iterations / FileBytes, 1, MaxFilesPerIteration);
        var pattern = Session.Pattern;
        var createRates = new List<double>();
        var readRates = new List<double>();
        var deleteRates = new List<double>();
        var validation = KernelValidation.NotRun;
        long written = 0;
        var bypassUsed = CacheBypassMode.None;
        using var buffer = new NativeBuffer(FileBytes);

        for (var i = 0; i < iterations; i++)
        {
            var paths = new List<string>(maxFiles);
            try
            {
                var deadline = Stopwatch.GetTimestamp() + (long)(profile.StorageRandomIterationTime.TotalSeconds * Stopwatch.Frequency);
                var start = Stopwatch.GetTimestamp();
                while (paths.Count < maxFiles && Stopwatch.GetTimestamp() < deadline)
                {
                    token.ThrowIfCancellationRequested();
                    var path = Session.NewFilePath("-s");
                    paths.Add(path);
                    using var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.WriteThrough);
                    RandomAccess.Write(handle, new ReadOnlySpan<byte>(pattern + ((paths.Count * (long)FileBytes) % Session.PatternBytes), FileBytes), 0);
                    written += FileBytes;
                }

                createRates.Add(paths.Count / Stopwatch.GetElapsedTime(start).TotalSeconds);

                start = Stopwatch.GetTimestamp();
                var span = new Span<byte>(buffer.Pointer, FileBytes);
                for (var f = 0; f < paths.Count; f++)
                {
                    token.ThrowIfCancellationRequested();
                    using var handle = CacheBypass.Open(paths[f], FileMode.Open, FileAccess.Read, FileShare.Read, bypass: true, FileOptions.None, out var mode);
                    bypassUsed = mode;
                    var read = RandomAccess.Read(handle, span, 0);
                    var expected = new ReadOnlySpan<byte>(pattern + (((f + 1) * (long)FileBytes) % Session.PatternBytes), FileBytes);
                    if (read != FileBytes || !span.SequenceEqual(expected))
                    {
                        validation = KernelValidation.Combine(validation, KernelValidation.Failed("A small file was read back with unexpected content."));
                    }
                }

                readRates.Add(paths.Count / Stopwatch.GetElapsedTime(start).TotalSeconds);

                var count = paths.Count;
                start = Stopwatch.GetTimestamp();
                for (var f = paths.Count - 1; f >= 0; f--)
                {
                    Session.DeleteFile(paths[f]);
                    paths.RemoveAt(f);
                }

                deleteRates.Add(count / Stopwatch.GetElapsedTime(start).TotalSeconds);
            }
            finally
            {
                foreach (var path in paths)
                {
                    Session.DeleteFile(path);
                }
            }

            context.Progress?.Report((i + 1.0) / iterations);
        }

        validation = KernelValidation.Combine(validation, KernelValidation.Passed);
        var metrics = new List<SecondaryMetric>
        {
            new("read", "Read (files/s)", IoThroughputTest.Median(readRates), "files/s"),
            new("delete", "Delete (files/s)", IoThroughputTest.Median(deleteRates), "files/s"),
        };
        var warnings = new List<string>();
        if (bypassUsed == CacheBypassMode.None)
        {
            warnings.Add("Small file reads could not bypass the OS cache: the read rate may reflect cached data.");
        }

        var info = new Dictionary<string, string>
        {
            ["maxFilesPerIteration"] = maxFiles.ToString(CultureInfo.InvariantCulture),
            ["readCacheBypass"] = CacheBypass.Describe(bypassUsed),
            ["bytesWritten"] = written.ToString(CultureInfo.InvariantCulture),
        };
        var parameters = new Dictionary<string, string>
        {
            ["fileBytes"] = FileBytes.ToString(CultureInfo.InvariantCulture),
            ["writeThrough"] = "true",
        };
        return (Build(createRates, validation, metrics, parameters, info, warnings, scorable: false, 1), written);
    }
}

/// <summary>
/// Large file written through the normal buffered path and flushed to the device (what copying a large file looks
/// like to an application). Extended mode only.
/// </summary>
public sealed unsafe class LargeFileWriteTest : StorageTestBase
{
    private const int Block = 1 << 20;

    public LargeFileWriteTest(TestDefinition definition, StorageSession session, double budgetShare)
        : base(definition, session, budgetShare)
    {
    }

    public override TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment) =>
        TimeSpan.FromSeconds((2 * Session.FileSizeBytes / 300e6) + 0.2);

    protected override (TestResult Result, long BytesWritten) Run(TestExecutionContext context, long writeGrant)
    {
        var token = context.CancellationToken;
        const int Iterations = 2;
        var size = Math.Min(Session.FileSizeBytes, writeGrant / Iterations) / Block * Block;
        var pattern = Session.Pattern;
        var rates = new List<double>();
        long written = 0;
        var validation = KernelValidation.NotRun;
        for (var i = 0; i < Iterations && size >= Block; i++)
        {
            var path = Session.NewFilePath("-l");
            try
            {
                var start = Stopwatch.GetTimestamp();
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.None))
                {
                    for (long offset = 0; offset < size; offset += Block)
                    {
                        token.ThrowIfCancellationRequested();
                        stream.Write(new ReadOnlySpan<byte>(pattern + (offset % Session.PatternBytes), Block));
                        written += Block;
                    }

                    stream.Flush(flushToDisk: true);
                }

                rates.Add(size / Stopwatch.GetElapsedTime(start).TotalSeconds / 1e6);
                validation = KernelValidation.Combine(validation, new FileInfo(path).Length == size
                    ? KernelValidation.Passed
                    : KernelValidation.Failed("The written file has an unexpected length."));
            }
            finally
            {
                Session.DeleteFile(path);
            }

            context.Progress?.Report((i + 1.0) / Iterations);
        }

        if (rates.Count == 0)
        {
            return (TestResult.NotExecuted(Definition, TestOutcome.Skipped, "The storage write budget is too small for this test."), written);
        }

        var info = new Dictionary<string, string>
        {
            ["fileBytes"] = size.ToString(CultureInfo.InvariantCulture),
            ["bytesWritten"] = written.ToString(CultureInfo.InvariantCulture),
        };
        var parameters = new Dictionary<string, string>
        {
            ["blockBytes"] = Block.ToString(CultureInfo.InvariantCulture),
            ["path"] = "buffered + flush",
            ["fileSizeMiB"] = (size >> 20).ToString(CultureInfo.InvariantCulture),
        };
        return (Build(rates, validation, [], parameters, info, [], scorable: false, 1), written);
    }
}
