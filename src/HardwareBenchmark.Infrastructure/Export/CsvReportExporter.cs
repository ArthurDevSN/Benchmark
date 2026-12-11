using System.Globalization;
using System.Text;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Infrastructure.Export;

/// <summary>
/// RFC 4180 CSV (UTF-8 with BOM, CRLF, invariant culture numbers) with one row per score, test result, secondary
/// metric of a completed test and stress workload; the <c>record_type</c> column tells them apart (<c>score</c>,
/// <c>test</c>, <c>metric</c>, <c>stress</c>). A metric row's key is "&lt;test id&gt;/&lt;metric key&gt;" and it repeats the
/// test's version, category and parameters. Column names are stable for scripts.
/// </summary>
public sealed class CsvReportExporter : IReportExporter
{
    private static readonly string[] Columns =
    [
        "record_type", "run_id", "run_started_utc", "run_kind", "run_status", "device_name", "device_fingerprint", "platform", "architecture",
        "mode", "suite_version", "scoring_model", "key", "version", "name", "category", "threading", "class", "variant", "outcome",
        "value", "unit", "direction", "score", "validation", "samples", "mean", "stddev", "cv_percent", "min", "max", "ci95_low", "ci95_high",
        "threads", "initial", "final", "retention_percent", "errors", "parameters", "message",
    ];

    public ReportFormat Format => ReportFormat.Csv;
    public string FileExtension => ".csv";
    public string MediaType => "text/csv";

    public async Task ExportAsync(IReadOnlyList<BenchmarkRun> runs, Stream destination, ReportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(destination);
        await using var writer = new StreamWriter(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 65536, leaveOpen: true) { NewLine = "\r\n" };
        await writer.WriteLineAsync(string.Join(',', Columns)).ConfigureAwait(false);
        foreach (var run in runs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var score in run.Scores)
            {
                var row = Row(run, "score");
                row["key"] = score.Kind.ToString();
                row["name"] = score.Kind.ToString();
                row["value"] = Number(score.Value);
                row["unit"] = "points";
                row["direction"] = "HigherIsBetter";
                row["score"] = Number(score.Value);
                row["message"] = score.IsPartial ? $"partial ({score.ComponentsIncluded}/{score.ComponentsExpected}); key {score.ComparabilityKey}" : $"key {score.ComparabilityKey}";
                await WriteRowAsync(writer, row).ConfigureAwait(false);
            }

            foreach (var test in run.Tests)
            {
                var row = Row(run, "test");
                var stats = test.Statistics;
                row["key"] = test.TestId;
                row["version"] = test.TestVersion.ToString(CultureInfo.InvariantCulture);
                row["name"] = test.Name;
                row["category"] = test.Category.ToString();
                row["threading"] = test.Threading.ToString();
                row["class"] = test.Class.ToString();
                row["variant"] = test.Variant;
                row["outcome"] = test.Outcome.ToString();
                row["unit"] = test.Unit;
                row["direction"] = test.Direction.ToString();
                row["validation"] = test.Validation.ToString();
                row["threads"] = test.Threads.ToString(CultureInfo.InvariantCulture);
                row["parameters"] = string.Join(';', test.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
                row["message"] = string.Join(" | ", new[] { test.OutcomeMessage, test.ValidationMessage }.Concat(test.Warnings).Where(m => !string.IsNullOrEmpty(m)));
                if (stats.Count > 0)
                {
                    row["value"] = Number(test.Value);
                    row["score"] = test.Score is { } s ? Number(s) : null;
                    row["samples"] = stats.Count.ToString(CultureInfo.InvariantCulture);
                    row["mean"] = Number(stats.Mean);
                    row["stddev"] = Number(stats.StandardDeviation);
                    row["cv_percent"] = Number(stats.CoefficientOfVariation * 100);
                    row["min"] = Number(stats.Min);
                    row["max"] = Number(stats.Max);
                    row["ci95_low"] = Number(stats.ConfidenceLow95);
                    row["ci95_high"] = Number(stats.ConfidenceHigh95);
                }

                await WriteRowAsync(writer, row).ConfigureAwait(false);
                if (test.Outcome != TestOutcome.Completed)
                {
                    continue;
                }

                foreach (var metric in test.SecondaryMetrics)
                {
                    var metricRow = Row(run, "metric");
                    foreach (var column in (string[])["version", "category", "threading", "class", "variant", "outcome", "threads", "parameters"])
                    {
                        metricRow[column] = row[column];
                    }

                    metricRow["key"] = $"{test.TestId}/{metric.Key}";
                    metricRow["name"] = metric.Name;
                    metricRow["value"] = Number(metric.Value);
                    metricRow["unit"] = metric.Unit;
                    metricRow["direction"] = metric.Direction.ToString();
                    await WriteRowAsync(writer, metricRow).ConfigureAwait(false);
                }
            }

            if (run.Stress is { } stress)
            {
                foreach (var workload in stress.Workloads)
                {
                    var row = Row(run, "stress");
                    row["key"] = workload.Component;
                    row["name"] = workload.Name;
                    row["value"] = Number(workload.AverageThroughput);
                    row["unit"] = workload.Unit;
                    row["direction"] = "HigherIsBetter";
                    row["threads"] = workload.Threads.ToString(CultureInfo.InvariantCulture);
                    row["initial"] = Number(workload.InitialThroughput);
                    row["final"] = Number(workload.FinalThroughput);
                    row["retention_percent"] = Number(workload.RetentionPercent);
                    row["errors"] = workload.Errors.ToString(CultureInfo.InvariantCulture);
                    row["outcome"] = stress.Verdict.ToString();
                    row["message"] = stress.AbortReason;
                    await WriteRowAsync(writer, row).ConfigureAwait(false);
                }
            }
        }
    }

    private static Dictionary<string, string?> Row(BenchmarkRun run, string type) => new(StringComparer.Ordinal)
    {
        ["record_type"] = type,
        ["run_id"] = run.Id.ToString(),
        ["run_started_utc"] = run.StartedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
        ["run_kind"] = run.Kind.ToString(),
        ["run_status"] = run.Status.ToString(),
        ["device_name"] = run.Device.Name,
        ["device_fingerprint"] = run.Device.Fingerprint,
        ["platform"] = run.Device.Platform,
        ["architecture"] = run.Device.Architecture,
        ["mode"] = run.Mode.ToString(),
        ["suite_version"] = run.SuiteVersion,
        ["scoring_model"] = run.ScoringModelVersion,
    };

    private static async Task WriteRowAsync(StreamWriter writer, Dictionary<string, string?> row)
    {
        var builder = new StringBuilder(256);
        for (var i = 0; i < Columns.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append(Escape(row.GetValueOrDefault(Columns[i])));
        }

        await writer.WriteLineAsync(builder.ToString()).ConfigureAwait(false);
    }

    internal static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        // Cells starting with formula characters are prefixed so spreadsheets do not evaluate them (CSV injection).
        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
