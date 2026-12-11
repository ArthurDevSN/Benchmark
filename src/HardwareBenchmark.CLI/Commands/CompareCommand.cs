using System.CommandLine;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Cli.Output;
using HardwareBenchmark.Domain.Comparison;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Cli.Commands;

internal static class CompareCommand
{
    public static Command Create()
    {
        var sources = new Argument<string[]>("runs")
        {
            Description = "Two or more report files (.json exported by this app) or run ids of the local history. The first run is the baseline.",
            Arity = ArgumentArity.OneOrMore,
        };
        var allowModified = new Option<bool>("--allow-modified") { Description = "Compare runs whose integrity hash does not match (they are flagged as modified)." };
        var json = new Option<bool>("--json") { Description = "Print the comparison as JSON on stdout." };
        var output = GlobalOptions.OutputOption("Also write a comparison report: .json, .csv, .html or .pdf.");
        var format = GlobalOptions.FormatOption();
        var includeHostName = new Option<bool>("--include-hostname") { Description = "Include computer names in the exported file." };

        var command = new Command("compare", "Compare results. Only results of the same test version, parameters, mode and scoring model are compared; the others are listed as not comparable.");
        command.Arguments.Add(sources);
        foreach (var option in new Option[] { allowModified, json, output, format, includeHostName })
        {
            command.Options.Add(option);
        }

        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var runs = new List<BenchmarkRun>();
            var integrityFailure = false;
            foreach (var source in result.GetValue(sources) ?? [])
            {
                if (File.Exists(source))
                {
                    var imported = RunSources.ReadFile(source);
                    if (imported is null)
                    {
                        return ExitCodes.Error;
                    }

                    foreach (var item in imported)
                    {
                        if (RunSources.DescribeIntegrity(item, Path.GetFileName(source)) is { } problem)
                        {
                            if (item.Integrity == IntegrityStatus.Mismatch && !result.GetValue(allowModified))
                            {
                                ConsoleUi.Error(problem + " Use --allow-modified to compare it anyway.");
                                integrityFailure = true;
                                continue;
                            }

                            ConsoleUi.Warning(problem);
                        }

                        runs.Add(item.Run);
                    }
                }
                else if (await RunSources.FindInHistoryAsync(cli.Get<IRunRepository>(), source, cancellationToken).ConfigureAwait(false) is { } stored)
                {
                    runs.Add(stored);
                }
                else
                {
                    return ExitCodes.InvalidUsage;
                }
            }

            if (integrityFailure)
            {
                return ExitCodes.IntegrityFailure;
            }

            if (runs.Count < 2)
            {
                ConsoleUi.Error("At least two runs are needed for a comparison.");
                return ExitCodes.InvalidUsage;
            }

            var comparison = ComparisonEngine.Compare(runs);
            if (result.GetValue(json))
            {
                WriteJson(comparison);
            }
            else
            {
                Print(comparison);
            }

            if (result.GetValue(output) is { } path
                && !await GlobalOptions.ExportAsync(cli.Services, runs, path, result.GetValue(format), cli.Language, result.GetValue(includeHostName), CancellationToken.None).ConfigureAwait(false))
            {
                return ExitCodes.InvalidUsage;
            }

            return ExitCodes.Success;
        });
        return command;
    }

    private static string Label(BenchmarkRun run, int index) => $"#{index + 1}";

    private static void Print(RunComparison comparison)
    {
        ConsoleUi.Heading("Runs");
        for (var i = 0; i < comparison.Runs.Count; i++)
        {
            var run = comparison.Runs[i];
            ConsoleUi.KeyValue(Label(run, i) + (i == 0 ? " (baseline)" : string.Empty),
                $"{run.Device.Name}{(run.Hardware.Cpu.Model is { } cpu && cpu != run.Device.Name ? $" · {cpu}" : string.Empty)} · {run.Mode} · {run.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} · {run.Id.ToString()[..8]}{(run.IsImported ? " · imported" : string.Empty)}");
        }

        var headers = new List<string> { "Result" };
        headers.AddRange(comparison.Runs.Select(Label));
        var rightAligned = Enumerable.Range(1, comparison.Runs.Count).ToHashSet();

        var scores = comparison.Scores.Where(s => s.Cells.Any(c => c is not null)).ToList();
        ConsoleUi.Heading("Scores");
        if (scores.Count == 0)
        {
            ConsoleUi.Line("  No scores to compare (the runs have no scores, for example because the reference set is not calibrated).");
        }
        else
        {
            ConsoleUi.Table([.. headers, "Notes"], scores.Select(s => Cells(s.Kind.ToString(), s.Cells, s.IsComparable, s.NotComparableReason, v => Formats.Number(v))), rightAligned);
        }

        foreach (var group in comparison.Tests.GroupBy(t => t.Category))
        {
            ConsoleUi.Heading($"{group.Key} tests");
            ConsoleUi.Table(
                [.. headers, "Unit", "Notes"],
                group.Select(t =>
                {
                    var row = Cells(t.Name, t.Cells, t.IsComparable, t.NotComparableReason, Formats.Measurement);
                    return (IReadOnlyList<string>)[.. row.Take(row.Count - 1), t.Unit, row[^1]];
                }),
                rightAligned);
        }

        if (comparison.Warnings.Count > 0)
        {
            ConsoleUi.Heading("Notes");
            foreach (var warning in comparison.Warnings)
            {
                ConsoleUi.Line($"  - {warning}");
            }
        }

        ConsoleUi.Line();
        ConsoleUi.Line("  Differences are relative to the baseline (#1); positive = better, whatever the metric direction. ▲ marks the best result.");
    }

    private static List<string> Cells(string name, IReadOnlyList<ComparisonCell?> cells, bool comparable, string? reason, Func<double, string> format)
    {
        var row = new List<string> { name };
        for (var i = 0; i < cells.Count; i++)
        {
            if (cells[i] is not { } cell)
            {
                row.Add("-");
                continue;
            }

            var text = format(cell.Value);
            if (comparable && i > 0)
            {
                text += " (" + cell.DifferencePercent.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%)";
            }

            if (comparable && cell.IsBest && cells.Count(c => c is not null) > 1)
            {
                text += " ▲";
            }

            row.Add(text);
        }

        row.Add(comparable ? string.Empty : "not comparable: " + reason);
        return row;
    }

    private static void WriteJson(RunComparison comparison)
    {
        using var stdout = Console.OpenStandardOutput();
        using (var writer = new Utf8JsonWriter(stdout, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("runs");
            foreach (var run in comparison.Runs)
            {
                writer.WriteStartObject();
                writer.WriteString("id", run.Id);
                writer.WriteString("device", run.Device.Name);
                writer.WriteString("cpu", run.Hardware.Cpu.Model);
                writer.WriteString("mode", run.Mode.ToString());
                writer.WriteString("startedAt", run.StartedAt);
                writer.WriteString("scoringModel", run.ScoringModelVersion);
                writer.WriteString("integrity", ReportSerializer.VerifyIntegrity(run).ToString());
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("scores");
            foreach (var row in comparison.Scores.Where(s => s.Cells.Any(c => c is not null)))
            {
                WriteRow(writer, row.Kind.ToString(), null, null, row.Cells, row.IsComparable, row.NotComparableReason);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("tests");
            foreach (var row in comparison.Tests)
            {
                WriteRow(writer, row.Key, row.Name, row.Unit, row.Cells, row.IsComparable, row.NotComparableReason);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("warnings");
            foreach (var warning in comparison.Warnings)
            {
                writer.WriteStringValue(warning);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        stdout.Write("\n"u8);
    }

    private static void WriteRow(Utf8JsonWriter writer, string key, string? name, string? unit, IReadOnlyList<ComparisonCell?> cells, bool comparable, string? reason)
    {
        writer.WriteStartObject();
        writer.WriteString("key", key);
        if (name is not null)
        {
            writer.WriteString("name", name);
            writer.WriteString("unit", unit);
        }

        writer.WriteBoolean("comparable", comparable);
        if (reason is not null)
        {
            writer.WriteString("reason", reason);
        }

        writer.WriteStartArray("values");
        foreach (var cell in cells)
        {
            if (cell is null)
            {
                writer.WriteNullValue();
                continue;
            }

            writer.WriteStartObject();
            writer.WriteNumber("value", cell.Value);
            if (cell.Score is { } score)
            {
                writer.WriteNumber("score", score);
            }

            writer.WriteNumber("differencePercent", Math.Round(cell.DifferencePercent, 3));
            writer.WriteBoolean("best", cell.IsBest);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
