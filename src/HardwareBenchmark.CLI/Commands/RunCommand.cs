using System.CommandLine;
using System.Globalization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Comparison;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Cli.Output;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Cli.Commands;

internal static class RunCommand
{
    public static Command Create()
    {
        var categories = new Argument<string[]>("categories")
        {
            Description = "What to measure: cpu, gpu, memory, storage or all (several can be given).",
            Arity = ArgumentArity.OneOrMore,
        };
        categories.AcceptOnlyFromAmong("cpu", "gpu", "memory", "storage", "all");

        var preset = new Option<string?>("--preset", "--mode")
        {
            Description = "quick, standard or extended (default: the mode in the settings, else standard). Modes change warm-up and iteration counts, never the work (except the size of the storage test file).",
        };
        preset.AcceptOnlyFromAmong("quick", "standard", "extended");
        var output = GlobalOptions.OutputOption("Also write the result to a file: .json (full data, re-importable), .csv, .html or .pdf.");
        var format = GlobalOptions.FormatOption();
        var json = new Option<bool>("--json") { Description = "Print the complete result as JSON on stdout instead of tables." };
        var threads = new Option<int?>("--threads") { Description = "Worker threads of multi-threaded tests (default: all logical processors)." };
        threads.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int?>() is < 1 or > 4096)
            {
                r.AddError("--threads must be between 1 and 4096.");
            }
        });
        var pin = new Option<bool>("--pin-threads") { Description = "Pin worker threads to logical processors when the operating system allows it." };
        var storagePath = new Option<string?>("--storage-path")
        {
            Description = "Folder on the drive to test. The app creates its own subfolder there and deletes it at the end; existing files are never read or changed. Default: the app's local data folder.",
        };
        var storageSize = new Option<int?>("--storage-size-mib") { Description = "Size of the storage test file in MiB, 64 to 65536 (default: depends on the preset)." };
        storageSize.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int?>() is < 64 or > 65536)
            {
                r.AddError("--storage-size-mib must be between 64 and 65536.");
            }
        });
        var osCache = new Option<bool>("--os-cache") { Description = "Do not bypass the operating system file cache in storage tests (results then include cache effects)." };
        var gpu = new GpuCliOptions();
        var filter = new Option<string[]>("--filter") { Description = "Only run tests whose id starts with one of these prefixes (repeatable or comma separated; see --list)." };
        var list = new Option<bool>("--list") { Description = "List the tests that would run and whether this device supports them, then exit." };
        var noSave = new Option<bool>("--no-save") { Description = "Do not store the result in the local history." };
        var noTelemetry = new Option<bool>("--no-telemetry") { Description = "Do not sample sensors (temperature, frequency, load) during the run." };
        var includeHostName = new Option<bool>("--include-hostname") { Description = "Include the computer name in the exported file (off by default for privacy)." };
        var notes = new Option<string?>("--notes") { Description = "Note stored with the result." };

        var command = new Command("run", "Run benchmarks. Progress goes to stderr, results to stdout.");
        command.Arguments.Add(categories);
        foreach (var option in new Option[] { preset, output, format, json, threads, pin, storagePath, storageSize, osCache, filter, list, noSave, noTelemetry, includeHostName, notes }.Concat(gpu.All))
        {
            command.Options.Add(option);
        }

        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var settings = cli.Settings;
            var orchestrator = cli.Get<BenchmarkOrchestrator>();
            var selected = result.GetValue(categories) ?? [];
            var requested = selected.Contains("all") ? BenchmarkRequest.AllCategories.ToList() : selected.Select(ParseCategory).Distinct().ToList();
            var prefixes = (result.GetValue(filter) ?? []).SelectMany(f => f.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
            var storageMiB = result.GetValue(storageSize) ?? settings.StorageFileSizeMiB;
            var request = new BenchmarkRequest
            {
                Categories = requested,
                Mode = result.GetValue(preset) is { } mode ? Enum.Parse<BenchmarkMode>(mode, ignoreCase: true) : settings.DefaultMode,
                Threads = result.GetValue(threads),
                PinThreads = result.GetValue(pin) || settings.PinThreads,
                CollectTelemetry = !result.GetValue(noTelemetry) && settings.CollectTelemetry,
                TelemetryInterval = TimeSpan.FromMilliseconds(settings.MonitoringIntervalMs),
                TestFilter = prefixes.Count > 0 ? prefixes : null,
                Notes = result.GetValue(notes),
                Storage = new StorageTestOptions
                {
                    TargetDirectory = result.GetValue(storagePath) ?? settings.StorageTargetDirectory,
                    FileSizeBytes = storageMiB is { } mib ? (long)mib << 20 : null,
                    UseDirectIo = !result.GetValue(osCache) && settings.StorageDirectIo,
                },
                Gpu = gpu.Read(result, settings),
            };

            if (result.GetValue(list))
            {
                PrintPlan(orchestrator, request);
                return ExitCodes.Success;
            }

            if (request.Storage.TargetDirectory is { } target && !Directory.Exists(target))
            {
                ConsoleUi.Error($"The storage target folder does not exist: {target}");
                return ExitCodes.InvalidUsage;
            }

            var missing = requested.Except(orchestrator.AvailableCategories).ToList();
            if (missing.Count > 0)
            {
                ConsoleUi.Warning($"Not available in this build: {string.Join(", ", missing)} (reported as missing in the result).");
            }

            ConsoleUi.Note($"Running {string.Join(", ", request.Categories.Select(c => c.ToString()))} benchmarks ({request.Mode} mode). Press Ctrl+C to cancel.");
            BenchmarkRun run;
            try
            {
                run = await orchestrator.RunAsync(request, new SyncProgress<BenchmarkProgress>(ShowProgress), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ConsoleUi.ClearStatus();
                ConsoleUi.Warning("Cancelled before any test ran.");
                return ExitCodes.Cancelled;
            }

            ConsoleUi.ClearStatus();
            if (result.GetValue(json))
            {
                Console.Out.WriteLine(ReportSerializer.Serialize(RunPrivacy.ForExport(run, result.GetValue(includeHostName) || settings.IncludeHostNameInExports)));
            }
            else
            {
                RunPrinter.Print(run);
            }

            // The rest must complete even after Ctrl+C: the run is already measured.
            var repository = cli.Get<IRunRepository>();
            if (run.Status == RunStatus.Cancelled)
            {
                ConsoleUi.Note("The run was cancelled: it is not stored in the history.");
            }
            else if (!result.GetValue(noSave))
            {
                await repository.SaveAsync(run, CancellationToken.None).ConfigureAwait(false);
                ConsoleUi.Note($"Saved to the history (run {run.Id}).");
                if (settings.DetectRegressions && !result.GetValue(json))
                {
                    RunPrinter.PrintChanges(await RegressionDetector.DetectAsync(repository, run, CancellationToken.None).ConfigureAwait(false));
                }
            }

            if (result.GetValue(output) is { } path
                && !await GlobalOptions.ExportAsync(cli.Services, [run], path, result.GetValue(format), cli.Language, result.GetValue(includeHostName) || settings.IncludeHostNameInExports, CancellationToken.None).ConfigureAwait(false))
            {
                return ExitCodes.InvalidUsage;
            }

            return run.Status switch
            {
                RunStatus.Completed => ExitCodes.Success,
                RunStatus.Cancelled => ExitCodes.Cancelled,
                _ => ExitCodes.Incomplete,
            };
        });
        return command;
    }

    private static BenchmarkCategory ParseCategory(string name) => name switch
    {
        "cpu" => BenchmarkCategory.Cpu,
        "gpu" => BenchmarkCategory.Gpu,
        "memory" => BenchmarkCategory.Memory,
        "storage" => BenchmarkCategory.Storage,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    private static void PrintPlan(BenchmarkOrchestrator orchestrator, BenchmarkRequest request)
    {
        var plan = orchestrator.DescribePlan(request);
        ConsoleUi.Heading($"{plan.Count} tests ({request.Mode} mode)");
        ConsoleUi.Table(
            ["Id", "Version", "Name", "Threading", "Class", "Score", "Available"],
            plan.Select(p => (IReadOnlyList<string>)
            [
                p.Definition.Id,
                p.Definition.Version.ToString(CultureInfo.InvariantCulture),
                p.Definition.Name,
                p.Definition.Threading == ThreadingMode.SingleThread ? "single" : "multi",
                p.Definition.Class == WorkloadClass.Portable ? "portable" : $"accelerated ({p.Definition.Variant})",
                p.Definition.ScoreKind?.ToString() ?? "-",
                p.Availability.IsSupported ? "yes" : $"no: {p.Availability.Reason}",
            ]));
        var missing = request.Categories.Except(orchestrator.AvailableCategories).ToList();
        if (missing.Count > 0)
        {
            ConsoleUi.Line();
            ConsoleUi.Line($"  Not available in this build: {string.Join(", ", missing)}.");
        }
    }

    private static void ShowProgress(BenchmarkProgress progress)
    {
        if (progress.CompletedTest is { } test)
        {
            var row = RunPrinter.Row(test);
            var value = test.Outcome == TestOutcome.Completed ? $"{row[2]} {row[3]} (CV {row[4]}, {row[5]})" : $"{test.Outcome}: {test.OutcomeMessage}";
            ConsoleUi.Note($"  [{progress.TestIndex}/{progress.TestCount}] {row[0]}: {value}");
            return;
        }

        if (progress.Phase == BenchmarkPhase.Running)
        {
            var eta = progress.EstimatedRemaining is { } remaining ? $" · ETA {Formats.Duration(remaining)}" : string.Empty;
            ConsoleUi.Status($"[{progress.TestIndex}/{progress.TestCount}] {Formats.Percent(progress.OverallFraction)} · {progress.CurrentTestName} {Formats.Percent(progress.TestFraction)} · {Formats.Duration(progress.Elapsed)}{eta}");
        }
        else if (progress.Message is { } message)
        {
            ConsoleUi.Status(message + "…");
        }
    }
}
