using System.Buffers.Binary;
using System.Globalization;
using System.Management;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;
using HardwareBenchmark.Platform.Common;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HardwareBenchmark.Platform.Windows;

/// <summary>
/// Windows hardware information from documented APIs that need no administrator rights: the registry hardware
/// description, GetLogicalProcessorInformationEx, CallNtPowerInformation, DXGI / Direct3D 12, storage IOCTLs issued
/// on handles opened without data access, EnumDisplaySettings, GetSystemPowerStatus and WMI (memory modules and
/// battery capacity only).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class WindowsHardwareInfoProvider : IHardwareInfoProvider
{
    private static readonly string[] PlaceholderValues =
    [
        "To Be Filled By O.E.M.", "Default string", "System Product Name", "System manufacturer", "Not Applicable",
        "Not Specified", "None", "N/A", "0123456789", "Unknown", "OEM", "O.E.M.", "Type1ProductConfigId", "Base Board Product Name",
    ];

    private readonly Lock _gate = new();
    private List<StorageDeviceInfo>? _disks;

    public string PlatformName => "Windows";

    public HardwareSnapshot Capture(CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>();
        var cpu = ReadCpu();
        cancellationToken.ThrowIfCancellationRequested();
        var gpus = WindowsGpus.Enumerate(diagnostics).Select(a => a.Info).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        var memory = ReadMemoryWithModules(diagnostics);
        cancellationToken.ThrowIfCancellationRequested();
        var storage = ReadDisks(refresh: true);
        diagnostics.Add("Disk SMART attributes and temperatures need administrator rights on Windows; they are not read.");
        diagnostics.Add("CPU temperature and power on Windows need a kernel driver; the application does not install one.");
        return new HardwareSnapshot
        {
            CapturedAt = DateTimeOffset.UtcNow,
            Cpu = cpu,
            Gpus = gpus,
            Memory = memory,
            Storage = storage,
            System = ReadSystem(cpu.Hypervisor),
            Displays = ReadDisplays(),
            Battery = ReadBattery(),
            Power = ReadPowerState(),
            Diagnostics = diagnostics,
        };
    }

    public MemoryInfo ReadMemory()
    {
        var status = new WindowsNative.MemoryStatusEx { Length = (uint)sizeof(WindowsNative.MemoryStatusEx) };
        return WindowsNative.GlobalMemoryStatusEx(ref status)
            ? new MemoryInfo { TotalBytes = (long)status.TotalPhys, AvailableBytes = (long)status.AvailPhys, Source = "GlobalMemoryStatusEx" }
            : new MemoryInfo { Source = "GlobalMemoryStatusEx (failed)" };
    }

    public PowerInfo ReadPowerState()
    {
        WindowsNative.GetSystemPowerStatus(out var status);
        return new PowerInfo
        {
            Source = status.AcLineStatus switch
            {
                1 => PowerSource.Ac,
                0 => PowerSource.Battery,
                _ => PowerSource.Unknown,
            },
            PowerMode = PowerMode(),
            LowPowerMode = status.SystemStatusFlag == 1,
            ThermalState = OsThermalState.Unknown,
        };
    }

    public BatteryInfo? ReadBattery()
    {
        if (!WindowsNative.GetSystemPowerStatus(out var status) || (status.BatteryFlag & 128) != 0 || status.BatteryFlag == 255)
        {
            return null; // no system battery (desktop) or unknown
        }

        var state = (status.BatteryFlag & 8) != 0
            ? BatteryState.Charging
            : status.AcLineStatus == 0
                ? BatteryState.Discharging
                : status.BatteryLifePercent == 100 ? BatteryState.Full : BatteryState.NotCharging;

        double? design = null;
        double? full = null;
        int? cycles = null;
        double? power = null;
        try
        {
            design = WmiFirst(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity") is { } d ? Convert.ToDouble(d, CultureInfo.InvariantCulture) / 1000 : null;
            full = WmiFirst(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity") is { } f ? Convert.ToDouble(f, CultureInfo.InvariantCulture) / 1000 : null;
            cycles = WmiFirst(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount", "CycleCount") is { } c ? Convert.ToInt32(c, CultureInfo.InvariantCulture) : null;
            var rate = WmiFirst(@"root\WMI", "SELECT DischargeRate, ChargeRate FROM BatteryStatus", state == BatteryState.Charging ? "ChargeRate" : "DischargeRate");
            power = rate is null ? null : Convert.ToDouble(rate, CultureInfo.InvariantCulture) / 1000;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException or FormatException)
        {
            // Battery capacity classes are optional (some firmware does not implement them).
        }

        return new BatteryInfo
        {
            ChargePercent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : null,
            State = state,
            PowerDrawWatts = power is > 0 ? power : null,
            DesignCapacityWh = design is > 0 ? design : null,
            FullChargeCapacityWh = full is > 0 ? full : null,
            CycleCount = cycles is > 0 ? cycles : null,
        };
    }

    public StorageDeviceInfo? ResolveStorageDevice(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        DriveInfo drive;
        try
        {
            drive = new DriveInfo(root);
            if (drive.DriveType == DriveType.Network || root.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return new StorageDeviceInfo { Model = "Network share", MediaType = StorageMediaType.Network, Interface = "network", Source = "DriveInfo" };
            }

            if (drive.DriveType == DriveType.Ram)
            {
                return new StorageDeviceInfo { Model = "RAM disk", MediaType = StorageMediaType.Ram, Interface = "memory", Source = "DriveInfo" };
            }
        }
        catch (ArgumentException)
        {
            return null;
        }

        var diskNumber = DiskNumberOfVolume(root);
        return diskNumber is null ? null : ReadDisks(refresh: false).FirstOrDefault(d => d.DeviceName == $@"\\.\PhysicalDrive{diskNumber}");
    }

    /// <summary>Cache sizes for the engine (L1 data and L2 per core, last level in total).</summary>
    public CacheSizes ReadCacheSizes()
    {
        var caches = ReadProcessorTopology().Caches;
        long? Size(int level) => caches.Where(c => c.Level == level && c.Type != "Instruction").Select(c => (long?)c.SizeBytes).FirstOrDefault();
        var last = caches.Where(c => c.Level >= 3 && c.Type != "Instruction").OrderByDescending(c => c.Level).FirstOrDefault();
        return new CacheSizes { L1DataBytes = Size(1), L2Bytes = Size(2), L3Bytes = last is null ? null : last.SizeBytes * (last.Instances ?? 1) };
    }

    private sealed record Topology(int? Cores, int? Packages, int Logical, int? PerformanceCores, int? EfficiencyCores, List<CacheInfo> Caches);

    private static Topology ReadProcessorTopology()
    {
        uint length = 0;
        WindowsNative.GetLogicalProcessorInformationEx(WindowsNative.RelationAll, null, ref length);
        if (length == 0)
        {
            return new Topology(null, null, Environment.ProcessorCount, null, null, []);
        }

        var buffer = new byte[length];
        fixed (byte* start = buffer)
        {
            if (!WindowsNative.GetLogicalProcessorInformationEx(WindowsNative.RelationAll, start, ref length))
            {
                return new Topology(null, null, Environment.ProcessorCount, null, null, []);
            }
        }

        var cores = new List<(byte EfficiencyClass, int Threads)>();
        var packages = 0;
        var caches = new Dictionary<(int Level, string Type), (long Size, int Count)>();
        var offset = 0;
        while (offset + 8 <= length)
        {
            var record = buffer.AsSpan(offset);
            var relationship = BinaryPrimitives.ReadInt32LittleEndian(record);
            var size = BinaryPrimitives.ReadInt32LittleEndian(record[4..]);
            if (size <= 0)
            {
                break;
            }

            switch (relationship)
            {
                case WindowsNative.RelationProcessorCore:
                {
                    // PROCESSOR_RELATIONSHIP: Flags, EfficiencyClass, Reserved[20], GroupCount, GROUP_AFFINITY[] (16 bytes each on 64-bit).
                    var efficiencyClass = record[9];
                    var groupCount = BinaryPrimitives.ReadUInt16LittleEndian(record[30..]);
                    var threads = 0;
                    for (var g = 0; g < groupCount; g++)
                    {
                        threads += BitOperations.PopCount(BinaryPrimitives.ReadUInt64LittleEndian(record[(32 + (g * 16))..]));
                    }

                    cores.Add((efficiencyClass, threads));
                    break;
                }

                case WindowsNative.RelationProcessorPackage:
                    packages++;
                    break;
                case WindowsNative.RelationCache:
                {
                    // CACHE_RELATIONSHIP: Level, Associativity, LineSize, CacheSize, Type.
                    var level = record[8];
                    var cacheSize = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
                    var type = BinaryPrimitives.ReadInt32LittleEndian(record[16..]) switch
                    {
                        0 => "Unified",
                        1 => "Instruction",
                        2 => "Data",
                        _ => "Trace",
                    };
                    var key = (level, type);
                    caches[key] = caches.TryGetValue(key, out var existing) ? (existing.Size, existing.Count + 1) : (cacheSize, 1);
                    break;
                }
            }

            offset += size;
        }

        int? performance = null;
        int? efficiency = null;
        if (cores.Select(c => c.EfficiencyClass).Distinct().Count() > 1)
        {
            // Higher EfficiencyClass = higher performance (documented for PROCESSOR_RELATIONSHIP).
            var top = cores.Max(c => c.EfficiencyClass);
            performance = cores.Count(c => c.EfficiencyClass == top);
            efficiency = cores.Count - performance;
        }

        var logical = cores.Sum(c => c.Threads);
        return new Topology(
            cores.Count > 0 ? cores.Count : null,
            packages > 0 ? packages : null,
            logical > 0 ? logical : Environment.ProcessorCount,
            performance,
            efficiency,
            caches.OrderBy(c => c.Key.Level).ThenBy(c => c.Key.Type, StringComparer.Ordinal)
                .Select(c => new CacheInfo(c.Key.Level, c.Key.Type, c.Value.Size, c.Value.Count)).ToList());
    }

    private static CpuInfo ReadCpu()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        var registryName = (key?.GetValue("ProcessorNameString") as string)?.Trim();
        var registryVendor = key?.GetValue("VendorIdentifier") as string;
        var topology = ReadProcessorTopology();

        double? baseMhz = null;
        var count = Environment.ProcessorCount;
        var info = new WindowsNative.ProcessorPowerInformation[count];
        fixed (WindowsNative.ProcessorPowerInformation* p = info)
        {
            if (WindowsNative.CallNtPowerInformation(WindowsNative.ProcessorInformation, null, 0, p, (uint)(count * sizeof(WindowsNative.ProcessorPowerInformation))) == 0)
            {
                baseMhz = info.Max(i => i.MaxMhz) is var max and > 0 ? max : null;
            }
        }

        string? hypervisor = null;
        string? vendor = registryVendor;
        var model = registryName;
        var identification = key?.GetValue("Identifier") as string;
        if (X86CpuId.IsSupported)
        {
            vendor = X86CpuId.Vendor() ?? vendor;
            model = X86CpuId.Brand() ?? model;
            identification = X86CpuId.SignatureText() ?? identification;
            hypervisor = X86CpuId.Hypervisor();
            if (hypervisor is not null && X86CpuId.IsHyperVRootPartition())
            {
                hypervisor = "Microsoft Hyper-V (this system is the host partition: Hyper-V or virtualization-based security is enabled)";
            }
        }

        return new CpuInfo
        {
            Vendor = vendor switch
            {
                "GenuineIntel" => "Intel",
                "AuthenticAMD" => "AMD",
                _ => vendor,
            },
            Model = model,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            PhysicalCores = topology.Cores,
            LogicalProcessors = topology.Logical,
            Packages = topology.Packages,
            PerformanceCores = topology.PerformanceCores,
            EfficiencyCores = topology.EfficiencyCores,
            BaseFrequencyMHz = baseMhz,
            Identification = identification,
            Caches = topology.Caches,
            InstructionSets = IsaSupport.Detect().ToNames(),
            Hypervisor = hypervisor,
            Source = "registry, GetLogicalProcessorInformationEx, CallNtPowerInformation" + (X86CpuId.IsSupported ? ", CPUID" : string.Empty),
        };
    }

    private MemoryInfo ReadMemoryWithModules(List<string> diagnostics)
    {
        var basic = ReadMemory();
        var modules = new List<MemoryModuleInfo>();
        int? slots = null;
        try
        {
            using (var searcher = new ManagementObjectSearcher("SELECT Capacity, ConfiguredClockSpeed, Speed, Manufacturer, PartNumber, SMBIOSMemoryType, FormFactor, DeviceLocator FROM Win32_PhysicalMemory"))
            using (var results = searcher.Get())
            {
                foreach (var item in results)
                {
                    using (item)
                    {
                        var configured = ToDouble(item["ConfiguredClockSpeed"]);
                        var rated = ToDouble(item["Speed"]);
                        modules.Add(new MemoryModuleInfo(
                            Meaningful(item["DeviceLocator"] as string),
                            item["Capacity"] is { } capacity ? Convert.ToInt64(capacity, CultureInfo.InvariantCulture) : null,
                            Meaningful(item["Manufacturer"] as string),
                            Meaningful((item["PartNumber"] as string)?.Trim()),
                            configured is > 0 ? configured : rated is > 0 ? rated : null,
                            SmbiosMemoryType(ToDouble(item["SMBIOSMemoryType"])),
                            (int?)ToDouble(item["FormFactor"]) switch
                            {
                                8 => "DIMM",
                                12 => "SODIMM",
                                13 => "SRIMM",
                                _ => null,
                            }));
                    }
                }
            }

            using var arrays = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
            using var arrayResults = arrays.Get();
            foreach (var item in arrayResults)
            {
                using (item)
                {
                    if (ToDouble(item["MemoryDevices"]) is { } devices)
                    {
                        slots = (slots ?? 0) + (int)devices;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            diagnostics.Add($"Memory modules (WMI Win32_PhysicalMemory) could not be read: {ex.Message}");
        }

        var types = modules.Select(m => m.Type).OfType<string>().Distinct().ToList();
        var speeds = modules.Select(m => m.SpeedMTps).OfType<double>().ToList();
        return new MemoryInfo
        {
            TotalBytes = basic.TotalBytes,
            AvailableBytes = basic.AvailableBytes,
            Type = types.Count == 1 ? types[0] : types.Count > 1 ? string.Join(" / ", types) : null,
            SpeedMTps = speeds.Count > 0 ? speeds.Min() : null,
            ModuleCount = modules.Count > 0 ? modules.Count : null,
            SlotCount = slots is > 0 ? slots : null,
            Modules = modules,
            Source = modules.Count > 0 ? "GlobalMemoryStatusEx + WMI (SMBIOS)" : basic.Source,
        };
    }

    private static string? SmbiosMemoryType(double? type) => (int?)type switch
    {
        18 => "DDR",
        19 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        32 => "HBM",
        33 => "HBM2",
        34 => "DDR5",
        35 => "LPDDR5",
        36 => "HBM3",
        _ => null,
    };

    private List<StorageDeviceInfo> ReadDisks(bool refresh)
    {
        lock (_gate)
        {
            if (_disks is not null && !refresh)
            {
                return _disks;
            }

            var volumes = new Dictionary<int, List<VolumeInfo>>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady)
                    {
                        continue;
                    }

                    if (DiskNumberOfVolume(drive.RootDirectory.FullName) is { } disk)
                    {
                        if (!volumes.TryGetValue(disk, out var list))
                        {
                            volumes[disk] = list = [];
                        }

                        list.Add(new VolumeInfo(drive.RootDirectory.FullName, drive.DriveFormat, drive.TotalSize, drive.AvailableFreeSpace));
                    }
                }
                catch (IOException)
                {
                }
            }

            var disks = new List<StorageDeviceInfo>();
            for (var number = 0; number < 64; number++)
            {
                using var handle = WindowsNative.OpenDeviceForQuery($@"\\.\PhysicalDrive{number}");
                if (handle is null)
                {
                    continue;
                }

                disks.Add(DescribeDisk(handle, number, volumes.GetValueOrDefault(number) ?? []));
            }

            _disks = disks;
            return disks;
        }
    }

    private static StorageDeviceInfo DescribeDisk(SafeFileHandle handle, int number, List<VolumeInfo> volumes)
    {
        Span<byte> buffer = stackalloc byte[1024];
        string? vendor = null;
        string? product = null;
        var bus = 0;
        bool? removable = null;
        if (WindowsNative.QueryStorageProperty(handle, WindowsNative.StorageDeviceProperty, buffer))
        {
            // STORAGE_DEVICE_DESCRIPTOR: RemovableMedia @10, VendorIdOffset @12, ProductIdOffset @16, BusType @28.
            removable = buffer[10] != 0;
            vendor = AsciiAt(buffer, BinaryPrimitives.ReadInt32LittleEndian(buffer[12..]));
            product = AsciiAt(buffer, BinaryPrimitives.ReadInt32LittleEndian(buffer[16..]));
            bus = BinaryPrimitives.ReadInt32LittleEndian(buffer[28..]);
        }

        bool? seekPenalty = null;
        buffer.Clear();
        if (WindowsNative.QueryStorageProperty(handle, WindowsNative.StorageDeviceSeekPenaltyProperty, buffer))
        {
            seekPenalty = buffer[8] != 0; // DEVICE_SEEK_PENALTY_DESCRIPTOR.IncursSeekPenalty
        }

        long? capacity = null;
        buffer.Clear();
        fixed (byte* geometry = buffer)
        {
            // DISK_GEOMETRY_EX: DISK_GEOMETRY (24 bytes) followed by DiskSize.
            if (WindowsNative.DeviceIoControl(handle, WindowsNative.IoctlDiskGetDriveGeometryEx, null, 0, geometry, (uint)buffer.Length, out _, 0))
            {
                capacity = BinaryPrimitives.ReadInt64LittleEndian(buffer[24..]);
            }
        }

        var (interfaceName, media) = bus switch
        {
            17 => ("NVMe", StorageMediaType.Nvme),
            11 => ("SATA", seekPenalty is true ? StorageMediaType.Hdd : seekPenalty is false ? StorageMediaType.Ssd : StorageMediaType.Unknown),
            3 or 2 => ("ATA", seekPenalty is true ? StorageMediaType.Hdd : seekPenalty is false ? StorageMediaType.Ssd : StorageMediaType.Unknown),
            7 => ("USB", seekPenalty is true ? StorageMediaType.Hdd : seekPenalty is false ? StorageMediaType.Ssd : StorageMediaType.Unknown),
            12 => ("SD", StorageMediaType.SdCard),
            13 => ("MMC", StorageMediaType.Emmc),
            19 => ("UFS", StorageMediaType.Ufs),
            14 or 15 => ("Virtual", StorageMediaType.Virtual),
            16 => ("Storage Spaces", StorageMediaType.Unknown),
            8 => ("RAID", seekPenalty is true ? StorageMediaType.Hdd : seekPenalty is false ? StorageMediaType.Ssd : StorageMediaType.Unknown),
            1 or 10 => (bus == 1 ? "SCSI" : "SAS", seekPenalty is true ? StorageMediaType.Hdd : seekPenalty is false ? StorageMediaType.Ssd : StorageMediaType.Unknown),
            _ => ("Unknown", seekPenalty is true ? StorageMediaType.Hdd : seekPenalty is false ? StorageMediaType.Ssd : StorageMediaType.Unknown),
        };
        var model = string.Join(' ', new[] { vendor, product }.OfType<string>());
        if (media is StorageMediaType.Ssd or StorageMediaType.Hdd or StorageMediaType.Unknown
            && (model.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || model.Contains("VMware", StringComparison.OrdinalIgnoreCase) || model.Contains("QEMU", StringComparison.OrdinalIgnoreCase) || model.Contains("VBOX", StringComparison.OrdinalIgnoreCase)))
        {
            media = StorageMediaType.Virtual;
        }

        return new StorageDeviceInfo
        {
            Model = model.Length > 0 ? model : null,
            Vendor = vendor,
            DeviceName = $@"\\.\PhysicalDrive{number}",
            CapacityBytes = capacity is > 0 ? capacity : null,
            MediaType = media,
            Interface = interfaceName,
            IsRemovable = removable,
            Volumes = volumes,
            Source = "IOCTL_STORAGE_QUERY_PROPERTY",
        };
    }

    private static string? AsciiAt(ReadOnlySpan<byte> buffer, int offset)
    {
        if (offset <= 0 || offset >= buffer.Length)
        {
            return null;
        }

        var text = buffer[offset..];
        var end = text.IndexOf((byte)0);
        var value = Encoding.ASCII.GetString(end >= 0 ? text[..end] : text).Trim();
        return value.Length > 0 ? value : null;
    }

    private static int? DiskNumberOfVolume(string root)
    {
        var letter = root.TrimEnd('\\');
        if (letter.Length != 2 || letter[1] != ':')
        {
            return null;
        }

        using var handle = WindowsNative.OpenDeviceForQuery($@"\\.\{letter}");
        if (handle is null)
        {
            return null;
        }

        Span<byte> extents = stackalloc byte[256];
        fixed (byte* output = extents)
        {
            // VOLUME_DISK_EXTENTS: NumberOfDiskExtents, padding, DISK_EXTENT { DiskNumber, ... }.
            if (!WindowsNative.DeviceIoControl(handle, WindowsNative.IoctlVolumeGetVolumeDiskExtents, null, 0, output, (uint)extents.Length, out _, 0)
                || BinaryPrimitives.ReadUInt32LittleEndian(extents) == 0)
            {
                return null;
            }
        }

        return BinaryPrimitives.ReadInt32LittleEndian(extents[8..]);
    }

    private static SystemInfo ReadSystem(string? hypervisor)
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        using var current = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        string? Bios(string name) => Meaningful(bios?.GetValue(name) as string);
        var version = Environment.OSVersion.Version;
        var productName = current?.GetValue("ProductName") as string;
        if (productName is not null && version.Build >= 22000)
        {
            productName = productName.Replace("Windows 10", "Windows 11", StringComparison.Ordinal); // ProductName was never updated for Windows 11
        }

        var displayVersion = current?.GetValue("DisplayVersion") as string;
        var ubr = current?.GetValue("UBR") is int revision ? revision : (int?)null;
        var manufacturer = Bios("SystemManufacturer");
        var model = Bios("SystemProductName");
        var virtualModel = $"{manufacturer} {model}" is var text
            && (text.Contains("Virtual Machine", StringComparison.OrdinalIgnoreCase) || text.Contains("VMware", StringComparison.OrdinalIgnoreCase)
                || text.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) || text.Contains("QEMU", StringComparison.OrdinalIgnoreCase)
                || text.Contains("KVM", StringComparison.OrdinalIgnoreCase) || text.Contains("Parallels", StringComparison.OrdinalIgnoreCase));
        var isGuest = virtualModel || (hypervisor is not null && !hypervisor.Contains("host partition", StringComparison.Ordinal));

        string? firmware = WindowsNative.GetFirmwareType(out var type)
            ? type switch
            {
                1 => "BIOS (legacy)",
                2 => "UEFI",
                _ => null,
            }
            : null;

        return new SystemInfo
        {
            OsName = productName ?? "Windows",
            OsVersion = displayVersion is null ? version.ToString() : $"{displayVersion} (build {version.Build}{(ubr is null ? string.Empty : $".{ubr}")})",
            KernelVersion = version.ToString(),
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            DeviceManufacturer = manufacturer,
            DeviceModel = model,
            MotherboardVendor = Bios("BaseBoardManufacturer"),
            MotherboardModel = Bios("BaseBoardProduct"),
            FirmwareType = firmware,
            FirmwareVendor = Bios("BIOSVendor"),
            FirmwareVersion = Bios("BIOSVersion"),
            FirmwareDate = Bios("BIOSReleaseDate"),
            Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
            RuntimeVersion = RuntimeInfo.FrameworkDescription,
            RuntimeIdentifier = RuntimeInfo.RuntimeIdentifier,
            IsVirtualMachine = isGuest,
            HostName = Environment.MachineName,
        };
    }

    private static List<DisplayInfo> ReadDisplays()
    {
        var displays = new List<DisplayInfo>();
        var device = stackalloc byte[840];
        var monitor = stackalloc byte[840];
        var mode = stackalloc byte[220];
        for (uint index = 0; index < 64; index++)
        {
            new Span<byte>(device, 840).Clear();
            *(uint*)device = 840; // DISPLAY_DEVICEW.cb
            if (!WindowsNative.EnumDisplayDevices(null, index, device, 0))
            {
                break;
            }

            var flags = *(uint*)(device + 324);
            if ((flags & WindowsNative.DisplayDeviceAttachedToDesktop) == 0)
            {
                continue;
            }

            var deviceName = new string((char*)(device + 4));
            new Span<byte>(mode, 220).Clear();
            *(ushort*)(mode + 68) = 220; // DEVMODEW.dmSize
            if (!WindowsNative.EnumDisplaySettings(deviceName, WindowsNative.EnumCurrentSettings, mode))
            {
                continue;
            }

            var width = *(int*)(mode + 172);
            var height = *(int*)(mode + 176);
            var frequency = *(int*)(mode + 184);

            // The monitor attached to this output (DeviceString holds its name).
            string? monitorName = null;
            new Span<byte>(monitor, 840).Clear();
            *(uint*)monitor = 840;
            if (WindowsNative.EnumDisplayDevices(deviceName, 0, monitor, 0))
            {
                monitorName = new string((char*)(monitor + 68)).Trim();
            }

            displays.Add(new DisplayInfo(
                string.IsNullOrEmpty(monitorName) ? deviceName : $"{monitorName} ({deviceName.TrimStart('\\', '.')})",
                width,
                height,
                frequency > 1 ? frequency : null,
                null,
                (flags & WindowsNative.DisplayDevicePrimaryDevice) != 0));
        }

        return displays;
    }

    private static string? PowerMode()
    {
        var parts = new List<string>();
        Guid* scheme = null;
        try
        {
            if (WindowsNative.PowerGetActiveScheme(0, &scheme) == 0 && scheme != null)
            {
                uint size = 0;
                WindowsNative.PowerReadFriendlyName(0, scheme, null, null, null, ref size);
                if (size > 0)
                {
                    var name = new byte[size];
                    fixed (byte* n = name)
                    {
                        if (WindowsNative.PowerReadFriendlyName(0, scheme, null, null, n, ref size) == 0)
                        {
                            parts.Add($"Power plan: {new string((char*)n).Trim()}");
                        }
                    }
                }
            }
        }
        finally
        {
            if (scheme != null)
            {
                WindowsNative.LocalFree((nint)scheme);
            }
        }

        try
        {
            if (WindowsNative.PowerGetEffectiveOverlayScheme(out var overlay) == 0)
            {
                var mode = overlay.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant() switch
                {
                    "00000000-0000-0000-0000-000000000000" => "Balanced",
                    "DED574B5-45A0-4F42-8737-46345C09C238" => "Best performance",
                    "961CC777-2547-4F9D-8174-7D86181B8A7A" => "Best power efficiency",
                    var other => $"overlay {other}",
                };
                parts.Add($"Power mode: {mode}");
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Windows versions without the power slider.
        }

        return parts.Count > 0 ? string.Join("; ", parts) : null;
    }

    private static object? WmiFirst(string scope, string query, string property)
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        using var results = searcher.Get();
        foreach (var item in results)
        {
            using (item)
            {
                return item[property];
            }
        }

        return null;
    }

    private static double? ToDouble(object? value) => value is null ? null : Convert.ToDouble(value, CultureInfo.InvariantCulture);

    private static string? Meaningful(string? value) =>
        value is null || PlaceholderValues.Any(p => string.Equals(p, value.Trim(), StringComparison.OrdinalIgnoreCase)) || value.Trim().Length == 0
            ? null
            : value.Trim();
}
