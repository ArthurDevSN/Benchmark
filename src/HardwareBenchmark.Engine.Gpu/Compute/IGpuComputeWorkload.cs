using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Gpu.Rendering;

namespace HardwareBenchmark.Engine.Gpu.Compute;

/// <summary>
/// A GPU workload measured in steps rather than frames (compute dispatches, transfers). The test batches several
/// steps between fences so that the synchronization cost stays negligible.
/// </summary>
internal interface IGpuComputeWorkload : IDisposable
{
    IReadOnlyDictionary<string, string> Info { get; }

    /// <summary>Parameters that define the work (part of the comparability key), for example the body count.</summary>
    IReadOnlyDictionary<string, string> Parameters { get; }

    /// <summary>Work of one step, in the base quantity of the result unit (interactions, bytes...).</summary>
    double WorkPerStep { get; }

    /// <summary>Divisor from work per second to the result unit (1e9 for "G.../s" and GB/s).</summary>
    double UnitDivisor { get; }

    /// <summary>Creates the programs and buffers. Untimed.</summary>
    void Initialize(GpuDevice device);

    /// <summary>Restores the initial data, so that validation always starts from the same state.</summary>
    void Reset();

    /// <summary>Records one step (no synchronization).</summary>
    void Step();

    /// <summary>Checks the state after <see cref="Reset"/> + one <see cref="Step"/> (the GPU has finished). Untimed.</summary>
    ComputeCheck Validate();

    /// <summary>Additional metrics measured or derived after the main measurement (untimed for the main metric).</summary>
    IReadOnlyList<SecondaryMetric> ExtraMetrics(double primaryValue, CancellationToken cancellationToken);
}

/// <param name="Hash">Hash of the checked data: identical before and after the measurement when the GPU is deterministic.</param>
internal sealed record ComputeCheck(ValidationStatus Status, string Message, string Hash);
