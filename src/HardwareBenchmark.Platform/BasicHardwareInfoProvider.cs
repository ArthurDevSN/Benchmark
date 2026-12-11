using System.Runtime.InteropServices;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Platform;

/// <summary>
/// Portable provider for platforms without a dedicated implementation: only what the .NET runtime itself reports.
/// Everything else stays unavailable (null) and the reason is listed in the diagnostics.
/// </summary>
public sealed class BasicHardwareInfoProvider : IHardwareInfoProvider
{
    public string PlatformName => RuntimeInformation.OSDescription;

    public HardwareSnapshot Capture(CancellationToken cancellationToken = default) => new()
    {
        CapturedAt = DateTimeOffset.UtcNow,
        Cpu = new CpuInfo
        {
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            LogicalProcessors = Environment.ProcessorCount,
            InstructionSets = IsaSupport.Detect().ToNames(),
            Source = ".NET runtime",
        },
        Memory = ReadMemory(),
        Storage = DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
            .Select(d => new StorageDeviceInfo
            {
                Volumes = [new VolumeInfo(d.RootDirectory.FullName, d.DriveFormat, d.TotalSize, d.AvailableFreeSpace)],
                Source = "DriveInfo (device unknown)",
            })
            .ToList(),
        System = new SystemInfo
        {
            OsName = RuntimeInformation.OSDescription,
            OsVersion = Environment.OSVersion.VersionString,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
            RuntimeVersion = RuntimeInfo.FrameworkDescription,
            RuntimeIdentifier = RuntimeInfo.RuntimeIdentifier,
            HostName = Environment.MachineName,
        },
        Diagnostics =
        [
            $"No hardware information provider for {RuntimeInformation.OSDescription}: only the values reported by the .NET runtime are shown.",
        ],
    };

    public MemoryInfo ReadMemory()
    {
        var total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return new MemoryInfo { TotalBytes = total > 0 ? total : null, Source = "GC memory info (memory visible to the runtime)" };
    }

    public PowerInfo ReadPowerState() => new();

    public BatteryInfo? ReadBattery() => null;

    public StorageDeviceInfo? ResolveStorageDevice(string path) => null;

    public CacheSizes ReadCacheSizes() => new();
}

/// <summary>Sensor source for platforms without sensor support: no sensors, with the reason.</summary>
public sealed class UnsupportedPlatformSensorSource : ISensorSource
{
    public IReadOnlyList<SensorDescriptor> Sensors => [];

    public IReadOnlyList<string> Diagnostics { get; } =
        [$"Real-time sensors are not implemented for {RuntimeInformation.OSDescription}."];

    public void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default)
    {
    }

    public void Dispose()
    {
    }
}
