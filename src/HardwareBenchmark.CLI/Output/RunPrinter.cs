using System.Globalization;
using HardwareBenchmark.Application.Comparison;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Cli.Output;

/// <summary>Plain-text summaries of runs on stdout (English, invariant number format, stable for scripts).</summary>
internal static class RunPrinter
{
    public static void Print(BenchmarkRun run, bool showTests = true)
    {
        ConsoleUi.Heading(run.Kind == RunKind.StressTest ? "Stress test result" : "Benchmark result");
        ConsoleUi.KeyValue("Run id", run.Id.ToString());
        ConsoleUi.KeyValue("Device", run.Device.Name);
        ConsoleUi.KeyValue("Started", run.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        ConsoleUi.KeyValue("Duration", Formats.Duration(run.Duration));
        if (run.Kind == RunKind.Benchmark)
        {
            ConsoleUi.KeyValue("Mode", run.Mode.ToString());
            ConsoleUi.KeyValue("Categories", string.Join(", ", run.Categories));
        }

        ConsoleUi.KeyValue("Status", run.Status + (run.StatusMessage is { } message ? $" — {message}" : string.Empty));
        ConsoleUi.KeyValue("Versions", string.Join(", ", new[] { ("app", run.AppVersion), ("suite", run.SuiteVersion), ("scoring", run.ScoringModelVersion) }
            .Where(v => !string.IsNullOrEmpty(v.Item2)).Select(v => $"{v.Item1} {v.Item2}")));
        ConsoleUi.KeyValue("Integrity", run.IntegrityHash is { } hash ? $"{hash[..Math.Min(hash.Length, 23)]}… ({ReportSerializer.VerifyIntegrity(run)})" : "none");
        if (run.IsImported)
        {
            ConsoleUi.KeyValue("Imported from", run.ImportSource);
        }

        if (!string.IsNullOrWhiteSpace(run.Notes))
        {
            ConsoleUi.KeyValue("Notes", run.Notes);
        }

        if (run.Kind == RunKind.Benchmark)
        {
            PrintScores(run);
            if (showTests)
            {
                PrintTests(run.Tests);
            }
        }

        if (run.Stress is { } stress)
        {
            PrintStress(stress);
        }

        PrintConditions(run.Conditions);
    }

    public static void PrintScores(BenchmarkRun run)
    {
        ConsoleUi.Heading("Scores");
        if (run.Scores.Count == 0)
        {
            ConsoleUi.Line("  No scores: " + (run.StatusMessage ?? "no scorable test completed."));
            return;
        }

        ConsoleUi.Table(
            ["Score", "Value", "Components", "Notes"],
            run.Scores.Select(s => (IReadOnlyList<string>)[s.Kind.ToString(), Formats.Number(s.Value), $"{s.ComponentsIncluded}/{s.ComponentsExpected}", s.IsPartial ? "partial" : string.Empty]),
            new HashSet<int> { 1 });
    }

    public static void PrintTests(IReadOnlyList<TestResult> tests)
    {
        foreach (var group in tests.GroupBy(t => t.Category))
        {
            ConsoleUi.Heading($"{group.Key} tests");
            ConsoleUi.Table(
                ["Test", "Threads", "Result", "Unit", "CV", "Check", "Score", "Notes"],
                group.Select(Row),
                new HashSet<int> { 1, 2, 4, 6 });
            PrintSecondaryMetrics(group);
        }

        if (tests.Any(t => t.Class == WorkloadClass.Accelerated))
        {
            ConsoleUi.Line();
            ConsoleUi.Line("  * Accelerated path (instruction set or platform specific): reported separately and not used by the scores.");
        }
    }

    /// <summary>Additional metrics of the completed tests (1% low FPS, frame-time percentiles, IOPS, efficiency...).</summary>
    private static void PrintSecondaryMetrics(IEnumerable<TestResult> tests)
    {
        var rows = tests.Where(t => t.Outcome == TestOutcome.Completed)
            .SelectMany(t => t.SecondaryMetrics.Select((m, i) => (IReadOnlyList<string>)[i == 0 ? t.Name : string.Empty, m.Name, Formats.Measurement(m.Value), m.Unit]))
            .ToList();
        if (rows.Count == 0)
        {
            return;
        }

        ConsoleUi.Line();
        ConsoleUi.Line("  Additional metrics:");
        ConsoleUi.Table(["Test", "Metric", "Value", "Unit"], rows, new HashSet<int> { 2 });
    }

    public static IReadOnlyList<string> Row(TestResult test)
    {
        var name = test.Variant is { } variant && !test.Name.Contains(variant, StringComparison.OrdinalIgnoreCase) ? $"{test.Name} [{variant}]" : test.Name;
        if (test.Class == WorkloadClass.Accelerated)
        {
            name += " *";
        }

        if (test.Outcome != TestOutcome.Completed)
        {
            return [name, test.Threads.ToString(CultureInfo.InvariantCulture), test.Outcome.ToString(), string.Empty, string.Empty, string.Empty, string.Empty, test.OutcomeMessage ?? string.Empty];
        }

        var notes = new List<string>();
        if (test.Statistics.OutlierCount > 0)
        {
            notes.Add($"{test.Statistics.OutlierCount} outlier(s)");
        }

        notes.AddRange(test.Warnings);
        if (test.Validation == ValidationStatus.Failed && test.ValidationMessage is { } validation)
        {
            notes.Insert(0, validation);
        }

        return
        [
            name,
            test.Threads.ToString(CultureInfo.InvariantCulture),
            Formats.Measurement(test.Value),
            test.Unit,
            (test.Statistics.CoefficientOfVariation * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%",
            test.Validation switch
            {
                ValidationStatus.Passed => "ok",
                ValidationStatus.Unverified => "unverified",
                ValidationStatus.Failed => "FAILED",
                _ => "-",
            },
            test.Score is { } score ? Formats.Number(score) : "-",
            string.Join("; ", notes),
        ];
    }

    public static void PrintStress(StressTestOutcome stress)
    {
        ConsoleUi.Heading("Stress test");
        ConsoleUi.KeyValue("Kind", stress.Kind.ToString());
        ConsoleUi.KeyValue("Verdict", stress.Verdict + (stress.AbortReason is { } reason ? $" — {reason}" : string.Empty));
        ConsoleUi.KeyValue("Duration", $"{Formats.Duration(stress.ActualDuration)} of {Formats.Duration(stress.RequestedDuration)}");
        ConsoleUi.KeyValue("Computation errors", stress.ComputationErrors.ToString(CultureInfo.InvariantCulture));
        ConsoleUi.KeyValue("Memory errors", stress.MemoryErrors.ToString(CultureInfo.InvariantCulture));
        ConsoleUi.KeyValue("Throttling detected", stress.ThrottlingDetected ? "yes" : "no");
        ConsoleUi.KeyValue("Max CPU temperature", stress.MaxTemperatureC is { } t ? $"{t:0.0} °C" : null);
        if (stress.MaxGpuTemperatureC is { } gpu)
        {
            ConsoleUi.KeyValue("Max GPU temperature", $"{gpu:0.0} °C");
        }

        ConsoleUi.KeyValue("CPU frequency range", stress.MinFrequencyMHz is { } min && stress.MaxFrequencyMHz is { } max ? $"{min:0}–{max:0} MHz" : null);
        if (stress.Workloads.Count > 0)
        {
            ConsoleUi.Line();
            ConsoleUi.Table(
                ["Workload", "Threads", "Initial", "Final", "Average", "Unit", "Retention", "Errors"],
                stress.Workloads.Select(w => (IReadOnlyList<string>)
                [
                    w.Name,
                    w.Threads.ToString(CultureInfo.InvariantCulture),
                    Formats.Measurement(w.InitialThroughput),
                    Formats.Measurement(w.FinalThroughput),
                    Formats.Measurement(w.AverageThroughput),
                    w.Unit,
                    w.RetentionPercent > 0 ? w.RetentionPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "-",
                    w.Errors.ToString(CultureInfo.InvariantCulture),
                ]),
                new HashSet<int> { 1, 2, 3, 4, 6, 7 });
        }

        if (stress.Evidence.Count > 0)
        {
            ConsoleUi.Heading("Evidence");
            foreach (var item in stress.Evidence)
            {
                ConsoleUi.Line($"  - {item}");
            }
        }

        if (stress.SafetyLimits.Count > 0)
        {
            ConsoleUi.Heading("Safety limits");
            foreach (var item in stress.SafetyLimits)
            {
                ConsoleUi.Line($"  - {item}");
            }
        }
    }

    public static void PrintConditions(ExecutionConditions conditions)
    {
        ConsoleUi.Heading("Conditions");
        ConsoleUi.KeyValue("Runtime", $"{conditions.RuntimeVersion} ({conditions.RuntimeIdentifier}), {conditions.CodeGeneration}");
        ConsoleUi.KeyValue("Optimized build", conditions.IsOptimizedBuild ? "yes" : "NO (Debug build: results are not representative)");
        ConsoleUi.KeyValue("Power at start", $"{conditions.PowerAtStart.Source}{(conditions.PowerAtStart.PowerMode is { } mode ? $", {mode}" : string.Empty)}");
        ConsoleUi.KeyValue("Background CPU load", conditions.BackgroundCpuLoadPercent is { } load ? $"{load:0.0} %" : null);
        ConsoleUi.KeyValue("CPU temperature", conditions.CpuTemperatureAtStartC is null && conditions.CpuTemperatureAtEndC is null ? null
            : $"{conditions.CpuTemperatureAtStartC?.ToString("0.0", CultureInfo.InvariantCulture) ?? "?"} → {conditions.CpuTemperatureAtEndC?.ToString("0.0", CultureInfo.InvariantCulture) ?? "?"} °C");
        if (conditions.StorageTarget is { } target)
        {
            ConsoleUi.KeyValue("Storage target", $"{target.Model ?? target.DeviceName ?? ConsoleUi.Unavailable} ({target.MediaType})");
        }

        foreach (var warning in conditions.Warnings)
        {
            ConsoleUi.Line($"  ! {warning}");
        }
    }

    public static void PrintChanges(IReadOnlyList<PerformanceChange> changes)
    {
        if (changes.Count == 0)
        {
            return;
        }

        ConsoleUi.Heading("Changes compared with earlier runs of this device");
        ConsoleUi.Table(
            ["Result", "Baseline", "Current", "Unit", "Change", "Severity"],
            changes.Select(c => (IReadOnlyList<string>)
            [
                c.Name,
                Formats.Measurement(c.Baseline),
                Formats.Measurement(c.Current),
                c.Unit,
                c.ChangePercent.ToString("+0.0;-0.0", CultureInfo.InvariantCulture) + "%",
                (c.IsRegression ? "regression, " : "improvement, ") + c.Severity.ToString().ToLowerInvariant(),
            ]),
            new HashSet<int> { 1, 2, 4 });
    }
}
