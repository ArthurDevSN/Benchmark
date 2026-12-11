using System.CommandLine;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Cli.Output;

namespace HardwareBenchmark.Cli.Commands;

internal static class ImportCommand
{
    public static Command Create()
    {
        var files = new Argument<string[]>("files") { Description = "Report files (.json) exported by HardwareBenchmark.", Arity = ArgumentArity.OneOrMore };
        var force = new Option<bool>("--force") { Description = "Replace runs that are already in the history (same id)." };
        var allowModified = new Option<bool>("--allow-modified") { Description = "Import runs whose integrity hash does not match. They stay flagged as modified." };
        var command = new Command("import", "Import results exported on this or another device into the local history. Imported runs are marked as imported.");
        command.Arguments.Add(files);
        command.Options.Add(force);
        command.Options.Add(allowModified);
        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var repository = cli.Get<IRunRepository>();
            int imported = 0, skipped = 0, rejected = 0;
            var failed = false;
            foreach (var path in result.GetValue(files) ?? [])
            {
                var source = Path.GetFileName(path);
                var runs = RunSources.ReadFile(path);
                if (runs is null)
                {
                    failed = true;
                    continue;
                }

                var outcomes = await RunImporter.ImportAsync(repository, runs, source, result.GetValue(force), result.GetValue(allowModified), cancellationToken).ConfigureAwait(false);
                foreach (var outcome in outcomes)
                {
                    var run = outcome.Item.Run;
                    var problem = RunSources.DescribeIntegrity(outcome.Item, source);
                    switch (outcome.Decision)
                    {
                        case ImportDecision.RejectedModified:
                            ConsoleUi.Error(problem + " Not imported (use --allow-modified to import it flagged as modified).");
                            rejected++;
                            continue;
                        case ImportDecision.AlreadyInHistory:
                            ConsoleUi.Note($"{source}: run {run.Id} is already in the history (use --force to replace it).");
                            skipped++;
                            continue;
                    }

                    if (problem is not null)
                    {
                        ConsoleUi.Warning(problem);
                    }

                    ConsoleUi.Note($"{source}: {(outcome.Decision == ImportDecision.Replaced ? "replaced" : "imported")} run {run.Id} ({run.Kind}, {run.Device.Name}, {run.StartedAt:yyyy-MM-dd}).");
                    imported++;
                }
            }

            ConsoleUi.Line($"Imported {imported}, skipped {skipped}, rejected {rejected}.");
            return failed ? ExitCodes.Error : rejected > 0 ? ExitCodes.IntegrityFailure : ExitCodes.Success;
        });
        return command;
    }
}
