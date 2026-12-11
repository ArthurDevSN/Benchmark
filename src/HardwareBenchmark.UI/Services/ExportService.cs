using Avalonia.Platform.Storage;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UI.Localization;

namespace HardwareBenchmark.UI.Services;

/// <summary>Writes runs to JSON, CSV, HTML or PDF files chosen by the user, and reads exported runs back.</summary>
public sealed class ExportService(IEnumerable<IReportExporter> exporters, FileService files, SettingsService settings)
{
    /// <summary>Largest report file accepted for import or comparison.</summary>
    public const long MaxImportBytes = 64L * 1024 * 1024;

    private readonly IReadOnlyList<IReportExporter> _exporters = [.. exporters.OrderBy(e => e.Format)];

    public IReadOnlyList<ReportFormat> Formats => [.. _exporters.Select(e => e.Format)];

    public bool CanSave => files.CanSave;

    public bool CanOpen => files.CanOpen;

    /// <summary>Asks for a destination and writes the report. Returns the saved name, or null when cancelled.</summary>
    public async Task<string?> ExportAsync(IReadOnlyList<BenchmarkRun> runs, ReportFormat format, string baseName)
    {
        var exporter = _exporters.First(e => e.Format == format);
        var extension = exporter.FileExtension.TrimStart('.');
        var options = new ReportOptions
        {
            Language = Tr.Instance.Language,
            IncludeHostName = settings.Current.IncludeHostNameInExports,
            IncludeTelemetry = true,
        };

        // The report is built off the UI thread (PDF and HTML layout can take a moment), then copied to the file.
        using var buffer = new MemoryStream();
        await Task.Run(() => exporter.ExportAsync(runs, buffer, options)).ConfigureAwait(true);
        var type = new FilePickerFileType(format.ToString().ToUpperInvariant())
        {
            Patterns = [$"*.{extension}"],
            MimeTypes = [exporter.MediaType],
        };
        return await files.SaveAsync(Tr.T("export.title"), $"{baseName}.{extension}", type, extension, async stream =>
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(stream).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    /// <summary>Lets the user pick exported JSON reports and reads their runs (with the integrity check result).</summary>
    public async Task<(IReadOnlyList<ImportedRun> Runs, IReadOnlyList<string> Errors, string Source)> OpenReportsAsync()
    {
        var picked = await files.OpenAsync(Tr.T("import.title"), FileService.JsonType, allowMultiple: true, MaxImportBytes).ConfigureAwait(true);
        var runs = new List<ImportedRun>();
        var errors = new List<string>();
        foreach (var (name, content) in picked)
        {
            try
            {
                using var stream = new MemoryStream(content, writable: false);
                runs.AddRange(ReportSerializer.Read(stream));
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or NotSupportedException or ArgumentException)
            {
                errors.Add($"{name}: {ex.Message}");
            }
        }

        return (runs, errors, string.Join(", ", picked.Select(p => p.Name)));
    }

    public static string BaseName(IReadOnlyList<BenchmarkRun> runs) => runs.Count == 1
        ? $"hardwarebenchmark-{runs[0].StartedAt.ToLocalTime():yyyyMMdd-HHmm}"
        : $"hardwarebenchmark-comparison-{DateTimeOffset.Now:yyyyMMdd-HHmm}";
}
