using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Application.Stress;

public sealed record StressTestRequest
{
    public static IReadOnlyList<TimeSpan> StandardDurations { get; } =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60)];

    public required StressTestKind Kind { get; init; }
    public required TimeSpan Duration { get; init; }

    /// <summary>The user confirmed a test of <see cref="StressSafetyPolicy.ConfirmationThreshold"/> or longer.</summary>
    public bool LongRunConfirmed { get; init; }

    /// <summary>Temperature that stops the test. Null = policy default; never above the hardware limit minus the safety margin.</summary>
    public double? MaxCpuTemperatureC { get; init; }

    public double? MaxGpuTemperatureC { get; init; }

    /// <summary>CPU worker threads. Null = every logical processor.</summary>
    public int? Threads { get; init; }

    /// <summary>Memory tested by the memory workload. Null = the safe default budget.</summary>
    public long? MemoryBytes { get; init; }

    public GpuTestOptions Gpu { get; init; } = new();
    public TimeSpan SampleInterval { get; init; } = TimeSpan.FromSeconds(1);
}

public enum StressStopReason
{
    /// <summary>The user stopped the test.</summary>
    UserRequest,

    /// <summary>The application lost focus, went to the background or the system is suspending.</summary>
    ApplicationInactive,
}

/// <summary>Live state of a stress test.</summary>
public sealed record StressProgress
{
    public TimeSpan Elapsed { get; init; }
    public TimeSpan Duration { get; init; }
    public double Fraction { get; init; }
    public IReadOnlyList<StressWorkloadProgress> Workloads { get; init; } = [];
    public long Errors { get; init; }
    public double? CpuTemperatureC { get; init; }
    public double? GpuTemperatureC { get; init; }
    public double? CpuFrequencyMHz { get; init; }
    public double? CpuUsagePercent { get; init; }
    public double? CpuPowerW { get; init; }
    public OsThermalState ThermalState { get; init; }
    public string? Message { get; init; }
}

public sealed record StressWorkloadProgress(string Name, string Unit, double Throughput, long Errors);

/// <summary>The safety policy refused to start the test.</summary>
public sealed class StressTestRejectedException(string message) : InvalidOperationException(message);
