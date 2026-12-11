using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Category check box of the dashboard.</summary>
public sealed partial class CategoryOption : ObservableObject
{
    public CategoryOption(BenchmarkCategory category)
    {
        Category = category;
        Tr.Instance.LanguageChanged += (_, _) => OnPropertyChanged(nameof(Title));
    }

    public BenchmarkCategory Category { get; }

    public string Title => Tr.Instance.Localizer.Category(Category);

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}

/// <summary>Overview: this device, a one-click full run, the latest results and recent history.</summary>
public sealed partial class DashboardViewModel : PageViewModel
{
    private readonly HardwareInfoService _hardware;
    private readonly HistoryService _history;
    private readonly NavigationService _navigation;
    private readonly SettingsService _settings;
    private bool _loaded;

    public DashboardViewModel(HardwareInfoService hardware, HistoryService history, NavigationService navigation, SettingsService settings, BenchmarkSession session)
    {
        _hardware = hardware;
        _history = history;
        _navigation = navigation;
        _settings = settings;
        Session = session;
        Modes = [.. Enum.GetValues<BenchmarkMode>().Select(m => Choice<BenchmarkMode>.Key(m, $"mode.{m}"))];
        SelectedMode = Modes.Find(settings.Current.DefaultMode);
        Categories = [.. session.AvailableCategories.Select(c => new CategoryOption(c))];
        foreach (var category in Categories)
        {
            category.PropertyChanged += (_, _) => RunCommand.NotifyCanExecuteChanged();
        }

        session.PropertyChanged += OnSessionChanged;
        session.RunFinished += (_, _) => UpdateChanges();
        history.Changed += async (_, _) => await LoadHistoryAsync();
        hardware.SnapshotUpdated += (_, snapshot) => ShowDevice(snapshot);
        Tr.Instance.LanguageChanged += async (_, _) =>
        {
            if (_hardware.Latest is { } snapshot)
            {
                ShowDevice(snapshot);
            }

            UpdateChanges();
            await LoadHistoryAsync();
        };
    }

    public BenchmarkSession Session { get; }

    public IReadOnlyList<Choice<BenchmarkMode>> Modes { get; }

    [ObservableProperty]
    public partial Choice<BenchmarkMode>? SelectedMode { get; set; }

    public IReadOnlyList<CategoryOption> Categories { get; }

    [ObservableProperty]
    public partial string DeviceName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<InfoRow> Device { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsLoadingDevice { get; private set; }

    [ObservableProperty]
    public partial RunResultsViewModel? Latest { get; private set; }

    public bool HasLatest => Latest is not null;

    public ObservableCollection<RunRowViewModel> Recent { get; } = [];

    [ObservableProperty]
    public partial bool HasRecent { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChangeRow> Changes { get; private set; } = [];

    public bool HasChanges => Changes.Count > 0;

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public override async void OnNavigatedTo(object? parameter)
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        await Task.WhenAll(LoadDeviceAsync(), LoadHistoryAsync());
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        var categories = Categories.Where(c => c.IsSelected).Select(c => c.Category).ToList();
        if (categories.Count == 0)
        {
            return;
        }

        var mode = SelectedMode?.Value ?? BenchmarkMode.Standard;
        await Session.RunAsync(Session.CreateRequest(categories, mode));
    }

    private bool CanRun() => !Session.IsMeasuring && Categories.Any(c => c.IsSelected);

    [RelayCommand]
    private void OpenRun(RunRowViewModel? run)
    {
        if (run is not null)
        {
            _navigation.Navigate(PageKey.RunDetail, run.Id);
        }
    }

    [RelayCommand]
    private void OpenLatest()
    {
        if (Latest is { } latest)
        {
            _navigation.Navigate(PageKey.RunDetail, latest.Run.Id);
        }
    }

    [RelayCommand]
    private void Navigate(PageKey page) => _navigation.Navigate(page);

    partial void OnLatestChanged(RunResultsViewModel? value) => OnPropertyChanged(nameof(HasLatest));

    partial void OnChangesChanged(IReadOnlyList<ChangeRow> value) => OnPropertyChanged(nameof(HasChanges));

    partial void OnSelectedModeChanged(Choice<BenchmarkMode>? value)
    {
        if (value is not null && value.Value != _settings.Current.DefaultMode)
        {
            _settings.Update(s => s with { DefaultMode = value.Value });
        }
    }

    private async Task LoadDeviceAsync()
    {
        IsLoadingDevice = true;
        try
        {
            ShowDevice(await _hardware.GetSnapshotAsync());
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.hardware", ex.Message);
        }
        finally
        {
            IsLoadingDevice = false;
        }
    }

    private void ShowDevice(HardwareSnapshot hw)
    {
        var model = string.Join(' ', new[] { hw.System.DeviceManufacturer, hw.System.DeviceModel }.Where(s => !string.IsNullOrWhiteSpace(s)));
        DeviceName = string.IsNullOrWhiteSpace(model) ? Fmt.Text(hw.Cpu.Model) : model;
        Device = RunResultsViewModel.BuildHardware(hw);
    }

    private async Task LoadHistoryAsync()
    {
        try
        {
            var recent = await _history.QueryAsync(new RunQuery { Take = 5 });
            Recent.Clear();
            foreach (var run in recent)
            {
                Recent.Add(new RunRowViewModel(run) { OpenCommand = OpenRunCommand });
            }

            HasRecent = Recent.Count > 0;
            var latest = recent.FirstOrDefault(r => r.Kind == RunKind.Benchmark)
                ?? (await _history.QueryAsync(new RunQuery { Kind = RunKind.Benchmark, Take = 1 })).FirstOrDefault();
            Latest = latest is not null && await _history.GetAsync(latest.Id) is { } stored ? new RunResultsViewModel(stored, Session.IsScoringCalibrated) : null;
            Error = null;
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
    }

    private void UpdateChanges() => Changes = Session.LastChanges.Select(ChangeRow.From).ToList();

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BenchmarkSession.IsRunning))
        {
            RunCommand.NotifyCanExecuteChanged();
        }
    }
}
