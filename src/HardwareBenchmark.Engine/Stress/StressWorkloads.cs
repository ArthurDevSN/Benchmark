using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Cpu.Kernels;
using HardwareBenchmark.Engine.Memory;
using HardwareBenchmark.Engine.Memory.Kernels;

namespace HardwareBenchmark.Engine.Stress;

/// <summary>
/// CPU load: every worker multiplies 256×256 single precision matrices with the portable SIMD kernel (the hottest
/// sustained path of the vector units). Every result is compared with the worker's first result, and every 64th
/// result is also verified independently in double precision: any difference is a computation error.
/// </summary>
public sealed class CpuStressWorkload : ThreadedStressWorkload
{
    private const int IndependentCheckInterval = 64;

    public CpuStressWorkload(int threads, bool pinThreads = false, Action<string>? log = null)
        : base(threads, pinThreads, log)
    {
        Info = new Dictionary<string, string>
        {
            ["kernel"] = "SGEMM 256³ FP32 (Vector<T>)",
            ["threads"] = threads.ToString(CultureInfo.InvariantCulture),
            ["vectorBits"] = (System.Numerics.Vector<byte>.Count * 8).ToString(CultureInfo.InvariantCulture),
            ["verification"] = "bit-exact repeat + sampled FP64 recomputation every 64 products",
        };
    }

    public override StressComponent Component => StressComponent.Cpu;
    public override string Name => "CPU (FP32 matrix multiplication)";
    public override string Unit => "GFLOPS";
    public override string ErrorDescription => "Matrix product different from the reference result";
    public override IReadOnlyDictionary<string, string> Info { get; }

    protected override void RunWorker(WorkerContext context)
    {
        using var kernel = new SgemmKernel();
        var reference = kernel.Execute(1, context.Token);
        var initial = kernel.ValidateOutput();
        context.SignalReady(kernel.WorkPerRepetition / 1e9);
        if (initial.Status == ValidationStatus.Failed)
        {
            context.Completed(1);
        }

        var count = 0;
        while (!context.IsStopping)
        {
            var checksum = kernel.Execute(1, CancellationToken.None);
            long errors = checksum == reference ? 0 : 1;
            if (++count % IndependentCheckInterval == 0 && kernel.ValidateOutput().Status == ValidationStatus.Failed)
            {
                errors++;
            }

            context.Completed(errors);
        }
    }
}

/// <summary>
/// Memory load: workers write and verify seven test patterns over buffers allocated by the application. Every
/// corrupted 64-bit word is counted. Throughput counts bytes written plus bytes verified.
/// </summary>
public sealed class MemoryStressWorkload : ThreadedStressWorkload
{
    private readonly long _bytesPerThread;

    public MemoryStressWorkload(long totalBytes, int threads, bool pinThreads = false, Action<string>? log = null)
        : base(threads, pinThreads, log)
    {
        _bytesPerThread = Math.Max(4L << 20, totalBytes / threads / (4L << 20) * (4L << 20));
        Info = new Dictionary<string, string>
        {
            ["bytes"] = (_bytesPerThread * threads).ToString(CultureInfo.InvariantCulture),
            ["threads"] = threads.ToString(CultureInfo.InvariantCulture),
            ["patterns"] = string.Join(",", Enum.GetNames<IntegrityPattern>()),
        };
    }

    public long TotalBytes => _bytesPerThread * Threads;

    public override StressComponent Component => StressComponent.Memory;
    public override string Name => "Memory (pattern write and verify)";
    public override string Unit => "GB/s";
    public override string ErrorDescription => "Corrupted 64-bit memory word";
    public override IReadOnlyDictionary<string, string> Info { get; }

    protected override void RunWorker(WorkerContext context)
    {
        // Work is counted in MiB written or verified, as the kernel progresses (a pass over a large buffer takes
        // seconds: counting whole passes would make the throughput curve jump between 0 and several times its value).
        const long Unit = 1L << 20;
        using var kernel = new MemoryIntegrityKernel(_bytesPerThread, context.Token);
        context.SignalReady(Unit / 1e9);
        long pending = 0;
        Action<long> progress = bytes =>
        {
            pending += bytes;
            context.AddWork(pending / Unit);
            pending %= Unit;
        };
        var patterns = Enum.GetValues<IntegrityPattern>();
        while (!context.IsStopping)
        {
            foreach (var pattern in patterns)
            {
                if (context.IsStopping)
                {
                    return;
                }

                context.AddErrors(kernel.RunPattern(pattern, progress));
            }
        }
    }
}

public sealed class CpuStressWorkloadSource : IStressWorkloadSource
{
    public StressComponent Component => StressComponent.Cpu;

    public TestAvailability CheckAvailability(EngineEnvironment environment, StressWorkloadOptions options) => TestAvailability.Supported;

    public IStressWorkload Create(StressWorkloadOptions options, EngineEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        var threads = Math.Clamp(options.Threads, 1, environment.LogicalProcessors);
        return new CpuStressWorkload(threads, options.PinThreads, options.Log);
    }
}

/// <summary>
/// Memory stress sizing: by default the safe budget of <see cref="MemoryPlan"/> (25 % of available memory, capped);
/// an explicit size is limited to half of the available memory so the system never runs out of memory.
/// </summary>
public sealed class MemoryStressWorkloadSource : IStressWorkloadSource
{
    public const long MobileMaxBytes = 1L << 30;

    public StressComponent Component => StressComponent.Memory;

    public TestAvailability CheckAvailability(EngineEnvironment environment, StressWorkloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var plan = MemoryPlan.Create(environment, ExecutionProfile.Standard);
        return plan.IsSufficient ? TestAvailability.Supported : TestAvailability.Unsupported(plan.InsufficientReason);
    }

    public static long MaxBytes(EngineEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var available = environment.AvailableMemoryBytes ?? (environment.TotalMemoryBytes / 4);
        var max = available / 2;
        return environment.IsMobile ? Math.Min(max, MobileMaxBytes) : max;
    }

    public IStressWorkload Create(StressWorkloadOptions options, EngineEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        var plan = MemoryPlan.Create(environment, ExecutionProfile.Standard);
        var bytes = options.MemoryBytes is { } requested ? Math.Min(requested, MaxBytes(environment)) : plan.BudgetBytes;
        bytes = Math.Max(MemoryPlan.MinimumBudgetBytes, bytes);
        var threads = Math.Clamp(options.Threads, 1, environment.LogicalProcessors);
        return new MemoryStressWorkload(bytes, threads, options.PinThreads, options.Log);
    }
}
