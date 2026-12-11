using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>A stored run: every result and condition, notes, export, comparison and deletion.</summary>
public sealed partial class RunDetailViewModel : PageViewModel
{
    private readonly HistoryService _history;
    private readonly NavigationService _navigation;
    private readonly DialogService _dialogs;
    private readonly ExportService _export;
    private readonly BenchmarkSession _session;
    private readonly ComparisonViewModel _comparison;
    private BenchmarkRun? _run;

    public RunDetailViewModel(HistoryService history, NavigationService navigation, DialogService dialogs, ExportService export, BenchmarkSession session, ComparisonViewModel comparison)
    {
        _history = history;
        _navigation = navigation;
        _dialogs = dialogs;
        _export = export;
        _session = session;
        _comparison = comparison;
        Formats = [.. export.Formats.Select(f => new CommandItem(f.ToString().ToUpperInvariant(), ExportCommand, f))];
        Tr.Instance.LanguageChanged += (_, _) => Show();
    }

    [ObservableProperty]
    public partial RunResultsViewModel? Results { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveNotesCommand))]
    public partial string? Notes { get; set; }

    public IReadOnlyList<CommandItem> Formats { get; }

    public bool CanExport => _export.CanSave;

    public override async void OnNavigatedTo(object? parameter)
    {
        if (parameter is not Guid id)
        {
            return;
        }

        Message = null;
        Error = null;
        if (_run?.Id == id)
        {
            return;
        }

        IsLoading = true;
        Results = null;
        try
        {
            _run = await _history.GetAsync(id);
            if (_run is null)
            {
                Error = Tr.T("detail.notFound");
                return;
            }

            Notes = _run.Notes;
            Show();
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveNotes))]
    private async Task SaveNotesAsync()
    {
        if (_run is null)
        {
            return;
        }

        try
        {
            await _history.UpdateNotesAsync(_run.Id, Notes);
            _run.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
            Message = Tr.T("detail.notesSaved");
            SaveNotesCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
    }

    private bool CanSaveNotes() => _run is not null && !string.Equals(_run.Notes ?? string.Empty, (Notes ?? string.Empty).Trim(), StringComparison.Ordinal);

    [RelayCommand]
    private async Task ExportAsync(ReportFormat format)
    {
        if (_run is null)
        {
            return;
        }

        try
        {
            var saved = await _export.ExportAsync([_run], format, ExportService.BaseName([_run]));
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

    [RelayCommand]
    private void Compare()
    {
        if (_run is null)
        {
            return;
        }

        _comparison.Add(_run);
        _navigation.Navigate(PageKey.Comparison);
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_run is null)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(Tr.T("history.deleteTitle"), Tr.F("history.deleteOne", Results?.Subtitle ?? string.Empty), Tr.T("common.delete"), Tr.T("common.cancel"), destructive: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await _history.DeleteAsync([_run.Id]);
            _run = null;
            Results = null;
            _navigation.GoBack();
        }
        catch (Exception ex)
        {
            Error = Tr.F("error.history", ex.Message);
        }
    }

    partial void OnNotesChanged(string? value) => SaveNotesCommand.NotifyCanExecuteChanged();

    private void Show()
    {
        if (_run is not null)
        {
            Results = new RunResultsViewModel(_run, _session.IsScoringCalibrated);
        }
    }
}
