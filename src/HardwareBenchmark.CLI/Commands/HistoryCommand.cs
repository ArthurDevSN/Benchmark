using System.CommandLine;
using System.Globalization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Cli.Output;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Cli.Commands;

internal static class HistoryCommand
{
    public static Command Create()
    {
        var command = new Command("history", "Browse, export and delete the results stored on this device.");
        command.Subcommands.Add(CreateList());
        command.Subcommands.Add(CreateShow());
        command.Subcommands.Add(CreateExport());
        command.Subcommands.Add(CreateDelete());
        command.Subcommands.Add(CreateDevices());
        return command;
    }

    private static Command CreateList()
    {
        var kind = new Option<string?>("--kind") { Description = "benchmark or stress." };
        kind.AcceptOnlyFromAmong("benchmark", "stress");
        var mode = new Option<string?>("--mode") { Description = "quick, standard or extended." };
        mode.AcceptOnlyFromAmong("quick", "standard", "extended");
        var device = new Option<string?>("--device") { Description = "Device fingerprint (see 'history devices')." };
        var search = new Option<string?>("--search") { Description = "Text in the device name, notes, CPU or GPU." };
        var limit = new Option<int>("--limit") { Description = "Maximum number of runs.", DefaultValueFactory = _ => 50 };
        var json = new Option<bool>("--json") { Description = "Print JSON lines (one object per run)." };
        var command = new Command("list", "List stored runs, newest first.");
        foreach (var option in new Option[] { kind, mode, device, search, limit, json })
        {
            command.Options.Add(option);
        }

        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var runs = await cli.Get<IRunRepository>().QueryAsync(new RunQuery
            {
                Kind = result.GetValue(kind) switch
                {
                    "benchmark" => RunKind.Benchmark,
                    "stress" => RunKind.StressTest,
                    _ => null,
                },
                Mode = result.GetValue(mode) is { } m ? Enum.Parse<BenchmarkMode>(m, ignoreCase: true) : null,
                DeviceFingerprint = result.GetValue(device),
                Text = result.GetValue(search),
                Take = Math.Max(1, result.GetValue(limit)),
            }, cancellationToken).ConfigureAwait(false);

            if (result.GetValue(json))
            {
                foreach (var run in runs)
                {
                    Console.Out.WriteLine(ToJsonLine(run));
                }

                return ExitCodes.Success;
            }

            if (runs.Count == 0)
            {
                ConsoleUi.Line("No runs stored.");
                return ExitCodes.Success;
            }

            ConsoleUi.Table(
                ["Id", "Date", "Kind", "Mode", "Status", "Device", "CPU ST", "CPU MT", "GPU", "Memory", "Storage", "Overall"],
                runs.Select(r => (IReadOnlyList<string>)
                [
                    r.Id.ToString()[..8],
                    r.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    r.Kind == RunKind.StressTest ? $"stress {r.StressKind?.ToString().ToLowerInvariant()}" : string.Join("+", r.Categories.Select(c => c.ToString().ToLowerInvariant())),
                    r.Kind == RunKind.StressTest ? "-" : r.Mode.ToString().ToLowerInvariant(),
                    r.Kind == RunKind.StressTest && r.StressVerdict is { } verdict ? verdict.ToString() : r.Status.ToString(),
                    r.DeviceName + (r.IsImported ? " (imported)" : string.Empty),
                    Score(r, ScoreKind.CpuSingleCore),
                    Score(r, ScoreKind.CpuMultiCore),
                    Score(r, ScoreKind.Gpu),
                    Score(r, ScoreKind.Memory),
                    Score(r, ScoreKind.Storage),
                    Score(r, ScoreKind.Overall),
                ]),
                new HashSet<int> { 6, 7, 8, 9, 10, 11 });
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command CreateShow()
    {
        var id = new Argument<string>("id") { Description = "Run id or a unique prefix of it." };
        var json = new Option<bool>("--json") { Description = "Print the complete run as JSON." };
        var command = new Command("show", "Show a stored run.");
        command.Arguments.Add(id);
        command.Options.Add(json);
        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            if (await RunSources.FindInHistoryAsync(cli.Get<IRunRepository>(), result.GetValue(id)!, cancellationToken).ConfigureAwait(false) is not { } run)
            {
                return ExitCodes.InvalidUsage;
            }

            if (result.GetValue(json))
            {
                Console.Out.WriteLine(ReportSerializer.Serialize(run));
            }
            else
            {
                RunPrinter.Print(run);
            }

            return ExitCodes.Success;
        });
        return command;
    }

    private static Command CreateExport()
    {
        var ids = new Argument<string[]>("ids") { Description = "Run ids (or unique prefixes). With two or more runs, HTML and PDF reports include a comparison.", Arity = ArgumentArity.ZeroOrMore };
        var all = new Option<bool>("--all") { Description = "Export every stored run (newest first)." };
        var output = GlobalOptions.OutputOption("File to write: .json, .csv, .html or .pdf.");
        output.Required = true;
        var format = GlobalOptions.FormatOption();
        var includeHostName = new Option<bool>("--include-hostname") { Description = "Include computer names (off by default for privacy)." };
        var command = new Command("export", "Export stored runs to a file.");
        command.Arguments.Add(ids);
        foreach (var option in new Option[] { all, output, format, includeHostName })
        {
            command.Options.Add(option);
        }

        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var repository = cli.Get<IRunRepository>();
            var runs = new List<BenchmarkRun>();
            if (result.GetValue(all))
            {
                foreach (var summary in await repository.QueryAsync(new RunQuery { Take = int.MaxValue }, cancellationToken).ConfigureAwait(false))
                {
                    if (await repository.GetAsync(summary.Id, cancellationToken).ConfigureAwait(false) is { } run)
                    {
                        runs.Add(run);
                    }
                }
            }

            foreach (var text in result.GetValue(ids) ?? [])
            {
                if (await RunSources.FindInHistoryAsync(repository, text, cancellationToken).ConfigureAwait(false) is not { } run)
                {
                    return ExitCodes.InvalidUsage;
                }

                runs.Add(run);
            }

            if (runs.Count == 0)
            {
                ConsoleUi.Error("Nothing to export: give run ids or --all.");
                return ExitCodes.InvalidUsage;
            }

            var includeHost = result.GetValue(includeHostName) || cli.Settings.IncludeHostNameInExports;
            return await GlobalOptions.ExportAsync(cli.Services, runs, result.GetValue(output)!, result.GetValue(format), cli.Language, includeHost, cancellationToken).ConfigureAwait(false)
                ? ExitCodes.Success
                : ExitCodes.InvalidUsage;
        });
        return command;
    }

    private static Command CreateDelete()
    {
        var ids = new Argument<string[]>("ids") { Description = "Run ids (or unique prefixes).", Arity = ArgumentArity.ZeroOrMore };
        var all = new Option<bool>("--all") { Description = "Delete the whole history." };
        var yes = new Option<bool>("--yes", "-y") { Description = "Do not ask for confirmation." };
        var command = new Command("delete", "Delete stored runs. This cannot be undone.");
        command.Arguments.Add(ids);
        command.Options.Add(all);
        command.Options.Add(yes);
        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var repository = cli.Get<IRunRepository>();
            if (result.GetValue(all))
            {
                if (!result.GetValue(yes) && !ConsoleUi.Confirm("Delete every stored run?"))
                {
                    ConsoleUi.Note("Nothing deleted (use --yes in scripts).");
                    return ExitCodes.Cancelled;
                }

                var count = await repository.DeleteAllAsync(cancellationToken).ConfigureAwait(false);
                ConsoleUi.Note($"Deleted {count} run(s).");
                return ExitCodes.Success;
            }

            var targets = new List<BenchmarkRun>();
            foreach (var text in result.GetValue(ids) ?? [])
            {
                if (await RunSources.FindInHistoryAsync(repository, text, cancellationToken).ConfigureAwait(false) is not { } run)
                {
                    return ExitCodes.InvalidUsage;
                }

                targets.Add(run);
            }

            if (targets.Count == 0)
            {
                ConsoleUi.Error("Give run ids or --all.");
                return ExitCodes.InvalidUsage;
            }

            if (!result.GetValue(yes) && !ConsoleUi.Confirm($"Delete {targets.Count} run(s)?"))
            {
                ConsoleUi.Note("Nothing deleted (use --yes in scripts).");
                return ExitCodes.Cancelled;
            }

            foreach (var run in targets)
            {
                await repository.DeleteAsync(run.Id, cancellationToken).ConfigureAwait(false);
            }

            ConsoleUi.Note($"Deleted {targets.Count} run(s).");
            return ExitCodes.Success;
        });
        return command;
    }

    private static Command CreateDevices()
    {
        var command = new Command("devices", "List the devices that have results in the history.");
        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var devices = await cli.Get<IRunRepository>().GetDevicesAsync(cancellationToken).ConfigureAwait(false);
            if (devices.Count == 0)
            {
                ConsoleUi.Line("No devices.");
                return ExitCodes.Success;
            }

            ConsoleUi.Table(
                ["Fingerprint", "Name", "Platform", "Architecture", "Runs", "Last run"],
                devices.Select(d => (IReadOnlyList<string>)
                [
                    d.Fingerprint,
                    d.Name,
                    d.Platform,
                    d.Architecture,
                    d.RunCount.ToString(CultureInfo.InvariantCulture),
                    d.LastSeen.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                ]),
                new HashSet<int> { 4 });
            return ExitCodes.Success;
        });
        return command;
    }

    private static string Score(RunSummary run, ScoreKind kind) => run.Score(kind) is { } value ? Formats.Number(value) : "-";

    private static string ToJsonLine(RunSummary run)
    {
        using var buffer = new MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer, new System.Text.Json.JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("id", run.Id);
            writer.WriteString("kind", run.Kind.ToString());
            writer.WriteString("startedAt", run.StartedAt);
            writer.WriteNumber("durationSeconds", Math.Round(run.Duration.TotalSeconds, 3));
            writer.WriteString("mode", run.Mode.ToString());
            writer.WriteString("status", run.Status.ToString());
            writer.WriteString("device", run.DeviceName);
            writer.WriteString("deviceFingerprint", run.DeviceFingerprint);
            writer.WriteString("cpu", run.CpuModel);
            writer.WriteString("gpu", run.GpuModel);
            writer.WriteString("scoringModel", run.ScoringModelVersion);
            writer.WriteBoolean("imported", run.IsImported);
            if (run.StressVerdict is { } verdict)
            {
                writer.WriteString("stressKind", run.StressKind?.ToString());
                writer.WriteString("stressVerdict", verdict.ToString());
            }

            writer.WriteStartObject("scores");
            foreach (var (kind, value) in run.Scores)
            {
                writer.WriteNumber(kind.ToString(), value);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
