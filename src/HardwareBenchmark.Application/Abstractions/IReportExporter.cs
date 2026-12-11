using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Application.Abstractions;

public enum ReportFormat
{
    Json,
    Csv,
    Html,
    Pdf,
}

public sealed record ReportOptions
{
    /// <summary>Include the computer's host name (privacy setting, off by default).</summary>
    public bool IncludeHostName { get; init; }

    /// <summary>Report language ("en" or "pt-BR"). Formats with fixed schemas (JSON, CSV headers) ignore it.</summary>
    public string Language { get; init; } = "en";

    public bool IncludeTelemetry { get; init; } = true;
}

/// <summary>Writes one or more runs in a file format. With two or more runs, formats that can show it add a comparison.</summary>
public interface IReportExporter
{
    ReportFormat Format { get; }

    string FileExtension { get; }

    string MediaType { get; }

    Task ExportAsync(IReadOnlyList<BenchmarkRun> runs, Stream destination, ReportOptions options, CancellationToken cancellationToken = default);
}
