using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Controls;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.Localization;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>
/// Display of a stored run: scores, tests by category with their details, execution conditions, telemetry and the
/// stress test outcome. Built once per run and language; nothing here is estimated or filled in.
/// </summary>
public sealed class RunResultsViewModel
{
    private static readonly ScoreKind[] TileOrder = [ScoreKind.CpuSingleCore, ScoreKind.CpuMultiCore, ScoreKind.Gpu, ScoreKind.GpuCompute, ScoreKind.Memory, ScoreKind.Storage, ScoreKind.Overall];

    public RunResultsViewModel(BenchmarkRun run, bool scoringCalibrated, IReadOnlyCollection<BenchmarkCategory>? onlyCategories = null)
    {
        var l = Tr.Instance.Localizer;
        Run = run;
        Title = run.Kind == RunKind.StressTest && run.Stress is { } stress ? Tr.F("run.stressTitle", l.StressKind(stress.Kind)) : string.Join(" · ", run.Categories.Select(l.Category));
        Subtitle = string.Join(" · ", new[]
        {
            Fmt.Date(run.StartedAt),
            run.Kind == RunKind.Benchmark ? l.Mode(run.Mode) : null,
            Fmt.Duration(run.Duration),
            run.IsImported ? Tr.T("report.imported") : null,
        }.Where(s => s is not null));
        Status = l.Status(run.Status);
        StatusKind = run.Status switch
        {
            RunStatus.Completed => StatusKind.Good,
            RunStatus.Partial => StatusKind.Warning,
            RunStatus.Failed => StatusKind.Critical,
            _ => StatusKind.Neutral,
        };
        Device = run.Device.Name;

        var categories = onlyCategories ?? run.Categories;
        // Placeholder tiles only make sense next to real scores; with none, the note below says why.
        var tiles = BuildScores(run, categories, scoringCalibrated);
        Scores = tiles.Any(t => t.HasScore) ? tiles : [];
        ScoresNote = run.Kind == RunKind.Benchmark && run.Scores.Count == 0
            ? scoringCalibrated && string.Equals(run.ScoringModelVersion, Domain.Scoring.ScoringModel.CurrentVersion, StringComparison.Ordinal) ? Tr.T("report.notScored") : Tr.T("report.uncalibrated")
            : null;

        // The stored message repeats what this page shows in its own place: the calibration note of a benchmark without
        // scores (ScoresNote, localized) or the abort reason of a stress test (shown with the verdict).
        StatusMessage = run.Kind == RunKind.StressTest || ScoresNote is not null ? null : run.StatusMessage;

        Groups = run.Tests
            .Where(t => categories.Contains(t.Category))
            .GroupBy(t => t.Category)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.Select(t => new TestRowViewModel(t)).ToList();
                var completed = g.Count(t => t.Outcome == TestOutcome.Completed);
                return new CategoryGroup(g.Key, l.Category(g.Key), rows, Tr.F("run.categorySummary", completed, g.Count()));
            })
            .ToList();

        Versions =
        [
            new(Tr.T("report.appVersion"), Fmt.Text(run.AppVersion)),
            new(Tr.T("report.suite"), Fmt.Text(run.SuiteVersion)),
            new(Tr.T("report.scoringModel"), Fmt.Text(run.ScoringModelVersion)),
            new(Tr.T("detail.runId"), run.Id.ToString()),
        ];

        // Notes, the device name and the import marks are outside the hash, so only changes to the results show here.
        var integrity = ReportSerializer.VerifyIntegrity(run);
        Versions = [.. Versions, new(Tr.T("report.integrity"), Tr.T($"integrity.{integrity}"))];
        Hardware = BuildHardware(run.Hardware);
        Conditions = BuildConditions(run.Conditions);
        Warnings = integrity == IntegrityStatus.Mismatch ? [Tr.T("integrity.MismatchWarning"), .. run.Conditions.Warnings.Select(Tr.Instance.Localizer.Message)] : [.. run.Conditions.Warnings.Select(Tr.Instance.Localizer.Message)];
        Telemetry = run.Telemetry is { } trace ? BuildTelemetry(trace) : [];
        Stress = run.Stress is { } outcome ? new StressOutcomeViewModel(outcome) : null;
        Notes = run.Notes;
    }

    public BenchmarkRun Run { get; }

    public string Title { get; }

    public string Subtitle { get; }

    public string Status { get; }

    public StatusKind StatusKind { get; }

    public string? StatusMessage { get; }

    public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

    public string Device { get; }

    public IReadOnlyList<ScoreTile> Scores { get; }

    public bool HasScores => Scores.Count > 0;

    public string? ScoresNote { get; }

    public bool HasScoresNote => ScoresNote is not null;

    public bool HasScoresSection => HasScores || HasScoresNote;

    public IReadOnlyList<CategoryGroup> Groups { get; }

    public IReadOnlyList<InfoRow> Versions { get; }

    public IReadOnlyList<InfoRow> Hardware { get; }

    public IReadOnlyList<InfoRow> Conditions { get; }

    public IReadOnlyList<string> Warnings { get; }

    public bool HasWarnings => Warnings.Count > 0;

    public IReadOnlyList<ChartModel> Telemetry { get; }

    public bool HasTelemetry => Telemetry.Count > 0;

    public StressOutcomeViewModel? Stress { get; }

    public bool IsStress => Stress is not null;

    public string? Notes { get; }

    private static List<ScoreTile> BuildScores(BenchmarkRun run, IReadOnlyCollection<BenchmarkCategory> categories, bool calibrated)
    {
        if (run.Kind != RunKind.Benchmark)
        {
            return [];
        }

        var l = Tr.Instance.Localizer;
        var tiles = new List<ScoreTile>();
        foreach (var kind in TileOrder)
        {
            var relevant = kind switch
            {
                ScoreKind.CpuSingleCore or ScoreKind.CpuMultiCore => categories.Contains(BenchmarkCategory.Cpu),
                ScoreKind.Gpu or ScoreKind.GpuCompute => categories.Contains(BenchmarkCategory.Gpu),
                ScoreKind.Memory => categories.Contains(BenchmarkCategory.Memory),
                ScoreKind.Storage => categories.Contains(BenchmarkCategory.Storage),
                ScoreKind.Overall => categories.Count == run.Categories.Count && run.Categories.Count > 1,
                _ => false,
            };
            if (!relevant)
            {
                continue;
            }

            if (run.GetScore(kind) is { } score)
            {
                tiles.Add(new ScoreTile(l.Score(kind), l.Number(score.Value, 0), score.IsPartial ? Tr.F("score.partial", score.ComponentsIncluded, score.ComponentsExpected) : null, true));
            }
            else
            {
                tiles.Add(new ScoreTile(l.Score(kind), "—", calibrated ? Tr.T("report.notScored") : Tr.T("score.uncalibratedShort"), false));
            }
        }

        return tiles;
    }

    public static List<InfoRow> BuildHardware(HardwareSnapshot hw)
    {
        var l = Tr.Instance.Localizer;
        var rows = new List<InfoRow>
        {
            new(Tr.T("hw.cpu"), Fmt.Text(hw.Cpu.Model)),
            new(Tr.T("info.coresAndThreads"), hw.Cpu.PhysicalCores is { } cores ? Tr.F("hw.cores", cores, hw.Cpu.LogicalProcessors) : Tr.F("hw.threads", hw.Cpu.LogicalProcessors)),
        };
        if (hw.Gpus.Count == 0)
        {
            rows.Add(new(Tr.T("hw.gpu"), Fmt.Unavailable));
        }

        foreach (var gpu in hw.Gpus)
        {
            rows.Add(new(Tr.T("hw.gpu"), Fmt.Text(gpu.Name) + (gpu.Type != GpuType.Unknown ? $" ({Tr.T($"gpuType.{gpu.Type}")})" : string.Empty)));
        }

        rows.Add(new(Tr.T("hw.memory"), Fmt.Bytes(hw.Memory.TotalBytes) + (hw.Memory.Type is { } type ? $" {type}" : string.Empty)));
        rows.Add(new(Tr.T("hw.os"), Fmt.Text(hw.System.OsDescription())));
        rows.Add(new(Tr.T("hw.system"), Fmt.Text(string.Join(' ', new[] { hw.System.DeviceManufacturer, hw.System.DeviceModel }.Where(s => !string.IsNullOrWhiteSpace(s))))));
        if (hw.System.IsVirtualMachine == true)
        {
            rows.Add(new(Tr.T("hw.virtualMachine"), Tr.T("common.yes")));
        }

        return rows;
    }

    public static string Power(PowerInfo power)
    {
        var parts = new List<string> { Tr.T($"power.{power.Source}") };
        if (power.PowerMode is { } mode)
        {
            parts.Add(mode);
        }

        if (power.LowPowerMode == true)
        {
            parts.Add(Tr.T("power.lowPowerMode"));
        }

        if (power.ThermalState != OsThermalState.Unknown)
        {
            parts.Add(Tr.F("power.thermal", Tr.T($"thermal.{power.ThermalState}")));
        }

        return string.Join(", ", parts);
    }

    private static List<InfoRow> BuildConditions(ExecutionConditions c)
    {
        var l = Tr.Instance.Localizer;
        var rows = new List<InfoRow>
        {
            new(Tr.T("cond.runtime"), $"{c.RuntimeVersion} ({c.RuntimeIdentifier}, {c.ProcessArchitecture})"),
            new(Tr.T("cond.codeGeneration"), Fmt.Text(c.CodeGeneration)),
            new(Tr.T("cond.gc"), Fmt.Text(c.GarbageCollector)),
            new(Tr.T("cond.timer"), c.HighResolutionTimer ? $"{l.Number(c.TimerFrequencyHz / 1e6, 1)} MHz" : Fmt.Unavailable),
            new(Tr.T("cond.power"), Power(c.PowerAtStart) + (c.PowerAtEnd is { } end ? $" → {Power(end)}" : string.Empty)),
            new(Tr.T("cond.cpuTempStart"), Fmt.Temperature(c.CpuTemperatureAtStartC)),
            new(Tr.T("cond.cpuTempEnd"), Fmt.Temperature(c.CpuTemperatureAtEndC)),
            new(Tr.T("cond.backgroundLoad"), c.BackgroundCpuLoadPercent is { } load ? l.Number(load, 1) + " %" : Fmt.Unavailable),
            new(Tr.T("cond.threadAffinity"), Fmt.YesNo(c.ThreadAffinity)),
        };
        if (c.StorageTarget is { } target)
        {
            rows.Add(new(Tr.T("cond.storageTarget"), $"{target.Model ?? target.DeviceName ?? Fmt.Unavailable} — {Tr.T($"media.{target.MediaType}")}{(target.Interface is { } bus ? $", {bus}" : string.Empty)}"));
        }

        if (!c.IsOptimizedBuild || c.DebuggerAttached)
        {
            rows.Add(new(Tr.T("cond.build"), Tr.T(c.DebuggerAttached ? "cond.debugger" : "cond.notOptimized")));
        }

        return rows;
    }

    private static List<ChartModel> BuildTelemetry(TelemetryTrace trace)
    {
        var l = Tr.Instance.Localizer;
        var charts = new List<ChartModel>();
        foreach (var channel in trace.Channels.Where(c => c.Points.Count >= 2))
        {
            var values = channel.Points.Select(p => p.Y).Where(double.IsFinite).ToArray();
            if (values.Length == 0)
            {
                continue;
            }

            var (timeTitle, timeFormat) = ChartModel.TimeAxis(channel.Points[^1].X);
            var name = l.SensorName(channel.SensorId, channel.Name);
            charts.Add(new ChartModel(name, [new ChartSeries(name, channel.Points.Select(p => p.X).ToArray(), channel.Points.Select(p => p.Y).ToArray())], timeTitle, channel.Unit)
            {
                XFormat = timeFormat,
                XIsTime = true,
                YFormat = v => Fmt.Sensor(v, channel.Unit),
                IncludeZero = channel.Unit is "%" or "W" or "B/s",
                YMaximum = channel.Unit == "%" ? 100 : null,
                Note = $"{Tr.T("report.min")} {Fmt.Sensor(values.Min(), channel.Unit)} · {Tr.T("report.max")} {Fmt.Sensor(values.Max(), channel.Unit)} · {Tr.T("report.avg")} {Fmt.Sensor(values.Average(), channel.Unit)}",
            });
        }

        return charts;
    }
}

/// <summary>Outcome of a stress test: verdict, evidence and per-workload throughput.</summary>
public sealed class StressOutcomeViewModel
{
    public StressOutcomeViewModel(StressTestOutcome outcome)
    {
        var l = Tr.Instance.Localizer;
        Verdict = l.Verdict(outcome.Verdict);
        VerdictKind = RunRowViewModel.VerdictStatus(outcome.Verdict);
        VerdictDescription = Tr.T($"verdict.{outcome.Verdict}.description");
        AbortReason = outcome.AbortReason;
        Summary =
        [
            new(Tr.T("stress.kind"), l.StressKind(outcome.Kind)),
            new(Tr.T("stress.requested"), Fmt.Minutes(outcome.RequestedDuration)),
            new(Tr.T("stress.actual"), Fmt.Duration(outcome.ActualDuration)),
            new(Tr.T("stress.intensity"), l.Number(outcome.IntensityPercent, 0) + " %"),
            new(Tr.T("stress.computationErrors"), l.Number(outcome.ComputationErrors, 0)),
            new(Tr.T("stress.memoryErrors"), l.Number(outcome.MemoryErrors, 0)),
            new(Tr.T("stress.gpuMismatches"), l.Number(outcome.GpuFrameMismatches, 0)),
            new(Tr.T("stress.throttling"), Fmt.YesNo(outcome.ThrottlingDetected)),
            new(Tr.T("stress.maxCpuTemp"), Fmt.Temperature(outcome.MaxTemperatureC)),
            new(Tr.T("stress.maxGpuTemp"), Fmt.Temperature(outcome.MaxGpuTemperatureC)),
            new(Tr.T("stress.frequencyRange"), outcome.MinFrequencyMHz is { } min && outcome.MaxFrequencyMHz is { } max ? $"{Fmt.Frequency(min)} – {Fmt.Frequency(max)}" : Fmt.Unavailable),
        ];
        Workloads = outcome.Workloads.Select(w => new InfoSection(
            w.Name,
            [
                new(Tr.T("report.initial"), $"{Fmt.Measurement(w.InitialThroughput)} {w.Unit}"),
                new(Tr.T("report.final"), $"{Fmt.Measurement(w.FinalThroughput)} {w.Unit}"),
                new(Tr.T("report.retention"), l.Number(w.RetentionPercent, 1) + " %"),
                new(Tr.T("report.average"), $"{Fmt.Measurement(w.AverageThroughput)} {w.Unit}"),
                new(Tr.T("col.threads"), l.Number(w.Threads, 0)),
                new(Tr.T("report.errors"), l.Number(w.Errors, 0) + (w.Errors > 0 && !string.IsNullOrEmpty(w.ErrorDescription) ? $" — {w.ErrorDescription}" : string.Empty)),
            ])).ToList();
        var (timeTitle, timeFormat) = ChartModel.TimeAxis(outcome.Workloads.SelectMany(w => w.Timeline).Select(p => p.X).DefaultIfEmpty(0).Max());
        Charts = outcome.Workloads.Where(w => w.Timeline.Count >= 2).Select((w, i) => new ChartModel(
            w.Name,
            [new ChartSeries(w.Name, w.Timeline.Select(p => p.X).ToArray(), w.Timeline.Select(p => p.Y).ToArray(), i)],
            timeTitle,
            w.Unit)
        {
            XFormat = timeFormat,
            XIsTime = true,
        }).ToList();
        Evidence = outcome.Evidence;
        SafetyLimits = outcome.SafetyLimits;
    }

    public string Verdict { get; }

    public StatusKind VerdictKind { get; }

    public string VerdictDescription { get; }

    public string? AbortReason { get; }

    public bool HasAbortReason => !string.IsNullOrEmpty(AbortReason);

    public IReadOnlyList<InfoRow> Summary { get; }

    public IReadOnlyList<InfoSection> Workloads { get; }

    public IReadOnlyList<ChartModel> Charts { get; }

    public IReadOnlyList<string> Evidence { get; }

    public bool HasEvidence => Evidence.Count > 0;

    public IReadOnlyList<string> SafetyLimits { get; }
}
