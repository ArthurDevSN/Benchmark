using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;
using HardwareBenchmark.Platform.Common;

namespace HardwareBenchmark.Platform.Linux;

/// <summary>
/// Linux (and Android) hardware information from /proc, /sys and CPUID. Everything is readable without root;
/// data that needs root (DMI memory tables, SMART) is reported as unavailable with the reason.
/// </summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("android")]
public sealed class LinuxHardwareInfoProvider : IHardwareInfoProvider
{
    private static readonly string[] PlaceholderValues =
    [
        "To Be Filled By O.E.M.", "To be filled by O.E.M.", "Default string", "System Product Name", "System manufacturer",
        "Not Applicable", "Not Specified", "None", "N/A", "0123456789", "Unknown", "OEM", "O.E.M.", "Type1ProductConfigId",
    ];

    private readonly LinuxPaths _paths;
    private readonly LinuxBlockDevices _blocks;
    private readonly bool _useCpuId;

    public LinuxHardwareInfoProvider()
        : this(new LinuxPaths())
    {
    }

    /// <param name="paths">Root of /proc and /sys (a fixture tree in tests).</param>
    public LinuxHardwareInfoProvider(LinuxPaths paths, string platformName = "Linux")
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _blocks = new LinuxBlockDevices(paths);
        _useCpuId = paths.IsLiveSystem;
        PlatformName = platformName;
    }

    public string PlatformName { get; }

    public HardwareSnapshot Capture(CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>();
        var cpu = ReadCpu(diagnostics);
        cancellationToken.ThrowIfCancellationRequested();
        var gpus = ReadGpus(diagnostics);
        cancellationToken.ThrowIfCancellationRequested();
        var memory = ReadMemory();
        diagnostics.Add("Memory type, speed and modules: the firmware (SMBIOS/DMI) tables are readable by root only on Linux.");
        var mounts = _blocks.Mounts();
        var storage = _blocks.DiskNames().Select(d => _blocks.Describe(d, mounts)).OfType<StorageDeviceInfo>().ToList();
        if (storage.Count > 0)
        {
            diagnostics.Add("Disk SMART data requires root access on Linux (NVMe temperature is read from hwmon when available).");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var system = ReadSystem(cpu.Hypervisor, diagnostics);
        return new HardwareSnapshot
        {
            CapturedAt = DateTimeOffset.UtcNow,
            Cpu = cpu,
            Gpus = gpus,
            Memory = memory,
            Storage = storage,
            System = system,
            Displays = ReadDisplays(),
            Battery = ReadBattery(),
            Power = ReadPowerState(),
            Diagnostics = diagnostics,
        };
    }

    public MemoryInfo ReadMemory()
    {
        long? total = null;
        long? available = null;
        foreach (var line in TextFile.ReadLines(_paths["/proc/meminfo"]))
        {
            if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
            {
                total = KiloBytes(line);
            }
            else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
            {
                available = KiloBytes(line);
            }
        }

        return new MemoryInfo { TotalBytes = total, AvailableBytes = available, Source = "/proc/meminfo" };
    }

    public PowerInfo ReadPowerState()
    {
        var supplies = PowerSupplies();
        var battery = supplies.FirstOrDefault(s => s.Type == "Battery");
        var externalOnline = supplies.Any(s => s.Type is "Mains" or "USB" or "USB_C" or "USB_PD" && TextFile.ReadLong(Path.Combine(s.Path, "online")) == 1);
        PowerSource source;
        if (externalOnline)
        {
            source = PowerSource.Ac;
        }
        else if (battery is not null)
        {
            var status = TextFile.Read(Path.Combine(battery.Path, "status"));
            source = status is "Discharging" ? PowerSource.Battery : status is "Charging" or "Full" ? PowerSource.Ac : PowerSource.Unknown;
        }
        else
        {
            // No battery at all: the machine can only run on external power.
            source = PowerSource.Ac;
        }

        var profile = TextFile.Read(_paths["/sys/firmware/acpi/platform_profile"]);
        var governor = TextFile.Read(_paths["/sys/devices/system/cpu/cpu0/cpufreq/scaling_governor"]);
        var preference = TextFile.Read(_paths["/sys/devices/system/cpu/cpu0/cpufreq/energy_performance_preference"]);
        string? mode = profile is not null
            ? $"Platform profile: {profile}"
            : governor is not null ? $"CPU governor: {governor}{(preference is null ? string.Empty : $" ({preference})")}" : null;
        return new PowerInfo
        {
            Source = source,
            PowerMode = mode,
            LowPowerMode = profile is null ? null : profile is "low-power" or "quiet" or "cool",
            ThermalState = OsThermalState.Unknown,
        };
    }

    public BatteryInfo? ReadBattery()
    {
        var battery = PowerSupplies().FirstOrDefault(s => s.Type == "Battery");
        if (battery is null)
        {
            return null;
        }

        double? Micro(string name) => TextFile.ReadLong(Path.Combine(battery.Path, name)) is { } v ? v / 1e6 : null;
        var status = TextFile.Read(Path.Combine(battery.Path, "status"));
        var power = Micro("power_now");
        if (power is null && Micro("current_now") is { } amps && Micro("voltage_now") is { } volts)
        {
            power = amps * volts;
        }

        var designWh = Micro("energy_full_design");
        var fullWh = Micro("energy_full");
        if (designWh is null && Micro("charge_full_design") is { } designAh && Micro("voltage_min_design") is { } designV)
        {
            designWh = designAh * designV;
            fullWh = Micro("charge_full") is { } fullAh ? fullAh * designV : null;
        }

        return new BatteryInfo
        {
            ChargePercent = TextFile.ReadDouble(Path.Combine(battery.Path, "capacity")),
            State = status switch
            {
                "Charging" => BatteryState.Charging,
                "Discharging" => BatteryState.Discharging,
                "Full" => BatteryState.Full,
                "Not charging" => BatteryState.NotCharging,
                _ => BatteryState.Unknown,
            },
            PowerDrawWatts = power is > 0 ? power : null,
            DesignCapacityWh = designWh is > 0 ? designWh : null,
            FullChargeCapacityWh = fullWh is > 0 ? fullWh : null,
            CycleCount = TextFile.ReadLong(Path.Combine(battery.Path, "cycle_count")) is { } cycles and > 0 ? (int)cycles : null,
        };
    }

    public StorageDeviceInfo? ResolveStorageDevice(string path) => _blocks.Resolve(path);

    /// <summary>Cache sizes for the engine (L1 data and L2 per core, last level in total).</summary>
    public CacheSizes ReadCacheSizes()
    {
        var caches = ReadCaches();
        long? Size(int level, bool data) => caches.Where(c => c.Level == level && (!data || c.Type != "Instruction")).Select(c => (long?)c.SizeBytes).FirstOrDefault();
        var l3 = caches.Where(c => c.Level >= 3).OrderByDescending(c => c.Level).FirstOrDefault();
        return new CacheSizes
        {
            L1DataBytes = Size(1, true),
            L2Bytes = Size(2, true),
            L3Bytes = l3 is null ? null : l3.SizeBytes * Math.Max(1, l3.Instances ?? 1),
        };
    }

    private CpuInfo ReadCpu(List<string> diagnostics)
    {
        var processors = ParseCpuInfo();
        var first = processors.FirstOrDefault() ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var cpuDirs = _paths.Directories("/sys/devices/system/cpu", "cpu*")
            .Where(d => int.TryParse(Path.GetFileName(d).AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .ToList();
        var logical = _paths.IsLiveSystem ? Environment.ProcessorCount : Math.Max(processors.Count, cpuDirs.Count);

        // Topology: distinct (package, cluster, core) triples are physical cores. ARM kernels number core_id within each
        // cluster (a phone SoC with four clusters has several cores 0), so the cluster is part of the key; kernels
        // without cluster_id (before 5.16) count by package and core.
        var coreOf = new Dictionary<int, (long Package, long Cluster, long Core)>();
        foreach (var dir in cpuDirs)
        {
            var index = int.Parse(Path.GetFileName(dir).AsSpan(3), CultureInfo.InvariantCulture);
            var package = TextFile.ReadLong(Path.Combine(dir, "topology/physical_package_id"));
            var cluster = TextFile.ReadLong(Path.Combine(dir, "topology/cluster_id"));
            var core = TextFile.ReadLong(Path.Combine(dir, "topology/core_id"));
            if (package is not null && core is not null)
            {
                coreOf[index] = (package.Value, cluster ?? -1, core.Value);
            }
        }

        int? physical = coreOf.Count > 0 ? coreOf.Values.Distinct().Count() : null;
        int? packages = coreOf.Count > 0 ? coreOf.Values.Select(v => v.Package).Distinct().Count() : null;
        var (performance, efficiency, hybridSource) = HybridCores(coreOf, cpuDirs);

        string? vendor;
        string? model;
        string? identification;
        if (_useCpuId && X86CpuId.IsSupported)
        {
            vendor = VendorName(X86CpuId.Vendor());
            model = X86CpuId.Brand() ?? first.GetValueOrDefault("model name");
            identification = X86CpuId.SignatureText();
        }
        else if (first.ContainsKey("vendor_id"))
        {
            vendor = VendorName(first.GetValueOrDefault("vendor_id"));
            model = first.GetValueOrDefault("model name");
            identification = first.TryGetValue("cpu family", out var family) && first.TryGetValue("model", out var m) && first.TryGetValue("stepping", out var stepping)
                ? $"Family {family}, Model {m}, Stepping {stepping}"
                : null;
        }
        else
        {
            (vendor, model, identification) = ArmIdentity(processors);
        }

        var frequencies = Frequencies(cpuDirs, model);
        // x86 kernels list "flags", ARM kernels "Features": a few names (aes) exist in both with different meanings.
        var armFeatures = !first.ContainsKey("flags") && first.ContainsKey("Features");
        var flags = (first.GetValueOrDefault("flags") ?? first.GetValueOrDefault("Features") ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var instructionSets = new SortedSet<string>(IsaSupport.Detect().ToNames(), StringComparer.Ordinal);
        foreach (var flag in flags)
        {
            if ((armFeatures && ArmFeatureNames.TryGetValue(flag, out var name)) || FlagNames.TryGetValue(flag, out name))
            {
                instructionSets.Add(name);
            }
        }

        var hypervisor = _useCpuId ? X86CpuId.Hypervisor() : null;
        if (hypervisor is null && flags.Contains("hypervisor"))
        {
            hypervisor = "Unknown hypervisor";
        }

        if (frequencies.Current is null)
        {
            diagnostics.Add(hypervisor is null
                ? "Current CPU frequency: cpufreq is not exposed by this kernel."
                : "Current CPU frequency: not exposed inside this virtual machine (cpufreq unavailable).");
        }

        return new CpuInfo
        {
            Vendor = vendor,
            Model = model,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            PhysicalCores = physical,
            LogicalProcessors = logical,
            Packages = packages,
            PerformanceCores = performance,
            EfficiencyCores = efficiency,
            BaseFrequencyMHz = frequencies.Base,
            MaxFrequencyMHz = frequencies.Max,
            CurrentFrequencyMHz = frequencies.Current,
            Identification = identification,
            Caches = ReadCaches(),
            InstructionSets = [.. instructionSets],
            Hypervisor = hypervisor,
            Source = string.Join(", ", new[] { _useCpuId && X86CpuId.IsSupported ? "CPUID" : null, "/proc/cpuinfo", "sysfs topology/cpufreq/cache", hybridSource }.OfType<string>()),
        };
    }

    private List<Dictionary<string, string>> ParseCpuInfo()
    {
        var processors = new List<Dictionary<string, string>>();
        var global = new Dictionary<string, string>(StringComparer.Ordinal);
        Dictionary<string, string>? current = null;
        foreach (var line in TextFile.ReadLines(_paths["/proc/cpuinfo"]))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (key == "processor")
            {
                current = new Dictionary<string, string>(StringComparer.Ordinal);
                processors.Add(current);
            }

            (current ?? global)[key] = value;
        }

        // Some ARM kernels print shared fields (Hardware, Features) outside the per-processor blocks.
        foreach (var processor in processors)
        {
            foreach (var pair in global)
            {
                processor.TryAdd(pair.Key, pair.Value);
            }
        }

        if (processors.Count == 0 && global.Count > 0)
        {
            processors.Add(global);
        }

        return processors;
    }

    private (string? Vendor, string? Model, string? Identification) ArmIdentity(List<Dictionary<string, string>> processors)
    {
        var parts = new List<string>();
        string? vendor = null;
        string? identification = null;
        foreach (var group in processors.GroupBy(p => (Implementer: TextFile.ParseHex(p.GetValueOrDefault("CPU implementer")), Part: TextFile.ParseHex(p.GetValueOrDefault("CPU part")))))
        {
            if (group.Key.Implementer is not { } implementer)
            {
                continue;
            }

            vendor ??= ArmCpuParts.ImplementerName(implementer);
            var name = group.Key.Part is { } part
                ? ArmCpuParts.PartName(implementer, part) ?? string.Create(CultureInfo.InvariantCulture, $"part 0x{part:x3}")
                : "unknown part";
            parts.Add($"{group.Count()}× {name}");
            identification ??= string.Create(CultureInfo.InvariantCulture, $"Implementer 0x{implementer:x2}, Part {group.First().GetValueOrDefault("CPU part")}, Variant {group.First().GetValueOrDefault("CPU variant")}, Revision {group.First().GetValueOrDefault("CPU revision")}");
        }

        var soc = TextFile.Read(_paths["/sys/devices/soc0/machine"]) ?? processors.FirstOrDefault()?.GetValueOrDefault("Hardware");
        var model = parts.Count > 0 ? string.Join(" + ", parts) : processors.FirstOrDefault()?.GetValueOrDefault("model name");
        if (soc is not null && model is not null)
        {
            model = $"{soc} ({model})";
        }

        return (vendor, model ?? soc, identification);
    }

    private (int? Performance, int? Efficiency, string? Source) HybridCores(Dictionary<int, (long Package, long Cluster, long Core)> coreOf, List<string> cpuDirs)
    {
        // Intel hybrid: the perf PMUs list which logical CPUs are P-cores and E-cores.
        var pCpus = TextFile.ParseCpuList(TextFile.Read(_paths["/sys/devices/cpu_core/cpus"]));
        var eCpus = TextFile.ParseCpuList(TextFile.Read(_paths["/sys/devices/cpu_atom/cpus"]));
        if (pCpus.Count > 0 && eCpus.Count > 0)
        {
            int Count(List<int> cpus) => cpus.Select(c => coreOf.TryGetValue(c, out var core) ? core : (-1, -1, c)).Distinct().Count();
            return (Count(pCpus), Count(eCpus), "perf PMU (cpu_core/cpu_atom)");
        }

        // ARM big.LITTLE / DynamIQ: cores with the smallest capacity are the efficiency cores.
        var capacities = new Dictionary<int, long>();
        foreach (var dir in cpuDirs)
        {
            if (TextFile.ReadLong(Path.Combine(dir, "cpu_capacity")) is { } capacity)
            {
                capacities[int.Parse(Path.GetFileName(dir).AsSpan(3), CultureInfo.InvariantCulture)] = capacity;
            }
        }

        if (capacities.Values.Distinct().Count() > 1)
        {
            var minimum = capacities.Values.Min();
            var efficiency = capacities.Count(c => c.Value == minimum);
            return (capacities.Count - efficiency, efficiency, "cpu_capacity");
        }

        return (null, null, null);
    }

    private (double? Base, double? Max, double? Current) Frequencies(List<string> cpuDirs, string? model)
    {
        double? max = null;
        double? baseFrequency = null;
        var current = new List<double>();
        foreach (var dir in cpuDirs)
        {
            if (TextFile.ReadLong(Path.Combine(dir, "cpufreq/cpuinfo_max_freq")) is { } maxKhz)
            {
                max = Math.Max(max ?? 0, maxKhz / 1000.0);
            }

            if (baseFrequency is null && TextFile.ReadLong(Path.Combine(dir, "cpufreq/base_frequency")) is { } baseKhz)
            {
                baseFrequency = baseKhz / 1000.0;
            }

            if (TextFile.ReadLong(Path.Combine(dir, "cpufreq/scaling_cur_freq")) is { } curKhz)
            {
                current.Add(curKhz / 1000.0);
            }
        }

        // Intel brand strings state the base frequency ("... @ 2.30GHz").
        if (baseFrequency is null && model is not null)
        {
            var at = model.LastIndexOf('@');
            if (at >= 0)
            {
                var text = model[(at + 1)..].Trim();
                if (text.EndsWith("GHz", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(text[..^3], NumberStyles.Float, CultureInfo.InvariantCulture, out var ghz))
                {
                    baseFrequency = ghz * 1000;
                }
            }
        }

        return (baseFrequency, max, current.Count > 0 ? current.Average() : null);
    }

    private List<CacheInfo> ReadCaches()
    {
        var result = new List<CacheInfo>();
        var cpuDirs = _paths.Directories("/sys/devices/system/cpu", "cpu*")
            .Where(d => int.TryParse(Path.GetFileName(d).AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .ToList();
        if (cpuDirs.Count == 0)
        {
            return result;
        }

        foreach (var index in _paths.Directories(Path.Combine("/sys/devices/system/cpu", Path.GetFileName(cpuDirs[0]), "cache"), "index*"))
        {
            var level = TextFile.ReadLong(Path.Combine(index, "level"));
            var type = TextFile.Read(Path.Combine(index, "type"));
            var size = TextFile.ParseSize(TextFile.Read(Path.Combine(index, "size")));
            if (level is null || type is null || size is null)
            {
                continue;
            }

            var name = Path.GetFileName(index);
            var instances = cpuDirs
                .Select(d => TextFile.Read(Path.Combine(d, "cache", name, "shared_cpu_list")))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Count();
            result.Add(new CacheInfo((int)level, type, size.Value, instances > 0 ? instances : null));
        }

        return result;
    }

    private List<GpuInfo> ReadGpus(List<string> diagnostics)
    {
        var gpus = new List<GpuInfo>();
        var devices = LinuxGpus.Enumerate(_paths);
        using var nvml = _paths.IsLiveSystem && devices.Any(d => d.VendorId == 0x10de) ? Nvml.TryLoad() : null;
        var nvmlDevices = nvml?.Devices() ?? [];
        foreach (var device in devices)
        {
            string? name = null;
            long? vram = null;
            var driverVersion = device.Driver is null ? null : TextFile.Read(_paths[$"/sys/module/{device.Driver}/version"]);
            var source = "DRM sysfs";
            var handle = nvml is not null && device.VendorId == 0x10de ? FindNvmlDevice(nvml, nvmlDevices, device) : 0;
            if (nvml is not null && handle != 0)
            {
                name = nvml.Name(handle);
                vram = nvml.Memory(handle) is { } memory ? (long)memory.Total : null;
                driverVersion = nvml.DriverVersion() ?? driverVersion;
                source = "DRM sysfs + NVML";
            }
            else if (device.VendorId == 0x10de && device.Driver == "nvidia")
            {
                diagnostics.Add("NVIDIA GPU details (VRAM, exact name) need NVML (libnvidia-ml), which ships with the proprietary driver.");
            }

            if (device.Driver == "amdgpu" && TextFile.ReadLong(Path.Combine(device.DeviceDirectory, "mem_info_vram_total")) is { } amdVram)
            {
                vram = amdVram;
            }

            var (type, typeSource) = LinuxGpus.Classify(device, vram);
            gpus.Add(new GpuInfo
            {
                Name = name ?? LinuxGpus.Name(device),
                Vendor = LinuxGpus.Vendor(device),
                VendorId = device.VendorId?.ToString("x4", CultureInfo.InvariantCulture),
                DeviceId = device.DeviceId?.ToString("x4", CultureInfo.InvariantCulture),
                DriverVersion = driverVersion is null ? device.Driver : $"{device.Driver} {driverVersion}",
                DedicatedMemoryBytes = vram,
                Type = type,
                TypeSource = typeSource,
                Source = source,
            });
        }

        if (gpus.Count == 0 && MobileGpu() is { } mobile)
        {
            gpus.Add(mobile);
        }

        if (gpus.Count == 0)
        {
            diagnostics.Add("No GPU found through DRM (/sys/class/drm): no display driver loaded, a headless server or a container. The graphics benchmark reports the renderer it actually uses.");
        }

        return gpus;
    }

    /// <summary>
    /// The GPU of a phone or ARM board without a DRM card that apps can see: Qualcomm Adreno (kgsl, "Adreno750v2") or
    /// Arm Mali ("Mali-G715 10 cores r0p0 0xA862"). Both are part of the system-on-chip.
    /// </summary>
    private GpuInfo? MobileGpu()
    {
        var adreno = TextFile.Read(_paths["/sys/class/kgsl/kgsl-3d0/gpu_model"])?.Trim();
        if (!string.IsNullOrEmpty(adreno))
        {
            var model = Regex.Match(adreno, @"^Adreno\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return new GpuInfo
            {
                Name = model.Success ? $"Qualcomm Adreno {model.Groups[1].Value}" : $"Qualcomm {adreno}",
                Vendor = "Qualcomm",
                Type = GpuType.Integrated,
                TypeSource = "system-on-chip GPU",
                Source = "kgsl sysfs (gpu_model)",
            };
        }

        var mali = TextFile.Read(_paths["/sys/class/misc/mali0/device/gpuinfo"])?.Trim();
        if (!string.IsNullOrEmpty(mali))
        {
            var model = Regex.Match(mali, @"^(Mali-\S+)(?:\s+(\d+)\s+cores?)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return new GpuInfo
            {
                Name = !model.Success ? mali : model.Groups[2].Success ? $"Arm {model.Groups[1].Value} MC{model.Groups[2].Value}" : $"Arm {model.Groups[1].Value}",
                Vendor = "Arm",
                Type = GpuType.Integrated,
                TypeSource = "system-on-chip GPU",
                Source = "Mali sysfs (gpuinfo)",
            };
        }

        return null;
    }

    private static nint FindNvmlDevice(Nvml nvml, IReadOnlyList<nint> handles, LinuxGpus.Device device)
    {
        if (device.PciSlot is null || !LinuxGpus.TryParsePciSlot(device.PciSlot, out var location))
        {
            return 0;
        }

        foreach (var handle in handles)
        {
            if (nvml.PciLocation(handle) == location)
            {
                return handle;
            }
        }

        return 0;
    }

    private SystemInfo ReadSystem(string? hypervisor, List<string> diagnostics)
    {
        var osRelease = TextFile.ReadKeyValues(_paths["/etc/os-release"]);
        string? Dmi(string name) => Meaningful(TextFile.Read(_paths[$"/sys/class/dmi/id/{name}"]));
        var dtModel = Meaningful(TextFile.Read(_paths["/sys/firmware/devicetree/base/model"]) ?? TextFile.Read(_paths["/proc/device-tree/model"]));
        var manufacturer = Dmi("sys_vendor");
        var product = Dmi("product_name") ?? dtModel;
        if (manufacturer is null && product is null)
        {
            diagnostics.Add("Device model and firmware: no DMI or device-tree information is exposed (common in virtual machines and containers).");
        }

        string? firmwareType = Directory.Exists(_paths["/sys/firmware/efi"])
            ? "UEFI"
            : RuntimeInformation.OSArchitecture is Architecture.X64 or Architecture.X86 && Directory.Exists(_paths["/sys/firmware"]) ? "BIOS (legacy)" : null;
        TimeSpan? uptime = TextFile.Read(_paths["/proc/uptime"]) is { } up
            && double.TryParse(up.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
        var productLooksVirtual = $"{manufacturer} {product}" is var p
            && (p.Contains("QEMU", StringComparison.OrdinalIgnoreCase) || p.Contains("KVM", StringComparison.OrdinalIgnoreCase)
                || p.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) || p.Contains("VMware", StringComparison.OrdinalIgnoreCase)
                || p.Contains("Virtual Machine", StringComparison.OrdinalIgnoreCase));

        return new SystemInfo
        {
            OsName = osRelease.GetValueOrDefault("PRETTY_NAME") ?? osRelease.GetValueOrDefault("NAME") ?? "Linux",
            OsVersion = osRelease.GetValueOrDefault("VERSION_ID"),
            KernelVersion = TextFile.Read(_paths["/proc/sys/kernel/osrelease"]),
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            DeviceManufacturer = manufacturer,
            DeviceModel = product,
            MotherboardVendor = Dmi("board_vendor"),
            MotherboardModel = Dmi("board_name"),
            FirmwareType = firmwareType,
            FirmwareVendor = Dmi("bios_vendor"),
            FirmwareVersion = Dmi("bios_version"),
            FirmwareDate = Dmi("bios_date"),
            Uptime = uptime,
            RuntimeVersion = RuntimeInfo.FrameworkDescription,
            RuntimeIdentifier = RuntimeInfo.RuntimeIdentifier,
            IsVirtualMachine = hypervisor is not null || productLooksVirtual,
            HostName = _paths.IsLiveSystem ? Environment.MachineName : null,
        };
    }

    private List<DisplayInfo> ReadDisplays()
    {
        var displays = new List<DisplayInfo>();
        foreach (var connector in _paths.Directories("/sys/class/drm", "card*-*"))
        {
            if (TextFile.Read(Path.Combine(connector, "status")) != "connected")
            {
                continue;
            }

            Edid.Info? edid = null;
            try
            {
                var bytes = File.ReadAllBytes(Path.Combine(connector, "edid"));
                edid = Edid.Parse(bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            var connectorName = Path.GetFileName(connector);
            connectorName = connectorName[(connectorName.IndexOf('-', StringComparison.Ordinal) + 1)..];
            if (edid is { Width: > 0 })
            {
                displays.Add(new DisplayInfo(edid.Name is null ? connectorName : $"{edid.Name} ({connectorName})", edid.Width, edid.Height, edid.RefreshRateHz, null, false));
                continue;
            }

            var mode = TextFile.ReadLines(Path.Combine(connector, "modes")).FirstOrDefault();
            var parts = mode?.Split('x');
            if (parts is { Length: 2 }
                && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var width)
                && int.TryParse(parts[1].TrimEnd('i'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var height))
            {
                displays.Add(new DisplayInfo(connectorName, width, height, null, null, false));
            }
        }

        return displays;
    }

    private sealed record Supply(string Path, string Type);

    private List<Supply> PowerSupplies()
    {
        var supplies = new List<Supply>();
        foreach (var path in _paths.Directories("/sys/class/power_supply"))
        {
            var type = TextFile.Read(Path.Combine(path, "type"));
            // Peripheral batteries (mouse, keyboard) report scope "Device".
            if (type is null || TextFile.Read(Path.Combine(path, "scope")) == "Device")
            {
                continue;
            }

            supplies.Add(new Supply(path, type));
        }

        return supplies;
    }

    private static string? VendorName(string? cpuidVendor) => cpuidVendor switch
    {
        "GenuineIntel" => "Intel",
        "AuthenticAMD" => "AMD",
        "HygonGenuine" => "Hygon",
        "CentaurHauls" => "Centaur / Zhaoxin",
        "  Shanghai  " or "Shanghai" => "Zhaoxin",
        null => null,
        _ => cpuidVendor,
    };

    private static string? Meaningful(string? value) =>
        value is null || PlaceholderValues.Any(p => string.Equals(p, value.Trim(), StringComparison.OrdinalIgnoreCase)) ? null : value.Trim();

    private static long? KiloBytes(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb) ? kb * 1024 : null;
    }

    /// <summary>ARM "Features" whose name means something else among the x86 flags of <see cref="FlagNames"/>.</summary>
    private static readonly Dictionary<string, string> ArmFeatureNames = new(StringComparer.Ordinal)
    {
        ["aes"] = "ARMv8 AES",
    };

    private static readonly Dictionary<string, string> FlagNames = new(StringComparer.Ordinal)
    {
        ["sse3"] = "SSE3",
        ["pni"] = "SSE3",
        ["ssse3"] = "SSSE3",
        ["sse4_1"] = "SSE4.1",
        ["sse4_2"] = "SSE4.2",
        ["avx"] = "AVX",
        ["avx2"] = "AVX2",
        ["fma"] = "FMA3",
        ["f16c"] = "F16C",
        ["bmi1"] = "BMI1",
        ["bmi2"] = "BMI2",
        ["popcnt"] = "POPCNT",
        ["aes"] = "AES-NI",
        ["vaes"] = "VAES",
        ["pclmulqdq"] = "PCLMULQDQ",
        ["sha_ni"] = "SHA-NI",
        ["adx"] = "ADX",
        ["rdrand"] = "RDRAND",
        ["rdseed"] = "RDSEED",
        ["avx512f"] = "AVX-512F",
        ["avx512dq"] = "AVX-512DQ",
        ["avx512cd"] = "AVX-512CD",
        ["avx512bw"] = "AVX-512BW",
        ["avx512vl"] = "AVX-512VL",
        ["avx512_vnni"] = "AVX-512 VNNI",
        ["avx512_bf16"] = "AVX-512 BF16",
        ["avx512_fp16"] = "AVX-512 FP16",
        ["avx_vnni"] = "AVX-VNNI",
        ["amx_tile"] = "AMX-TILE",
        ["amx_bf16"] = "AMX-BF16",
        ["amx_int8"] = "AMX-INT8",
        ["vmx"] = "VT-x",
        ["svm"] = "AMD-V",
        ["asimd"] = "NEON (AdvSIMD)",
        ["sha1"] = "ARMv8 SHA-1",
        ["sha2"] = "ARMv8 SHA-256",
        ["sha3"] = "ARMv8.2 SHA-3",
        ["sha512"] = "ARMv8.2 SHA-512",
        ["crc32"] = "ARMv8 CRC32",
        ["pmull"] = "ARMv8 PMULL",
        ["atomics"] = "ARMv8.1 LSE atomics",
        ["asimdhp"] = "ARMv8.2 FP16 (AdvSIMD)",
        ["asimddp"] = "ARMv8.2 DotProd",
        ["asimdfhm"] = "ARMv8.2 FHM",
        ["sve"] = "SVE",
        ["sve2"] = "SVE2",
        ["i8mm"] = "I8MM",
        ["bf16"] = "BF16",
        ["sme"] = "SME",
    };
}
