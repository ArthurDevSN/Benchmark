using System.CommandLine;
using HardwareBenchmark.Cli;
using HardwareBenchmark.Cli.Commands;
using HardwareBenchmark.Cli.Output;

ConsoleUi.Initialize();
var root = new RootCommand(
    "HardwareBenchmark — hardware benchmark, diagnostics and monitoring.\n" +
    "Units: MB/s and GB/s are decimal (10^6 / 10^9 bytes per second), sizes in KiB/MiB/GiB are binary, latency in ns, temperatures in °C, frequencies in MHz.\n" +
    "Scores (HBS model) are only comparable between runs with the same scoring model, mode and workload versions.");
GlobalOptions.AddTo(root);
root.Subcommands.Add(InfoCommand.Create());
root.Subcommands.Add(RunCommand.Create());
root.Subcommands.Add(StressCommand.Create());
root.Subcommands.Add(CompareCommand.Create());
root.Subcommands.Add(HistoryCommand.Create());
root.Subcommands.Add(ImportCommand.Create());
root.Subcommands.Add(MonitorCommand.Create());
// Ctrl+C / SIGTERM cancel the running command, which then has up to 30 s to stop its workers and delete its files.
var parseResult = root.Parse(args);
var exitCode = await parseResult.InvokeAsync(new InvocationConfiguration { ProcessTerminationTimeout = TimeSpan.FromSeconds(30) });
return parseResult.Errors.Count > 0 ? ExitCodes.InvalidUsage : exitCode;
