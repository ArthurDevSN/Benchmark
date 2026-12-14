using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Comparison;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Controls;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>A run in the comparison. <see cref="Slot"/> is its color everywhere on the page.</summary>
public sealed record ComparedRun(int Slot, string Label, string Detail, BenchmarkRun Run, ICommand RemoveCommand);

/// <summary>Value of one run in a compared row (<see cref="Slot"/> is the run's color key).</summary>
public sealed record ComparisonValue(int Slot, string Run, string Value);

/// <summary>One compared result: a value per run, the difference to the first run and bars of relative performance.</summary>
public sealed record ComparisonRowModel(string Name, string Unit, IReadOnlyList<ComparisonValue> Values, IReadOnlyList<BarItem> Bars, bool IsComparable, string? Reason, string? Winner)
{
    public bool HasReason => !string.IsNullOrEmpty(Reason);

    public bool HasWinner => Winner is not null;

    /// <summary>Bars are drawn only for comparable results; the others list the values with the reason.</summary>
    public bool HasBars => Bars.Count > 0;
}

public sealed record ComparisonSection(string Title, IReadOnlyList<ComparisonRowModel> Rows);

/// <summary>
/// Side-by-side comparison of up to eight runs (from the history or from exported files). Only results with identical
/// comparability keys are compared; the others are listed with the reason.
/// </summary>
public sealed partial class ComparisonViewModel : PageViewModel
{
    public const int MaxRuns = ChartTheme.SeriesSlots;
    private readonly ExportService _export;
    private readonly NavigationService _navigation;
    private readonly List<BenchmarkRun> _runs = [];
    private bool _sameDevice = true;

    public ComparisonViewModel(ExportService export, NavigationService navigation)
    {
        _export = export;
        _navigation = navigation;
        Formats = [.. export.Formats.Select(f => new CommandItem(f.ToString().ToUpperInvariant(), ExportCommand, f))];
        Tr.Instance.LanguageChanged += (_, _) => Recompute();
    }

    public ObservableCollection<ComparedRun> Runs { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ComparisonSection> Sections { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Warnings { get; private set; } = [];

    public bool HasWarnings => Warnings.Count > 0;

    [ObservableProperty]
    public partial bool OnlyComparable { get; set; } = true;

    /// <summary>Why nothing is listed although two or more runs were added (no result measured the same way).</summary>
    [ObservableProperty]
    public partial string? EmptyMessage { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool CanCompare { get; private set; }

    public bool NeedsMoreRuns => !CanCompare;

    public IReadOnlyList<CommandItem> Formats { get; }

    public bool CanImport => _export.CanOpen;

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public override void OnNavigatedTo(object? parameter) => OnPropertyChanged(nameof(CanImport));

    public void Add(BenchmarkRun run)
    {
        if (_runs.Any(r => r.Id == run.Id))
        {
            return;
        }

        if (_runs.Count >= MaxRuns)
        {
            Error = Tr.F("compare.tooMany", MaxRuns);
            return;
        }

        _runs.Add(run);
        Recompute();
    }

    public void Replace(IEnumerable<BenchmarkRun> runs)
    {
        _runs.Clear();
        _runs.AddRange(runs.DistinctBy(r => r.Id).Take(MaxRuns));
        Error = null;
        Recompute();
    }

    [RelayCommand]
    private void Remove(ComparedRun? run)
    {
        if (run is not null && _runs.Remove(run.Run))
        {
            Recompute();
        }
    }

    [RelayCommand]
    private void Clear()
    {
        _runs.Clear();
        Recompute();
    }

    [RelayCommand]
    private void AddFromHistory() => _navigation.Navigate(PageKey.History);

    /// <summary>Adds runs from exported JSON reports without storing them in the history.</summary>
    [RelayCommand]
    private async Task AddFromFileAsync()
    {
        Error = null;
        try
        {
            var (runs, errors, _) = await _export.OpenReportsAsync();
            foreach (var run in runs)
            {
                if (run.Integrity == Application.Reports.IntegrityStatus.Mismatch)
                {
                    run.Run.Notes = Tr.T("compare.modifiedNote");
                }

                Add(run.Run);
            }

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

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private async Task ExportAsync(ReportFormat format)
    {
        try
        {
            var saved = await _export.ExportAsync([.. _runs], format, ExportService.BaseName(_runs));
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

    partial void OnOnlyComparableChanged(bool value) => Recompute();

    partial void OnWarningsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasWarnings));

    partial void OnCanCompareChanged(bool value) => OnPropertyChanged(nameof(NeedsMoreRuns));

    private void Recompute()
    {
        var l = Tr.Instance.Localizer;
        Runs.Clear();
        _sameDevice = _runs.Select(r => r.Device.Fingerprint).Distinct(StringComparer.Ordinal).Count() <= 1;
        for (var i = 0; i < _runs.Count; i++)
        {
            var run = _runs[i];
            var detail = string.Join(" · ", new[]
            {
                _sameDevice ? run.Device.Name : $"{Title(run)} · {Fmt.Date(run.StartedAt)}",
                run.Kind == RunKind.Benchmark ? l.Mode(run.Mode) : null,
                run.ScoringModelVersion,
                run.IsImported ? Tr.T("report.imported") : null,
            }.Where(s => !string.IsNullOrEmpty(s)));
            Runs.Add(new ComparedRun(i, Label(i), detail, run, RemoveCommand));
        }

        CanCompare = _runs.Count >= 2;
        if (!CanCompare)
        {
            Sections = [];
            Warnings = [];
            EmptyMessage = null;
            return;
        }

        var comparison = ComparisonEngine.Compare(_runs);
        var sections = new List<ComparisonSection>();
        var scoreRows = comparison.Scores
            .Where(r => r.IsComparable || !OnlyComparable)
            .Select(r => Row(l.Score(r.Kind), string.Empty, r.Cells, r.IsComparable, r.NotComparableReason, v => l.Number(v, 0)))
            .ToList();
        if (scoreRows.Count > 0)
        {
            sections.Add(new ComparisonSection(Tr.T("report.scores"), scoreRows));
        }

        foreach (var group in comparison.Tests.Where(r => r.IsComparable || !OnlyComparable).GroupBy(r => r.Category).OrderBy(g => g.Key))
        {
            sections.Add(new ComparisonSection(l.Category(group.Key), group
                .Select(r => Row(l.TestName(r.TestId, r.Name) + (r.Class == WorkloadClass.Accelerated ? $" ({l[$"class.{r.Class}"]})" : string.Empty), r.Unit, r.Cells, r.IsComparable, r.NotComparableReason, Fmt.Measurement))
                .ToList()));
        }

        Sections = sections;
        Warnings = [.. comparison.Warnings.Select(Tr.Instance.Localizer.Message)];
        EmptyMessage = sections.Count > 0 ? null : Tr.T(OnlyComparable ? "compare.noneComparable" : "compare.noResults");
    }

    /// <summary>
    /// Name of a run in the lists and charts: its device when the runs come from several devices, otherwise what was
    /// measured and when (the device name would be the same for all of them).
    /// </summary>
    private string Label(int index) =>
        _sameDevice ? $"{index + 1}. {Title(_runs[index])} · {Fmt.Date(_runs[index].StartedAt)}" : $"{index + 1}. {_runs[index].Device.Name}";

    private static string Title(BenchmarkRun run)
    {
        var l = Tr.Instance.Localizer;
        return run.Kind == RunKind.StressTest && run.Stress is { } stress
            ? Tr.F("run.stressTitle", l.StressKind(stress.Kind))
            : string.Join(" · ", run.Categories.Select(l.Category));
    }

    private ComparisonRowModel Row(string name, string unit, IReadOnlyList<ComparisonCell?> cells, bool comparable, string? reason, Func<double, string> format)
    {
        var values = new List<ComparisonValue>();
        var bars = new List<BarItem>();
        string? winner = null;
        for (var i = 0; i < cells.Count; i++)
        {
            var label = Label(i);
            if (cells[i] is not { } cell)
            {
                values.Add(new ComparisonValue(i, label, "—"));
                continue;
            }

            var text = string.IsNullOrEmpty(unit) ? format(cell.Value) : $"{format(cell.Value)} {unit}";
            var difference = i == 0 ? Tr.T("compare.baseline") : Fmt.SignedPercent(cell.DifferencePercent);
            values.Add(new ComparisonValue(i, label, i == 0 || !comparable ? text : $"{text} ({difference})"));
            if (comparable)
            {
                // Bars carry the run number only: the run list above pairs each number and color with the full description.
                bars.Add(new BarItem(Tr.F("compare.runNumber", i + 1), cell.RelativePerformance, text, i, cell.IsBest ? $"{difference} · {Tr.T("compare.best")}" : difference));
            }

            if (comparable && cell.IsBest)
            {
                winner = Tr.F("compare.winner", label);
            }
        }

        return new ComparisonRowModel(name, unit, values, bars, comparable, reason, winner);
    }
}
