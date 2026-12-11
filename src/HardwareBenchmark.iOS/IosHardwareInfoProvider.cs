using System.Globalization;
using System.Runtime.InteropServices;
using Foundation;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;
using Metal;
using ObjCRuntime;
using UIKit;

namespace HardwareBenchmark.iOS;

/// <summary>Names UIKit reports for the device; read once on the main thread at launch.</summary>
internal sealed record IosDeviceNames(string? SystemName, string? SystemVersion, string? Model);

/// <summary>
/// iOS hardware information from public interfaces only: sysctl (core counts, caches, model identifier),
/// <see cref="NSProcessInfo"/> (memory, thermal state, Low Power Mode), os_proc_available_memory, Metal (GPU name)
/// and <see cref="UIDevice"/> (battery). iOS does not expose the processor name, clocks, temperatures or power to
/// apps; those stay unavailable instead of being looked up in a model table.
/// </summary>
internal sealed class IosHardwareInfoProvider : IHardwareInfoProvider
{
    private readonly IosBatteryMonitor _battery;
    private readonly IosDeviceNames _names;

    public IosHardwareInfoProvider(IosBatteryMonitor battery, IosDeviceNames names)
    {
        _battery = battery ?? throw new ArgumentNullException(nameof(battery));
        _names = names ?? throw new ArgumentNullException(nameof(names));
    }

    public string PlatformName => _names.SystemName ?? "iOS";

    private static bool IsSimulator => Runtime.Arch == Arch.SIMULATOR;

    /// <summary>Must run on the main thread (UIKit).</summary>
    public static IosDeviceNames ReadDeviceNames()
    {
        UIApplication.EnsureUIThread();
        var device = UIDevice.CurrentDevice;
        return new IosDeviceNames(device.SystemName, device.SystemVersion, device.Model);
    }

    public HardwareSnapshot Capture(CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>
        {
            "iOS does not give apps the processor name, clock frequencies, temperatures or power draw without private interfaces: they are shown as unavailable.",
            "Memory type and speed, the storage device model and SMART data are not exposed by iOS.",
            "Available memory is what iOS still lets this app allocate (os_proc_available_memory), not the free memory of the whole device.",
        };
        if (IsSimulator)
        {
            diagnostics.Add("Running in the iOS Simulator: the measurements describe the Mac that runs it, not an iOS device.");
        }

        var cpu = ReadCpu();
        cancellationToken.ThrowIfCancellationRequested();
        return new HardwareSnapshot
        {
            CapturedAt = DateTimeOffset.UtcNow,
            Cpu = cpu,
            Gpus = ReadGpus(diagnostics),
            Memory = ReadMemory(),
            Storage = Volume(Path.GetTempPath()) is { } volume ? [volume] : [],
            System = ReadSystem(),
            Battery = ReadBattery(),
            Power = ReadPowerState(),
            Diagnostics = diagnostics,
        };
    }

    public MemoryInfo ReadMemory()
    {
        var total = NSProcessInfo.ProcessInfo.PhysicalMemory;
        var available = IosNative.os_proc_available_memory();
        return new MemoryInfo
        {
            TotalBytes = total > 0 ? (long)total : null,
            AvailableBytes = available > 0 ? (long)available : null,
            Source = "NSProcessInfo.physicalMemory, os_proc_available_memory (memory this app may still use)",
        };
    }

    public PowerInfo ReadPowerState()
    {
        var info = NSProcessInfo.ProcessInfo;
        var lowPower = info.LowPowerModeEnabled;
        return new PowerInfo
        {
            Source = _battery.State switch
            {
                UIDeviceBatteryState.Unplugged => PowerSource.Battery,
                UIDeviceBatteryState.Charging or UIDeviceBatteryState.Full => PowerSource.Ac,
                _ => PowerSource.Unknown,
            },
            PowerMode = lowPower ? "Low Power Mode" : null,
            LowPowerMode = lowPower,
            ThermalState = info.ThermalState switch
            {
                NSProcessInfoThermalState.Nominal => OsThermalState.Nominal,
                NSProcessInfoThermalState.Fair => OsThermalState.Fair,
                NSProcessInfoThermalState.Serious => OsThermalState.Serious,
                NSProcessInfoThermalState.Critical => OsThermalState.Critical,
                _ => OsThermalState.Unknown,
            },
        };
    }

    public BatteryInfo? ReadBattery()
    {
        var state = _battery.State;
        var charge = _battery.ChargePercent;
        if (state == UIDeviceBatteryState.Unknown && charge is null)
        {
            return null;
        }

        return new BatteryInfo
        {
            ChargePercent = charge,
            State = state switch
            {
                UIDeviceBatteryState.Unplugged => BatteryState.Discharging,
                UIDeviceBatteryState.Charging => BatteryState.Charging,
                UIDeviceBatteryState.Full => BatteryState.Full,
                _ => BatteryState.Unknown,
            },
        };
    }

    public StorageDeviceInfo? ResolveStorageDevice(string path) => Volume(path);

    /// <summary>Cache sizes for the engine: performance-core L1D / L2 (Apple chips expose no L3 to apps).</summary>
    public CacheSizes ReadCacheSizes()
    {
        var prefix = (IosNative.SysctlLong("hw.nperflevels") ?? 1) > 1 || IosNative.SysctlLong("hw.perflevel0.l2cachesize") is not null ? "hw.perflevel0." : "hw.";
        var l3 = IosNative.SysctlLong("hw.l3cachesize");
        return new CacheSizes
        {
            L1DataBytes = IosNative.SysctlLong(prefix + "l1dcachesize") ?? IosNative.SysctlLong("hw.l1dcachesize"),
            L2Bytes = IosNative.SysctlLong(prefix + "l2cachesize") ?? IosNative.SysctlLong("hw.l2cachesize"),
            L3Bytes = l3 is > 0 ? l3 : null,
        };
    }

    private static CpuInfo ReadCpu()
    {
        var physical = (int?)IosNative.SysctlLong("hw.physicalcpu");
        int? performance = null;
        int? efficiency = null;
        var caches = new List<CacheInfo>();
        if ((IosNative.SysctlLong("hw.nperflevels") ?? 1) > 1)
        {
            performance = (int?)IosNative.SysctlLong("hw.perflevel0.physicalcpu");
            efficiency = (int?)IosNative.SysctlLong("hw.perflevel1.physicalcpu");
            AddClusterCaches(caches, "hw.perflevel0.", performance, " (performance cores)");
            AddClusterCaches(caches, "hw.perflevel1.", efficiency, " (efficiency cores)");
        }
        else
        {
            AddClusterCaches(caches, "hw.", physical, string.Empty);
        }

        return new CpuInfo
        {
            // Every iOS device runs on an Apple chip; the simulator runs on the Mac's processor, which is not named here.
            Vendor = IsSimulator ? null : "Apple",
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            PhysicalCores = physical,
            LogicalProcessors = (int?)IosNative.SysctlLong("hw.logicalcpu") ?? Environment.ProcessorCount,
            PerformanceCores = performance,
            EfficiencyCores = efficiency,
            Identification = IosNative.SysctlLong("hw.cpufamily") is { } family ? string.Create(CultureInfo.InvariantCulture, $"CPU family 0x{(uint)family:x8}") : null,
            Caches = caches,
            InstructionSets = IsaSupport.Detect().ToNames(),
            Hypervisor = IsSimulator ? "iOS Simulator" : null,
            Source = "sysctl",
        };
    }

    private static void AddClusterCaches(List<CacheInfo> caches, string prefix, int? cores, string suffix)
    {
        if (IosNative.SysctlLong(prefix + "l1dcachesize") is > 0 and var l1d)
        {
            caches.Add(new CacheInfo(1, "Data" + suffix, l1d, cores));
        }

        if (IosNative.SysctlLong(prefix + "l1icachesize") is > 0 and var l1i)
        {
            caches.Add(new CacheInfo(1, "Instruction" + suffix, l1i, cores));
        }

        if (IosNative.SysctlLong(prefix + "l2cachesize") is > 0 and var l2)
        {
            var perL2 = IosNative.SysctlLong(prefix + "cpusperl2");
            int? instances = cores is { } c && perL2 is > 0 ? (int)Math.Max(1, c / perL2.Value) : null;
            caches.Add(new CacheInfo(2, "Unified" + suffix, l2, instances));
        }
    }

    private static List<GpuInfo> ReadGpus(List<string> diagnostics)
    {
        using var device = MTLDevice.SystemDefault;
        if (device is null)
        {
            diagnostics.Add("Metal reported no GPU.");
            return [];
        }

        return
        [
            new GpuInfo
            {
                Name = device.Name,
                Vendor = "Apple",
                // Memory Metal recommends the app's GPU work stays within, out of the shared system memory (the .NET
                // binding exposes it from iOS 17).
                SharedMemoryBytes = OperatingSystem.IsIOSVersionAtLeast(17) && device.RecommendedMaxWorkingSetSize > 0
                    ? (long)device.RecommendedMaxWorkingSetSize
                    : null,
                Type = GpuType.Integrated,
                TypeSource = "API (Metal: unified memory)",
                SupportedApis = ["Metal"],
                Source = "Metal (MTLCreateSystemDefaultDevice)",
            },
        ];
    }

    private SystemInfo ReadSystem()
    {
        // The simulator reports the Mac's architecture as hw.machine; Xcode passes the simulated model separately.
        var machine = IsSimulator
            ? Environment.GetEnvironmentVariable("SIMULATOR_MODEL_IDENTIFIER") ?? IosNative.SysctlString("hw.machine")
            : IosNative.SysctlString("hw.machine");
        return new SystemInfo
        {
            OsName = _names.SystemName ?? "iOS",
            OsVersion = _names.SystemVersion,
            KernelVersion = IosNative.SysctlString("kern.osrelease"),
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            DeviceManufacturer = "Apple",
            DeviceModel = (_names.Model, machine) switch
            {
                ({ } model, { } id) => $"{model} ({id})",
                (var model, var id) => model ?? id,
            },
            Uptime = TimeSpan.FromSeconds(NSProcessInfo.ProcessInfo.SystemUptime),
            RuntimeVersion = RuntimeInfo.FrameworkDescription,
            RuntimeIdentifier = RuntimeInfo.RuntimeIdentifier,
            IsVirtualMachine = IsSimulator ? true : null,
        };
    }

    /// <summary>Capacity and free space of the volume that holds <paramref name="path"/> (iOS names no device).</summary>
    private static StorageDeviceInfo? Volume(string path)
    {
        try
        {
            var drive = new DriveInfo(path);
            return new StorageDeviceInfo
            {
                CapacityBytes = drive.TotalSize,
                Volumes = [new VolumeInfo(drive.RootDirectory.FullName, drive.DriveFormat, drive.TotalSize, drive.AvailableFreeSpace)],
                Source = "statfs (the app's volume)",
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
