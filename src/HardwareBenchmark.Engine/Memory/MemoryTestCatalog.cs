using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Memory.Kernels;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Memory;

/// <summary>
/// Builds the memory test plan. Bandwidth, latency and random access tests use unmanaged buffers sized to exceed
/// the caches (see <see cref="MemoryPlan"/>), so they measure the memory subsystem as seen by a user-mode process,
/// not the managed heap. Allocation tests measure the allocators (C runtime heap and .NET GC) and are informational.
/// </summary>
public static class MemoryTestCatalog
{
    public static IReadOnlyList<IBenchmarkTest> Create(ExecutionProfile profile, EngineEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(environment);

        var plan = MemoryPlan.Create(environment, profile);
        var workingSet = plan.DramWorkingSetBytes;
        var info = PlanInfo(plan);
        IReadOnlyList<string> warnings = plan.CacheWarning is null ? [] : [plan.CacheWarning];
        TestAvailability Availability(EngineEnvironment _) =>
            plan.IsSufficient ? TestAvailability.Supported : TestAvailability.Unsupported(plan.InsufficientReason);

        var tests = new List<IBenchmarkTest>
        {
            Kernel("mem.read.st", "Memory read bandwidth (single-core)", "GB/s", ThreadingMode.SingleThread, ScoreKind.Memory,
                "Sequential vector loads over a buffer larger than the caches, one thread.",
                _ => new MemoryReadKernel(workingSet), 1e9, Sequential, info, warnings, Availability),
            Kernel("mem.read.mt", "Memory read bandwidth (multi-core)", "GB/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Sequential vector loads, every thread reading its own part of the working set.",
                ctx => new MemoryReadKernel(workingSet / ctx.WorkerCount), 1e9, Sequential, info, warnings, Availability),
            Kernel("mem.write.mt", "Memory write bandwidth (multi-core)", "GB/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Sequential regular vector stores (includes read-for-ownership traffic on x86).",
                ctx => new MemoryWriteKernel(workingSet / ctx.WorkerCount), 1e9, Sequential, info, warnings, Availability),
            Kernel("mem.copy.mt", "Memory copy throughput (multi-core)", "GB/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Bytes copied per second between two buffers (each byte read once and written once).",
                ctx => new MemoryCopyKernel(workingSet / 2 / ctx.WorkerCount), 1e9, Sequential, info, warnings, Availability),
            Kernel("mem.latency", "Memory latency (random access)", "ns", ThreadingMode.SingleThread, ScoreKind.Memory,
                "Dependent loads following a random cycle through the working set (includes TLB misses with the default page size).",
                ctx => new MemoryLatencyKernel(workingSet, ctx.CancellationToken), null, LatencyParameters, info, warnings, Availability,
                direction: MetricDirection.LowerIsBetter, timePerUnitScale: 1e9, nominalSeconds: 0.5),
            Kernel("mem.random.mt", "Random access throughput (multi-core)", "Mreads/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Independent random 64-bit reads over each thread's part of the working set (memory-level parallelism).",
                ctx => new MemoryRandomReadKernel(workingSet / ctx.WorkerCount), 1e6, RandomParameters, info, warnings, Availability),
        };

        if (profile.IncludeDeepAnalysis)
        {
            tests.Add(Kernel("mem.write.st", "Memory write bandwidth (single-core)", "GB/s", ThreadingMode.SingleThread, null,
                "Sequential regular vector stores, one thread.",
                _ => new MemoryWriteKernel(workingSet), 1e9, Sequential, info, warnings, Availability));
            tests.Add(Kernel("mem.copy.st", "Memory copy throughput (single-core)", "GB/s", ThreadingMode.SingleThread, null,
                "Bytes copied per second between two buffers, one thread.",
                _ => new MemoryCopyKernel(workingSet / 2), 1e9, Sequential, info, warnings, Availability));
        }

        tests.Add(new MemorySweepTest(MemorySweepKind.Latency, plan, environment.Caches));
        tests.Add(new MemorySweepTest(MemorySweepKind.Bandwidth, plan, environment.Caches));

        tests.Add(Kernel("mem.alloc.native", "Allocation and release (native heap)", "Mallocs/s", ThreadingMode.SingleThread, null,
            "malloc/free pairs (NativeMemory) of 16 B – 32 KiB blocks with 4096 live blocks.",
            _ => new NativeAllocationKernel(), 1e6, AllocationParameters, new Dictionary<string, string>(), [], null));
        tests.Add(Kernel("mem.alloc.managed", "Allocation and release (.NET GC)", "Mallocs/s", ThreadingMode.SingleThread, null,
            "new byte[n] of 16 B – 32 KiB with 4096 live objects; includes garbage collection cost.",
            _ => new ManagedAllocationKernel(), 1e6, AllocationParameters, new Dictionary<string, string>(), [], null,
            allocatesByDesign: true));

        var integrityBytes = IntegrityBytes(profile, plan);
        var integrityInfo = new Dictionary<string, string>(info)
        {
            ["integrityBytes"] = integrityBytes.ToString(CultureInfo.InvariantCulture),
            ["patterns"] = string.Join(",", Enum.GetNames<IntegrityPattern>()),
        };
        tests.Add(Kernel("mem.integrity", "Memory integrity (application buffer)", "GB/s", ThreadingMode.MultiThread, null,
            "Writes and verifies seven test patterns over memory allocated by the application. Any corrupted word fails the test.",
            ctx => new MemoryIntegrityKernel(integrityBytes / ctx.WorkerCount, ctx.CancellationToken), 1e9, IntegrityParameters, integrityInfo, [], Availability));

        return tests;
    }

    /// <summary>Bytes tested by the integrity test in a benchmark run (stress tests use the whole budget).</summary>
    public static long IntegrityBytes(ExecutionProfile profile, MemoryPlan plan) => profile.Mode switch
    {
        BenchmarkMode.Quick => Math.Min(plan.BudgetBytes, 256L << 20),
        BenchmarkMode.Standard => Math.Min(plan.BudgetBytes, 512L << 20),
        _ => plan.BudgetBytes,
    };

    private static KernelTest Kernel(
        string id,
        string name,
        string unit,
        ThreadingMode threading,
        ScoreKind? scoreKind,
        string description,
        Func<KernelCreationContext, IComputeKernel> factory,
        double? divisor,
        IReadOnlyDictionary<string, string> parameters,
        IReadOnlyDictionary<string, string> info,
        IReadOnlyList<string> warnings,
        Func<EngineEnvironment, TestAvailability>? availability,
        MetricDirection direction = MetricDirection.HigherIsBetter,
        double? timePerUnitScale = null,
        double nominalSeconds = 0.1,
        bool allocatesByDesign = false)
    {
        var definition = new TestDefinition
        {
            Id = id,
            Version = 1,
            Category = BenchmarkCategory.Memory,
            Name = name,
            Unit = unit,
            Direction = direction,
            Class = WorkloadClass.Portable,
            Threading = threading,
            ScoreKind = scoreKind,
            Description = description,
        };
        var spec = new KernelSpec
        {
            Factory = factory,
            UnitDivisor = divisor ?? 1.0,
            TimePerUnitScale = timePerUnitScale,
            AllocatesByDesign = allocatesByDesign,
            Parameters = parameters,
            Info = info,
            Warnings = warnings,
        };
        return new KernelTest(definition, spec, availability, nominalSeconds);
    }

    // Fixed parameters of each work definition (part of the comparability key). The working set size itself is
    // adaptive (it follows the cache size and the memory budget) and is recorded as info.
    private const string WorkingSetRule = "max(256 MiB, 4×LLC) within budget";

    private static readonly Dictionary<string, string> Sequential = new()
    {
        ["access"] = "sequential",
        ["workingSet"] = WorkingSetRule,
    };

    private static readonly Dictionary<string, string> LatencyParameters = new()
    {
        ["access"] = "random-cycle",
        ["slotBytes"] = PointerChain.SlotBytes.ToString(CultureInfo.InvariantCulture),
        ["hopsPerRepetition"] = MemoryLatencyKernel.HopsPerRepetition.ToString(CultureInfo.InvariantCulture),
        ["workingSet"] = WorkingSetRule,
    };

    private static readonly Dictionary<string, string> RandomParameters = new()
    {
        ["access"] = "random-independent",
        ["elementBytes"] = "8",
        ["readsPerRepetition"] = MemoryRandomReadKernel.ReadsPerRepetition.ToString(CultureInfo.InvariantCulture),
        ["workingSet"] = WorkingSetRule,
    };

    private static readonly Dictionary<string, string> AllocationParameters = new()
    {
        ["liveBlocks"] = AllocationTrace.LiveBlocks.ToString(CultureInfo.InvariantCulture),
        ["maxBlockBytes"] = AllocationTrace.MaxBlockBytes.ToString(CultureInfo.InvariantCulture),
        ["operationsPerRepetition"] = AllocationTrace.OperationsPerRepetition.ToString(CultureInfo.InvariantCulture),
    };

    private static readonly Dictionary<string, string> IntegrityParameters = new()
    {
        ["patterns"] = MemoryIntegrityKernel.PatternCount.ToString(CultureInfo.InvariantCulture),
    };

    private static Dictionary<string, string> PlanInfo(MemoryPlan plan)
    {
        var info = new Dictionary<string, string>
        {
            ["workingSetBytes"] = plan.DramWorkingSetBytes.ToString(CultureInfo.InvariantCulture),
            ["budgetBytes"] = plan.BudgetBytes.ToString(CultureInfo.InvariantCulture),
            ["budgetSource"] = plan.BudgetSource,
            ["vectorBits"] = (System.Numerics.Vector<byte>.Count * 8).ToString(CultureInfo.InvariantCulture),
            ["pageSize"] = Environment.SystemPageSize.ToString(CultureInfo.InvariantCulture),
        };
        if (plan.LastLevelCacheBytes is { } llc)
        {
            info["lastLevelCacheBytes"] = llc.ToString(CultureInfo.InvariantCulture);
        }

        if (TransparentHugePages() is { } thp)
        {
            info["transparentHugePages"] = thp;
        }

        return info;
    }

    /// <summary>Linux transparent huge page policy (affects TLB behavior of large buffers).</summary>
    private static string? TransparentHugePages()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            var text = File.ReadAllText("/sys/kernel/mm/transparent_hugepage/enabled");
            var start = text.IndexOf('[', StringComparison.Ordinal);
            var end = text.IndexOf(']', StringComparison.Ordinal);
            return start >= 0 && end > start ? text[(start + 1)..end] : text.Trim();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
