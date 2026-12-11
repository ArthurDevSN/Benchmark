using System.Globalization;
using Android.App;
using Android.Content;
using Android.Hardware.Display;
using Android.OS;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Platform.Linux;

namespace HardwareBenchmark.Android;

/// <summary>
/// Android hardware information: what the Linux provider can read from /proc and /sys inside the app sandbox,
/// completed with public Android APIs that need no permission: device and SoC names (<see cref="Build"/>), battery
/// (<see cref="BatteryManager"/>), battery saver and thermal status (<see cref="PowerManager"/>), displays
/// (<see cref="DisplayManager"/>) and memory (<see cref="ActivityManager"/>). Values Android does not expose stay null.
/// </summary>
internal sealed class AndroidHardwareInfoProvider : IHardwareInfoProvider
{
    private readonly Context _context;
    private readonly LinuxHardwareInfoProvider _linux = new(new LinuxPaths(), "Android");

    public AndroidHardwareInfoProvider(Context context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public string PlatformName => "Android";

    public HardwareSnapshot Capture(CancellationToken cancellationToken = default)
    {
        var linux = _linux.Capture(cancellationToken);
        var diagnostics = new List<string>(linux.Diagnostics);
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            diagnostics.Add("Android reports its thermal status to apps from Android 10 (API 29): on this version the stress tests rely on temperature sensors only.");
        }

        var displays = ReadDisplays();
        return new HardwareSnapshot
        {
            CapturedAt = linux.CapturedAt,
            Cpu = WithSystemOnChip(linux.Cpu),
            Gpus = linux.Gpus,
            Memory = linux.Memory.TotalBytes is null ? ReadMemory() : linux.Memory,
            Storage = linux.Storage,
            System = ReadSystem(linux.System),
            Displays = displays.Count > 0 ? displays : linux.Displays,
            Battery = ReadBattery(),
            Power = ReadPowerState(),
            Diagnostics = diagnostics,
        };
    }

    public MemoryInfo ReadMemory()
    {
        var linux = _linux.ReadMemory();
        if (linux.TotalBytes is not null || _context.GetSystemService(Context.ActivityService) is not ActivityManager manager)
        {
            return linux;
        }

        using var info = new ActivityManager.MemoryInfo();
        manager.GetMemoryInfo(info);
        return new MemoryInfo
        {
            TotalBytes = info.TotalMem > 0 ? info.TotalMem : null,
            AvailableBytes = info.AvailMem > 0 ? info.AvailMem : null,
            Source = "ActivityManager.MemoryInfo",
        };
    }

    public PowerInfo ReadPowerState()
    {
        var battery = AndroidBattery.Read(_context);
        var power = _context.GetSystemService(Context.PowerService) as PowerManager;
        var thermal = OsThermalState.Unknown;
        if (power is not null && OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            // Android's seven levels on the four of the model: light and moderate throttling keep the user experience
            // intact (fair); severe is where Android asks apps to reduce their load (serious, which stops a stress
            // test on mobile); critical and above mean the platform is already shedding load (critical).
            thermal = power.CurrentThermalStatus switch
            {
                ThermalStatus.None => OsThermalState.Nominal,
                ThermalStatus.Light or ThermalStatus.Moderate => OsThermalState.Fair,
                ThermalStatus.Severe => OsThermalState.Serious,
                ThermalStatus.Critical or ThermalStatus.Emergency or ThermalStatus.Shutdown => OsThermalState.Critical,
                _ => OsThermalState.Unknown,
            };
        }

        var linux = _linux.ReadPowerState();
        return new PowerInfo
        {
            Source = battery switch
            {
                { ExternalPower: true } => PowerSource.Ac,
                { Present: true } => PowerSource.Battery,
                _ => linux.Source,
            },
            PowerMode = linux.PowerMode,
            LowPowerMode = power?.IsPowerSaveMode,
            ThermalState = thermal,
        };
    }

    public BatteryInfo? ReadBattery()
    {
        if (AndroidBattery.Read(_context) is not { Present: true } battery)
        {
            return null;
        }

        return new BatteryInfo
        {
            ChargePercent = battery.ChargePercent,
            State = battery.State,
            PowerDrawWatts = battery.PowerWatts,
            CycleCount = battery.CycleCount,
        };
    }

    public StorageDeviceInfo? ResolveStorageDevice(string path) => _linux.ResolveStorageDevice(path);

    public CacheSizes ReadCacheSizes() => _linux.ReadCacheSizes();

    private static SystemInfo ReadSystem(SystemInfo linux)
    {
        var hardware = Known(Build.Hardware);
        return new SystemInfo
        {
            OsName = "Android",
            OsVersion = string.Create(CultureInfo.InvariantCulture, $"{Build.VERSION.Release} (API {(int)Build.VERSION.SdkInt})"),
            KernelVersion = linux.KernelVersion,
            OsArchitecture = linux.OsArchitecture,
            ProcessArchitecture = linux.ProcessArchitecture,
            DeviceManufacturer = Known(Build.Manufacturer) ?? linux.DeviceManufacturer,
            DeviceModel = Known(Build.Model) ?? linux.DeviceModel,
            MotherboardVendor = linux.MotherboardVendor,
            MotherboardModel = Known(Build.Board) ?? linux.MotherboardModel,
            FirmwareType = linux.FirmwareType,
            FirmwareVendor = linux.FirmwareVendor,
            FirmwareVersion = Known(Build.Bootloader) ?? linux.FirmwareVersion,
            FirmwareDate = linux.FirmwareDate,
            Uptime = linux.Uptime,
            RuntimeVersion = linux.RuntimeVersion,
            RuntimeIdentifier = linux.RuntimeIdentifier,

            // "ranchu" and "goldfish" are the virtual boards of the Android emulator.
            IsVirtualMachine = hardware is "ranchu" or "goldfish" ? true : linux.IsVirtualMachine,
            HostName = linux.HostName,
        };
    }

    /// <summary>Adds the system-on-chip name that Android 12+ reports when the kernel files did not name it.</summary>
    private static CpuInfo WithSystemOnChip(CpuInfo cpu)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || Known(Build.SocModel) is not { } soc
            || (cpu.Model?.Contains(soc, StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return cpu;
        }

        var name = Known(Build.SocManufacturer) is { } maker ? $"{maker} {soc}" : soc;
        return new CpuInfo
        {
            Vendor = cpu.Vendor,
            Model = cpu.Model is null ? name : $"{name} ({cpu.Model})",
            Architecture = cpu.Architecture,
            PhysicalCores = cpu.PhysicalCores,
            LogicalProcessors = cpu.LogicalProcessors,
            Packages = cpu.Packages,
            PerformanceCores = cpu.PerformanceCores,
            EfficiencyCores = cpu.EfficiencyCores,
            BaseFrequencyMHz = cpu.BaseFrequencyMHz,
            MaxFrequencyMHz = cpu.MaxFrequencyMHz,
            CurrentFrequencyMHz = cpu.CurrentFrequencyMHz,
            Identification = cpu.Identification,
            Caches = cpu.Caches,
            InstructionSets = cpu.InstructionSets,
            Hypervisor = cpu.Hypervisor,
            Source = cpu.Source is null ? "Build.SOC_MODEL" : $"{cpu.Source}; Build.SOC_MODEL",
        };
    }

    private List<DisplayInfo> ReadDisplays()
    {
        var displays = new List<DisplayInfo>();
        if (_context.GetSystemService(Context.DisplayService) is not DisplayManager manager)
        {
            return displays;
        }

        var density = _context.Resources?.DisplayMetrics?.Density;
        foreach (var display in manager.GetDisplays() ?? [])
        {
            using (display)
            {
                if (display.GetMode() is not { } mode)
                {
                    continue;
                }

                var primary = display.DisplayId == global::Android.Views.Display.DefaultDisplay;
                displays.Add(new DisplayInfo(
                    display.Name,
                    mode.PhysicalWidth,
                    mode.PhysicalHeight,
                    mode.RefreshRate > 0 ? Math.Round(mode.RefreshRate, 2) : null,
                    primary && density is > 0 ? density : null,
                    primary));
            }
        }

        return displays;
    }

    /// <summary>Build fields hold "unknown" when the device maker left them empty.</summary>
    private static string? Known(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Equals(Build.Unknown, StringComparison.OrdinalIgnoreCase) ? null : value.Trim();
}
