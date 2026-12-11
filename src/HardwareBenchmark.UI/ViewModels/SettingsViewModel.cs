using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Settings;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Preferences. Every change is applied and saved at once (no "save" button to forget).</summary>
public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly SettingsService _settings;
    private readonly HistoryService _history;
    private readonly DialogService _dialogs;
    private readonly FileService _files;

    public SettingsViewModel(SettingsService settings, HistoryService history, DialogService dialogs, FileService files)
    {
        _settings = settings;
        _history = history;
        _dialogs = dialogs;
        _files = files;
        Languages =
        [
            Choice<string>.Key("system", "settings.languageSystem"),
            Choice<string>.Fixed("en", "English"),
            Choice<string>.Fixed("pt-BR", "Português (Brasil)"),
        ];
        Themes = [.. Enum.GetValues<AppTheme>().Select(t => Choice<AppTheme>.Key(t, $"theme.{t}"))];
        Modes = [.. Enum.GetValues<BenchmarkMode>().Select(m => Choice<BenchmarkMode>.Key(m, $"mode.{m}"))];
        Intervals = [.. new[] { 250, 500, 1000, 2000, 5000 }.Select(ms => new Choice<int>(ms, () => Fmt.Interval(TimeSpan.FromMilliseconds(ms))))];
        settings.Changed += (_, _) => RaiseAll();
    }

    private static readonly string[] SettingProperties =
    [
        nameof(SelectedLanguage), nameof(SelectedTheme), nameof(SelectedMode), nameof(SelectedInterval), nameof(CollectTelemetry),
        nameof(PinThreads), nameof(DetectRegressions), nameof(IncludeHostNameInExports), nameof(MaxCpuTemperature), nameof(MaxGpuTemperature),
        nameof(SaveError), nameof(HasSaveError),
    ];

    private AppSettings Current => _settings.Current;

    public IReadOnlyList<Choice<string>> Languages { get; }

    public Choice<string>? SelectedLanguage
    {
        get => Languages.Find(Current.Language);
        set
        {
            if (value is not null && value.Value != Current.Language)
            {
                Apply(s => s with { Language = value.Value });
            }
        }
    }

    public IReadOnlyList<Choice<AppTheme>> Themes { get; }

    public Choice<AppTheme>? SelectedTheme
    {
        get => Themes.Find(Current.Theme);
        set
        {
            if (value is not null && value.Value != Current.Theme)
            {
                Apply(s => s with { Theme = value.Value });
            }
        }
    }

    public IReadOnlyList<Choice<BenchmarkMode>> Modes { get; }

    public Choice<BenchmarkMode>? SelectedMode
    {
        get => Modes.Find(Current.DefaultMode);
        set
        {
            if (value is not null && value.Value != Current.DefaultMode)
            {
                Apply(s => s with { DefaultMode = value.Value });
            }
        }
    }

    public IReadOnlyList<Choice<int>> Intervals { get; }

    public Choice<int>? SelectedInterval
    {
        get => Intervals.Find(Current.MonitoringIntervalMs) ?? Intervals[2];
        set
        {
            if (value is not null && value.Value != Current.MonitoringIntervalMs)
            {
                Apply(s => s with { MonitoringIntervalMs = value.Value });
            }
        }
    }

    public bool CollectTelemetry
    {
        get => Current.CollectTelemetry;
        set
        {
            if (value != Current.CollectTelemetry)
            {
                Apply(s => s with { CollectTelemetry = value });
            }
        }
    }

    public bool PinThreads
    {
        get => Current.PinThreads;
        set
        {
            if (value != Current.PinThreads)
            {
                Apply(s => s with { PinThreads = value });
            }
        }
    }

    public bool DetectRegressions
    {
        get => Current.DetectRegressions;
        set
        {
            if (value != Current.DetectRegressions)
            {
                Apply(s => s with { DetectRegressions = value });
            }
        }
    }

    public bool IncludeHostNameInExports
    {
        get => Current.IncludeHostNameInExports;
        set
        {
            if (value != Current.IncludeHostNameInExports)
            {
                Apply(s => s with { IncludeHostNameInExports = value });
            }
        }
    }

    public decimal? MaxCpuTemperature
    {
        get => (decimal)Current.StressMaxCpuTemperatureC;
        set
        {
            if (value is { } v && (double)v != Current.StressMaxCpuTemperatureC)
            {
                Apply(s => s with { StressMaxCpuTemperatureC = (double)v });
            }
        }
    }

    public decimal? MaxGpuTemperature
    {
        get => (decimal)Current.StressMaxGpuTemperatureC;
        set
        {
            if (value is { } v && (double)v != Current.StressMaxGpuTemperatureC)
            {
                Apply(s => s with { StressMaxGpuTemperatureC = (double)v });
            }
        }
    }

    public decimal MinTemperature => (decimal)Application.Stress.StressSafetyPolicy.MinUserTemperatureC;

    public decimal MaxTemperature => (decimal)Application.Stress.StressSafetyPolicy.MaxUserTemperatureC;

    public string DataDirectory => _settings.DataDirectory;

    public string? SaveError => _settings.LastSaveError is { } error ? Tr.F("settings.saveFailed", error) : null;

    public bool HasSaveError => SaveError is not null;

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [RelayCommand]
    private async Task OpenDataFolderAsync()
    {
        if (!await _files.OpenFolderAsync(DataDirectory))
        {
            Message = Tr.F("settings.folderPath", DataDirectory);
        }
    }

    [RelayCommand]
    private async Task DeleteHistoryAsync()
    {
        if (!await _dialogs.ConfirmAsync(Tr.T("settings.deleteHistoryTitle"), Tr.T("settings.deleteHistoryMessage"), Tr.T("common.delete"), Tr.T("common.cancel"), destructive: true))
        {
            return;
        }

        try
        {
            var deleted = await _history.DeleteAllAsync();
            Message = Tr.F("history.deleted", deleted);
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        if (await _dialogs.ConfirmAsync(Tr.T("settings.resetTitle"), Tr.T("settings.resetMessage"), Tr.T("settings.reset"), Tr.T("common.cancel")))
        {
            _settings.Update(_ => new AppSettings());
            Message = Tr.T("settings.resetDone");
        }
    }

    private void Apply(Func<AppSettings, AppSettings> change) => _settings.Update(change);

    private void RaiseAll()
    {
        foreach (var name in SettingProperties)
        {
            OnPropertyChanged(name);
        }
    }
}
