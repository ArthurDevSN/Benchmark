using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Application.Stress;
using HardwareBenchmark.Cli.Output;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Cli.Commands;

internal static class StressCommand
{
    private static readonly TimeSpan PlainProgressInterval = TimeSpan.FromSeconds(10);

    public static Command Create()
    {
        var kind = new Argument<string>("kind") { Description = "What to load: cpu, gpu, memory or combined." };
        kind.AcceptOnlyFromAmong("cpu", "gpu", "memory", "combined");
        var duration = new Option<string>("--duration", "-d")
        {
            Description = "Duration: a number of minutes (\"5\") or a value with units (\"90s\", \"10m\", \"1h\"). Tests of 10 minutes or more need confirmation.",
            DefaultValueFactory = _ => "1",
        };
        duration.Validators.Add(r =>
        {
            if (!Formats.TryParseDuration(r.GetValueOrDefault<string>(), out _))
            {
                r.AddError("--duration must be a positive number of minutes or a duration such as 90s, 10m or 1h.");
            }
        });
        var yes = new Option<bool>("--yes", "-y") { Description = "Confirm long tests (10 minutes or more) without asking." };
        var maxTemp = new Option<double?>("--max-temp") { Description = "CPU temperature (°C) that stops the test, 50 to 100 (default 95; always at least 5 °C below the hardware limit)." };
        var maxGpuTemp = new Option<double?>("--max-gpu-temp") { Description = "GPU temperature (°C) that stops the test, 50 to 100 (default 90)." };
        foreach (var option in new[] { maxTemp, maxGpuTemp })
        {
            option.Validators.Add(r =>
            {
                if (r.GetValueOrDefault<double?>() is < 50 or > 100)
                {
                    r.AddError($"{r.Option.Name} must be between 50 and 100 °C.");
                }
            });
        }

        var threads = new Option<int?>("--threads") { Description = "CPU worker threads (default: all logical processors)." };
        threads.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int?>() is < 1 or > 4096)
            {
                r.AddError("--threads must be between 1 and 4096.");
            }
        });
        var memory = new Option<int?>("--memory-mib") { Description = "Memory tested by the memory workload in MiB (default: a safe share of the available memory; never more than half of it)." };
        memory.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int?>() is < 16)
            {
                r.AddError("--memory-mib must be at least 16.");
            }
        });
        var output = GlobalOptions.OutputOption("Also write the result to a file: .json, .csv, .html or .pdf.");
        var format = GlobalOptions.FormatOption();
        var json = new Option<bool>("--json") { Description = "Print the complete result as JSON on stdout instead of tables." };
        var noSave = new Option<bool>("--no-save") { Description = "Do not store the result in the local history." };
        var includeHostName = new Option<bool>("--include-hostname") { Description = "Include the computer name in the exported file." };
        var gpu = new GpuCliOptions();

        var command = new Command("stress", "Run a stability test. It only generates load: clocks, voltages, fans and thermal limits are never changed. It stops at the temperature limit, on low battery or memory, and on Ctrl+C.");
        command.Arguments.Add(kind);
        foreach (var option in new Option[] { duration, yes, maxTemp, maxGpuTemp, threads, memory, output, format, json, noSave, includeHostName }.Concat(gpu.All))
        {
            command.Options.Add(option);
        }

        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var settings = cli.Settings;
            var service = cli.Get<StressTestService>();
            Formats.TryParseDuration(result.GetValue(duration), out var length);
            var request = new StressTestRequest
            {
                Kind = Enum.Parse<StressTestKind>(result.GetValue(kind)!, ignoreCase: true),
                Duration = length,

                // The confirmation is asked below, before anything starts.
                LongRunConfirmed = true,
                MaxCpuTemperatureC = result.GetValue(maxTemp) ?? settings.StressMaxCpuTemperatureC,
                MaxGpuTemperatureC = result.GetValue(maxGpuTemp) ?? settings.StressMaxGpuTemperatureC,
                Threads = result.GetValue(threads),
                MemoryBytes = result.GetValue(memory) is { } mib ? (long)mib << 20 : null,
                Gpu = gpu.Read(result, settings),
                SampleInterval = TimeSpan.FromSeconds(1),
            };

            var preflight = await service.EvaluateAsync(request, cancellationToken).ConfigureAwait(false);
            foreach (var warning in preflight.Warnings)
            {
                ConsoleUi.Warning(warning.Text);
            }

            if (!preflight.Allowed)
            {
                ConsoleUi.Error($"The stress test cannot start: {preflight.Reason?.Text}");
                return ExitCodes.Error;
            }

            ConsoleUi.Note("Safety limits:");
            foreach (var limit in preflight.Limits.Describe())
            {
                ConsoleUi.Note($"  - {limit}");
            }

            if (preflight.RequiresConfirmation(length) && !result.GetValue(yes))
            {
                if (Console.IsInputRedirected || !ConsoleUi.Interactive)
                {
                    ConsoleUi.Error("Stress tests of 10 minutes or longer must be confirmed: add --yes.");
                    return ExitCodes.InvalidUsage;
                }

                if (!ConsoleUi.Confirm($"Run a {Formats.Duration(length)} {request.Kind.ToString().ToLowerInvariant()} stress test? The device will run at full load."))
                {
                    ConsoleUi.Note("Not started.");
                    return ExitCodes.Cancelled;
                }
            }

            ConsoleUi.Note($"Starting a {Formats.Duration(length)} {request.Kind.ToString().ToLowerInvariant()} stress test. Press Ctrl+C to stop.");
            var reporter = new ProgressReporter();
            StressTestSession session;
            try
            {
                session = await service.StartAsync(request, new SyncProgress<StressProgress>(reporter.Show), cancellationToken).ConfigureAwait(false);
            }
            catch (StressTestRejectedException ex)
            {
                ConsoleUi.Error($"The stress test cannot start: {ex.Message}");
                return ExitCodes.Error;
            }
            catch (OperationCanceledException)
            {
                return ExitCodes.Cancelled;
            }

            BenchmarkRun run;
            using (cancellationToken.Register(() => session.Stop(StressStopReason.UserRequest, "Stopped with Ctrl+C.")))
            {
                run = await session.Completion.ConfigureAwait(false);
            }

            ConsoleUi.ClearStatus();
            var includeHost = result.GetValue(includeHostName) || settings.IncludeHostNameInExports;
            if (result.GetValue(json))
            {
                Console.Out.WriteLine(ReportSerializer.Serialize(RunPrivacy.ForExport(run, includeHost)));
            }
            else
            {
                RunPrinter.Print(run);
            }

            var verdict = run.Stress?.Verdict ?? StressVerdict.Cancelled;
            if (verdict == StressVerdict.Cancelled)
            {
                ConsoleUi.Note("Stopped by the user without errors: the result is not stored in the history.");
            }
            else if (!result.GetValue(noSave))
            {
                await cli.Get<IRunRepository>().SaveAsync(run, CancellationToken.None).ConfigureAwait(false);
                ConsoleUi.Note($"Saved to the history (run {run.Id}).");
            }

            if (result.GetValue(output) is { } path
                && !await GlobalOptions.ExportAsync(cli.Services, [run], path, result.GetValue(format), cli.Language, includeHost, CancellationToken.None).ConfigureAwait(false))
            {
                return ExitCodes.InvalidUsage;
            }

            return verdict switch
            {
                StressVerdict.ErrorsDetected => ExitCodes.StressErrors,
                StressVerdict.AbortedBySafety => ExitCodes.Incomplete,
                StressVerdict.Cancelled => ExitCodes.Cancelled,
                _ => ExitCodes.Success,
            };
        });
        return command;
    }

    private sealed class ProgressReporter
    {
        private readonly Stopwatch _sinceLastLine = Stopwatch.StartNew();
        private string? _lastMessage;

        public void Show(StressProgress progress)
        {
            if (progress.Message is { } message && message != _lastMessage)
            {
                _lastMessage = message;
                ConsoleUi.Note(message);
            }

            var parts = new List<string>
            {
                $"{Formats.Duration(progress.Elapsed)}/{Formats.Duration(progress.Duration)}",
            };
            parts.AddRange(progress.Workloads.Select(w => $"{w.Name} {Formats.Measurement(w.Throughput)} {w.Unit}"));
            parts.Add($"errors {progress.Errors.ToString(CultureInfo.InvariantCulture)}");
            if (progress.CpuTemperatureC is { } cpu)
            {
                parts.Add($"CPU {cpu:0} °C");
            }

            if (progress.GpuTemperatureC is { } gpu)
            {
                parts.Add($"GPU {gpu:0} °C");
            }

            if (progress.CpuFrequencyMHz is { } frequency)
            {
                parts.Add($"{frequency:0} MHz");
            }

            if (progress.CpuUsagePercent is { } usage)
            {
                parts.Add($"load {usage:0}%");
            }

            if (progress.CpuPowerW is { } power)
            {
                parts.Add($"{power:0.0} W");
            }

            var line = string.Join(" · ", parts);
            if (ConsoleUi.Interactive)
            {
                ConsoleUi.Status(line);
            }
            else if (_sinceLastLine.Elapsed >= PlainProgressInterval)
            {
                _sinceLastLine.Restart();
                ConsoleUi.Note(line);
            }
        }
    }
}
