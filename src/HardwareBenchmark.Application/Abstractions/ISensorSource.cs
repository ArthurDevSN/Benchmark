namespace HardwareBenchmark.Application.Abstractions;

public enum SensorKind
{
    CpuUsage,
    CpuCoreUsage,
    CpuFrequency,
    CpuCoreFrequency,
    CpuTemperature,
    CpuPower,

    /// <summary>Thermal throttling events reported by the CPU since monitoring started.</summary>
    CpuThrottling,
    GpuUsage,
    GpuFrequency,
    GpuTemperature,
    GpuPower,
    GpuMemoryUsed,
    MemoryUsed,
    MemoryLoad,
    DiskRead,
    DiskWrite,
    DiskActive,
    BatteryCharge,
    BatteryPower,
    Temperature,
    FanSpeed,
}

/// <summary>A sensor discovered on this device. <paramref name="Id"/> is stable across samples and sessions.</summary>
public sealed record SensorDescriptor(string Id, string Name, SensorKind Kind, string Unit, string Source)
{
    /// <summary>Device the sensor belongs to (GPU name, disk name, thermal zone...).</summary>
    public string? Device { get; init; }

    /// <summary>Core, GPU or disk index for per-instance sensors.</summary>
    public int? Index { get; init; }

    /// <summary>High / critical threshold reported by the hardware for this sensor (temperature sensors), if any.</summary>
    public double? Limit { get; init; }
}

/// <summary>
/// Real-time sensors exposed by the platform. Discovery happens once; <see cref="Sample"/> is designed to be cheap
/// (a few file reads or counter queries) so that monitoring has a negligible overhead.
/// </summary>
public interface ISensorSource : IDisposable
{
    IReadOnlyList<SensorDescriptor> Sensors { get; }

    /// <summary>Why expected sensors are missing on this device (permissions, platform limits, virtual machine...).</summary>
    IReadOnlyList<string> Diagnostics { get; }

    /// <summary>
    /// Writes the current value of every sensor into <paramref name="values"/> (same order as <see cref="Sensors"/>).
    /// <see cref="double.NaN"/> marks a value that is unavailable for this sample (for example the first usage sample,
    /// which needs a previous reading).
    /// </summary>
    /// <param name="values">At least <see cref="Sensors"/>.Count elements.</param>
    /// <param name="enabled">
    /// Optional mask (same order as <see cref="Sensors"/>): sensors that are not enabled are not read and report NaN,
    /// which keeps the sampling overhead minimal while a benchmark is running. Empty = all sensors.
    /// </param>
    void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default);
}
