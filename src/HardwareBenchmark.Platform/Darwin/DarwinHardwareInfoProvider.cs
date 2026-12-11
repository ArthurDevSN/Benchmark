using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;
using HardwareBenchmark.Platform.Common;

namespace HardwareBenchmark.Platform.Darwin;

/// <summary>
/// macOS hardware information from public interfaces: sysctl, Mach host statistics, Metal (MTLCopyAllDevices),
/// the IOKit registry (storage characteristics, platform model), IOKit power sources, CoreGraphics and NSProcessInfo.
/// Sensors that need the SMC or root (temperatures, power) are not read.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed unsafe class DarwinHardwareInfoProvider : IHardwareInfoProvider
{
    private static readonly (string Sysctl, string Name)[] ArmFeatures =
    [
        ("hw.optional.arm.FEAT_LSE", "ARMv8.1 LSE atomics"),
        ("hw.optional.arm.FEAT_CRC32", "ARMv8 CRC32"),
        ("hw.optional.arm.FEAT_SHA256", "ARMv8 SHA-256"),
        ("hw.optional.arm.FEAT_SHA512", "ARMv8.2 SHA-512"),
        ("hw.optional.arm.FEAT_SHA3", "ARMv8.2 SHA-3"),
        ("hw.optional.arm.FEAT_FP16", "ARMv8.2 FP16 (AdvSIMD)"),
        ("hw.optional.arm.FEAT_DotProd", "ARMv8.2 DotProd"),
        ("hw.optional.arm.FEAT_FHM", "ARMv8.2 FHM"),
        ("hw.optional.arm.FEAT_BF16", "BF16"),
        ("hw.optional.arm.FEAT_I8MM", "I8MM"),
        ("hw.optional.arm.FEAT_SME", "SME"),
        ("hw.optional.arm.FEAT_SME2", "SME2"),
    ];

    public string PlatformName => "macOS";

    public HardwareSnapshot Capture(CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>();
        var cpu = ReadCpu();
        cancellationToken.ThrowIfCancellationRequested();
        var gpus = ReadGpus(diagnostics);
        cancellationToken.ThrowIfCancellationRequested();
        var storage = ReadStorage();
        diagnostics.Add("Memory type, speed and modules are not exposed to applications by macOS public interfaces.");
        diagnostics.Add("Temperatures, CPU/GPU power and fan speeds need the SMC or root access (powermetrics); they are not read.");
        diagnostics.Add("Disk SMART data is not exposed by macOS public interfaces without a third-party driver.");
        return new HardwareSnapshot
        {
            CapturedAt = DateTimeOffset.UtcNow,
            Cpu = cpu,
            Gpus = gpus,
            Memory = ReadMemory(),
            Storage = storage,
            System = ReadSystem(cpu.Hypervisor is not null),
            Displays = ReadDisplays(),
            Battery = ReadBattery(),
            Power = ReadPowerState(),
            Diagnostics = diagnostics,
        };
    }

    public MemoryInfo ReadMemory()
    {
        var total = DarwinNative.SysctlLong("hw.memsize");
        var page = DarwinNative.SysctlLong("hw.pagesize") ?? 4096;
        long? available = null;
        if (total is { } t && DarwinNative.VmStatistics() is { } vm)
        {
            // "Memory Used" as Activity Monitor defines it: app memory (anonymous minus purgeable) + wired + compressed.
            var used = ((long)vm.InternalPageCount - vm.PurgeableCount + vm.WireCount + vm.CompressorPageCount) * page;
            available = Math.Clamp(t - used, 0, t);
        }

        return new MemoryInfo { TotalBytes = total, AvailableBytes = available, Source = "sysctl hw.memsize, host_statistics64" };
    }

    public PowerInfo ReadPowerState()
    {
        var source = PowerSource.Unknown;
        var blob = DarwinIOKit.IOPSCopyPowerSourcesInfo();
        if (blob != 0)
        {
            try
            {
                source = DarwinIOKit.ToManagedString(DarwinIOKit.IOPSGetProvidingPowerSourceType(blob)) switch
                {
                    "AC Power" or "UPS Power" => PowerSource.Ac,
                    "Battery Power" => PowerSource.Battery,
                    _ => PowerSource.Unknown,
                };
            }
            finally
            {
                DarwinIOKit.CFRelease(blob);
            }
        }

        var (lowPower, thermal) = ProcessInfoState();
        return new PowerInfo
        {
            Source = source,
            PowerMode = lowPower == true ? "Low Power Mode" : null,
            LowPowerMode = lowPower,
            ThermalState = thermal,
        };
    }

    /// <summary>NSProcessInfo low power mode (macOS 12+) and thermal state.</summary>
    internal static (bool? LowPower, OsThermalState Thermal) ProcessInfoState()
    {
        var pool = DarwinNative.objc_autoreleasePoolPush();
        try
        {
            var info = DarwinNative.ProcessInfo();
            bool? lowPower = DarwinNative.RespondsTo(info, "isLowPowerModeEnabled") ? DarwinNative.SendBool(info, "isLowPowerModeEnabled") : null;
            var thermal = DarwinNative.RespondsTo(info, "thermalState")
                ? DarwinNative.Send(info, "thermalState") switch
                {
                    0 => OsThermalState.Nominal,
                    1 => OsThermalState.Fair,
                    2 => OsThermalState.Serious,
                    3 => OsThermalState.Critical,
                    _ => OsThermalState.Unknown,
                }
                : OsThermalState.Unknown;
            return (lowPower, thermal);
        }
        finally
        {
            DarwinNative.objc_autoreleasePoolPop(pool);
        }
    }

    public BatteryInfo? ReadBattery()
    {
        var blob = DarwinIOKit.IOPSCopyPowerSourcesInfo();
        if (blob == 0)
        {
            return null;
        }

        var list = DarwinIOKit.IOPSCopyPowerSourcesList(blob);
        try
        {
            for (nint i = 0; list != 0 && i < DarwinIOKit.CFArrayGetCount(list); i++)
            {
                var description = DarwinIOKit.IOPSGetPowerSourceDescription(blob, DarwinIOKit.CFArrayGetValueAtIndex(list, i));
                if (DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(description, "Type")) != "InternalBattery")
                {
                    continue;
                }

                var current = DarwinIOKit.ToDouble(DarwinIOKit.DictionaryValue(description, "Current Capacity"));
                var max = DarwinIOKit.ToDouble(DarwinIOKit.DictionaryValue(description, "Max Capacity"));
                var charging = DarwinIOKit.ToBool(DarwinIOKit.DictionaryValue(description, "Is Charging"));
                var charged = DarwinIOKit.ToBool(DarwinIOKit.DictionaryValue(description, "Is Charged"));
                var state = DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(description, "Power Source State"));
                var cycles = DarwinIOKit.ServiceProperty("AppleSmartBattery", "CycleCount", DarwinIOKit.ToInt64);
                var amperage = DarwinIOKit.ServiceProperty("AppleSmartBattery", "InstantAmperage", DarwinIOKit.ToInt64)
                    ?? DarwinIOKit.ServiceProperty("AppleSmartBattery", "Amperage", DarwinIOKit.ToInt64);
                var voltage = DarwinIOKit.ServiceProperty("AppleSmartBattery", "Voltage", DarwinIOKit.ToInt64);
                double? watts = amperage is { } ma && voltage is { } mv && ma != 0 ? Math.Abs(ma * mv) / 1e6 : null;
                return new BatteryInfo
                {
                    ChargePercent = current is { } c && max is > 0 ? c / max * 100 : null,
                    State = charging == true
                        ? BatteryState.Charging
                        : charged == true ? BatteryState.Full : state == "Battery Power" ? BatteryState.Discharging : state == "AC Power" ? BatteryState.NotCharging : BatteryState.Unknown,
                    PowerDrawWatts = watts,
                    CycleCount = cycles is > 0 ? (int)cycles : null,
                };
            }

            return null;
        }
        finally
        {
            if (list != 0)
            {
                DarwinIOKit.CFRelease(list);
            }

            DarwinIOKit.CFRelease(blob);
        }
    }

    public StorageDeviceInfo? ResolveStorageDevice(string path)
    {
        var device = MountedFrom(path);
        if (device is null)
        {
            return null;
        }

        if (!device.StartsWith("/dev/disk", StringComparison.Ordinal))
        {
            return device.Contains(':', StringComparison.Ordinal) || device.StartsWith("//", StringComparison.Ordinal)
                ? new StorageDeviceInfo { Model = "Network volume", MediaType = StorageMediaType.Network, Interface = "network", Source = "statfs" }
                : null;
        }

        var physical = PhysicalDisk(device["/dev/".Length..]);
        return physical is null ? null : Describe(physical, []);
    }

    /// <summary>Cache sizes for the engine: performance-core L1D / L2 (Apple Silicon has no exposed L3).</summary>
    public CacheSizes ReadCacheSizes()
    {
        var hybrid = (DarwinNative.SysctlLong("hw.nperflevels") ?? 1) > 1;
        var prefix = hybrid || DarwinNative.SysctlLong("hw.perflevel0.l2cachesize") is not null ? "hw.perflevel0." : "hw.";
        var l3 = DarwinNative.SysctlLong("hw.l3cachesize");
        return new CacheSizes
        {
            L1DataBytes = DarwinNative.SysctlLong(prefix + "l1dcachesize") ?? DarwinNative.SysctlLong("hw.l1dcachesize"),
            L2Bytes = DarwinNative.SysctlLong(prefix + "l2cachesize") ?? DarwinNative.SysctlLong("hw.l2cachesize"),
            L3Bytes = l3 is > 0 ? l3 : null,
        };
    }

    private static CpuInfo ReadCpu()
    {
        var brand = DarwinNative.SysctlString("machdep.cpu.brand_string");
        var isArm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        var physical = (int?)DarwinNative.SysctlLong("hw.physicalcpu");
        var levels = DarwinNative.SysctlLong("hw.nperflevels") ?? 1;
        int? performance = null;
        int? efficiency = null;
        var caches = new List<CacheInfo>();
        if (levels > 1)
        {
            performance = (int?)DarwinNative.SysctlLong("hw.perflevel0.physicalcpu");
            efficiency = (int?)DarwinNative.SysctlLong("hw.perflevel1.physicalcpu");
            AddClusterCaches(caches, "hw.perflevel0.", performance, " (performance cores)");
            AddClusterCaches(caches, "hw.perflevel1.", efficiency, " (efficiency cores)");
        }
        else
        {
            AddClusterCaches(caches, DarwinNative.SysctlLong("hw.perflevel0.l2cachesize") is not null ? "hw.perflevel0." : "hw.", physical, string.Empty);
            if (DarwinNative.SysctlLong("hw.l3cachesize") is > 0 and var l3)
            {
                caches.Add(new CacheInfo(3, "Unified", l3, 1));
            }
        }

        var instructionSets = new SortedSet<string>(IsaSupport.Detect().ToNames(), StringComparer.Ordinal);
        foreach (var (sysctl, name) in ArmFeatures)
        {
            if (DarwinNative.SysctlLong(sysctl) == 1)
            {
                instructionSets.Add(name);
            }
        }

        string? hypervisor = DarwinNative.SysctlLong("kern.hv_vmm_present") == 1 ? "Virtual machine (kern.hv_vmm_present)" : null;
        if (!isArm && X86CpuId.IsSupported)
        {
            hypervisor = X86CpuId.Hypervisor() ?? hypervisor;
        }

        var baseHz = DarwinNative.SysctlLong("hw.cpufrequency");
        var maxHz = DarwinNative.SysctlLong("hw.cpufrequency_max");
        string? identification = isArm
            ? DarwinNative.SysctlLong("hw.cpufamily") is { } family ? string.Create(CultureInfo.InvariantCulture, $"CPU family 0x{(uint)family:x8}") : null
            : X86CpuId.SignatureText();
        return new CpuInfo
        {
            Vendor = isArm ? "Apple" : X86CpuId.Vendor() switch
            {
                "GenuineIntel" => "Intel",
                "AuthenticAMD" => "AMD",
                var other => other,
            },
            Model = brand,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            PhysicalCores = physical,
            LogicalProcessors = (int?)DarwinNative.SysctlLong("hw.logicalcpu") ?? Environment.ProcessorCount,
            Packages = (int?)DarwinNative.SysctlLong("hw.packages"),
            PerformanceCores = performance,
            EfficiencyCores = efficiency,
            BaseFrequencyMHz = baseHz is > 0 ? baseHz / 1e6 : null,
            MaxFrequencyMHz = maxHz is > 0 ? maxHz / 1e6 : null,
            Identification = identification,
            Caches = caches,
            InstructionSets = [.. instructionSets],
            Hypervisor = hypervisor,
            Source = "sysctl" + (!isArm && X86CpuId.IsSupported ? ", CPUID" : string.Empty),
        };
    }

    private static void AddClusterCaches(List<CacheInfo> caches, string prefix, int? cores, string suffix)
    {
        if (DarwinNative.SysctlLong(prefix + "l1dcachesize") is > 0 and var l1d)
        {
            caches.Add(new CacheInfo(1, "Data" + suffix, l1d, cores));
        }

        if (DarwinNative.SysctlLong(prefix + "l1icachesize") is > 0 and var l1i)
        {
            caches.Add(new CacheInfo(1, "Instruction" + suffix, l1i, cores));
        }

        if (DarwinNative.SysctlLong(prefix + "l2cachesize") is > 0 and var l2)
        {
            var perL2 = DarwinNative.SysctlLong(prefix + "cpusperl2");
            int? instances = cores is { } c && perL2 is > 0 ? (int)Math.Max(1, c / perL2.Value) : null;
            caches.Add(new CacheInfo(2, "Unified" + suffix, l2, instances));
        }
    }

    private static List<GpuInfo> ReadGpus(List<string> diagnostics)
    {
        var gpus = new List<GpuInfo>();
        if (!NativeLibrary.TryLoad("/System/Library/Frameworks/Metal.framework/Metal", out var metal)
            || !NativeLibrary.TryGetExport(metal, "MTLCopyAllDevices", out var copyAll))
        {
            diagnostics.Add("Metal is not available: GPUs cannot be enumerated.");
            return gpus;
        }

        var pool = DarwinNative.objc_autoreleasePoolPush();
        try
        {
            var devices = ((delegate* unmanaged<nint>)copyAll)();
            if (devices == 0)
            {
                diagnostics.Add("Metal reported no GPU.");
                return gpus;
            }

            try
            {
                var count = (long)DarwinNative.SendUInt64(devices, "count");
                for (nint i = 0; i < count; i++)
                {
                    var device = DarwinNative.Send(devices, "objectAtIndex:", i);
                    var name = DarwinNative.NSStringToString(DarwinNative.Send(device, "name"));
                    bool? unified = DarwinNative.RespondsTo(device, "hasUnifiedMemory") ? DarwinNative.SendBool(device, "hasUnifiedMemory") : null;
                    var removable = DarwinNative.RespondsTo(device, "isRemovable") && DarwinNative.SendBool(device, "isRemovable");
                    var lowPower = DarwinNative.RespondsTo(device, "isLowPower") && DarwinNative.SendBool(device, "isLowPower");
                    var workingSet = DarwinNative.RespondsTo(device, "recommendedMaxWorkingSetSize") ? (long)DarwinNative.SendUInt64(device, "recommendedMaxWorkingSetSize") : 0;
                    bool? rayTracing = DarwinNative.RespondsTo(device, "supportsRaytracing") ? DarwinNative.SendBool(device, "supportsRaytracing") : null;
                    var metal3 = DarwinNative.RespondsTo(device, "supportsFamily:") && DarwinNative.SendBool(device, "supportsFamily:", 5001); // MTLGPUFamilyMetal3
                    var (type, typeSource) = removable
                        ? (GpuType.Discrete, "Metal: removable (external GPU)")
                        : unified == true || lowPower
                            ? (GpuType.Integrated, unified == true ? "Metal: unified memory" : "Metal: low-power device")
                            : (GpuType.Discrete, "Metal: dedicated memory");
                    gpus.Add(new GpuInfo
                    {
                        Name = name,
                        Vendor = VendorFromName(name),
                        DedicatedMemoryBytes = unified == true || workingSet <= 0 ? null : workingSet,
                        SharedMemoryBytes = unified == true && workingSet > 0 ? workingSet : null,
                        Type = type,
                        TypeSource = typeSource,
                        SupportedApis = [metal3 ? "Metal 3" : "Metal"],
                        HardwareRayTracing = rayTracing,
                        RayTracingDetails = rayTracing is null ? null : rayTracing.Value ? "Metal ray tracing supported" : "Metal ray tracing not supported",
                        Source = "Metal (MTLCopyAllDevices)",
                    });
                }
            }
            finally
            {
                DarwinNative.Send(devices, "release");
            }
        }
        finally
        {
            DarwinNative.objc_autoreleasePoolPop(pool);
        }

        return gpus;
    }

    private static string? VendorFromName(string? name) => name switch
    {
        null => null,
        _ when name.StartsWith("Apple", StringComparison.Ordinal) => "Apple",
        _ when name.Contains("AMD", StringComparison.Ordinal) || name.Contains("Radeon", StringComparison.Ordinal) => "AMD",
        _ when name.Contains("Intel", StringComparison.Ordinal) => "Intel",
        _ when name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) => "NVIDIA",
        _ => null,
    };

    private sealed record PhysicalDiskInfo(string BsdName, long? Size, uint Service);

    private static List<StorageDeviceInfo> ReadStorage()
    {
        var byDisk = new Dictionary<string, (PhysicalDiskInfo Disk, List<VolumeInfo> Volumes)>(StringComparer.Ordinal);
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady
                    || drive.RootDirectory.FullName.StartsWith("/System/Volumes/", StringComparison.Ordinal) && drive.RootDirectory.FullName != "/System/Volumes/Data")
                {
                    continue;
                }

                var device = MountedFrom(drive.RootDirectory.FullName);
                if (device is null || !device.StartsWith("/dev/disk", StringComparison.Ordinal))
                {
                    continue;
                }

                var disk = PhysicalDisk(device["/dev/".Length..]);
                if (disk is null)
                {
                    continue;
                }

                if (!byDisk.TryGetValue(disk.BsdName, out var entry))
                {
                    entry = (disk, []);
                    byDisk[disk.BsdName] = entry;
                }
                else
                {
                    DarwinIOKit.IOObjectRelease(disk.Service);
                }

                entry.Volumes.Add(new VolumeInfo(drive.RootDirectory.FullName, drive.DriveFormat, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (IOException)
            {
            }
        }

        return byDisk.Values.Select(v => Describe(v.Disk, v.Volumes)).ToList();
    }

    /// <summary>Walks up the IOKit registry from a BSD device to the last whole IOMedia: the physical disk
    /// (APFS volumes live in a synthesized container disk whose physical store is a partition of that disk).</summary>
    private static PhysicalDiskInfo? PhysicalDisk(string bsdName)
    {
        var service = DarwinIOKit.IOServiceGetMatchingService(0, DarwinIOKit.IOBSDNameMatching(0, 0, bsdName));
        if (service == 0)
        {
            return null;
        }

        string? physical = null;
        long? size = null;
        var entry = service;
        for (var depth = 0; depth < 48 && entry != 0; depth++)
        {
            if (DarwinIOKit.IOObjectConformsTo(entry, "IOMedia") != 0)
            {
                var whole = DarwinIOKit.SearchProperty(entry, "Whole", parents: false);
                var name = DarwinIOKit.SearchProperty(entry, "BSD Name", parents: false);
                var length = DarwinIOKit.SearchProperty(entry, "Size", parents: false);
                if (DarwinIOKit.ToBool(whole) == true && DarwinIOKit.ToManagedString(name) is { } bsd)
                {
                    physical = bsd;
                    size = DarwinIOKit.ToInt64(length);
                }

                foreach (var value in new[] { whole, name, length })
                {
                    if (value != 0)
                    {
                        DarwinIOKit.CFRelease(value);
                    }
                }
            }

            uint parent;
            var hasParent = DarwinIOKit.IORegistryEntryGetParentEntry(entry, "IOService", &parent) == 0;
            if (entry != service)
            {
                DarwinIOKit.IOObjectRelease(entry);
            }

            entry = hasParent ? parent : 0;
        }

        if (entry != 0 && entry != service)
        {
            DarwinIOKit.IOObjectRelease(entry);
        }

        if (physical is null)
        {
            DarwinIOKit.IOObjectRelease(service);
            return null;
        }

        return new PhysicalDiskInfo(physical, size, service);
    }

    private static StorageDeviceInfo Describe(PhysicalDiskInfo disk, List<VolumeInfo> volumes)
    {
        try
        {
            var characteristics = DarwinIOKit.SearchProperty(disk.Service, "Device Characteristics", parents: true);
            var protocol = DarwinIOKit.SearchProperty(disk.Service, "Protocol Characteristics", parents: true);
            try
            {
                var product = DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(characteristics, "Product Name"))?.Trim();
                var vendor = DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(characteristics, "Vendor Name"))?.Trim();
                var medium = DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(characteristics, "Medium Type"));
                var interconnect = DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(protocol, "Physical Interconnect"));
                var location = DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(protocol, "Physical Interconnect Location"));
                var media = (interconnect, medium) switch
                {
                    ("Virtual Interface" or "Disk Image", _) => StorageMediaType.Virtual,
                    ("PCI-Express" or "PCI" or "Apple Fabric", "Solid State") => StorageMediaType.Nvme,
                    ("SD" or "Secure Digital", _) => StorageMediaType.SdCard,
                    (_, "Solid State") => StorageMediaType.Ssd,
                    (_, "Rotational") => StorageMediaType.Hdd,
                    _ => StorageMediaType.Unknown,
                };
                var model = string.Join(' ', new[] { vendor, product }.Where(s => !string.IsNullOrEmpty(s)));
                return new StorageDeviceInfo
                {
                    Model = model.Length > 0 ? model : null,
                    Vendor = string.IsNullOrEmpty(vendor) ? null : vendor,
                    DeviceName = $"/dev/{disk.BsdName}",
                    CapacityBytes = disk.Size is > 0 ? disk.Size : null,
                    MediaType = media,
                    Interface = interconnect,
                    IsRemovable = location switch
                    {
                        "External" => true,
                        "Internal" => false,
                        _ => null,
                    },
                    Volumes = volumes,
                    Source = "IOKit registry (Device / Protocol Characteristics)",
                };
            }
            finally
            {
                if (characteristics != 0)
                {
                    DarwinIOKit.CFRelease(characteristics);
                }

                if (protocol != 0)
                {
                    DarwinIOKit.CFRelease(protocol);
                }
            }
        }
        finally
        {
            DarwinIOKit.IOObjectRelease(disk.Service);
        }
    }

    /// <summary>f_mntfromname of the file system holding <paramref name="path"/> (statfs).</summary>
    private static string? MountedFrom(string path)
    {
        // struct statfs (64-bit inode layout): f_mntfromname at offset 1112, 1024 bytes; total 2168 bytes.
        var symbol = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "statfs$INODE64" : "statfs";
        if (!NativeLibrary.TryGetExport(NativeLibrary.Load("/usr/lib/libSystem.dylib"), symbol, out var statfs))
        {
            return null;
        }

        var buffer = stackalloc byte[2168];
        var utf8 = System.Text.Encoding.UTF8.GetBytes(path + "\0");
        fixed (byte* p = utf8)
        {
            if (((delegate* unmanaged<byte*, byte*, int>)statfs)(p, buffer) != 0)
            {
                return null;
            }
        }

        return Marshal.PtrToStringUTF8((nint)(buffer + 1112));
    }

    private static SystemInfo ReadSystem(bool virtualMachine)
    {
        var bootTime = DarwinNative.BootTime();
        string? product = null;
        string? manufacturer = null;
        var platform = DarwinIOKit.IOServiceGetMatchingService(0, DarwinIOKit.IOServiceMatching("IOPlatformExpertDevice"));
        if (platform != 0)
        {
            try
            {
                product = Property(platform, "product-name");
                manufacturer = Property(platform, "manufacturer");
            }
            finally
            {
                DarwinIOKit.IOObjectRelease(platform);
            }
        }

        var model = DarwinNative.SysctlString("hw.model");
        var productVersion = DarwinNative.SysctlString("kern.osproductversion");
        var build = DarwinNative.SysctlString("kern.osversion");
        return new SystemInfo
        {
            OsName = "macOS",
            OsVersion = productVersion is null ? null : build is null ? productVersion : $"{productVersion} ({build})",
            KernelVersion = DarwinNative.SysctlString("kern.osrelease") is { } release ? $"Darwin {release}" : null,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            DeviceManufacturer = manufacturer,
            DeviceModel = product is null ? model : model is null ? product : $"{product} ({model})",
            FirmwareType = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "iBoot" : "EFI",
            Uptime = bootTime is { } boot ? DateTimeOffset.UtcNow - boot : null,
            RuntimeVersion = RuntimeInfo.FrameworkDescription,
            RuntimeIdentifier = RuntimeInfo.RuntimeIdentifier,
            IsVirtualMachine = virtualMachine,
            HostName = Environment.MachineName,
        };

        static string? Property(uint entry, string key)
        {
            var value = DarwinIOKit.SearchProperty(entry, key, parents: false);
            if (value == 0)
            {
                return null;
            }

            try
            {
                return DarwinIOKit.DataToString(value) ?? DarwinIOKit.ToManagedString(value);
            }
            finally
            {
                DarwinIOKit.CFRelease(value);
            }
        }
    }

    private static List<DisplayInfo> ReadDisplays()
    {
        var displays = new List<DisplayInfo>();
        var ids = stackalloc uint[16];
        uint count = 0;
        if (DarwinIOKit.CGGetActiveDisplayList(16, ids, &count) != 0)
        {
            return displays;
        }

        for (var i = 0; i < count; i++)
        {
            var mode = DarwinIOKit.CGDisplayCopyDisplayMode(ids[i]);
            if (mode == 0)
            {
                continue;
            }

            try
            {
                var pixelWidth = (int)DarwinIOKit.CGDisplayModeGetPixelWidth(mode);
                var pixelHeight = (int)DarwinIOKit.CGDisplayModeGetPixelHeight(mode);
                var pointWidth = (double)DarwinIOKit.CGDisplayModeGetWidth(mode);
                var refresh = DarwinIOKit.CGDisplayModeGetRefreshRate(mode);
                var builtIn = DarwinIOKit.CGDisplayIsBuiltin(ids[i]) != 0;
                displays.Add(new DisplayInfo(
                    builtIn ? "Built-in display" : string.Create(CultureInfo.InvariantCulture, $"Display {ids[i]}"),
                    pixelWidth,
                    pixelHeight,
                    refresh > 0 ? refresh : null,
                    pointWidth > 0 ? pixelWidth / pointWidth : null,
                    DarwinIOKit.CGDisplayIsMain(ids[i]) != 0));
            }
            finally
            {
                DarwinIOKit.CGDisplayModeRelease(mode);
            }
        }

        return displays;
    }
}
