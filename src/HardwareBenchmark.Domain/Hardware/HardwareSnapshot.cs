namespace HardwareBenchmark.Domain.Hardware;

/// <summary>
/// Hardware and system description captured from real platform APIs. Every optional value is <c>null</c> when the
/// platform does not expose it (the UI shows it as "unavailable"); values are never estimated or invented.
/// </summary>
public sealed class HardwareSnapshot
{
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;
    public CpuInfo Cpu { get; init; } = new();
    public IReadOnlyList<GpuInfo> Gpus { get; init; } = [];
    public MemoryInfo Memory { get; init; } = new();
    public IReadOnlyList<StorageDeviceInfo> Storage { get; init; } = [];
    public SystemInfo System { get; init; } = new();
    public IReadOnlyList<DisplayInfo> Displays { get; init; } = [];
    public BatteryInfo? Battery { get; init; }
    public PowerInfo Power { get; init; } = new();

    /// <summary>Non-fatal problems found while collecting information (for diagnostics).</summary>
    public IReadOnlyList<string> Diagnostics { get; init; } = [];
}

public sealed class CpuInfo
{
    public string? Vendor { get; init; }
    public string? Model { get; init; }
    public string Architecture { get; init; } = "Unknown";
    public int? PhysicalCores { get; init; }
    public int LogicalProcessors { get; init; }
    public int? Packages { get; init; }
    public int? PerformanceCores { get; init; }
    public int? EfficiencyCores { get; init; }
    public double? BaseFrequencyMHz { get; init; }
    public double? MaxFrequencyMHz { get; init; }
    public double? CurrentFrequencyMHz { get; init; }

    /// <summary>"family 6 model 173 stepping 1" style identification when available.</summary>
    public string? Identification { get; init; }

    public IReadOnlyList<CacheInfo> Caches { get; init; } = [];

    /// <summary>Instruction set extensions usable by this process (as reported by the runtime / CPU).</summary>
    public IReadOnlyList<string> InstructionSets { get; init; } = [];

    /// <summary>Hypervisor detected (for example "KVM"), which affects benchmark repeatability.</summary>
    public string? Hypervisor { get; init; }

    public string? Source { get; init; }
}

public sealed record CacheInfo(int Level, string Type, long SizeBytes, int? Instances);

public enum GpuType
{
    Unknown,
    Integrated,
    Discrete,
    Virtual,
    Software,
}

public sealed class GpuInfo
{
    public string? Name { get; init; }
    public string? Vendor { get; init; }
    public string? VendorId { get; init; }
    public string? DeviceId { get; init; }
    public string? DriverVersion { get; init; }
    public long? DedicatedMemoryBytes { get; init; }
    public long? SharedMemoryBytes { get; init; }
    public GpuType Type { get; init; }

    /// <summary>How <see cref="Type"/> was determined ("API", "heuristic: ...").</summary>
    public string? TypeSource { get; init; }

    public IReadOnlyList<string> SupportedApis { get; init; } = [];
    public string? MaxResolution { get; init; }

    /// <summary>null = could not be determined.</summary>
    public bool? HardwareRayTracing { get; init; }

    public string? RayTracingDetails { get; init; }
    public string? Source { get; init; }
}

public sealed class MemoryInfo
{
    public long? TotalBytes { get; init; }
    public long? AvailableBytes { get; init; }
    public long? UsedBytes => TotalBytes is { } total && AvailableBytes is { } available ? total - available : null;
    public string? Type { get; init; }

    /// <summary>Data rate in MT/s as reported by the firmware tables.</summary>
    public double? SpeedMTps { get; init; }

    public int? ModuleCount { get; init; }
    public int? SlotCount { get; init; }
    public IReadOnlyList<MemoryModuleInfo> Modules { get; init; } = [];
    public string? Source { get; init; }
}

public sealed record MemoryModuleInfo(string? Slot, long? CapacityBytes, string? Manufacturer, string? PartNumber, double? SpeedMTps, string? Type, string? FormFactor);

public enum StorageMediaType
{
    Unknown,
    Hdd,
    Ssd,
    Nvme,
    Emmc,
    Ufs,
    SdCard,
    Virtual,
    Network,
    Ram,
}

public sealed class StorageDeviceInfo
{
    public string? Model { get; init; }
    public string? Vendor { get; init; }
    public string? DeviceName { get; init; }
    public long? CapacityBytes { get; init; }
    public StorageMediaType MediaType { get; init; }
    public string? Interface { get; init; }
    public bool? IsRemovable { get; init; }
    public double? TemperatureCelsius { get; init; }
    public string? SmartStatus { get; init; }
    public IReadOnlyList<VolumeInfo> Volumes { get; init; } = [];
    public string? Source { get; init; }
}

public sealed record VolumeInfo(string MountPoint, string? FileSystem, long? TotalBytes, long? FreeBytes);

public sealed class SystemInfo
{
    public string? OsName { get; init; }
    public string? OsVersion { get; init; }
    public string? KernelVersion { get; init; }
    public string OsArchitecture { get; init; } = "Unknown";
    public string ProcessArchitecture { get; init; } = "Unknown";
    public string? DeviceManufacturer { get; init; }
    public string? DeviceModel { get; init; }
    public string? MotherboardVendor { get; init; }
    public string? MotherboardModel { get; init; }
    public string? FirmwareType { get; init; }
    public string? FirmwareVendor { get; init; }
    public string? FirmwareVersion { get; init; }
    public string? FirmwareDate { get; init; }
    public TimeSpan? Uptime { get; init; }
    public string? RuntimeVersion { get; init; }
    public string? RuntimeIdentifier { get; init; }
    public bool? IsVirtualMachine { get; init; }

    /// <summary>Host name. Never exported unless the user enables it in the privacy settings.</summary>
    public string? HostName { get; init; }

    /// <summary>
    /// Name and version of the operating system for display, without repeating a version the name already contains
    /// (Linux distributions report "Ubuntu 24.04.5 LTS" with version "24.04"). Null when neither is known.
    /// </summary>
    public string? OsDescription()
    {
        var name = OsName?.Trim();
        var version = OsVersion?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return string.IsNullOrEmpty(version) ? null : version;
        }

        return string.IsNullOrEmpty(version) || name.Contains(version, StringComparison.OrdinalIgnoreCase) ? name : $"{name} {version}";
    }
}

public sealed record DisplayInfo(string? Name, int Width, int Height, double? RefreshRateHz, double? ScaleFactor, bool IsPrimary);

public enum BatteryState
{
    Unknown,
    Charging,
    Discharging,
    Full,
    NotCharging,
}

public sealed class BatteryInfo
{
    public double? ChargePercent { get; init; }
    public BatteryState State { get; init; }
    public double? PowerDrawWatts { get; init; }
    public double? DesignCapacityWh { get; init; }
    public double? FullChargeCapacityWh { get; init; }
    public int? CycleCount { get; init; }
    public double? HealthPercent => DesignCapacityWh is > 0 && FullChargeCapacityWh is { } full ? full / DesignCapacityWh * 100 : null;
}

public enum PowerSource
{
    Unknown,
    Ac,
    Battery,
}

/// <summary>Thermal pressure reported by the operating system (macOS/iOS thermal state, Android thermal status).</summary>
public enum OsThermalState
{
    Unknown,
    Nominal,
    Fair,
    Serious,
    Critical,
}

public sealed class PowerInfo
{
    public PowerSource Source { get; init; }

    /// <summary>OS power plan / profile / governor, as reported by the platform.</summary>
    public string? PowerMode { get; init; }

    public bool? LowPowerMode { get; init; }
    public OsThermalState ThermalState { get; init; }
}
