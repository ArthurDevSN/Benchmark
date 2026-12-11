using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Storage;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

public sealed partial class CpuPageViewModel : BenchmarkPageViewModel
{
    public CpuPageViewModel(BenchmarkSession session, HistoryService history, NavigationService navigation, SettingsService settings)
        : base(BenchmarkCategory.Cpu, session, history, navigation, settings)
    {
        var logical = Environment.ProcessorCount;
        var options = new List<Choice<int?>> { new(null, () => Tr.F("cpu.threadsAll", logical)) };
        for (var n = 1; n < logical; n *= 2)
        {
            var count = n;
            options.Add(new Choice<int?>(count, () => Tr.Instance.Localizer.Number(count, 0)));
        }

        ThreadOptions = options;
        SelectedThreads = options[0];
    }

    public IReadOnlyList<Choice<int?>> ThreadOptions { get; }

    [ObservableProperty]
    public partial Choice<int?>? SelectedThreads { get; set; }

    public bool PinThreads
    {
        get => Settings.Current.PinThreads;
        set
        {
            if (value != Settings.Current.PinThreads)
            {
                Update(s => s with { PinThreads = value });
                OnPropertyChanged();
            }
        }
    }

    protected override int? Threads => SelectedThreads?.Value;

    protected override void OnSettingsChanged() => OnPropertyChanged(nameof(PinThreads));
}

public sealed partial class GpuPageViewModel : BenchmarkPageViewModel
{
    private readonly HardwareInfoService _hardware;
    private int _summaryVersion;

    public GpuPageViewModel(BenchmarkSession session, HistoryService history, NavigationService navigation, SettingsService settings, HardwareInfoService hardware)
        : base(BenchmarkCategory.Gpu, session, history, navigation, settings)
    {
        _hardware = hardware;
        Presets = [.. Enum.GetValues<GpuQualityPreset>().Select(p => Choice<GpuQualityPreset>.Key(p, $"preset.{p}"))];
        Resolutions = [.. Enum.GetValues<GpuResolution>().Select(r => Choice<GpuResolution>.Fixed(r, ResolutionTitle(r)))];
        Apis =
        [
            Choice<string?>.Key(null, "gpu.apiAuto"),
            Choice<string?>.Fixed("OpenGL", "OpenGL"),
            Choice<string?>.Fixed("OpenGL ES", "OpenGL ES"),
        ];
        Tr.Instance.LanguageChanged += (_, _) => ShowSummary();
    }

    public bool HasGraphicsEngine => _hardware.HasGraphicsEngine;

    public IReadOnlyList<Choice<GpuQualityPreset>> Presets { get; }

    public IReadOnlyList<Choice<GpuResolution>> Resolutions { get; }

    public IReadOnlyList<Choice<string?>> Apis { get; }

    public Choice<GpuQualityPreset>? SelectedPreset
    {
        get => Presets.Find(Settings.Current.GpuPreset);
        set => Apply(value, v => Settings.Current.GpuPreset != v.Value, v => Update(s => s with { GpuPreset = v.Value }));
    }

    public Choice<GpuResolution>? SelectedResolution
    {
        get => Resolutions.Find(Settings.Current.GpuResolution);
        set => Apply(value, v => Settings.Current.GpuResolution != v.Value, v => Update(s => s with { GpuResolution = v.Value }));
    }

    public Choice<string?>? SelectedApi
    {
        get => Apis.Find(Settings.Current.GpuApi);
        set => Apply(value, v => Settings.Current.GpuApi != v.Value, v =>
        {
            Update(s => s with { GpuApi = v.Value });
            LoadSummary(refresh: false);
        });
    }

    public bool AllowSoftwareRenderer
    {
        get => Settings.Current.GpuAllowSoftwareRenderer;
        set => Apply(value, v => Settings.Current.GpuAllowSoftwareRenderer != v, v => Update(s => s with { GpuAllowSoftwareRenderer = v }));
    }

    /// <summary>Presets and resolutions other than High at 1080p are measured but not scored (scores use one fixed workload).</summary>
    public bool IsScoredConfiguration => Settings.Current.GpuPreset == GpuQualityPreset.High && Settings.Current.GpuResolution == GpuResolution.FullHd1080;

    [ObservableProperty]
    public partial InfoSection? Graphics { get; private set; }

    [ObservableProperty]
    public partial string? RendererClass { get; private set; }

    [ObservableProperty]
    public partial StatusKind RendererStatus { get; private set; }

    [ObservableProperty]
    public partial string? RendererWarning { get; private set; }

    public bool HasRendererWarning => RendererWarning is not null;

    private GraphicsContextSummary? Summary { get; set; }

    public override void OnNavigatedTo(object? parameter)
    {
        base.OnNavigatedTo(parameter);
        if (Summary is null)
        {
            LoadSummary(refresh: false);
        }
    }

    [RelayCommand]
    private void RefreshGraphics() => LoadSummary(refresh: true);

    protected override void OnSettingsChanged()
    {
        OnPropertyChanged(nameof(SelectedPreset));
        OnPropertyChanged(nameof(SelectedResolution));
        OnPropertyChanged(nameof(SelectedApi));
        OnPropertyChanged(nameof(AllowSoftwareRenderer));
        OnPropertyChanged(nameof(IsScoredConfiguration));
        UpdateWarning();
    }

    partial void OnRendererWarningChanged(string? value) => OnPropertyChanged(nameof(HasRendererWarning));

    private static string ResolutionTitle(GpuResolution resolution)
    {
        var (width, height) = resolution.ToSize();
        return $"{resolution.ToLabel()} ({width} × {height})";
    }

    private void Apply<T>(T? value, Func<T, bool> changed, Action<T> update, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (value is null || !changed(value))
        {
            return;
        }

        update(value);
        OnPropertyChanged(property);
        OnPropertyChanged(nameof(IsScoredConfiguration));
        UpdateWarning();
        ReloadPlan();
    }

    private async void LoadSummary(bool refresh)
    {
        var version = ++_summaryVersion;
        if (Session.IsMeasuring && !refresh)
        {
            // Probing the driver while a measurement runs would disturb it; the summary loads on the next visit.
            return;
        }

        var summary = await _hardware.GetGraphicsAsync(Settings.Current.GpuApi, refresh);
        if (version == _summaryVersion)
        {
            Summary = summary;
            ShowSummary();
        }
    }

    private void ShowSummary()
    {
        if (Summary is not { } g)
        {
            return;
        }

        var l = Tr.Instance.Localizer;
        if (!g.IsAvailable)
        {
            Graphics = new InfoSection(Tr.T("info.graphicsApi"), [new(Tr.T("info.status"), Tr.T("info.noContext"))], g.Error);
            RendererClass = null;
        }
        else
        {
            Graphics = new InfoSection(Tr.T("info.graphicsApi"),
            [
                new(Tr.T("info.api"), Fmt.Text(g.Api)),
                new(Tr.T("info.renderer"), Fmt.Text(g.Renderer)),
                new(Tr.T("info.vendor"), Fmt.Text(g.Vendor)),
                new(Tr.T("info.driver"), Fmt.Text(g.DriverVersion)),
                new(Tr.T("info.compute"), Fmt.YesNo(g.SupportsCompute)),
                new(Tr.T("info.tessellation"), Fmt.YesNo(g.SupportsTessellation)),
                new(Tr.T("info.maxRenderTarget"), g.LargestRenderTarget is { } size ? $"{l.Number(size, 0)} × {l.Number(size, 0)}" : Fmt.Unavailable),
            ], g.RendererClassReason is { } reason ? Tr.F("info.rendererReason", reason) : null);
            RendererClass = g.RendererClass is { } rc ? Tr.T($"renderer.{rc}") : Tr.T("renderer.unknown");
            RendererStatus = g.RendererClass == GraphicsRendererClass.Hardware ? StatusKind.Good : StatusKind.Warning;
        }

        UpdateWarning();
    }

    private void UpdateWarning()
    {
        RendererWarning = Summary switch
        {
            { IsAvailable: false } => Tr.T("gpu.noContextWarning"),
            { RendererClass: GraphicsRendererClass.Software } when !Settings.Current.GpuAllowSoftwareRenderer => Tr.T("gpu.softwareBlocked"),
            { RendererClass: GraphicsRendererClass.Software } => Tr.T("gpu.softwareAllowed"),
            { RendererClass: GraphicsRendererClass.Virtual } => Tr.T("gpu.virtualWarning"),
            _ => null,
        };
    }
}

public sealed partial class MemoryPageViewModel : BenchmarkPageViewModel
{
    private readonly HardwareInfoService _hardware;

    public MemoryPageViewModel(BenchmarkSession session, HistoryService history, NavigationService navigation, SettingsService settings, HardwareInfoService hardware)
        : base(BenchmarkCategory.Memory, session, history, navigation, settings)
    {
        _hardware = hardware;
    }

    [ObservableProperty]
    public partial string? MemoryStatus { get; private set; }

    public override void OnNavigatedTo(object? parameter)
    {
        base.OnNavigatedTo(parameter);
        try
        {
            var memory = _hardware.ReadMemory();
            MemoryStatus = memory.TotalBytes is { } total
                ? Tr.F("memory.status", Fmt.Bytes(memory.AvailableBytes), Fmt.Bytes(total))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MemoryStatus = null;
        }
    }
}

public sealed partial class StoragePageViewModel : BenchmarkPageViewModel
{
    private static readonly int?[] Sizes = [null, 256, 512, 1024, 2048, 4096, 8192];
    private readonly FileService _files;
    private readonly HardwareInfoService _hardware;

    public StoragePageViewModel(BenchmarkSession session, HistoryService history, NavigationService navigation, SettingsService settings, FileService files, HardwareInfoService hardware)
        : base(BenchmarkCategory.Storage, session, history, navigation, settings)
    {
        _files = files;
        _hardware = hardware;
        FileSizes = [.. Sizes.Select(size => size is { } mib
            ? Choice<int?>.Fixed(mib, Fmt.Bytes(mib * 1024L * 1024))
            : new Choice<int?>(null, () => Tr.T("storage.sizeAuto")))];
    }

    public IReadOnlyList<Choice<int?>> FileSizes { get; }

    public Choice<int?>? SelectedFileSize
    {
        get => FileSizes.Find(Settings.Current.StorageFileSizeMiB) ?? FileSizes[0];
        set
        {
            if (value is not null && value.Value != Settings.Current.StorageFileSizeMiB)
            {
                Update(s => s with { StorageFileSizeMiB = value.Value });
                OnPropertyChanged();
                ReloadPlan();
            }
        }
    }

    public bool DirectIo
    {
        get => Settings.Current.StorageDirectIo;
        set
        {
            if (value != Settings.Current.StorageDirectIo)
            {
                Update(s => s with { StorageDirectIo = value });
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Folder chosen by the user (the test creates its own sub-folder there), or null for the default.</summary>
    public string? TargetDirectory => Settings.Current.StorageTargetDirectory;

    public bool HasCustomTarget => !string.IsNullOrWhiteSpace(TargetDirectory);

    /// <summary>Folder the test files will be created in.</summary>
    public string EffectiveFolder => HasCustomTarget
        ? Path.Combine(Path.GetFullPath(TargetDirectory!), StorageSession.CustomFolderName)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "HardwareBenchmark", StorageSession.DefaultFolderName);

    public bool CanPickFolder => _files.CanPickFolder;

    [ObservableProperty]
    public partial string? TargetInfo { get; private set; }

    public override void OnNavigatedTo(object? parameter)
    {
        base.OnNavigatedTo(parameter);
        OnPropertyChanged(nameof(CanPickFolder));
        UpdateTargetInfo();
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var folder = await _files.PickFolderAsync(Tr.T("storage.pickFolder"));
        if (folder is null)
        {
            return;
        }

        Update(s => s with { StorageTargetDirectory = folder });
        TargetChanged();
    }

    [RelayCommand]
    private void ResetTarget()
    {
        Update(s => s with { StorageTargetDirectory = null });
        TargetChanged();
    }

    protected override void OnSettingsChanged()
    {
        OnPropertyChanged(nameof(SelectedFileSize));
        OnPropertyChanged(nameof(DirectIo));
        OnPropertyChanged(nameof(TargetDirectory));
        OnPropertyChanged(nameof(HasCustomTarget));
        OnPropertyChanged(nameof(EffectiveFolder));
    }

    private void TargetChanged()
    {
        OnPropertyChanged(nameof(TargetDirectory));
        OnPropertyChanged(nameof(HasCustomTarget));
        OnPropertyChanged(nameof(EffectiveFolder));
        UpdateTargetInfo();
        ReloadPlan();
    }

    private async void UpdateTargetInfo()
    {
        var folder = EffectiveFolder;
        TargetInfo = await Task.Run(() =>
        {
            try
            {
                var probe = folder;
                while (!Directory.Exists(probe) && Path.GetDirectoryName(probe) is { } parent)
                {
                    probe = parent;
                }

                var drive = new DriveInfo(probe);
                var device = _hardware.Latest?.Storage.FirstOrDefault(d => d.Volumes.Any(v => string.Equals(v.MountPoint, drive.RootDirectory.FullName.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal) || string.Equals(v.MountPoint, drive.Name, StringComparison.Ordinal)));
                var text = Tr.F("storage.free", Fmt.Bytes(drive.AvailableFreeSpace), Fmt.Bytes(drive.TotalSize), drive.DriveFormat);
                return device?.Model is { } model ? $"{text} · {model}" : text;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return Tr.F("storage.freeUnknown", ex.Message);
            }
        });
    }
}
