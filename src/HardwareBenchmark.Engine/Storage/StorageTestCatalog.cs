using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Engine.Storage;

/// <summary>Storage tests of one run plus the session that owns their files. Dispose it to delete every file created.</summary>
public sealed class StorageTestPlan : IDisposable
{
    internal StorageTestPlan(StorageSession session, IReadOnlyList<IBenchmarkTest> tests)
    {
        Session = session;
        Tests = tests;
    }

    public StorageSession Session { get; }

    public IReadOnlyList<IBenchmarkTest> Tests { get; }

    public void Dispose() => Session.Dispose();
}

/// <summary>
/// Builds the storage test plan. Scored tests follow the common SEQ 1MiB QD8 / RND 4KiB QD32 / RND 4KiB QD1 layout;
/// results are only scored when the OS cache is bypassed and the target is not RAM-backed. A queue depth of N means N
/// requests in flight from N threads doing synchronous I/O, so figures are close to, but not the same as, tools that
/// keep N asynchronous requests in flight from one thread.
/// </summary>
public static class StorageTestCatalog
{
    // Shares of the write budget (after the test file) per write test. Unused shares are simply not written.
    private const double SeqWriteShare = 0.35;
    private const double RandomQ32WriteShare = 0.25;
    private const double RandomQ1WriteShare = 0.10;
    private const double SmallFilesShare = 0.02;
    private const double SeqQ1WriteShare = 0.08;
    private const double SweepWriteShare = 0.10;
    private const double LargeFileShare = 0.10;

    public static StorageTestPlan Create(ExecutionProfile profile, EngineEnvironment environment, StorageTestOptions options, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);
        var session = new StorageSession(profile, environment, options, log);
        var tests = new List<IBenchmarkTest>
        {
            Io(session, "storage.seq.read", "Sequential read (SEQ 1MiB QD8)", "MB/s", ScoreKind.Storage, new IoPattern(IoDirection.Read, IoAccess.Sequential, 1 << 20, 8), 0, includesFileCreation: true),
            Io(session, "storage.seq.write", "Sequential write (SEQ 1MiB QD8)", "MB/s", ScoreKind.Storage, new IoPattern(IoDirection.Write, IoAccess.Sequential, 1 << 20, 8), SeqWriteShare),
            Io(session, "storage.rnd4k.read.qd32", "Random 4K read (RND 4KiB QD32)", "IOPS", ScoreKind.Storage, new IoPattern(IoDirection.Read, IoAccess.Random, 4096, 32), 0),
            Io(session, "storage.rnd4k.write.qd32", "Random 4K write (RND 4KiB QD32)", "IOPS", ScoreKind.Storage, new IoPattern(IoDirection.Write, IoAccess.Random, 4096, 32), RandomQ32WriteShare),
            Io(session, "storage.rnd4k.read.qd1", "Random 4K read (RND 4KiB QD1)", "IOPS", ScoreKind.Storage, new IoPattern(IoDirection.Read, IoAccess.Random, 4096, 1), 0),
            Io(session, "storage.rnd4k.write.qd1", "Random 4K write (RND 4KiB QD1)", "IOPS", ScoreKind.Storage, new IoPattern(IoDirection.Write, IoAccess.Random, 4096, 1), RandomQ1WriteShare),
        };

        if (profile.IncludeDeepAnalysis)
        {
            tests.Add(Io(session, "storage.seq.read.qd1", "Sequential read (SEQ 1MiB QD1)", "MB/s", null, new IoPattern(IoDirection.Read, IoAccess.Sequential, 1 << 20, 1), 0));
            tests.Add(Io(session, "storage.seq.write.qd1", "Sequential write (SEQ 1MiB QD1)", "MB/s", null, new IoPattern(IoDirection.Write, IoAccess.Sequential, 1 << 20, 1), SeqQ1WriteShare));
        }

        tests.Add(new BlockSizeSweepTest(Definition("storage.blocksweep.read", "Block size sweep (sequential read, Q4)", "MB/s", null, ThreadingMode.MultiThread,
            "Sequential reads with 4 KiB to 4 MiB blocks at queue depth 4. Primary value: best throughput."), session, IoDirection.Read, 0));
        if (profile.IncludeDeepAnalysis)
        {
            tests.Add(new BlockSizeSweepTest(Definition("storage.blocksweep.write", "Block size sweep (sequential write, Q4)", "MB/s", null, ThreadingMode.MultiThread,
                "Sequential writes with 4 KiB to 4 MiB blocks at queue depth 4. Primary value: best throughput."), session, IoDirection.Write, SweepWriteShare));
        }

        tests.Add(new CacheInfluenceTest(Definition("storage.cache.read", "OS cache influence (buffered re-read)", "MB/s", null, ThreadingMode.SingleThread,
            "Reads the test file through the OS cache twice: the repeated read shows the cache (RAM) speed, not the device."), session));
        tests.Add(new SmallFilesTest(Definition("storage.files.small", "Small files (4 KiB create / read / delete)", "files/s", null, ThreadingMode.SingleThread,
            "Durable creation of 4 KiB files, uncached read back and deletion. Primary value: files created per second."), session, SmallFilesShare));
        if (profile.IncludeDeepAnalysis)
        {
            tests.Add(new LargeFileWriteTest(Definition("storage.files.large", "Large file write (buffered + flush)", "MB/s", null, ThreadingMode.SingleThread,
                "Writes a large new file through the OS cache and flushes it to the device, like a file copy."), session, LargeFileShare));
        }

        return new StorageTestPlan(session, tests);
    }

    private static IoThroughputTest Io(StorageSession session, string id, string name, string unit, ScoreKind? scoreKind, IoPattern pattern, double writeShare, bool includesFileCreation = false) =>
        new(Definition(id, name, unit, scoreKind, pattern.QueueDepth > 1 ? ThreadingMode.MultiThread : ThreadingMode.SingleThread,
                $"{pattern.Label}: {pattern.QueueDepth} request(s) in flight, one per thread (synchronous I/O), on the application's test file, bypassing the OS cache where supported."),
            session, pattern, writeShare, includesFileCreation);

    private static TestDefinition Definition(string id, string name, string unit, ScoreKind? scoreKind, ThreadingMode threading, string description) => new()
    {
        Id = id,
        Version = 1,
        Category = BenchmarkCategory.Storage,
        Name = name,
        Unit = unit,
        Class = WorkloadClass.Portable,
        Threading = threading,
        ScoreKind = scoreKind,
        Description = description,
    };
}
