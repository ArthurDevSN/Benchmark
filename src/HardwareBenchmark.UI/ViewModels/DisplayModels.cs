using System.Windows.Input;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Comparison;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Controls;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Label and value of an information list.</summary>
public sealed record InfoRow(string Label, string Value)
{
    public bool IsUnavailable => Value == Fmt.Unavailable;
}

/// <summary>Group of information rows with an optional note.</summary>
public sealed record InfoSection(string Title, IReadOnlyList<InfoRow> Rows, string? Note = null)
{
    public bool HasNote => !string.IsNullOrEmpty(Note);
}

/// <summary>Visual state of a status badge. The badge always shows a word, never only a color.</summary>
public enum StatusKind
{
    Neutral,
    Good,
    Warning,
    Serious,
    Critical,
}

/// <summary>A chart and the texts around it.</summary>
public sealed record ChartModel(string Title, IReadOnlyList<ChartSeries> Series, string? XTitle, string? YTitle)
{
    public bool LogX { get; init; }

    public bool IncludeZero { get; init; } = true;

    public double? YMaximum { get; init; }

    public double? XWindow { get; init; }

    public Func<double, string>? XFormat { get; init; }

    public Func<double, string>? YFormat { get; init; }

    /// <summary>X is elapsed time in seconds (see <see cref="TimeAxis"/>).</summary>
    public bool XIsTime { get; init; }

    public IReadOnlyList<ChartReferenceLine>? ReferenceLines { get; init; }

    public string? Note { get; init; }

    public bool HasNote => !string.IsNullOrEmpty(Note);

    /// <summary>Largest curve listed as a table under the chart (longer series are summarized by the chart and its note).</summary>
    public const int MaxTableRows = 256;

    /// <summary>
    /// The points of a single-series chart as text (the table view of the chart, for screen readers and for reading
    /// exact values); null for multi-series or long series.
    /// </summary>
    public IReadOnlyList<InfoRow>? Table => _table ??= BuildTable();

    /// <summary>False for live charts, whose table view is the list of current values next to them.</summary>
    public bool ShowTable { get; init; } = true;

    public bool HasTable => ShowTable && Series.Count == 1 && Series[0].Count is >= 1 and <= MaxTableRows;

    private IReadOnlyList<InfoRow>? _table;

    private List<InfoRow>? BuildTable()
    {
        if (!HasTable)
        {
            return null;
        }

        var series = Series[0];
        var x = XFormat ?? Tr.Instance.Localizer.Measurement;
        var y = YFormat ?? Tr.Instance.Localizer.Measurement;
        var unit = YFormat is null && !string.IsNullOrEmpty(YTitle) ? " " + YTitle : string.Empty;
        var rows = new List<InfoRow>(series.Count);
        for (var i = 0; i < series.Count; i++)
        {
            rows.Add(new InfoRow(x(series.X[i]), double.IsFinite(series.Y[i]) ? y(series.Y[i]) + unit : "—"));
        }

        return rows;
    }

    /// <summary>
    /// Axis of elapsed time in seconds, titled "time". Every tick of one axis uses the same notation: seconds ("45 s") for
    /// spans under two minutes, minutes and seconds ("3:20") beyond. Charts using it set <see cref="XIsTime"/>.
    /// </summary>
    public static (string Title, Func<double, string> Format) TimeAxis(double spanSeconds)
    {
        var l = Tr.Instance.Localizer;
        return spanSeconds >= 120
            ? (l["axis.time"], v => l.Duration(TimeSpan.FromSeconds(Math.Max(0, v))))
            : (l["axis.time"], v => l.Number(v, v % 1 == 0 ? 0 : 1) + " s");
    }

    /// <summary>Formatter of single values measured in <paramref name="unit"/> (sizes in KiB, seconds, plain numbers).</summary>
    public static Func<double, string> AxisFormat(string unit) => unit switch
    {
        "KiB" => Fmt.KibiBytes,
        "B" => v => Fmt.Bytes(v),
        "B/s" => v => Fmt.Bytes(v) + "/s",
        "s" => v => Tr.Instance.Localizer.Number(v, v % 1 == 0 ? 0 : 1) + " s",
        "threads" or "frame" => v => Tr.Instance.Localizer.Number(v, 0),
        _ => Tr.Instance.Localizer.Measurement,
    };
}

/// <summary>Score of a run (one of CPU single-core, multi-core, GPU, memory, storage, overall).</summary>
public sealed record ScoreTile(string Title, string Value, string? Note, bool HasScore);

/// <summary>One test result, with its details (statistics, secondary metrics, curves).</summary>
public sealed class TestRowViewModel
{
    public TestRowViewModel(TestResult test)
    {
        var l = Tr.Instance.Localizer;
        Test = test;
        Name = l.TestName(test.TestId, test.Name);
        var completed = test.Outcome == TestOutcome.Completed;
        Value = completed && test.Statistics.Count > 0 ? $"{Fmt.Measurement(test.Value)} {test.Unit}" : "—";
        Outcome = l.Outcome(test.Outcome);
        Status = test.Outcome switch
        {
            TestOutcome.Completed when test.Validation == ValidationStatus.Failed => StatusKind.Critical,
            TestOutcome.Completed => StatusKind.Good,
            TestOutcome.Failed => StatusKind.Critical,
            TestOutcome.Unsupported or TestOutcome.Skipped => StatusKind.Neutral,
            _ => StatusKind.Warning,
        };
        StatusText = completed ? l.Validation(test.Validation) : Outcome;
        Reason = test.OutcomeMessage ?? (test.Validation == ValidationStatus.Failed ? test.ValidationMessage : null);
        Score = test.Score is { } score ? Tr.Instance.Localizer.Number(score, 0) : null;
        Details = BuildDetails(test);
        Parameters = [.. test.Parameters.Select(p => new InfoRow(p.Key, p.Value))];
        Metrics = completed
            ? test.SecondaryMetrics.Select(m => new InfoRow(l.MetricName(m), $"{Fmt.Measurement(m.Value)} {m.Unit}".TrimEnd())).ToList()
            : [];
        Charts = completed ? BuildCharts(test) : [];
        Warnings = [.. test.Warnings.Select(l.Message)];
    }

    public TestResult Test { get; }

    public string Name { get; }

    public string Value { get; }

    public string Outcome { get; }

    public StatusKind Status { get; }

    public string StatusText { get; }

    public string? Reason { get; }

    public bool HasReason => !string.IsNullOrEmpty(Reason);

    public string? Score { get; }

    public bool HasScore => Score is not null;

    /// <summary>Statistics and execution details (iterations, CV, threads, workload class...).</summary>
    public IReadOnlyList<InfoRow> Details { get; }

    public IReadOnlyList<InfoRow> Metrics { get; }

    public bool HasMetrics => Metrics.Count > 0;

    public IReadOnlyList<ChartModel> Charts { get; }

    public IReadOnlyList<string> Warnings { get; }

    public bool HasWarnings => Warnings.Count > 0;

    public bool HasDetails => Test.Outcome == TestOutcome.Completed;

    /// <summary>The workload parameters as recorded, under their technical names (the names of the exported files).</summary>
    public IReadOnlyList<InfoRow> Parameters { get; }

    public bool HasParameters => HasDetails && Parameters.Count > 0;

    private static List<InfoRow> BuildDetails(TestResult test)
    {
        var l = Tr.Instance.Localizer;
        var s = test.Statistics;
        var rows = new List<InfoRow>
        {
            new(Tr.T("detail.class"), test.Class == WorkloadClass.Accelerated && test.Variant is { } variant ? $"{l[$"class.{test.Class}"]} ({variant})" : l[$"class.{test.Class}"]),
            new(Tr.T("col.threads"), l.Number(test.Threads, 0)),
            new(Tr.T("detail.iterations"), l.Number(s.Count, 0)),
        };
        if (s.Count > 0)
        {
            rows.Add(new(Tr.T("detail.median"), $"{Fmt.Measurement(s.Median)} {test.Unit}"));
            rows.Add(new(Tr.T("detail.range"), $"{Fmt.Measurement(s.Min)} – {Fmt.Measurement(s.Max)} {test.Unit}"));
            rows.Add(new(Tr.T("col.cv"), Fmt.Percent(s.CoefficientOfVariation, 2)));
            if (s.Count >= 2)
            {
                rows.Add(new(Tr.T("detail.ci95"), $"{Fmt.Measurement(s.ConfidenceLow95)} – {Fmt.Measurement(s.ConfidenceHigh95)} {test.Unit}"));
            }
        }

        rows.Add(new(Tr.T("col.validation"), l.Validation(test.Validation) + (string.IsNullOrEmpty(test.ValidationMessage) ? string.Empty : $" — {test.ValidationMessage}")));
        rows.Add(new(Tr.T("report.duration"), Fmt.Duration(test.Duration)));
        rows.Add(new(Tr.T("detail.version"), test.VersionedId));
        return rows;
    }

    private static List<ChartModel> BuildCharts(TestResult test)
    {
        var l = Tr.Instance.Localizer;
        var charts = new List<ChartModel>();
        foreach (var series in test.Series.Where(s => s.Points.Count >= 2))
        {
            var xs = series.Points.Select(p => p.X).ToArray();
            var ys = series.Points.Select(p => p.Y).ToArray();
            var min = xs.Min();
            var log = min > 0 && xs.Max() / min >= 64;
            var name = l.SeriesName(series);
            // Size ticks carry their own unit (4 KiB ... 64 MiB), so the size axis is titled without one.
            var xTitle = series.XUnit == "KiB" ? l["axis.size"] : l.AxisName(series.XUnit);
            charts.Add(new ChartModel(name, [new ChartSeries(name, xs, ys, 0)], xTitle + (log ? " — " + l["report.logScale"] : string.Empty), series.YUnit)
            {
                LogX = log,
                XFormat = ChartModel.AxisFormat(series.XUnit),
                YFormat = ChartModel.AxisFormat(series.YUnit),
            });
        }

        return charts;
    }
}

/// <summary>Tests of one category of a run.</summary>
public sealed record CategoryGroup(BenchmarkCategory Category, string Title, IReadOnlyList<TestRowViewModel> Tests, string? Summary);

/// <summary>
/// A button of a list (such as the export format chips): the page's command with this item's parameter. Items carry the
/// command so that their template does not look up the page, which fails while the page is detached.
/// </summary>
public sealed record CommandItem(string Title, ICommand Command, object? Parameter);

/// <summary>A run of the history.</summary>
public sealed partial class RunRowViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public RunRowViewModel(RunSummary summary)
    {
        var l = Tr.Instance.Localizer;
        Summary = summary;
        Date = Fmt.Date(summary.StartedAt);
        Title = summary.Kind == RunKind.StressTest && summary.StressKind is { } kind
            ? Tr.F("run.stressTitle", l.StressKind(kind))
            : string.Join(" · ", summary.Categories.Select(l.Category));
        Subtitle = summary.Kind == RunKind.StressTest
            ? Fmt.Duration(summary.Duration)
            : $"{l.Mode(summary.Mode)} · {Fmt.Duration(summary.Duration)} · {Tr.F("run.tests", summary.TestCount)}";
        Device = summary.DeviceName;
        Status = summary.Kind == RunKind.StressTest && summary.StressVerdict is { } verdict ? l.Verdict(verdict) : l.Status(summary.Status);
        StatusKind = summary.Kind == RunKind.StressTest && summary.StressVerdict is { } v
            ? VerdictStatus(v)
            : summary.Status switch
            {
                RunStatus.Completed => StatusKind.Good,
                RunStatus.Partial => StatusKind.Warning,
                RunStatus.Failed => StatusKind.Critical,
                _ => StatusKind.Neutral,
            };
        var scores = summary.Scores.Where(s => s.Key != ScoreKind.Cpu).OrderBy(s => s.Key).Select(s => $"{l.Score(s.Key)} {l.Number(s.Value, 0)}").ToList();
        Scores = scores.Count > 0 ? string.Join(" · ", scores) : null;
    }

    public RunSummary Summary { get; }

    /// <summary>Opens the run (the page's command, with this row as parameter).</summary>
    public ICommand? OpenCommand { get; init; }

    public Guid Id => Summary.Id;

    public string Date { get; }

    public string Title { get; }

    public string Subtitle { get; }

    public string Device { get; }

    /// <summary>Date, device, mode and duration on one line.</summary>
    public string Meta => string.Join(" · ", new[] { Date, Device, Subtitle, IsImported ? Tr.T("report.imported") : null }.Where(s => !string.IsNullOrEmpty(s)));

    public string Status { get; }

    public StatusKind StatusKind { get; }

    public string? Scores { get; }

    public bool HasScores => Scores is not null;

    public bool IsImported => Summary.IsImported;

    public string? Notes => Summary.Notes;

    public bool HasNotes => !string.IsNullOrWhiteSpace(Summary.Notes);

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static StatusKind VerdictStatus(StressVerdict verdict) => verdict switch
    {
        StressVerdict.Stable => StatusKind.Good,
        StressVerdict.PerformanceDegradation or StressVerdict.ThermalThrottling => StatusKind.Warning,
        StressVerdict.ErrorsDetected => StatusKind.Critical,
        StressVerdict.AbortedBySafety => StatusKind.Serious,
        _ => StatusKind.Neutral,
    };
}

/// <summary>A change against earlier runs of the same device.</summary>
public sealed record ChangeRow(string Name, string Detail, string Change, bool IsRegression, string Severity)
{
    public static ChangeRow From(PerformanceChange change)
    {
        var l = Tr.Instance.Localizer;
        var name = change.IsScore && Enum.TryParse<ScoreKind>(change.Key, out var kind) ? l.Score(kind) : change.Name;
        return new ChangeRow(
            name,
            Tr.F("change.detail", Fmt.Measurement(change.Baseline), Fmt.Measurement(change.Current), change.Unit, change.BaselineRuns),
            Fmt.SignedPercent(change.ChangePercent),
            change.IsRegression,
            Tr.T(change.IsRegression ? $"change.regression.{change.Severity}" : $"change.improvement.{change.Severity}"));
    }
}

/// <summary>A test of the plan, before running.</summary>
public sealed record PlanItem(string Name, string Description, string Details, bool IsSupported, string? Reason)
{
    public bool HasReason => !string.IsNullOrEmpty(Reason);
}
