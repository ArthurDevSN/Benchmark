using System.Runtime.CompilerServices;
using HardwareBenchmark.Domain.Benchmarks;

namespace HardwareBenchmark.Engine.Runtime;

public readonly record struct KernelValidation(ValidationStatus Status, string? Message)
{
    public static KernelValidation NotRun { get; } = new(ValidationStatus.NotRun, null);
    public static KernelValidation Passed { get; } = new(ValidationStatus.Passed, null);
    public static KernelValidation Unverified { get; } = new(ValidationStatus.Unverified, null);

    public static KernelValidation Failed(string message) => new(ValidationStatus.Failed, message);

    /// <summary>
    /// Failed dominates everything; an independent verification (Passed) upgrades determinism-only checks
    /// (Unverified); NotRun is neutral.
    /// </summary>
    public static KernelValidation Combine(KernelValidation a, KernelValidation b)
    {
        if (a.Status == ValidationStatus.Failed)
        {
            return a;
        }

        if (b.Status == ValidationStatus.Failed)
        {
            return b;
        }

        if (a.Status == ValidationStatus.NotRun)
        {
            return b;
        }

        if (b.Status == ValidationStatus.NotRun)
        {
            return a;
        }

        return a.Status == ValidationStatus.Passed || b.Status == ValidationStatus.Passed
            ? Passed
            : new(ValidationStatus.Unverified, a.Message ?? b.Message);
    }
}

/// <summary>A fixed amount of deterministic work that can be repeated.</summary>
public interface IComputeKernel : IDisposable
{
    /// <summary>Work units (bytes, operations, rays...) produced by one repetition. Fixed per instance.</summary>
    double WorkPerRepetition { get; }

    /// <summary>Executes <paramref name="repetitions"/> repetitions and returns the wrapping sum of their checksums.</summary>
    ulong Execute(int repetitions, CancellationToken cancellationToken);

    /// <summary>Checks the checksum returned by <see cref="Execute"/>.</summary>
    KernelValidation ValidateChecksum(ulong checksum, int repetitions);

    /// <summary>Checks the last output against an independent reference. Runs outside the timed region.</summary>
    KernelValidation ValidateOutput();
}

/// <summary>
/// Base class: every repetition performs the same work on the same input and returns the same checksum.
/// When a known answer exists (integer-exact kernels) it is used; otherwise the first observed checksum becomes
/// the determinism reference and the result is reported as <see cref="ValidationStatus.Unverified"/> unless
/// <see cref="ValidateOutput"/> confirms it independently.
/// </summary>
public abstract class ComputeKernel : IComputeKernel
{
    private ulong? _observedPerRepetition;

    public abstract double WorkPerRepetition { get; }

    /// <summary>Per-repetition checksum known in advance (exact integer kernels only).</summary>
    protected ulong? KnownAnswer { get; init; }

    public ulong Execute(int repetitions, CancellationToken cancellationToken)
    {
        ulong sum = 0;
        for (var i = 0; i < repetitions; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sum = unchecked(sum + RunOnce());
        }

        return sum;
    }

    public KernelValidation ValidateChecksum(ulong checksum, int repetitions)
    {
        if (KnownAnswer is { } known)
        {
            return checksum == unchecked(known * (ulong)repetitions)
                ? KernelValidation.Passed
                : KernelValidation.Failed($"Checksum mismatch: expected 0x{unchecked(known * (ulong)repetitions):X16}, got 0x{checksum:X16}.");
        }

        if (_observedPerRepetition is null)
        {
            if (repetitions != 1)
            {
                return KernelValidation.Unverified;
            }

            _observedPerRepetition = checksum;
            return KernelValidation.Unverified;
        }

        return checksum == unchecked(_observedPerRepetition.Value * (ulong)repetitions)
            ? KernelValidation.Unverified
            : KernelValidation.Failed("Non-deterministic result between repetitions (possible hardware instability).");
    }

    public virtual KernelValidation ValidateOutput() => KnownAnswer is null ? KernelValidation.Unverified : KernelValidation.Passed;

    /// <summary>One repetition of the work. Must not allocate managed memory (unless the spec sets <see cref="KernelSpec.AllocatesByDesign"/>).</summary>
    protected abstract ulong RunOnce();

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static ulong Mix(ulong hash, ulong value) => unchecked((hash ^ value) * 0x100000001B3UL + 0x9E3779B97F4A7C15UL);
}

/// <summary>How a multi-threaded test uses its threads.</summary>
public enum ParallelismModel
{
    /// <summary>Each worker thread owns an independent kernel instance with its own data (throughput test).</summary>
    IndependentCopies,

    /// <summary>One kernel instance splits its work across the threads (fork/join, work stealing).</summary>
    SharedWork,
}

/// <summary>Passed to kernel factories. Factories run on the worker that will execute the kernel (first-touch locality).</summary>
public sealed record KernelCreationContext(int WorkerIndex, int WorkerCount, int Threads)
{
    /// <summary>Lets long preparations (large buffers, pointer chains) stop early.</summary>
    public CancellationToken CancellationToken { get; init; }
}

/// <summary>How to build and measure the kernel of a test.</summary>
public sealed record KernelSpec
{
    public required Func<KernelCreationContext, IComputeKernel> Factory { get; init; }
    public ParallelismModel Parallelism { get; init; } = ParallelismModel.IndependentCopies;

    /// <summary>Divides work units per second to produce the metric (1e6 for MB/s, 1e9 for GFLOPS...).</summary>
    public double UnitDivisor { get; init; } = 1.0;

    /// <summary>
    /// When set, the metric is time per work unit (seconds / work × scale, e.g. 1e9 for nanoseconds) instead of
    /// throughput. Used by latency tests.
    /// </summary>
    public double? TimePerUnitScale { get; init; }

    /// <summary>The workload allocates managed memory on purpose (TPL fork/join, allocator tests): GC activity is expected.</summary>
    public bool AllocatesByDesign { get; init; }

    /// <summary>Recorded in the result; part of the comparability key.</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    /// <summary>Recorded in the result; not part of the comparability key (adaptive sizes...).</summary>
    public IReadOnlyDictionary<string, string> Info { get; init; } = new Dictionary<string, string>();

    /// <summary>Conditions known before the run that limit the meaning of the result.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
