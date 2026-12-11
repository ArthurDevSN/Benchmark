using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>
/// Hardware identification (CPU, GPU, memory, storage with SMART, system, firmware, displays, battery, power). Values
/// the platform does not expose are shown as unavailable, with the reasons the platform layer reported.
/// </summary>
public sealed partial class SystemInfoViewModel : PageViewModel
{
    private readonly HardwareInfoService _hardware;
    private bool _loaded;

    public SystemInfoViewModel(HardwareInfoService hardware)
    {
        _hardware = hardware;
        Tr.Instance.LanguageChanged += (_, _) => Show();
    }

    [ObservableProperty]
    public partial IReadOnlyList<InfoSection> Sections { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Diagnostics { get; private set; } = [];

    public bool HasDiagnostics => Diagnostics.Count > 0;

    [ObservableProperty]
    public partial InfoSection? Graphics { get; private set; }

    [ObservableProperty]
    public partial string? RendererClass { get; private set; }

    [ObservableProperty]
    public partial StatusKind RendererStatus { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string? CapturedAt { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    private HardwareSnapshot? Snapshot { get; set; }

    private GraphicsContextSummary? GraphicsSummary { get; set; }

    public override async void OnNavigatedTo(object? parameter)
    {
        if (!_loaded)
        {
            _loaded = true;
            await LoadAsync(refresh: false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => LoadAsync(refresh: true);

    private bool CanRefresh() => !IsLoading;

    partial void OnDiagnosticsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasDiagnostics));

    private async Task LoadAsync(bool refresh)
    {
        IsLoading = true;
        Error = null;
        try
        {
            Snapshot = await _hardware.GetSnapshotAsync(refresh);
            Show();
            GraphicsSummary = await _hardware.GetGraphicsAsync(null, refresh);
            Show();
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.hardware", ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Show()
    {
        if (Snapshot is not { } hw)
        {
            return;
        }

        var l = Tr.Instance.Localizer;
        CapturedAt = Tr.F("info.capturedAt", Fmt.Date(hw.CapturedAt));
        var sections = new List<InfoSection>
        {
            SystemSection(hw.System),
            CpuSection(hw.Cpu),
        };
        sections.AddRange(hw.Gpus.Count == 0
            ? [new InfoSection(Tr.T("hw.gpu"), [new(Tr.T("info.adapter"), Fmt.Unavailable)])]
            : hw.Gpus.Select((g, i) => GpuSection(g, hw.Gpus.Count > 1 ? i + 1 : null)));
        sections.Add(MemorySection(hw.Memory));
        sections.AddRange(hw.Storage.Count == 0
            ? [new InfoSection(Tr.T("hw.storage"), [new(Tr.T("info.devices"), Fmt.Unavailable)])]
            : hw.Storage.Select(StorageSection));
        if (hw.Displays.Count > 0)
        {
            sections.Add(new InfoSection(Tr.T("hw.display"), hw.Displays.Select(d => new InfoRow(
                (d.Name ?? Tr.T("info.display")) + (d.IsPrimary ? $" ({Tr.T("info.primary")})" : string.Empty),
                $"{d.Width} × {d.Height}" + (d.RefreshRateHz is { } hz ? $" @ {l.Number(hz, 0)} Hz" : string.Empty) + (d.ScaleFactor is { } scale ? $" · {l.Number(scale * 100, 0)} %" : string.Empty))).ToList()));
        }
        else
        {
            sections.Add(new InfoSection(Tr.T("hw.display"), [new(Tr.T("info.displays"), Fmt.Unavailable)]));
        }

        sections.Add(PowerSection(hw.Power, hw.Battery));
        Sections = sections;
        Diagnostics = hw.Diagnostics;
        ShowGraphics();
    }

    private void ShowGraphics()
    {
        if (GraphicsSummary is not { } g)
        {
            Graphics = null;
            RendererClass = null;
            return;
        }

        if (!g.IsAvailable)
        {
            Graphics = new InfoSection(Tr.T("info.graphicsApi"), [new(Tr.T("info.status"), Tr.T("info.noContext"))], g.Error);
            RendererClass = null;
            return;
        }

        var l = Tr.Instance.Localizer;
        Graphics = new InfoSection(Tr.T("info.graphicsApi"),
        [
            new(Tr.T("info.api"), Fmt.Text(g.Api)),
            new(Tr.T("info.renderer"), Fmt.Text(g.Renderer)),
            new(Tr.T("info.vendor"), Fmt.Text(g.Vendor)),
            new(Tr.T("info.driver"), Fmt.Text(g.DriverVersion)),
            new(Tr.T("info.shadingLanguage"), Fmt.Text(g.ShadingLanguage)),
            new(Tr.T("info.context"), Fmt.Text(g.Context)),
            new(Tr.T("info.compute"), Fmt.YesNo(g.SupportsCompute)),
            new(Tr.T("info.tessellation"), Fmt.YesNo(g.SupportsTessellation)),
            new(Tr.T("info.maxRenderTarget"), g.LargestRenderTarget is { } size ? $"{l.Number(size, 0)} × {l.Number(size, 0)}" : Fmt.Unavailable),
            new(Tr.T("info.videoMemory"), Fmt.Bytes(g.VideoMemoryBytes)),
        ], g.RendererClassReason is { } reason ? Tr.F("info.rendererReason", reason) : null);
        RendererClass = g.RendererClass is { } rc ? Tr.T($"renderer.{rc}") : Tr.T("renderer.unknown");
        RendererStatus = g.RendererClass switch
        {
            GraphicsRendererClass.Hardware => StatusKind.Good,
            GraphicsRendererClass.Software => StatusKind.Warning,
            GraphicsRendererClass.Virtual => StatusKind.Warning,
            _ => StatusKind.Neutral,
        };
    }

    private static InfoSection SystemSection(SystemInfo s)
    {
        var rows = new List<InfoRow>
        {
            new(Tr.T("info.os"), Fmt.Text(s.OsDescription())),
            new(Tr.T("info.kernel"), Fmt.Text(s.KernelVersion)),
            new(Tr.T("info.architecture"), $"{s.OsArchitecture} ({Tr.T("info.process")}: {s.ProcessArchitecture})"),
            new(Tr.T("info.manufacturer"), Fmt.Text(s.DeviceManufacturer)),
            new(Tr.T("info.model"), Fmt.Text(s.DeviceModel)),
            new(Tr.T("info.motherboard"), Fmt.Text(string.Join(' ', new[] { s.MotherboardVendor, s.MotherboardModel }.Where(v => !string.IsNullOrWhiteSpace(v))))),
            new(Tr.T("info.firmware"), Fmt.Text(string.Join(' ', new[] { s.FirmwareType, s.FirmwareVendor, s.FirmwareVersion, s.FirmwareDate }.Where(v => !string.IsNullOrWhiteSpace(v))))),
            new(Tr.T("info.uptime"), s.Uptime is { } up ? Uptime(up) : Fmt.Unavailable),
            new(Tr.T("info.runtime"), Fmt.Text(s.RuntimeVersion) + (s.RuntimeIdentifier is { } rid ? $" ({rid})" : string.Empty)),
            new(Tr.T("hw.virtualMachine"), Fmt.YesNo(s.IsVirtualMachine)),
        };
        return new InfoSection(Tr.T("hw.system"), rows);
    }

    private static string Uptime(TimeSpan value) =>
        value.TotalDays >= 1 ? Tr.F("info.uptimeDays", (int)value.TotalDays, value.Hours, value.Minutes) : Tr.F("info.uptimeHours", value.Hours, value.Minutes);

    private static InfoSection CpuSection(CpuInfo c)
    {
        var l = Tr.Instance.Localizer;
        var rows = new List<InfoRow>
        {
            new(Tr.T("info.model"), Fmt.Text(c.Model)),
            new(Tr.T("info.vendor"), Fmt.Text(c.Vendor)),
            new(Tr.T("info.architecture"), c.Architecture),
            new(Tr.T("info.physicalCores"), c.PhysicalCores is { } cores ? l.Number(cores, 0) : Fmt.Unavailable),
            new(Tr.T("info.logicalProcessors"), l.Number(c.LogicalProcessors, 0)),
        };
        if (c.PerformanceCores is { } p && c.EfficiencyCores is { } e)
        {
            rows.Add(new(Tr.T("info.hybrid"), Tr.F("info.hybridValue", p, e)));
        }

        if (c.Packages is > 1)
        {
            rows.Add(new(Tr.T("info.packages"), l.Number(c.Packages.Value, 0)));
        }

        rows.Add(new(Tr.T("info.baseFrequency"), Fmt.Frequency(c.BaseFrequencyMHz)));
        rows.Add(new(Tr.T("info.maxFrequency"), Fmt.Frequency(c.MaxFrequencyMHz)));
        rows.Add(new(Tr.T("info.currentFrequency"), Fmt.Frequency(c.CurrentFrequencyMHz)));
        rows.Add(new(Tr.T("info.identification"), Fmt.Text(c.Identification)));
        if (c.Caches.Count == 0)
        {
            rows.Add(new(Tr.T("info.cache"), Fmt.Unavailable));
        }

        foreach (var cache in c.Caches.OrderBy(x => x.Level).ThenBy(x => x.Type, StringComparer.Ordinal))
        {
            rows.Add(new($"{Tr.T("info.cache")} L{cache.Level} {cache.Type}", Fmt.Bytes(cache.SizeBytes) + (cache.Instances is > 1 ? $" × {cache.Instances}" : string.Empty)));
        }

        rows.Add(new(Tr.T("info.instructionSets"), c.InstructionSets.Count > 0 ? string.Join(", ", c.InstructionSets) : Fmt.Unavailable));
        if (c.Hypervisor is { } hypervisor)
        {
            rows.Add(new(Tr.T("info.hypervisor"), hypervisor));
        }

        return new InfoSection(Tr.T("hw.cpu"), rows, Source(c.Source));
    }

    private static InfoSection GpuSection(GpuInfo g, int? index)
    {
        var rows = new List<InfoRow>
        {
            new(Tr.T("info.name"), Fmt.Text(g.Name)),
            new(Tr.T("info.vendor"), Fmt.Text(g.Vendor)),
            new(Tr.T("info.type"), Tr.T($"gpuType.{g.Type}") + (g.TypeSource is { } source ? $" ({source})" : string.Empty)),
            new(Tr.T("info.pciIds"), g.VendorId is null && g.DeviceId is null ? Fmt.Unavailable : $"{g.VendorId ?? "?"}:{g.DeviceId ?? "?"}"),
            new(Tr.T("info.driver"), Fmt.Text(g.DriverVersion)),
            new(Tr.T("info.dedicatedMemory"), Fmt.Bytes(g.DedicatedMemoryBytes)),
            new(Tr.T("info.sharedMemory"), Fmt.Bytes(g.SharedMemoryBytes)),
            new(Tr.T("info.apis"), g.SupportedApis.Count > 0 ? string.Join(", ", g.SupportedApis) : Fmt.Unavailable),
            new(Tr.T("info.maxResolution"), Fmt.Text(g.MaxResolution)),
            new(Tr.T("info.rayTracing"), Fmt.YesNo(g.HardwareRayTracing) + (g.RayTracingDetails is { } rt ? $" — {rt}" : string.Empty)),
        };
        return new InfoSection(index is { } i ? $"{Tr.T("hw.gpu")} {i}" : Tr.T("hw.gpu"), rows, Source(g.Source));
    }

    private static InfoSection MemorySection(MemoryInfo m)
    {
        var l = Tr.Instance.Localizer;
        var rows = new List<InfoRow>
        {
            new(Tr.T("info.total"), Fmt.Bytes(m.TotalBytes)),
            new(Tr.T("info.available"), Fmt.Bytes(m.AvailableBytes)),
            new(Tr.T("info.used"), Fmt.Bytes(m.UsedBytes)),
            new(Tr.T("info.type"), Fmt.Text(m.Type)),
            new(Tr.T("info.speed"), m.SpeedMTps is { } speed ? $"{l.Number(speed, 0)} MT/s" : Fmt.Unavailable),
            new(Tr.T("info.modules"), m.ModuleCount is { } count ? (m.SlotCount is { } slots ? Tr.F("info.modulesOfSlots", count, slots) : l.Number(count, 0)) : Fmt.Unavailable),
        };
        foreach (var module in m.Modules)
        {
            var parts = new[]
            {
                Fmt.Bytes(module.CapacityBytes),
                module.Type,
                module.SpeedMTps is { } s ? $"{l.Number(s, 0)} MT/s" : null,
                module.Manufacturer,
                module.PartNumber,
                module.FormFactor,
            }.Where(p => !string.IsNullOrWhiteSpace(p));
            rows.Add(new(module.Slot ?? Tr.T("info.module"), string.Join(" · ", parts)));
        }

        return new InfoSection(Tr.T("hw.memory"), rows, Source(m.Source));
    }

    private static InfoSection StorageSection(StorageDeviceInfo d)
    {
        var rows = new List<InfoRow>
        {
            new(Tr.T("info.model"), Fmt.Text(d.Model)),
            new(Tr.T("info.vendor"), Fmt.Text(d.Vendor)),
            new(Tr.T("info.device"), Fmt.Text(d.DeviceName)),
            new(Tr.T("info.capacity"), Fmt.Bytes(d.CapacityBytes)),
            new(Tr.T("info.media"), Tr.T($"media.{d.MediaType}")),
            new(Tr.T("info.interface"), Fmt.Text(d.Interface)),
            new(Tr.T("info.removable"), Fmt.YesNo(d.IsRemovable)),
            new(Tr.T("info.temperature"), Fmt.Temperature(d.TemperatureCelsius)),
            new(Tr.T("info.smart"), Fmt.Text(d.SmartStatus)),
        };
        foreach (var volume in d.Volumes)
        {
            var space = volume.TotalBytes is { } total
                ? Tr.F("info.volumeSpace", Fmt.Bytes(volume.FreeBytes), Fmt.Bytes(total))
                : Fmt.Unavailable;
            rows.Add(new(volume.MountPoint, (volume.FileSystem is { } fs ? $"{fs} · " : string.Empty) + space));
        }

        return new InfoSection(d.Model ?? d.DeviceName ?? Tr.T("hw.storage"), rows, Source(d.Source));
    }

    private static InfoSection PowerSection(PowerInfo power, BatteryInfo? battery)
    {
        var l = Tr.Instance.Localizer;
        var rows = new List<InfoRow>
        {
            new(Tr.T("info.powerSource"), Tr.T($"power.{power.Source}")),
            new(Tr.T("info.powerMode"), Fmt.Text(power.PowerMode)),
            new(Tr.T("info.lowPowerMode"), Fmt.YesNo(power.LowPowerMode)),
            new(Tr.T("info.thermalState"), power.ThermalState == OsThermalState.Unknown ? Fmt.Unavailable : Tr.T($"thermal.{power.ThermalState}")),
        };
        if (battery is null)
        {
            rows.Add(new(Tr.T("hw.battery"), Tr.T("info.noBattery")));
        }
        else
        {
            rows.Add(new(Tr.T("info.charge"), battery.ChargePercent is { } charge ? l.Number(charge, 0) + " %" : Fmt.Unavailable));
            rows.Add(new(Tr.T("info.batteryState"), Tr.T($"battery.{battery.State}")));
            rows.Add(new(Tr.T("info.powerDraw"), battery.PowerDrawWatts is { } w ? l.Number(w, 1) + " W" : Fmt.Unavailable));
            rows.Add(new(Tr.T("info.health"), battery.HealthPercent is { } health ? l.Number(health, 0) + " %" : Fmt.Unavailable));
            rows.Add(new(Tr.T("info.cycles"), battery.CycleCount is { } cycles ? l.Number(cycles, 0) : Fmt.Unavailable));
        }

        return new InfoSection(Tr.T("info.power"), rows);
    }

    private static string? Source(string? source) => string.IsNullOrWhiteSpace(source) ? null : Tr.F("info.source", source);
}
