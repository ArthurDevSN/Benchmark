using HardwareBenchmark.Domain.Benchmarks;

namespace HardwareBenchmark.Engine.Abstractions;

public enum StressComponent
{
    Cpu,
    Memory,
    Gpu,
}

/// <summary>Creates a sustained load for one component. GPU workloads are provided by HardwareBenchmark.Engine.Gpu.</summary>
public interface IStressWorkloadSource
{
    StressComponent Component { get; }

    /// <summary>Whether the workload can run with <paramref name="options"/> (GPU: renderer, API, resolution). Cheap and side-effect free.</summary>
    TestAvailability CheckAvailability(EngineEnvironment environment, StressWorkloadOptions options);

    IStressWorkload Create(StressWorkloadOptions options, EngineEnvironment environment);
}

public sealed record StressWorkloadOptions
{
    /// <summary>Worker threads (CPU and memory workloads).</summary>
    public int Threads { get; init; } = Environment.ProcessorCount;

    /// <summary>Memory to allocate and verify (memory workload). Null = the safe budget of <see cref="Memory.MemoryPlan"/>.</summary>
    public long? MemoryBytes { get; init; }

    public bool PinThreads { get; init; }
    public GpuTestOptions Gpu { get; init; } = new();
    public Action<string>? Log { get; init; }
}

/// <summary>
/// A running load. Work and errors are cumulative counters that the stress service samples once per monitoring
/// interval: throughput = Δwork / Δtime, expressed in <see cref="Unit"/>.
/// </summary>
public interface IStressWorkload : IDisposable
{
    StressComponent Component { get; }
    string Name { get; }

    /// <summary>Throughput unit (work units per second), for example "GFLOPS" or "GB/s".</summary>
    string Unit { get; }

    /// <summary>What an error means for this workload ("wrong computation result", "corrupted memory word"...).</summary>
    string ErrorDescription { get; }

    int Threads { get; }

    /// <summary>Workload details recorded with the result (kernel, buffer sizes...).</summary>
    IReadOnlyDictionary<string, string> Info { get; }

    /// <summary>Conditions that qualify the load (for example a GPU load running on a software renderer). Complete once <see cref="Start"/> returned.</summary>
    IReadOnlyList<string> Warnings { get; }

    /// <summary>Starts the workers and returns once they run. They stop when <paramref name="cancellationToken"/> is cancelled.</summary>
    void Start(CancellationToken cancellationToken);

    /// <summary>Completes when every worker has stopped; faults if a worker failed.</summary>
    Task Completion { get; }

    StressCounters ReadCounters();
}

/// <param name="Work">Cumulative work, in units such that work per second = <see cref="IStressWorkload.Unit"/>.</param>
/// <param name="Errors">Cumulative number of detected errors (wrong results, corrupted words, mismatching frames).</param>
public readonly record struct StressCounters(double Work, long Errors);
