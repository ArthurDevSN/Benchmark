using System.Globalization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Comparison;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Infrastructure.Export;

/// <summary>Builds the content of human-readable reports (HTML, PDF). Every value comes from the run; missing values show as "unavailable".</summary>
internal sealed class ReportBuilder
{
    private static readonly ScoreKind[] ScoreOrder =
        [ScoreKind.Overall, ScoreKind.Cpu, ScoreKind.CpuSingleCore, ScoreKind.CpuMultiCore, ScoreKind.Gpu, ScoreKind.GpuCompute, ScoreKind.Memory, ScoreKind.Storage];

    private readonly Localizer _l;
    private readonly ReportOptions _options;
    private readonly List<ReportBlock> _blocks = [];

    private ReportBuilder(ReportOptions options)
    {
        _options = options;
        _l = Localizer.For(options.Language);
    }

    public static ReportContent Build(IReadOnlyList<BenchmarkRun> runs, ReportOptions options)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(options);
        var builder = new ReportBuilder(options);
        var exported = runs.Select(r => RunPrivacy.ForExport(r, options.IncludeHostName)).ToList();
        if (exported.Count >= 2)
        {
            builder.AddComparison(exported);
        }

        for (var i = 0; i < exported.Count; i++)
        {
            if (i > 0 || exported.Count >= 2)
            {
                builder._blocks.Add(new SectionBreakBlock());
            }

            builder.AddRun(exported[i]);
        }

        builder._blocks.Add(new ParagraphBlock(builder._l["report.disclaimer"], TextStyle.Muted));
        var subtitle = builder._l.Format("report.generated", ReportSerializer.Generator, builder._l.Date(DateTimeOffset.Now));
        return new ReportContent(builder._l["report.title"], subtitle, builder._blocks, builder._l.Language);
    }

    private string Unavailable => _l["report.unavailable"];

    private void AddRun(BenchmarkRun run)
    {
        var title = run.Kind == RunKind.StressTest ? _l["report.stressRun"] : _l["report.run"];
        _blocks.Add(new HeadingBlock(1, $"{title} — {run.Device.Name} — {_l.Date(run.StartedAt)}"));
        var summary = new List<KeyValuePair<string, string>>
        {
            new(_l["report.device"], $"{run.Device.Name} ({run.Device.Platform}, {run.Device.Architecture})"),
            new(_l["report.date"], _l.Date(run.StartedAt)),
            new(_l["report.duration"], _l.Duration(run.Duration)),
            new(_l["report.status"], _l.Status(run.Status) + (run.StatusMessage is { } m ? $" — {m}" : string.Empty)),
        };
        if (run.Kind == RunKind.Benchmark)
        {
            summary.Add(new(_l["report.mode"], _l.Mode(run.Mode)));
            summary.Add(new(_l["report.scoringModel"], string.IsNullOrEmpty(run.ScoringModelVersion) ? Unavailable : run.ScoringModelVersion));
        }

        summary.Add(new(_l["report.suite"], run.SuiteVersion));
        summary.Add(new(_l["report.appVersion"], run.AppVersion));
        summary.Add(new(_l["report.integrity"], run.IntegrityHash ?? Unavailable));
        if (run.IsImported)
        {
            summary.Add(new(_l["report.imported"], run.ImportSource ?? string.Empty));
        }

        if (!string.IsNullOrWhiteSpace(run.Notes))
        {
            summary.Add(new(_l["report.notes"], run.Notes));
        }

        _blocks.Add(new KeyValueBlock(summary));
        if (run.Kind == RunKind.Benchmark)
        {
            AddScores(run);
            AddTests(run);
        }

        if (run.Stress is { } stress)
        {
            AddStress(stress);
        }

        AddHardware(run.Hardware, RendererUsed(run));
        AddConditions(run.Conditions);
        if (_options.IncludeTelemetry && run.Telemetry is { Channels.Count: > 0 } telemetry)
        {
            _blocks.Add(new HeadingBlock(2, _l["report.telemetry"]));
            foreach (var channel in telemetry.Channels.Where(c => c.Points.Count >= 2))
            {
                var values = channel.Points.Select(p => p.Y).ToList();
                var stats = $"{_l["report.min"]} {_l.Measurement(values.Min())} · {_l["report.max"]} {_l.Measurement(values.Max())} · {_l["report.avg"]} {_l.Measurement(values.Average())} {channel.Unit}";
                _blocks.Add(new LineChartBlock(_l.SensorName(channel.SensorId, channel.Name), channel.Unit, channel.Points, stats, _l.AxisName("s")));
            }
        }
    }

    private void AddScores(BenchmarkRun run)
    {
        _blocks.Add(new HeadingBlock(2, _l["report.scores"]));
        var scores = ScoreOrder.Select(run.GetScore).Where(s => s is not null).Select(s => s!).ToList();
        if (scores.Count == 0)
        {
            _blocks.Add(new ParagraphBlock(_l["report.uncalibrated"], TextStyle.Muted));
            return;
        }

        _blocks.Add(new BarChartBlock(_l["report.scores"], scores.Select(s => new BarItem(
            _l.Score(s.Kind) + (s.IsPartial ? $" ({_l["report.partial"]})" : string.Empty),
            s.Value,
            _l.Number(s.Value, 0),
            s.Kind == ScoreKind.Overall)).ToList()));
    }

    private void AddTests(BenchmarkRun run)
    {
        _blocks.Add(new HeadingBlock(2, _l["report.tests"]));
        if (run.Tests.Count == 0)
        {
            _blocks.Add(new ParagraphBlock(_l["report.noTests"], TextStyle.Muted));
            return;
        }

        var columns = new[]
        {
            new TableColumn(_l["col.test"], Align.Left, 3.8),
            new TableColumn(_l["col.value"], Align.Right, 1.2),
            new TableColumn(_l["col.unit"], Align.Left, 1.4),
            new TableColumn(_l["col.score"], Align.Right, 1.1),
            new TableColumn(_l["col.cv"], Align.Right, 0.8),
            new TableColumn(_l["col.validation"], Align.Left, 1.2),
            new TableColumn(_l["col.outcome"], Align.Left, 1.3),
        };
        foreach (var group in run.Tests.GroupBy(t => t.Category).OrderBy(g => g.Key))
        {
            _blocks.Add(new HeadingBlock(3, _l.Category(group.Key)));
            var rows = new List<IReadOnlyList<TableCell>>();
            foreach (var test in group)
            {
                var completed = test.Outcome == TestOutcome.Completed && test.Statistics.Count > 0;
                rows.Add(
                [
                    new TableCell(TestTitle(test)),
                    new TableCell(completed ? _l.Measurement(test.Value) : "—"),
                    new TableCell(test.Unit),
                    new TableCell(test.Score is { } s ? _l.Number(s, 0) : "—", test.Score is null ? TextStyle.Muted : TextStyle.Normal),
                    new TableCell(completed && test.Statistics.Count > 1 ? _l.Number(test.Statistics.CoefficientOfVariation * 100, 1) + " %" : "—"),
                    new TableCell(_l.Validation(test.Validation), test.Validation == ValidationStatus.Failed ? TextStyle.Warning : test.Validation == ValidationStatus.Passed ? TextStyle.Good : TextStyle.Normal),
                    new TableCell(_l.Outcome(test.Outcome), test.Outcome is TestOutcome.Failed ? TextStyle.Warning : test.Outcome == TestOutcome.Completed ? TextStyle.Normal : TextStyle.Muted),
                ]);
            }

            _blocks.Add(new TableBlock(columns, rows));
            var notes = group.Where(t => t.Outcome != TestOutcome.Completed && !string.IsNullOrEmpty(t.OutcomeMessage))
                .Select(t => $"{_l.TestName(t.TestId, t.Name)}: {t.OutcomeMessage}")
                .Concat(group.SelectMany(t => t.Warnings.Select(w => $"{_l.TestName(t.TestId, t.Name)}: {_l.Message(w)}")))
                .ToList();
            if (notes.Count > 0)
            {
                _blocks.Add(new ListBlock(notes, TextStyle.Muted));
            }

            AddTestDetails(group.Where(t => t.Outcome == TestOutcome.Completed && t.Statistics.Count > 0).ToList());
        }
    }

    private string TestTitle(TestResult test) =>
        _l.TestName(test.TestId, test.Name) + (test.Class == WorkloadClass.Accelerated && test.Variant is { } v ? $" [{v}]" : string.Empty);

    /// <summary>Secondary metrics of the completed tests of one category (one table) and their data series (one chart each).</summary>
    private void AddTestDetails(IReadOnlyList<TestResult> tests)
    {
        var rows = new List<IReadOnlyList<TableCell>>();
        foreach (var test in tests)
        {
            for (var i = 0; i < test.SecondaryMetrics.Count; i++)
            {
                var metric = test.SecondaryMetrics[i];
                rows.Add(
                [
                    new TableCell(i == 0 ? TestTitle(test) : string.Empty),
                    new TableCell(_l.MetricName(metric)),
                    new TableCell(_l.Measurement(metric.Value)),
                    new TableCell(metric.Unit),
                ]);
            }
        }

        if (rows.Count > 0)
        {
            _blocks.Add(new ParagraphBlock(_l["report.secondaryMetrics"], TextStyle.Muted));
            _blocks.Add(new TableBlock(
                [
                    new TableColumn(_l["col.test"], Align.Left, 3),
                    new TableColumn(_l["col.metric"], Align.Left, 3),
                    new TableColumn(_l["col.value"], Align.Right, 1.2),
                    new TableColumn(_l["col.unit"], Align.Left, 1.2),
                ],
                rows));
        }

        foreach (var test in tests)
        {
            foreach (var series in test.Series.Where(s => s.Points.Count >= 2))
            {
                // Sweeps over sizes (KiB to GiB) are only readable on a logarithmic axis.
                var log = series.Points.All(p => p.X > 0) && series.Points.Max(p => p.X) / series.Points.Min(p => p.X) >= 64;
                var axis = _l.AxisName(series.XUnit) + (log ? $" — {_l["report.logScale"]}" : string.Empty);
                _blocks.Add(new LineChartBlock($"{TestTitle(test)} — {_l.SeriesName(series)}", series.YUnit, series.Points, string.Empty, axis) { LogX = log });
            }
        }
    }

    private void AddStress(StressTestOutcome stress)
    {
        _blocks.Add(new HeadingBlock(2, $"{_l["report.stressRun"]} — {_l.StressKind(stress.Kind)}"));
        var items = new List<KeyValuePair<string, string>>
        {
            new(_l["report.verdict"], _l.Verdict(stress.Verdict)),
            new(_l["report.duration"], $"{_l.Duration(stress.ActualDuration)} / {_l.Duration(stress.RequestedDuration)}"),
        };
        if (stress.AbortReason is { } reason)
        {
            items.Add(new(_l["report.abortReason"], reason));
        }

        items.Add(new(_l["report.errors"], (stress.ComputationErrors + stress.MemoryErrors + stress.GpuFrameMismatches).ToString(_l.Culture)));
        items.Add(new("CPU °C (max)", stress.MaxTemperatureC is { } t ? _l.Number(t, 0) + " °C" : Unavailable));
        if (stress.MaxGpuTemperatureC is { } g)
        {
            items.Add(new("GPU °C (max)", _l.Number(g, 0) + " °C"));
        }

        if (stress.MinFrequencyMHz is { } fMin && stress.MaxFrequencyMHz is { } fMax)
        {
            items.Add(new("CPU MHz", $"{_l.Number(fMin, 0)} – {_l.Number(fMax, 0)}"));
        }

        _blocks.Add(new KeyValueBlock(items));
        _blocks.Add(new TableBlock(
            [
                new TableColumn(_l["report.workload"], Align.Left, 3.2),
                new TableColumn(_l["col.threads"], Align.Right, 0.8),
                new TableColumn(_l["report.initial"], Align.Right, 1.2),
                new TableColumn(_l["report.final"], Align.Right, 1.2),
                new TableColumn(_l["report.retention"], Align.Right, 1.1),
                new TableColumn(_l["report.average"], Align.Right, 1.2),
                new TableColumn(_l["col.unit"], Align.Left, 0.9),
                new TableColumn(_l["report.errors"], Align.Right, 0.8),
            ],
            stress.Workloads.Select(w => (IReadOnlyList<TableCell>)
            [
                new TableCell(w.Name),
                new TableCell(w.Threads.ToString(_l.Culture)),
                new TableCell(_l.Measurement(w.InitialThroughput)),
                new TableCell(_l.Measurement(w.FinalThroughput)),
                new TableCell(_l.Number(w.RetentionPercent, 1) + " %", w.RetentionPercent is > 0 and < 90 ? TextStyle.Warning : TextStyle.Normal),
                new TableCell(_l.Measurement(w.AverageThroughput)),
                new TableCell(w.Unit),
                new TableCell(w.Errors.ToString(_l.Culture), w.Errors > 0 ? TextStyle.Warning : TextStyle.Good),
            ]).ToList()));
        if (stress.Evidence.Count > 0)
        {
            _blocks.Add(new HeadingBlock(3, _l["report.evidence"]));
            _blocks.Add(new ListBlock(stress.Evidence));
        }

        if (stress.SafetyLimits.Count > 0)
        {
            _blocks.Add(new HeadingBlock(3, _l["report.safetyLimits"]));
            _blocks.Add(new ListBlock(stress.SafetyLimits, TextStyle.Muted));
        }

        foreach (var workload in stress.Workloads.Where(w => w.Timeline.Count >= 2))
        {
            _blocks.Add(new LineChartBlock(workload.Name, workload.Unit, workload.Timeline,
                $"{_l["report.initial"]} {_l.Measurement(workload.InitialThroughput)} · {_l["report.final"]} {_l.Measurement(workload.FinalThroughput)} {workload.Unit}",
                _l.AxisName("s")));
        }
    }

    /// <summary>The renderer the GPU tests or the GPU stress load ran on, as the graphics API named it.</summary>
    private static string? RendererUsed(BenchmarkRun run)
    {
        var infos = run.Tests.Select(t => t.Info).Concat(run.Stress?.Workloads.Select(w => w.Info) ?? []);
        return infos.Select(i => i.TryGetValue("renderer", out var renderer) ? renderer : null)
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));
    }

    private void AddHardware(HardwareSnapshot hw, string? rendererUsed)
    {
        _blocks.Add(new HeadingBlock(2, _l["report.hardware"]));
        var cpu = hw.Cpu;
        var cpuText = cpu.Model ?? Unavailable;
        cpuText += cpu.PhysicalCores is { } cores ? $" — {_l.Format("hw.cores", cores, cpu.LogicalProcessors)}" : $" — {_l.Format("hw.threads", cpu.LogicalProcessors)}";
        if (cpu.BaseFrequencyMHz is { } baseMhz)
        {
            cpuText += $", {_l.Number(baseMhz, 0)} MHz";
        }

        if (cpu.MaxFrequencyMHz is { } maxMhz)
        {
            cpuText += $" (max {_l.Number(maxMhz, 0)} MHz)";
        }

        var items = new List<KeyValuePair<string, string>> { new(_l["hw.cpu"], cpuText) };
        if (cpu.Caches.Count > 0)
        {
            items.Add(new("Cache", string.Join(", ", cpu.Caches.Select(c => $"L{c.Level}{(c.Type == "Data" ? "D" : c.Type == "Instruction" ? "I" : string.Empty)} {Bytes(c.SizeBytes)}{(c.Instances is > 1 ? $" ×{c.Instances}" : string.Empty)}"))));
        }

        if (cpu.InstructionSets.Count > 0)
        {
            items.Add(new("ISA", string.Join(", ", cpu.InstructionSets)));
        }

        if (hw.Gpus.Count == 0)
        {
            // The system did not list its GPU (Android without kgsl/Mali access, containers): the renderer the GPU tests
            // ran on still names it.
            items.Add(new(_l["hw.gpu"], rendererUsed is null ? Unavailable : _l.Format("hw.gpuFromRenderer", rendererUsed)));
        }

        foreach (var gpu in hw.Gpus)
        {
            var text = $"{gpu.Name ?? Unavailable} ({_l[$"gpuType.{gpu.Type}"]})";
            if (gpu.DedicatedMemoryBytes is { } vram)
            {
                text += $", VRAM {Bytes(vram)}";
            }

            if (gpu.DriverVersion is { } driver)
            {
                text += $", driver {driver}";
            }

            if (gpu.SupportedApis.Count > 0)
            {
                text += $", {string.Join(" / ", gpu.SupportedApis)}";
            }

            items.Add(new(_l["hw.gpu"], text));
        }

        var memory = hw.Memory;
        var memoryText = memory.TotalBytes is { } total ? Bytes(total) : Unavailable;
        if (memory.Type is { } type)
        {
            memoryText += $" {type}";
        }

        if (memory.SpeedMTps is { } speed)
        {
            memoryText += $" {_l.Number(speed, 0)} MT/s";
        }

        if (memory.ModuleCount is { } modules)
        {
            memoryText += $", {modules} × DIMM";
        }

        items.Add(new(_l["hw.memory"], memoryText));
        foreach (var disk in hw.Storage)
        {
            var text = disk.Model ?? disk.DeviceName ?? Unavailable;
            text += $" — {disk.MediaType}";
            if (disk.Interface is { } bus)
            {
                text += $", {bus}";
            }

            if (disk.CapacityBytes is { } capacity)
            {
                text += $", {Bytes(capacity)}";
            }

            items.Add(new(_l["hw.storage"], text));
        }

        var system = hw.System;
        items.Add(new(_l["hw.os"], Join(system.OsDescription(), system.KernelVersion is { } k ? $"(kernel {k})" : null) ?? Unavailable));
        items.Add(new(_l["hw.system"], (Join(system.DeviceManufacturer, system.DeviceModel) ?? Unavailable) + (system.IsVirtualMachine == true ? $" — {_l["hw.virtualMachine"]}" : string.Empty)));
        items.Add(new(_l["hw.board"], Join(system.MotherboardVendor, system.MotherboardModel) ?? Unavailable));
        items.Add(new(_l["hw.firmware"], Join(system.FirmwareType, system.FirmwareVendor, system.FirmwareVersion, system.FirmwareDate) ?? Unavailable));
        if (system.HostName is { } host)
        {
            items.Add(new("Host", host));
        }

        foreach (var display in hw.Displays)
        {
            items.Add(new(_l["hw.display"], $"{display.Width} × {display.Height}{(display.RefreshRateHz is { } hz ? $" @ {_l.Number(hz, 0)} Hz" : string.Empty)}{(display.Name is { } n ? $" ({n})" : string.Empty)}"));
        }

        if (hw.Battery is { } battery)
        {
            var text = battery.ChargePercent is { } charge ? $"{_l.Number(charge, 0)} %, {battery.State}" : battery.State.ToString();
            if (battery.HealthPercent is { } health)
            {
                text += $", health {_l.Number(health, 0)} %";
            }

            items.Add(new(_l["hw.battery"], text));
        }

        _blocks.Add(new KeyValueBlock(items));
    }

    private void AddConditions(ExecutionConditions c)
    {
        _blocks.Add(new HeadingBlock(2, _l["report.conditions"]));
        var items = new List<KeyValuePair<string, string>>
        {
            new(_l["cond.runtime"], $"{c.RuntimeVersion} ({c.RuntimeIdentifier}, {c.ProcessArchitecture})"),
            new(_l["cond.codeGeneration"], c.CodeGeneration),
            new(_l["cond.gc"], c.GarbageCollector),
            new(_l["cond.timer"], c.HighResolutionTimer ? $"{_l.Number(c.TimerFrequencyHz / 1e6, 1)} MHz" : Unavailable),
            new(_l["cond.power"], Power(c.PowerAtStart) + (c.PowerAtEnd is { } end ? $" → {Power(end)}" : string.Empty)),
            new(_l["cond.cpuTempStart"], c.CpuTemperatureAtStartC is { } t0 ? _l.Number(t0, 0) + " °C" : Unavailable),
            new(_l["cond.cpuTempEnd"], c.CpuTemperatureAtEndC is { } t1 ? _l.Number(t1, 0) + " °C" : Unavailable),
            new(_l["cond.backgroundLoad"], c.BackgroundCpuLoadPercent is { } load ? _l.Number(load, 1) + " %" : Unavailable),
        };
        if (c.StorageTarget is { } target)
        {
            items.Add(new(_l["cond.storageTarget"], $"{target.Model ?? target.DeviceName ?? Unavailable} — {target.MediaType}{(target.Interface is { } bus ? $", {bus}" : string.Empty)}"));
        }

        _blocks.Add(new KeyValueBlock(items));
        if (c.Warnings.Count > 0)
        {
            _blocks.Add(new HeadingBlock(3, _l["report.warnings"]));
            _blocks.Add(new ListBlock([.. c.Warnings.Select(_l.Message)], TextStyle.Warning));
        }
    }

    private void AddComparison(List<BenchmarkRun> runs)
    {
        _blocks.Add(new HeadingBlock(1, _l["report.comparison"]));
        var comparison = ComparisonEngine.Compare(runs);
        var columns = new List<TableColumn> { new(string.Empty, Align.Left, 2.4) };
        columns.AddRange(runs.Select((r, i) => new TableColumn($"{i + 1}. {Shorten(r.Device.Name, 28)}", Align.Right, 1.6)));
        _blocks.Add(new TableBlock(
            [
                new TableColumn("#", Align.Left, 0.4),
                new TableColumn(_l["report.device"], Align.Left, 4.2),
                new TableColumn(_l["report.date"], Align.Left, 1.8),
                new TableColumn(_l["report.mode"], Align.Left, 1.6),
                new TableColumn(_l["report.scoringModel"], Align.Left, 1.6),
            ],
            runs.Select((r, i) => (IReadOnlyList<TableCell>)
            [
                new TableCell($"{i + 1}."),
                new TableCell(r.Device.Name + (r.IsImported ? $" ({_l["report.imported"]})" : string.Empty)),
                new TableCell(_l.Date(r.StartedAt)),
                new TableCell(r.Kind == RunKind.StressTest && r.Stress is { } stress ? _l.StressKind(stress.Kind) : _l.Mode(r.Mode)),
                new TableCell(string.IsNullOrEmpty(r.ScoringModelVersion) ? "—" : r.ScoringModelVersion),
            ]).ToList()));

        if (comparison.Scores.Count > 0)
        {
            _blocks.Add(new HeadingBlock(2, _l["report.scores"]));
            _blocks.Add(new TableBlock(columns, comparison.Scores.Select(row => Row(_l.Score(row.Kind), row.Cells, row.IsComparable, value => _l.Number(value, 0))).ToList()));
            if (comparison.Scores.FirstOrDefault(s => s.Kind == ScoreKind.Overall) is { } overall)
            {
                _blocks.Add(new BarChartBlock(_l.Score(ScoreKind.Overall), overall.Cells.Select((cell, i) => cell is null ? null : new BarItem(
                    $"{i + 1}. {Shorten(runs[i].Device.Name, 32)}", cell.Value, _l.Number(cell.Value, 0), cell.IsBest)).Where(b => b is not null).Select(b => b!).ToList()));
            }
        }

        var tests = comparison.Tests.Where(t => t.Cells.Count(c => c is not null) >= 2).ToList();
        if (tests.Count > 0)
        {
            _blocks.Add(new HeadingBlock(2, _l["report.tests"]));
            var testColumns = new List<TableColumn>(columns) { [0] = new TableColumn(_l["col.test"], Align.Left, 3.2) };
            _blocks.Add(new TableBlock(testColumns, tests.Select(row => Row($"{_l.TestName(row.TestId, row.Name)} ({row.Unit})", row.Cells, row.IsComparable, _l.Measurement)).ToList()));
        }

        if (comparison.Warnings.Count > 0)
        {
            _blocks.Add(new ListBlock([.. comparison.Warnings.Select(_l.Message)], TextStyle.Warning));
        }
    }

    private List<TableCell> Row(string label, IReadOnlyList<ComparisonCell?> cells, bool comparable, Func<double, string> format)
    {
        var row = new List<TableCell> { new(comparable ? label : $"{label} ({_l["report.notComparable"]})", comparable ? TextStyle.Normal : TextStyle.Muted) };
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (cell is null)
            {
                row.Add(new TableCell("—", TextStyle.Muted));
                continue;
            }

            var text = format(cell.Value);
            if (i > 0 && comparable)
            {
                text += $" ({(cell.DifferencePercent >= 0 ? "+" : string.Empty)}{_l.Number(cell.DifferencePercent, 1)} %)";
            }

            row.Add(new TableCell(text, !comparable ? TextStyle.Muted : cell.IsBest ? TextStyle.Good : TextStyle.Normal));
        }

        return row;
    }

    private string Power(PowerInfo power) =>
        _l[$"power.{power.Source}"] + (power.PowerMode is { } mode ? $", {mode}" : string.Empty) + (power.LowPowerMode == true ? ", low power" : string.Empty)
        + (power.ThermalState != OsThermalState.Unknown ? $", thermal {power.ThermalState}" : string.Empty);

    private string Bytes(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(value >= 100 || unit == 0 ? "N0" : "N1", _l.Culture) + " " + units[unit];
    }

    private static string? Join(params string?[] parts)
    {
        var present = parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return present.Count == 0 ? null : string.Join(' ', present);
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");

    internal static string Invariant(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
