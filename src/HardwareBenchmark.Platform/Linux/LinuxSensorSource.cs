using System.Buffers.Text;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Platform.Common;

namespace HardwareBenchmark.Platform.Linux;

/// <summary>
/// Real-time sensors from /proc and sysfs (cpufreq, hwmon, thermal zones, powercap, DRM, power_supply) and NVML.
/// Every file is opened once during discovery and re-read in place, so a sample costs a few system calls and does
/// not allocate: monitoring must not disturb the benchmarks it observes. Not thread-safe (one sampling thread).
/// </summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("android")]
public sealed class LinuxSensorSource : ISensorSource
{
    /// <summary>Thermal zone / hwmon names that describe the CPU on ARM boards and phones.</summary>
    private static readonly string[] CpuZoneTypes =
    [
        "cpu_thermal", "cpu-thermal", "cpu0_thermal", "cpu0-thermal", "cpu", "cpu-0-0-usr", "cpuss-0-usr", "cpu0-silver-usr",
        "mtktscpu", "soc_thermal", "soc-thermal",
    ];

    private const double MinimumPlausibleCelsius = 1;
    private const double MaximumPlausibleCelsius = 125;

    private readonly LinuxPaths _paths;
    private readonly bool _isVirtualMachine;
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<string> _diagnostics = [];
    private readonly List<Reader> _readers = [];
    private readonly List<KernelFile> _files = [];
    private readonly Nvml? _nvml;
    private long _sampleNumber;
    private bool _disposed;

    public LinuxSensorSource()
        : this(new LinuxPaths())
    {
    }

    public LinuxSensorSource(LinuxPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _isVirtualMachine = (paths.IsLiveSystem && X86CpuId.IsSupported && X86CpuId.Hypervisor() is not null)
            || TextFile.ReadLines(paths["/proc/cpuinfo"]).Any(l => l.StartsWith("flags", StringComparison.Ordinal) && l.Contains(" hypervisor", StringComparison.Ordinal));
        AddCpuUsage();
        AddCpuFrequency();
        AddTemperaturesAndFans();
        AddCpuPower();
        AddThrottling();
        var gpus = LinuxGpus.Enumerate(paths);
        if (paths.IsLiveSystem && gpus.Any(g => g.VendorId == 0x10de))
        {
            _nvml = Nvml.TryLoad();
        }

        AddGpus(gpus);
        AddMemory();
        AddDisks();
        AddBatteries();
    }

    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    public IReadOnlyList<string> Diagnostics => _diagnostics;

    public void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var count = _sensors.Count;
        if (values.Length < count)
        {
            throw new ArgumentException("The span must hold one value per sensor.", nameof(values));
        }

        if (!enabled.IsEmpty && enabled.Length < count)
        {
            throw new ArgumentException("The mask must hold one flag per sensor.", nameof(enabled));
        }

        values[..count].Fill(double.NaN);
        var sample = ++_sampleNumber;
        var timestamp = Stopwatch.GetTimestamp();
        foreach (var reader in _readers)
        {
            if (reader.IsEnabled(enabled))
            {
                reader.Read(values, timestamp, sample);
            }
        }

        if (!enabled.IsEmpty)
        {
            for (var i = 0; i < count; i++)
            {
                if (!enabled[i])
                {
                    values[i] = double.NaN;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var file in _files)
        {
            file.Dispose();
        }

        _nvml?.Dispose();
    }

    private int Add(SensorDescriptor descriptor)
    {
        _sensors.Add(descriptor);
        return _sensors.Count - 1;
    }

    private KernelFile? Open(string mappedPath, int capacity = 128, bool probe = true)
    {
        var file = KernelFile.TryOpen(mappedPath, capacity, probe);
        if (file is not null)
        {
            _files.Add(file);
        }

        return file;
    }

    private IEnumerable<(int Cpu, string Directory)> CpuDirectories() =>
        _paths.Directories("/sys/devices/system/cpu", "cpu*")
            .Select(d => (Ok: int.TryParse(Path.GetFileName(d).AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cpu), Cpu: cpu, Directory: d))
            .Where(x => x.Ok)
            .OrderBy(x => x.Cpu)
            .Select(x => (x.Cpu, x.Directory));

    private void AddCpuUsage()
    {
        var path = _paths["/proc/stat"];
        var file = Open(path, 64 * 1024);
        if (file is null)
        {
            _diagnostics.Add(KernelFile.IsAccessDenied(path) || OperatingSystem.IsAndroid()
                ? "CPU usage: /proc/stat is not readable by applications on this system (Android 8 and later restrict it)."
                : "CPU usage: /proc/stat is not available.");
            return;
        }

        var cpus = new List<int>();
        var text = file.Read();
        while (!text.IsEmpty)
        {
            var line = AsciiNumbers.NextLine(ref text);
            if (!line.StartsWith("cpu"u8))
            {
                break;
            }

            if (Utf8Parser.TryParse(line[3..], out int cpu, out _))
            {
                cpus.Add(cpu);
            }
        }

        var total = Add(new SensorDescriptor("cpu.usage", "CPU usage", SensorKind.CpuUsage, "%", "/proc/stat"));
        var slots = new int[cpus.Count == 0 ? 0 : cpus.Max() + 1];
        Array.Fill(slots, -1);
        foreach (var cpu in cpus)
        {
            slots[cpu] = Add(new SensorDescriptor($"cpu.core{cpu}.usage", $"CPU {cpu} usage", SensorKind.CpuCoreUsage, "%", "/proc/stat") { Index = cpu });
        }

        _readers.Add(new ProcStatReader(file, total, slots));
    }

    private void AddCpuFrequency()
    {
        var cores = new List<(int Cpu, KernelFile File)>();
        foreach (var (cpu, directory) in CpuDirectories())
        {
            if (Open(Path.Combine(directory, "cpufreq", "scaling_cur_freq")) is { } file)
            {
                cores.Add((cpu, file));
            }
        }

        if (cores.Count == 0)
        {
            _diagnostics.Add(_isVirtualMachine
                ? "CPU frequency: not exposed inside this virtual machine (no cpufreq driver)."
                : "CPU frequency: no cpufreq driver is active, or its files are not readable.");
            return;
        }

        var average = Add(new SensorDescriptor("cpu.frequency", "CPU frequency (average)", SensorKind.CpuFrequency, "MHz", "cpufreq"));
        var slots = cores
            .Select(c => Add(new SensorDescriptor($"cpu.core{c.Cpu}.frequency", $"CPU {c.Cpu} frequency", SensorKind.CpuCoreFrequency, "MHz", "cpufreq") { Index = c.Cpu }))
            .ToArray();
        _readers.Add(new CpuFrequencyReader(average, slots, cores.Select(c => c.File).ToArray()));
    }

    private sealed record TemperatureCandidate(string Id, string Name, string? Device, KernelFile File, double? Limit, int CpuPriority, string Source);

    private void AddTemperaturesAndFans()
    {
        var candidates = new List<TemperatureCandidate>();
        var hwmonNames = new HashSet<string>(StringComparer.Ordinal);
        var implausible = 0;
        foreach (var directory in _paths.Directories("/sys/class/hwmon", "hwmon*"))
        {
            var name = TextFile.Read(Path.Combine(directory, "name"));
            if (name is null)
            {
                continue;
            }

            hwmonNames.Add(name);
            if (name == "amdgpu")
            {
                continue; // read with the GPU sensors, which avoid waking a runtime-suspended GPU
            }

            var device = LinuxPaths.ResolveMapped(Path.Combine(directory, "device")) is { } d ? Path.GetFileName(d) : null;
            var key = device is null ? name : $"{name}@{device}";
            var display = HwmonDisplayName(name, device);
            // Old drivers keep their attributes in hwmonN/device.
            var attributeDirectory = Channels(directory, "temp", "_input").Count > 0 || Channels(directory, "fan", "_input").Count > 0
                ? directory
                : Path.Combine(directory, "device");
            foreach (var (channel, input) in Channels(attributeDirectory, "temp", "_input"))
            {
                var file = Open(input);
                if (file is null)
                {
                    continue;
                }

                if (!IsPlausibleMilliCelsius(file))
                {
                    implausible++;
                    continue;
                }

                var label = TextFile.Read(Path.Combine(attributeDirectory, $"temp{channel}_label"));
                var limit = PlausibleLimit(TextFile.ReadLong(Path.Combine(attributeDirectory, $"temp{channel}_crit")))
                    ?? PlausibleLimit(TextFile.ReadLong(Path.Combine(attributeDirectory, $"temp{channel}_max")));
                candidates.Add(new TemperatureCandidate(
                    $"hwmon.{key}.temp{channel}",
                    $"{display}: {label ?? $"temp{channel}"}",
                    display,
                    file,
                    limit,
                    CpuPriority(name, label),
                    $"hwmon {name}"));
            }

            foreach (var (channel, input) in Channels(attributeDirectory, "fan", "_input"))
            {
                if (Open(input) is not { } file)
                {
                    continue;
                }

                var label = TextFile.Read(Path.Combine(attributeDirectory, $"fan{channel}_label"));
                var slot = Add(new SensorDescriptor($"hwmon.{key}.fan{channel}", $"{display}: {label ?? $"fan {channel}"}", SensorKind.FanSpeed, "RPM", $"hwmon {name}") { Device = display });
                _readers.Add(new ValueReader(slot, file, 1));
            }
        }

        var zoneIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in _paths.Directories("/sys/class/thermal", "thermal_zone*"))
        {
            var type = TextFile.Read(Path.Combine(zone, "type"));
            if (type is null
                || hwmonNames.Contains(type.Replace('-', '_'))
                || (type == "x86_pkg_temp" && hwmonNames.Contains("coretemp"))
                || TextFile.Read(Path.Combine(zone, "mode")) == "disabled")
            {
                continue; // already exposed through hwmon, or switched off
            }

            var file = Open(Path.Combine(zone, "temp"));
            if (file is null)
            {
                continue;
            }

            if (!IsPlausibleMilliCelsius(file))
            {
                implausible++;
                continue;
            }

            var id = $"thermal.{type}";
            for (var n = 2; !zoneIds.Add(id); n++)
            {
                id = $"thermal.{type}#{n}";
            }

            var priority = type == "x86_pkg_temp" ? 2 : CpuZoneTypes.Contains(type, StringComparer.OrdinalIgnoreCase) ? 4 : int.MaxValue;
            candidates.Add(new TemperatureCandidate(id, $"Thermal zone: {type}", type, file, CriticalTrip(zone), priority, "thermal zone"));
        }

        var cpu = candidates.Where(c => c.CpuPriority < int.MaxValue).MinBy(c => c.CpuPriority);
        if (cpu is not null)
        {
            var slot = Add(new SensorDescriptor("cpu.temperature", "CPU temperature", SensorKind.CpuTemperature, "°C", $"{cpu.Source} ({cpu.Name})") { Device = "CPU", Limit = cpu.Limit });
            _readers.Add(new ValueReader(slot, cpu.File, 0.001));
        }
        else
        {
            _diagnostics.Add(_isVirtualMachine
                ? "CPU temperature: virtual machines do not expose the host's sensors."
                : "CPU temperature: no supported sensor found (coretemp / k10temp hwmon drivers or a CPU thermal zone); the driver may not be loaded or access is restricted.");
        }

        foreach (var candidate in candidates.Where(c => c != cpu))
        {
            var slot = Add(new SensorDescriptor(candidate.Id, candidate.Name, SensorKind.Temperature, "°C", candidate.Source) { Device = candidate.Device, Limit = candidate.Limit });
            _readers.Add(new ValueReader(slot, candidate.File, 0.001));
        }

        if (implausible > 0)
        {
            _diagnostics.Add(string.Create(CultureInfo.InvariantCulture, $"{implausible} temperature channel(s) ignored: their readings are outside {MinimumPlausibleCelsius}–{MaximumPlausibleCelsius} °C (disconnected inputs or values that do not follow the kernel's millidegree convention)."));
        }
    }

    private static int CpuPriority(string hwmonName, string? label) => hwmonName switch
    {
        "coretemp" => label == "Package id 0" ? 0 : int.MaxValue,
        "k10temp" or "zenpower" => label switch
        {
            "Tdie" => 0,
            "Tctl" => 1,
            _ => int.MaxValue,
        },
        _ => CpuZoneTypes.Contains(hwmonName, StringComparer.OrdinalIgnoreCase) ? 4 : int.MaxValue,
    };

    private static string HwmonDisplayName(string name, string? device) => name switch
    {
        "coretemp" or "k10temp" or "zenpower" => $"CPU ({name})",
        "nvme" => device is null ? "NVMe" : $"NVMe ({device})",
        "drivetemp" => device is null ? "Disk" : $"Disk ({device})",
        "acpitz" => "ACPI thermal zone",
        "radeon" or "nouveau" => $"GPU ({name})",
        _ when name.StartsWith("pch_", StringComparison.Ordinal) => "Chipset (PCH)",
        _ when name.StartsWith("iwlwifi", StringComparison.Ordinal) => "Wi-Fi",
        _ => name,
    };

    /// <summary>hwmon channels such as temp1_input…tempN_input, ordered by channel number.</summary>
    private static List<(int Channel, string Path)> Channels(string directory, string prefix, string suffix)
    {
        var channels = new List<(int Channel, string Path)>();
        try
        {
            if (!Directory.Exists(directory))
            {
                return channels;
            }

            foreach (var file in Directory.GetFiles(directory, $"{prefix}*{suffix}"))
            {
                var name = Path.GetFileName(file);
                if (int.TryParse(name.AsSpan(prefix.Length, name.Length - prefix.Length - suffix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var channel))
                {
                    channels.Add((channel, file));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        channels.Sort((a, b) => a.Channel.CompareTo(b.Channel));
        return channels;
    }

    private static bool IsPlausibleMilliCelsius(KernelFile file) =>
        file.TryReadLong(out var raw) && raw / 1000.0 is >= MinimumPlausibleCelsius and <= MaximumPlausibleCelsius;

    private static double? PlausibleLimit(long? milliCelsius) =>
        milliCelsius is { } value && value / 1000.0 is >= 40 and <= 150 ? value / 1000.0 : null;

    private static double? CriticalTrip(string zone)
    {
        for (var i = 0; i < 32; i++)
        {
            var type = TextFile.Read(Path.Combine(zone, $"trip_point_{i}_type"));
            if (type is null)
            {
                break;
            }

            if (type == "critical")
            {
                return PlausibleLimit(TextFile.ReadLong(Path.Combine(zone, $"trip_point_{i}_temp")));
            }
        }

        return null;
    }

    private void AddCpuPower()
    {
        var found = false;
        var denied = false;
        foreach (var zone in _paths.Directories("/sys/class/powercap", "intel-rapl:*"))
        {
            var zoneName = Path.GetFileName(zone);
            if (zoneName.Count(c => c == ':') != 1)
            {
                continue; // sub-domains (core, uncore, dram) of a package
            }

            var name = TextFile.Read(Path.Combine(zone, "name")) ?? zoneName;
            if (!name.StartsWith("package", StringComparison.Ordinal))
            {
                continue; // psys (whole platform) is not CPU power
            }

            var energy = Path.Combine(zone, "energy_uj");
            if (!File.Exists(energy))
            {
                continue;
            }

            found = true;
            if (Open(energy) is not { } file)
            {
                denied |= KernelFile.IsAccessDenied(energy);
                continue;
            }

            var slot = Add(new SensorDescriptor($"cpu.power.{name}", $"CPU package power ({name})", SensorKind.CpuPower, "W", "powercap RAPL") { Device = "CPU" });
            _readers.Add(new EnergyReader(slot, file, TextFile.ReadLong(Path.Combine(zone, "max_energy_range_uj")) ?? 0));
        }

        if (found && denied && !_sensors.Any(s => s.Kind == SensorKind.CpuPower))
        {
            _diagnostics.Add("CPU package power: the RAPL energy counters are readable only by root on this kernel (restricted since CVE-2020-8694); the application does not ask for elevated rights.");
        }
        else if (!found)
        {
            _diagnostics.Add(_isVirtualMachine
                ? "CPU power: not exposed inside a virtual machine."
                : RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86
                    ? "CPU power: no RAPL powercap interface (intel_rapl driver not loaded or not supported by this CPU)."
                    : "CPU power: Linux has no standard CPU power interface on this platform.");
        }
    }

    private void AddThrottling()
    {
        var files = new List<KernelFile>();
        var packages = new HashSet<long>();
        foreach (var (_, directory) in CpuDirectories())
        {
            var package = TextFile.ReadLong(Path.Combine(directory, "topology", "physical_package_id")) ?? 0;
            if (packages.Add(package) && Open(Path.Combine(directory, "thermal_throttle", "package_throttle_count")) is { } file)
            {
                files.Add(file);
            }
        }

        if (files.Count == 0)
        {
            if (!_isVirtualMachine && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86)
            {
                _diagnostics.Add("CPU throttling events: this CPU/kernel exposes no thermal throttle counter (Intel thermal_throttle interface); throttling is inferred from frequency and temperature.");
            }

            return;
        }

        long baseline = 0;
        foreach (var file in files)
        {
            baseline += file.TryReadLong(out var count) ? count : 0;
        }

        var slot = Add(new SensorDescriptor("cpu.throttling", "CPU thermal throttling events", SensorKind.CpuThrottling, "events", "thermal_throttle") { Device = "CPU" });
        _readers.Add(new ThrottleReader(slot, [.. files], baseline));
    }

    private void AddGpus(IReadOnlyList<LinuxGpus.Device> gpus)
    {
        var before = _sensors.Count;
        for (var index = 0; index < gpus.Count; index++)
        {
            var gpu = gpus[index];
            var label = LinuxGpus.Name(gpu) ?? gpu.Card;
            var key = gpu.PciSlot ?? gpu.Card;
            var cardDirectory = Path.GetDirectoryName(gpu.DeviceDirectory)!;
            switch (gpu.Driver)
            {
                case "amdgpu":
                    AddAmdGpu(gpu, index, label, key);
                    break;
                case "i915":
                    AddGpuValue(Gate(gpu), Path.Combine(cardDirectory, "gt_act_freq_mhz"), $"gpu.{key}.frequency", "GPU frequency", SensorKind.GpuFrequency, "MHz", 1, label, index, "i915");
                    _diagnostics.Add("Intel GPU usage: needs the i915 perf counters (CAP_PERFMON or perf_event_paranoid ≤ 0); only the GPU frequency is shown.");
                    break;
                case "xe":
                    AddGpuValue(Gate(gpu), Path.Combine(gpu.DeviceDirectory, "tile0", "gt0", "freq0", "act_freq"), $"gpu.{key}.frequency", "GPU frequency", SensorKind.GpuFrequency, "MHz", 1, label, index, "xe");
                    _diagnostics.Add("Intel GPU usage: needs the xe perf counters (CAP_PERFMON); only the GPU frequency is shown.");
                    break;
                case "nvidia":
                    AddNvidiaGpu(gpu, index, key);
                    break;
            }
        }

        AddKgsl();
        AddDevfreqGpus();
        if (_sensors.Count == before)
        {
            _diagnostics.Add(gpus.Count == 0
                ? "GPU sensors: no GPU is registered with the kernel (DRM)."
                : "GPU sensors: none of the supported interfaces were found (amdgpu, i915/xe, NVIDIA NVML, Adreno kgsl, devfreq).");
        }
    }

    /// <summary>runtime_status of a PCI GPU, used to skip reads (that would wake it up) while it is suspended.</summary>
    private KernelFile? Gate(LinuxGpus.Device gpu) => Open(Path.Combine(gpu.DeviceDirectory, "power", "runtime_status"), 32);

    private void AddGpuValue(KernelFile? gate, string path, string id, string name, SensorKind kind, string unit, double scale, string device, int? index, string source, double? limit = null)
    {
        var suspended = gate is not null && IsSuspended(gate);
        if (Open(path, probe: !suspended) is not { } file)
        {
            return;
        }

        var slot = Add(new SensorDescriptor(id, name, kind, unit, source) { Device = device, Index = index, Limit = limit });
        _readers.Add(new ValueReader(slot, file, scale, gate));
    }

    private void AddAmdGpu(LinuxGpus.Device gpu, int index, string label, string key)
    {
        var gate = Gate(gpu);
        var device = gpu.DeviceDirectory;
        AddGpuValue(gate, Path.Combine(device, "gpu_busy_percent"), $"gpu.{key}.usage", "GPU usage", SensorKind.GpuUsage, "%", 1, label, index, "amdgpu");
        var hwmon = _paths.Directories(Path.Combine("/sys/class/drm", gpu.Card, "device", "hwmon"), "hwmon*").FirstOrDefault();
        if (hwmon is not null)
        {
            foreach (var (channel, input) in Channels(hwmon, "temp", "_input"))
            {
                var channelLabel = TextFile.Read(Path.Combine(hwmon, $"temp{channel}_label")) ?? $"temp{channel}";
                var limit = PlausibleLimit(TextFile.ReadLong(Path.Combine(hwmon, $"temp{channel}_crit")));
                if (channel == 1)
                {
                    AddGpuValue(gate, input, $"gpu.{key}.temperature", "GPU temperature", SensorKind.GpuTemperature, "°C", 0.001, label, index, $"amdgpu hwmon ({channelLabel})", limit);
                }
                else
                {
                    AddGpuValue(gate, input, $"gpu.{key}.temp{channel}", $"GPU {channelLabel} temperature", SensorKind.Temperature, "°C", 0.001, label, index, "amdgpu hwmon", limit);
                }
            }

            var power = File.Exists(Path.Combine(hwmon, "power1_average")) ? "power1_average" : "power1_input";
            AddGpuValue(gate, Path.Combine(hwmon, power), $"gpu.{key}.power", "GPU power", SensorKind.GpuPower, "W", 1e-6, label, index, $"amdgpu hwmon ({power})");
            AddGpuValue(gate, Path.Combine(hwmon, "freq1_input"), $"gpu.{key}.frequency", "GPU frequency", SensorKind.GpuFrequency, "MHz", 1e-6, label, index, "amdgpu hwmon (sclk)");
            AddGpuValue(gate, Path.Combine(hwmon, "fan1_input"), $"gpu.{key}.fan", "GPU fan", SensorKind.FanSpeed, "RPM", 1, label, index, "amdgpu hwmon");
        }

        AddGpuValue(gate, Path.Combine(device, "mem_info_vram_used"), $"gpu.{key}.vram", "GPU memory used", SensorKind.GpuMemoryUsed, "MiB", 1.0 / (1 << 20), label, index, "amdgpu");
    }

    private void AddNvidiaGpu(LinuxGpus.Device gpu, int index, string key)
    {
        if (_nvml is null)
        {
            _diagnostics.Add("NVIDIA GPU sensors: need NVML (libnvidia-ml), which ships with the proprietary NVIDIA driver.");
            return;
        }

        if (gpu.PciSlot is null || !LinuxGpus.TryParsePciSlot(gpu.PciSlot, out var location))
        {
            return;
        }

        foreach (var handle in _nvml.Devices())
        {
            if (_nvml.PciLocation(handle) != location)
            {
                continue;
            }

            var label = _nvml.Name(handle) ?? LinuxGpus.Name(gpu) ?? gpu.Card;
            int Slot(bool supported, string id, string name, SensorKind kind, string unit) =>
                supported ? Add(new SensorDescriptor($"gpu.{key}.{id}", name, kind, unit, "NVML") { Device = label, Index = index }) : -1;
            var reader = new NvmlReader(
                _nvml,
                handle,
                Gate(gpu),
                Slot(_nvml.Utilization(handle) is not null, "usage", "GPU usage", SensorKind.GpuUsage, "%"),
                Slot(_nvml.Temperature(handle) is not null, "temperature", "GPU temperature", SensorKind.GpuTemperature, "°C"),
                Slot(_nvml.PowerWatts(handle) is not null, "power", "GPU power", SensorKind.GpuPower, "W"),
                Slot(_nvml.GraphicsClockMHz(handle) is not null, "frequency", "GPU frequency", SensorKind.GpuFrequency, "MHz"),
                Slot(_nvml.Memory(handle) is not null, "vram", "GPU memory used", SensorKind.GpuMemoryUsed, "MiB"));
            _readers.Add(reader);
            return;
        }
    }

    private void AddKgsl()
    {
        var kgsl = _paths["/sys/class/kgsl/kgsl-3d0"];
        if (!Directory.Exists(kgsl))
        {
            return;
        }

        const string Label = "Qualcomm Adreno";
        var before = _sensors.Count;
        AddGpuValue(null, Path.Combine(kgsl, "gpu_busy_percentage"), "gpu.kgsl.usage", "GPU usage", SensorKind.GpuUsage, "%", 1, Label, null, "kgsl");
        AddGpuValue(null, Path.Combine(kgsl, "gpuclk"), "gpu.kgsl.frequency", "GPU frequency", SensorKind.GpuFrequency, "MHz", 1e-6, Label, null, "kgsl");
        if (_sensors.Count == before)
        {
            _diagnostics.Add("Adreno GPU sensors (kgsl): present but not readable by applications on this system.");
        }
    }

    private void AddDevfreqGpus()
    {
        if (_sensors.Any(s => s.Id == "gpu.kgsl.frequency"))
        {
            return;
        }

        foreach (var device in _paths.Directories("/sys/class/devfreq"))
        {
            var name = Path.GetFileName(device);
            if (!name.Contains("gpu", StringComparison.OrdinalIgnoreCase) && !name.Contains("mali", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AddGpuValue(null, Path.Combine(device, "cur_freq"), $"gpu.devfreq.{name}.frequency", "GPU frequency", SensorKind.GpuFrequency, "MHz", 1e-6, name, null, "devfreq");
        }
    }

    private void AddMemory()
    {
        if (Open(_paths["/proc/meminfo"], 4096) is not { } file)
        {
            _diagnostics.Add("Memory usage: /proc/meminfo is not readable.");
            return;
        }

        var used = Add(new SensorDescriptor("memory.used", "Memory used", SensorKind.MemoryUsed, "GiB", "/proc/meminfo"));
        var load = Add(new SensorDescriptor("memory.load", "Memory load", SensorKind.MemoryLoad, "%", "/proc/meminfo"));
        _readers.Add(new MemInfoReader(used, load, file));
    }

    private void AddDisks()
    {
        var disks = new LinuxBlockDevices(_paths).DiskNames();
        if (disks.Count == 0)
        {
            return;
        }

        if (Open(_paths["/proc/diskstats"], 8192) is not { } file)
        {
            _diagnostics.Add("Disk activity: /proc/diskstats is not readable on this system.");
            return;
        }

        var read = new int[disks.Count];
        var write = new int[disks.Count];
        var active = new int[disks.Count];
        for (var i = 0; i < disks.Count; i++)
        {
            var disk = disks[i];
            read[i] = Add(new SensorDescriptor($"disk.{disk}.read", $"{disk} read", SensorKind.DiskRead, "MB/s", "/proc/diskstats") { Device = disk, Index = i });
            write[i] = Add(new SensorDescriptor($"disk.{disk}.write", $"{disk} write", SensorKind.DiskWrite, "MB/s", "/proc/diskstats") { Device = disk, Index = i });
            active[i] = Add(new SensorDescriptor($"disk.{disk}.active", $"{disk} active time", SensorKind.DiskActive, "%", "/proc/diskstats") { Device = disk, Index = i });
        }

        _readers.Add(new DiskStatsReader(file, disks, read, write, active));
    }

    private void AddBatteries()
    {
        var index = 0;
        foreach (var supply in _paths.Directories("/sys/class/power_supply"))
        {
            if (TextFile.Read(Path.Combine(supply, "type")) != "Battery" || TextFile.Read(Path.Combine(supply, "scope")) == "Device")
            {
                continue;
            }

            var name = Path.GetFileName(supply);
            if (Open(Path.Combine(supply, "capacity")) is { } capacity)
            {
                var slot = Add(new SensorDescriptor($"battery.{name}.charge", $"Battery charge ({name})", SensorKind.BatteryCharge, "%", "power_supply") { Device = name, Index = index });
                _readers.Add(new ValueReader(slot, capacity, 1));
            }

            var power = Open(Path.Combine(supply, "power_now"));
            var current = power is null ? Open(Path.Combine(supply, "current_now")) : null;
            var voltage = power is null ? Open(Path.Combine(supply, "voltage_now")) : null;
            if (power is not null || (current is not null && voltage is not null))
            {
                var slot = Add(new SensorDescriptor($"battery.{name}.power", $"Battery power ({name})", SensorKind.BatteryPower, "W", "power_supply") { Device = name, Index = index });
                _readers.Add(new BatteryPowerReader(slot, power, current, voltage));
            }

            index++;
        }
    }

    private static bool IsSuspended(KernelFile gate) => gate.Read().StartsWith("suspend"u8);

    private abstract class Reader
    {
        private readonly int[] _slots;

        protected Reader(int[] slots)
        {
            _slots = slots;
        }

        public bool IsEnabled(ReadOnlySpan<bool> enabled)
        {
            if (enabled.IsEmpty)
            {
                return true;
            }

            foreach (var slot in _slots)
            {
                if (enabled[slot])
                {
                    return true;
                }
            }

            return false;
        }

        public abstract void Read(Span<double> values, long timestamp, long sample);
    }

    /// <summary>One integer file × scale, skipped while its device is runtime-suspended.</summary>
    private sealed class ValueReader : Reader
    {
        private readonly int _slot;
        private readonly KernelFile _file;
        private readonly double _scale;
        private readonly KernelFile? _gate;

        public ValueReader(int slot, KernelFile file, double scale, KernelFile? gate = null)
            : base([slot])
        {
            _slot = slot;
            _file = file;
            _scale = scale;
            _gate = gate;
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            if (_gate is not null && IsSuspended(_gate))
            {
                return;
            }

            if (_file.TryReadLong(out var raw))
            {
                values[_slot] = raw * _scale;
            }
        }
    }

    /// <summary>CPU usage from the jiffies counters of /proc/stat (difference between two samples).</summary>
    private sealed class ProcStatReader : Reader
    {
        private readonly KernelFile _file;
        private readonly int _totalSlot;
        private readonly int[] _coreSlots;
        private readonly double[] _busy;
        private readonly double[] _total;
        private long _lastSample = long.MinValue;

        public ProcStatReader(KernelFile file, int totalSlot, int[] coreSlots)
            : base([totalSlot, .. coreSlots.Where(s => s >= 0)])
        {
            _file = file;
            _totalSlot = totalSlot;
            _coreSlots = coreSlots;
            _busy = new double[coreSlots.Length + 1];
            _total = new double[coreSlots.Length + 1];
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            var continuous = _lastSample == sample - 1;
            _lastSample = sample;
            var text = _file.Read();
            while (!text.IsEmpty)
            {
                var line = AsciiNumbers.NextLine(ref text);
                if (!line.StartsWith("cpu"u8))
                {
                    break; // the CPU lines come first
                }

                line = line[3..];
                int index;
                int slot;
                if (!line.IsEmpty && line[0] == (byte)' ')
                {
                    index = 0;
                    slot = _totalSlot;
                }
                else if (Utf8Parser.TryParse(line, out int cpu, out var consumed) && cpu >= 0 && cpu < _coreSlots.Length && _coreSlots[cpu] >= 0)
                {
                    line = line[consumed..];
                    index = cpu + 1;
                    slot = _coreSlots[cpu];
                }
                else
                {
                    continue;
                }

                // user nice system idle iowait irq softirq steal (guest time is already counted in user).
                double total = 0;
                double idle = 0;
                var field = 0;
                while (field < 8 && AsciiNumbers.TryReadNext(ref line, out var ticks))
                {
                    total += ticks;
                    if (field is 3 or 4)
                    {
                        idle += ticks;
                    }

                    field++;
                }

                if (field < 5)
                {
                    continue;
                }

                var busy = total - idle;
                var elapsed = total - _total[index];
                if (continuous && _total[index] > 0 && elapsed > 0)
                {
                    values[slot] = Math.Clamp((busy - _busy[index]) / elapsed * 100, 0, 100);
                }

                _busy[index] = busy;
                _total[index] = total;
            }
        }
    }

    private sealed class CpuFrequencyReader : Reader
    {
        private readonly int _averageSlot;
        private readonly int[] _coreSlots;
        private readonly KernelFile[] _files;

        public CpuFrequencyReader(int averageSlot, int[] coreSlots, KernelFile[] files)
            : base([averageSlot, .. coreSlots])
        {
            _averageSlot = averageSlot;
            _coreSlots = coreSlots;
            _files = files;
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            double sum = 0;
            var count = 0;
            for (var i = 0; i < _files.Length; i++)
            {
                if (_files[i].TryReadLong(out var kilohertz) && kilohertz > 0)
                {
                    var megahertz = kilohertz / 1000.0;
                    values[_coreSlots[i]] = megahertz;
                    sum += megahertz;
                    count++;
                }
            }

            if (count > 0)
            {
                values[_averageSlot] = sum / count;
            }
        }
    }

    /// <summary>Average power from a cumulative energy counter in µJ (RAPL), handling counter wrap-around.</summary>
    private sealed class EnergyReader : Reader
    {
        private readonly int _slot;
        private readonly KernelFile _file;
        private readonly long _range;
        private long _last = -1;
        private long _lastTimestamp;
        private long _lastSample = long.MinValue;

        public EnergyReader(int slot, KernelFile file, long rangeMicrojoules)
            : base([slot])
        {
            _slot = slot;
            _file = file;
            _range = rangeMicrojoules;
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            if (!_file.TryReadLong(out var energy))
            {
                _last = -1;
                return;
            }

            if (_last >= 0 && _lastSample == sample - 1)
            {
                var delta = energy - _last;
                if (delta < 0 && _range > 0)
                {
                    delta += _range;
                }

                var seconds = Stopwatch.GetElapsedTime(_lastTimestamp, timestamp).TotalSeconds;
                if (delta >= 0 && seconds > 0)
                {
                    values[_slot] = delta / 1e6 / seconds;
                }
            }

            _last = energy;
            _lastTimestamp = timestamp;
            _lastSample = sample;
        }
    }

    private sealed class ThrottleReader : Reader
    {
        private readonly int _slot;
        private readonly KernelFile[] _files;
        private readonly long _baseline;

        public ThrottleReader(int slot, KernelFile[] files, long baseline)
            : base([slot])
        {
            _slot = slot;
            _files = files;
            _baseline = baseline;
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            long sum = 0;
            foreach (var file in _files)
            {
                if (!file.TryReadLong(out var count))
                {
                    return;
                }

                sum += count;
            }

            values[_slot] = Math.Max(0, sum - _baseline);
        }
    }

    private sealed class MemInfoReader : Reader
    {
        private readonly int _usedSlot;
        private readonly int _loadSlot;
        private readonly KernelFile _file;

        public MemInfoReader(int usedSlot, int loadSlot, KernelFile file)
            : base([usedSlot, loadSlot])
        {
            _usedSlot = usedSlot;
            _loadSlot = loadSlot;
            _file = file;
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            var text = _file.Read();
            long total = -1;
            long available = -1;
            while (!text.IsEmpty && (total < 0 || available < 0))
            {
                var line = AsciiNumbers.NextLine(ref text);
                if (line.StartsWith("MemTotal:"u8))
                {
                    total = AsciiNumbers.TryParseLong(line["MemTotal:"u8.Length..], out var kib) ? kib : -1;
                }
                else if (line.StartsWith("MemAvailable:"u8))
                {
                    available = AsciiNumbers.TryParseLong(line["MemAvailable:"u8.Length..], out var kib) ? kib : -1;
                }
            }

            if (total > 0 && available >= 0)
            {
                var used = total - available;
                values[_usedSlot] = used * 1024.0 / (1L << 30);
                values[_loadSlot] = used * 100.0 / total;
            }
        }
    }

    /// <summary>Throughput and active time per disk from /proc/diskstats (sectors are always 512 bytes there).</summary>
    private sealed class DiskStatsReader : Reader
    {
        private readonly KernelFile _file;
        private readonly byte[][] _names;
        private readonly int[] _readSlots;
        private readonly int[] _writeSlots;
        private readonly int[] _activeSlots;
        private readonly double[] _sectorsRead;
        private readonly double[] _sectorsWritten;
        private readonly double[] _activeMilliseconds;
        private readonly long[] _seenAt;
        private readonly ulong[] _fields = new ulong[10];
        private long _lastTimestamp;
        private long _lastSample = long.MinValue;

        public DiskStatsReader(KernelFile file, IReadOnlyList<string> disks, int[] readSlots, int[] writeSlots, int[] activeSlots)
            : base([.. readSlots, .. writeSlots, .. activeSlots])
        {
            _file = file;
            _names = disks.Select(d => System.Text.Encoding.ASCII.GetBytes(d)).ToArray();
            _readSlots = readSlots;
            _writeSlots = writeSlots;
            _activeSlots = activeSlots;
            _sectorsRead = new double[disks.Count];
            _sectorsWritten = new double[disks.Count];
            _activeMilliseconds = new double[disks.Count];
            _seenAt = new long[disks.Count];
            Array.Fill(_seenAt, long.MinValue);
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            var continuous = _lastSample == sample - 1;
            var seconds = continuous ? Stopwatch.GetElapsedTime(_lastTimestamp, timestamp).TotalSeconds : 0;
            var text = _file.Read();
            while (!text.IsEmpty)
            {
                var line = AsciiNumbers.NextLine(ref text);
                AsciiNumbers.NextToken(ref line); // major
                AsciiNumbers.NextToken(ref line); // minor
                var name = AsciiNumbers.NextToken(ref line);
                var index = IndexOf(name);
                if (index < 0)
                {
                    continue;
                }

                // reads, merged, sectors read, ms reading, writes, merged, sectors written, ms writing, in flight, io ticks (ms)
                var count = 0;
                while (count < _fields.Length && AsciiNumbers.TryReadNext(ref line, out _fields[count]))
                {
                    count++;
                }

                if (count < _fields.Length)
                {
                    continue;
                }

                double sectorsRead = _fields[2];
                double sectorsWritten = _fields[6];
                double active = _fields[9];
                if (continuous && seconds > 0 && _seenAt[index] == sample - 1)
                {
                    values[_readSlots[index]] = Math.Max(0, sectorsRead - _sectorsRead[index]) * 512 / 1e6 / seconds;
                    values[_writeSlots[index]] = Math.Max(0, sectorsWritten - _sectorsWritten[index]) * 512 / 1e6 / seconds;
                    values[_activeSlots[index]] = Math.Clamp((active - _activeMilliseconds[index]) / (seconds * 1000) * 100, 0, 100);
                }

                _sectorsRead[index] = sectorsRead;
                _sectorsWritten[index] = sectorsWritten;
                _activeMilliseconds[index] = active;
                _seenAt[index] = sample;
            }

            _lastTimestamp = timestamp;
            _lastSample = sample;
        }

        private int IndexOf(ReadOnlySpan<byte> name)
        {
            for (var i = 0; i < _names.Length; i++)
            {
                if (name.SequenceEqual(_names[i]))
                {
                    return i;
                }
            }

            return -1;
        }
    }

    private sealed class BatteryPowerReader : Reader
    {
        private readonly int _slot;
        private readonly KernelFile? _power;
        private readonly KernelFile? _current;
        private readonly KernelFile? _voltage;

        public BatteryPowerReader(int slot, KernelFile? power, KernelFile? current, KernelFile? voltage)
            : base([slot])
        {
            _slot = slot;
            _power = power;
            _current = current;
            _voltage = voltage;
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            if (_power is not null)
            {
                if (_power.TryReadLong(out var microwatts))
                {
                    values[_slot] = Math.Abs(microwatts) / 1e6;
                }
            }
            else if (_current is not null && _voltage is not null
                && _current.TryReadLong(out var microamperes) && _voltage.TryReadLong(out var microvolts))
            {
                values[_slot] = Math.Abs(microamperes) * (double)microvolts / 1e12;
            }
        }
    }

    private sealed class NvmlReader : Reader
    {
        private readonly Nvml _nvml;
        private readonly nint _device;
        private readonly KernelFile? _gate;
        private readonly int _usage;
        private readonly int _temperature;
        private readonly int _power;
        private readonly int _clock;
        private readonly int _memory;

        public NvmlReader(Nvml nvml, nint device, KernelFile? gate, int usage, int temperature, int power, int clock, int memory)
            : base(new[] { usage, temperature, power, clock, memory }.Where(s => s >= 0).ToArray())
        {
            _nvml = nvml;
            _device = device;
            _gate = gate;
            _usage = usage;
            _temperature = temperature;
            _power = power;
            _clock = clock;
            _memory = memory;
        }

        public override void Read(Span<double> values, long timestamp, long sample)
        {
            if (_gate is not null && IsSuspended(_gate))
            {
                return; // NVML queries would wake a runtime-suspended GPU (laptops)
            }

            if (_usage >= 0 && _nvml.Utilization(_device) is { } usage)
            {
                values[_usage] = usage;
            }

            if (_temperature >= 0 && _nvml.Temperature(_device) is { } temperature)
            {
                values[_temperature] = temperature;
            }

            if (_power >= 0 && _nvml.PowerWatts(_device) is { } power)
            {
                values[_power] = power;
            }

            if (_clock >= 0 && _nvml.GraphicsClockMHz(_device) is { } clock)
            {
                values[_clock] = clock;
            }

            if (_memory >= 0 && _nvml.Memory(_device) is { } memory)
            {
                values[_memory] = memory.Used / (double)(1 << 20);
            }
        }
    }
}
