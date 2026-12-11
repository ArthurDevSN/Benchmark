using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Infrastructure.Export;

/// <summary>Full-fidelity "hb-report" JSON (re-importable, integrity hash per run). The host name is removed unless enabled.</summary>
public sealed class JsonReportExporter : IReportExporter
{
    public ReportFormat Format => ReportFormat.Json;
    public string FileExtension => ".json";
    public string MediaType => "application/json";

    public Task ExportAsync(IReadOnlyList<BenchmarkRun> runs, Stream destination, ReportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        ReportSerializer.Write(destination, runs.Select(r => RunPrivacy.ForExport(r, options.IncludeHostName)).ToList());
        return Task.CompletedTask;
    }
}
