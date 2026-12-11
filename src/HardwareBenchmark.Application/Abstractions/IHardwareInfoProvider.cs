using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Application.Abstractions;

/// <summary>
/// Reads hardware and system information from public operating system interfaces. Implementations never invent
/// values: anything the platform does not expose is left <c>null</c> and, when useful, explained in
/// <see cref="HardwareSnapshot.Diagnostics"/>.
/// </summary>
public interface IHardwareInfoProvider
{
    /// <summary>Platform name used in diagnostics ("Linux", "Windows", "macOS"...).</summary>
    string PlatformName { get; }

    /// <summary>Full description. Can take up to a few seconds (WMI queries, device enumeration).</summary>
    HardwareSnapshot Capture(CancellationToken cancellationToken = default);

    /// <summary>Cheap: total / available physical memory (used to size memory tests safely).</summary>
    MemoryInfo ReadMemory();

    /// <summary>Cheap: power source, power mode and OS thermal state (start/end of runs, stress safety policy).</summary>
    PowerInfo ReadPowerState();

    /// <summary>Cheap: battery state, or <c>null</c> when the device has no battery or it cannot be read.</summary>
    BatteryInfo? ReadBattery();

    /// <summary>Physical device that stores <paramref name="path"/>, or <c>null</c> when it cannot be determined.</summary>
    StorageDeviceInfo? ResolveStorageDevice(string path);

    /// <summary>Data cache sizes used to size the memory tests (L1/L2 per core, last level in total); null when unknown.</summary>
    CacheSizes ReadCacheSizes();
}
