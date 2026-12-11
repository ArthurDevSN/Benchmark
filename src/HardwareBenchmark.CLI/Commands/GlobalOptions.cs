using System.CommandLine;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Cli.Output;
using HardwareBenchmark.Domain.Results;
using Microsoft.Extensions.DependencyInjection;

namespace HardwareBenchmark.Cli.Commands;

internal static class GlobalOptions
{
    public static readonly Option<string?> DataDirectory = new("--data-dir")
    {
        Description = "Folder for the history database, settings and logs (default: the user's local application data folder).",
        Recursive = true,
    };

    public static readonly Option<bool> Verbose = new("--verbose", "-v")
    {
        Description = "Print diagnostic logs to stderr.",
        Recursive = true,
    };

    public static readonly Option<string?> Language = new("--language")
    {
        Description = "Language of HTML and PDF reports: en or pt-BR (default: the language in the settings, else the system language).",
        Recursive = true,
    };

    public static void AddTo(RootCommand root)
    {
        Language.AcceptOnlyFromAmong("en", "pt-BR");
        root.Options.Add(DataDirectory);
        root.Options.Add(Verbose);
        root.Options.Add(Language);
    }

    public static CliSession Open(ParseResult result) =>
        new(CliHost.Build(result.GetValue(DataDirectory), result.GetValue(Verbose)), result.GetValue(Language));

    /// <summary>Exports runs to a file; the format follows the extension unless given.</summary>
    public static async Task<bool> ExportAsync(IServiceProvider services, IReadOnlyList<BenchmarkRun> runs, string path, string? format, string language, bool includeHostName, CancellationToken cancellationToken)
    {
        var exporters = services.GetServices<IReportExporter>().ToList();
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var exporter = format is not null
            ? exporters.FirstOrDefault(e => e.Format.ToString().Equals(format, StringComparison.OrdinalIgnoreCase))
            : exporters.FirstOrDefault(e => e.FileExtension == extension || (extension == ".htm" && e.Format == ReportFormat.Html));
        if (exporter is null)
        {
            ConsoleUi.Error($"Unknown export format for '{path}'. Use .json, .csv, .html or .pdf (or --format).");
            return false;
        }

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temporary = full + ".partial";
        await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await exporter.ExportAsync(runs, stream, new ReportOptions { Language = language, IncludeHostName = includeHostName }, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporary, full, overwrite: true);
        ConsoleUi.Note($"Report written: {full} ({exporter.Format})");
        return true;
    }

    public static Option<string?> OutputOption(string description) => new("--output", "-o") { Description = description };

    public static Option<string?> FormatOption() => new("--format")
    {
        Description = "Report format: json, csv, html or pdf (default: from the file extension).",
    };
}
