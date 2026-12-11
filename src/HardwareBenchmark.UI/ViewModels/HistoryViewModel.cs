using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>
/// Local history (offline, never sent anywhere): filters, details, notes, export, import, deletion and comparison of
/// the selected runs.
/// </summary>
public sealed partial class HistoryViewModel : PageViewModel
{
    private readonly HistoryService _history;
    private readonly NavigationService _navigation;
    private readonly DialogService _dialogs;
    private readonly ExportService _export;
    private readonly ComparisonViewModel _comparison;
    private readonly Choice<string?> _allDevices = Choice<string?>.Key(null, "history.allDevices");
    private bool _loaded;
    private int _queryVersion;

    public HistoryViewModel(HistoryService history, NavigationService navigation, DialogService dialogs, ExportService export, ComparisonViewModel comparison)
    {
        _history = history;
        _navigation = navigation;
        _dialogs = dialogs;
        _export = export;
        _comparison = comparison;
        Periods =
        [
            Choice<int?>.Key(null, "history.period.all"),
            Choice<int?>.Key(7, "history.period.7"),
            Choice<int?>.Key(30, "history.period.30"),
            Choice<int?>.Key(90, "history.period.90"),
            Choice<int?>.Key(365, "history.period.365"),
        ];
        Kinds = [Choice<RunKind?>.Key(null, "history.allKinds"), Choice<RunKind?>.Key(RunKind.Benchmark, "history.kind.Benchmark"), Choice<RunKind?>.Key(RunKind.StressTest, "history.kind.StressTest")];
        CategoryFilters = [Choice<BenchmarkCategory?>.Key(null, "history.allCategories"), .. Enum.GetValues<BenchmarkCategory>().Select(c => Choice<BenchmarkCategory?>.Key(c, $"category.{c}"))];
        ModeFilters = [Choice<BenchmarkMode?>.Key(null, "history.allModes"), .. Enum.GetValues<BenchmarkMode>().Select(m => Choice<BenchmarkMode?>.Key(m, $"mode.{m}"))];
        Devices = [_allDevices];
        SelectedPeriod = Periods[0];
        SelectedKind = Kinds[0];
        SelectedCategory = CategoryFilters[0];
        SelectedModeFilter = ModeFilters[0];
        SelectedDevice = _allDevices;
        Formats = [.. export.Formats.Select(f => new CommandItem(f.ToString().ToUpperInvariant(), ExportSelectedCommand, f))];
        history.Changed += async (_, _) =>
        {
            if (_loaded)
            {
                await LoadAsync();
            }
        };
        Tr.Instance.LanguageChanged += async (_, _) =>
        {
            if (_loaded)
            {
                await LoadAsync();
            }
        };
    }

    public IReadOnlyList<Choice<int?>> Periods { get; }

    [ObservableProperty]
    public partial Choice<int?>? SelectedPeriod { get; set; }

    public IReadOnlyList<Choice<RunKind?>> Kinds { get; }

    [ObservableProperty]
    public partial Choice<RunKind?>? SelectedKind { get; set; }

    public IReadOnlyList<Choice<BenchmarkCategory?>> CategoryFilters { get; }

    [ObservableProperty]
    public partial Choice<BenchmarkCategory?>? SelectedCategory { get; set; }

    public IReadOnlyList<Choice<BenchmarkMode?>> ModeFilters { get; }

    [ObservableProperty]
    public partial Choice<BenchmarkMode?>? SelectedModeFilter { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice<string?>> Devices { get; private set; }

    [ObservableProperty]
    public partial Choice<string?>? SelectedDevice { get; set; }

    [ObservableProperty]
    public partial string? SearchText { get; set; }

    public ObservableCollection<RunRowViewModel> Runs { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompareCommand), nameof(DeleteSelectedCommand), nameof(ExportSelectedCommand))]
    public partial int SelectedCount { get; private set; }

    public bool HasSelection => SelectedCount > 0;

    public string SelectionText => Tr.F("history.selected", SelectedCount);

    public IReadOnlyList<CommandItem> Formats { get; }

    public bool CanImport => _export.CanOpen;

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public override async void OnNavigatedTo(object? parameter)
    {
        OnPropertyChanged(nameof(CanImport));
        if (!_loaded)
        {
            _loaded = true;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private void Open(RunRowViewModel? run)
    {
        if (run is not null)
        {
            _navigation.Navigate(PageKey.RunDetail, run.Id);
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var run in Runs)
        {
            run.IsSelected = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private async Task CompareAsync()
    {
        var runs = await _history.GetManyAsync(Runs.Where(r => r.IsSelected).Select(r => r.Id));
        _comparison.Replace(runs);
        _navigation.Navigate(PageKey.Comparison);
    }

    private bool CanCompare() => SelectedCount >= 2;

    [RelayCommand(CanExecute = nameof(HasSelectionValue))]
    private async Task ExportSelectedAsync(ReportFormat format)
    {
        try
        {
            var runs = await _history.GetManyAsync(Runs.Where(r => r.IsSelected).Select(r => r.Id));
            var saved = await _export.ExportAsync(runs, format, ExportService.BaseName(runs));
            if (saved is not null)
            {
                Message = Tr.F("export.saved", saved);
            }
        }
        catch (Exception ex)
        {
            Error = Tr.F("export.failed", ex.Message);
        }
    }

    private bool HasSelectionValue(ReportFormat format) => SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(HasSelectionCount))]
    private async Task DeleteSelectedAsync()
    {
        var ids = Runs.Where(r => r.IsSelected).Select(r => r.Id).ToList();
        if (ids.Count == 0 || !await _dialogs.ConfirmAsync(Tr.T("history.deleteTitle"), Tr.F("history.deleteMany", ids.Count), Tr.T("common.delete"), Tr.T("common.cancel"), destructive: true))
        {
            return;
        }

        try
        {
            var deleted = await _history.DeleteAsync(ids);
            Message = Tr.F("history.deleted", deleted);
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
    }

    private bool HasSelectionCount() => SelectedCount > 0;

    [RelayCommand]
    private async Task ImportAsync()
    {
        Message = null;
        Error = null;
        try
        {
            var (runs, errors, source) = await _export.OpenReportsAsync();
            if (runs.Count == 0 && errors.Count == 0)
            {
                return;
            }

            var modified = runs.Where(r => r.Integrity == IntegrityStatus.Mismatch).ToList();
            var allowModified = modified.Count > 0 && await _dialogs.ConfirmAsync(
                Tr.T("import.modifiedTitle"), Tr.F("import.modifiedMessage", modified.Count), Tr.T("import.importAnyway"), Tr.T("import.skipModified"), destructive: true);
            var duplicates = new List<ImportedRun>();
            foreach (var run in runs)
            {
                if (await _history.GetAsync(run.Run.Id) is not null)
                {
                    duplicates.Add(run);
                }
            }

            var replace = duplicates.Count > 0 && await _dialogs.ConfirmAsync(
                Tr.T("import.duplicatesTitle"), Tr.F("import.duplicatesMessage", duplicates.Count), Tr.T("import.replace"), Tr.T("import.keep"));
            var outcomes = await _history.ImportAsync(runs, source, replace, allowModified);
            var imported = outcomes.Count(o => o.Decision == ImportDecision.Imported);
            var replaced = outcomes.Count(o => o.Decision == ImportDecision.Replaced);
            var skipped = outcomes.Count(o => o.Decision is ImportDecision.AlreadyInHistory or ImportDecision.RejectedModified);
            Message = Tr.F("import.result", imported, replaced, skipped);
            if (errors.Count > 0)
            {
                Error = string.Join(Environment.NewLine, errors);
            }
        }
        catch (Exception ex)
        {
            Error = Tr.F("import.failed", ex.Message);
        }
    }

    partial void OnSelectedPeriodChanged(Choice<int?>? value) => Reload();

    partial void OnSelectedKindChanged(Choice<RunKind?>? value) => Reload();

    partial void OnSelectedCategoryChanged(Choice<BenchmarkCategory?>? value) => Reload();

    partial void OnSelectedModeFilterChanged(Choice<BenchmarkMode?>? value) => Reload();

    partial void OnSelectedDeviceChanged(Choice<string?>? value) => Reload();

    partial void OnSearchTextChanged(string? value) => Reload();

    partial void OnSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
    }

    private async void Reload()
    {
        if (_loaded)
        {
            await LoadAsync();
        }
    }

    private async Task LoadAsync()
    {
        var version = ++_queryVersion;
        IsLoading = true;
        try
        {
            var query = new RunQuery
            {
                Kind = SelectedKind?.Value,
                Category = SelectedCategory?.Value,
                Mode = SelectedModeFilter?.Value,
                DeviceFingerprint = SelectedDevice?.Value,
                From = SelectedPeriod?.Value is { } days ? DateTimeOffset.UtcNow.AddDays(-days) : null,
                Text = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                Take = 1000,
            };
            var runs = await _history.QueryAsync(query);
            var devices = await _history.GetDevicesAsync();
            if (version != _queryVersion)
            {
                return;
            }

            var selected = Runs.Where(r => r.IsSelected).Select(r => r.Id).ToHashSet();
            foreach (var row in Runs)
            {
                row.PropertyChanged -= OnRowChanged;
            }

            Runs.Clear();
            foreach (var summary in runs)
            {
                var row = new RunRowViewModel(summary) { IsSelected = selected.Contains(summary.Id), OpenCommand = OpenCommand };
                row.PropertyChanged += OnRowChanged;
                Runs.Add(row);
            }

            UpdateDevices(devices);
            IsEmpty = Runs.Count == 0;
            SelectedCount = Runs.Count(r => r.IsSelected);
            Error = null;
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
        finally
        {
            if (version == _queryVersion)
            {
                IsLoading = false;
            }
        }
    }

    private void UpdateDevices(IReadOnlyList<DeviceSummary> devices)
    {
        var current = SelectedDevice?.Value;
        if (Devices.Count == devices.Count + 1 && devices.All(d => Devices.Any(c => c.Value == d.Fingerprint)))
        {
            return;
        }

        Devices = [_allDevices, .. devices.Select(d => Choice<string?>.Fixed(d.Fingerprint, $"{d.Name} ({d.Platform}, {d.RunCount})"))];
        SelectedDevice = Devices.FirstOrDefault(d => d.Value == current) ?? _allDevices;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunRowViewModel.IsSelected))
        {
            SelectedCount = Runs.Count(r => r.IsSelected);
        }
    }
}
