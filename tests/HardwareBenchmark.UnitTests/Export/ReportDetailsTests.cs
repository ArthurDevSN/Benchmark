using System.Text;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Infrastructure.Export;
using HardwareBenchmark.Infrastructure.Export.Pdf;
using TestResult = HardwareBenchmark.Domain.Results.TestResult;

namespace HardwareBenchmark.UnitTests.Export;

/// <summary>Secondary metrics and data series of tests in reports (HTML/PDF layout, CSV rows) and their localized names.</summary>
public sealed class ReportDetailsTests
{
    private static readonly DataSeries LatencySweep = new()
    {
        Key = "latency",
        Name = "Latency vs. buffer size",
        XUnit = "KiB",
        YUnit = "ns",
        Points = [new(4, 1.2), new(64, 4.5), new(1024, 80)],
    };

    private static readonly DataSeries FrameTimes = new()
    {
        Key = "frametimes",
        Name = "Frame time",
        XUnit = "frame",
        YUnit = "ms",
        Points = [new(0, 16.6), new(1, 16.8), new(2, 17.1)],
    };

    [Fact]
    public void MetricName_UsesExactKeys_KeyPatterns_AndTheEngineNameOtherwise()
    {
        var pt = Localizer.For(Localizer.Portuguese);
        var en = Localizer.For(Localizer.English);

        Assert.Equal("FPS 1% low", pt.MetricName(new SecondaryMetric("fps.low1", "1% low FPS", 50, "FPS")));
        Assert.Equal("Eficiência com 8 threads", pt.MetricName(new SecondaryMetric("efficiency.8", "Efficiency @ 8 threads", 90, "%")));
        Assert.Equal("Blocos de 4 KiB", pt.MetricName(new SecondaryMetric("block.4k", "4KiB blocks", 100, "MB/s")));
        Assert.Equal("Blocos de 1 MiB", pt.MetricName(new SecondaryMetric("block.1024k", "1MiB blocks", 100, "MB/s")));
        Assert.Equal("≈ L1 (32 KiB)", pt.MetricName(new SecondaryMetric("level.l1", "≈ L1 (32 KiB)", 1.2, "ns")));
        Assert.Equal("Efficiency @ 8 threads", en.MetricName(new SecondaryMetric("efficiency.8", "Efficiency @ 8 threads", 90, "%")));
    }

    [Fact]
    public void SeriesName_RecognizesFrameTimesReducedToTheSlowestFrameOfEachBucket()
    {
        var pt = Localizer.For(Localizer.Portuguese);
        var en = Localizer.For(Localizer.English);
        var bucketed = new DataSeries
        {
            Key = "frametimes",
            Name = "Frame time (slowest of every 4 frames)",
            XUnit = "frame",
            YUnit = "ms",
            Points = [new(0, 16), new(4, 17), new(8, 16)],
        };

        Assert.Equal("Tempo de quadro", pt.SeriesName(FrameTimes));
        Assert.Equal("Tempo de quadro (o mais lento de cada 4 quadros)", pt.SeriesName(bucketed));
        Assert.Equal(bucketed.Name, en.SeriesName(bucketed));
        Assert.Equal("Custom", pt.SeriesName(new DataSeries { Key = "custom", Name = "Custom", XUnit = "x", YUnit = "y", Points = [] }));
        Assert.Equal("tamanho (KiB)", pt.AxisName("KiB"));
        Assert.Equal("furlongs", pt.AxisName("furlongs"));
    }

    [Fact]
    public void Report_ListsSecondaryMetricsOfCompletedTests_AndChartsTheirSeries()
    {
        var run = Run(
            Test("memory.latency.sweep", BenchmarkCategory.Memory, [new SecondaryMetric("level.l1", "≈ L1 (32 KiB)", 1.2, "ns")], [LatencySweep]),
            Test("gpu.scene.sprites", BenchmarkCategory.Gpu, [new SecondaryMetric("fps.low1", "1% low FPS", 55, "FPS"), new SecondaryMetric("frametime.p99", "Frame time P99", 18, "ms")], [FrameTimes]),
            Test("gpu.scene.lighting", BenchmarkCategory.Gpu, [new SecondaryMetric("fps.low1", "1% low FPS", 40, "FPS")], [FrameTimes], TestOutcome.Failed));

        var content = ReportBuilder.Build([run], new ReportOptions { Language = Localizer.English, IncludeTelemetry = false });

        // Categories follow the enumeration order (GPU before memory); the failed test's metrics are not listed.
        var metricRows = content.Blocks.OfType<TableBlock>().Where(t => t.Columns[1].Header == "Metric").SelectMany(t => t.Rows).ToList();
        Assert.Equal(3, metricRows.Count);
        Assert.Equal(["gpu.scene.sprites", "1% low FPS", "55.00", "FPS"], metricRows[0].Select(c => c.Text));
        Assert.Equal(["", "Frame time P99", "18.00", "ms"], metricRows[1].Select(c => c.Text));
        Assert.Equal(["memory.latency.sweep", "≈ L1 (32 KiB)", "1.20", "ns"], metricRows[2].Select(c => c.Text));

        var charts = content.Blocks.OfType<LineChartBlock>().ToList();
        Assert.Equal(2, charts.Count);
        Assert.Equal("gpu.scene.sprites — Frame time", charts[0].Title);
        Assert.False(charts[0].LogX);
        Assert.Equal("frame", charts[0].XAxis);
        Assert.Equal("ms", charts[0].Unit);
        Assert.Equal("memory.latency.sweep — Latency vs. buffer size", charts[1].Title);
        Assert.True(charts[1].LogX);
        Assert.Equal("size (KiB) — logarithmic scale", charts[1].XAxis);
    }

    [Fact]
    public void HtmlChart_WithLogarithmicAxis_PlacesTheGeometricMidpointInTheMiddle()
    {
        var content = ReportBuilder.Build(
            [Run(Test("memory.latency.sweep", BenchmarkCategory.Memory, [], [LatencySweep]))],
            new ReportOptions { Language = Localizer.English, IncludeTelemetry = false });

        var html = HtmlReportExporter.Render(content);

        // Plot from x = 56 to x = 732: 64 KiB lies halfway between 4 KiB and 1024 KiB on a log scale.
        Assert.Contains("M56 ", html, StringComparison.Ordinal);
        Assert.Contains(" L394 ", html, StringComparison.Ordinal);
        Assert.Contains(" L732 ", html, StringComparison.Ordinal);
        Assert.Contains(">size (KiB) — logarithmic scale</text>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"chart-summary\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Csv_HasOneMetricRowPerSecondaryMetricOfACompletedTest()
    {
        var run = Run(
            Test("gpu.scene.sprites", BenchmarkCategory.Gpu, [new SecondaryMetric("fps.low1", "1% low FPS", 55.5, "FPS"), new SecondaryMetric("frametime.p99", "Frame time P99", 18, "ms", MetricDirection.LowerIsBetter)], []),
            Test("gpu.scene.lighting", BenchmarkCategory.Gpu, [new SecondaryMetric("fps.low1", "1% low FPS", 40, "FPS")], [], TestOutcome.Failed));
        using var stream = new MemoryStream();

        await new CsvReportExporter().ExportAsync([run], stream, new ReportOptions(), TestContext.Current.CancellationToken);

        var lines = Encoding.UTF8.GetString(stream.ToArray()).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var header = lines[0].Split(',');
        var metrics = lines.Where(l => l.StartsWith("metric,", StringComparison.Ordinal)).Select(l => l.Split(',')).ToList();
        Assert.Equal(2, metrics.Count);
        Assert.Equal("gpu.scene.sprites/fps.low1", metrics[0][Array.IndexOf(header, "key")]);
        Assert.Equal("55.5", metrics[0][Array.IndexOf(header, "value")]);
        Assert.Equal("LowerIsBetter", metrics[1][Array.IndexOf(header, "direction")]);
        Assert.Equal("Gpu", metrics[1][Array.IndexOf(header, "category")]);
    }

    [Fact]
    public void PdfText_EncodesUnicodeSpacesAsSpaces()
    {
        // .NET (ICU) formats English times with a narrow no-break space before AM/PM.
        Assert.Equal(PdfFontMetrics.Encode("3:55 AM"), PdfFontMetrics.Encode("3:55 AM"));
        Assert.Equal(PdfFontMetrics.Encode("-1"), PdfFontMetrics.Encode("−1"));
    }

    private static TestResult Test(string id, BenchmarkCategory category, IReadOnlyList<SecondaryMetric> metrics, IReadOnlyList<DataSeries> series, TestOutcome outcome = TestOutcome.Completed)
    {
        IReadOnlyList<double> samples = outcome == TestOutcome.Completed ? [1.0, 1.1, 0.9] : [];
        return new TestResult
        {
            TestId = id,
            TestVersion = 1,
            Category = category,
            Name = id,
            Unit = "u",
            Outcome = outcome,
            Samples = samples,
            Statistics = samples.Count > 0 ? SampleStatistics.Compute(samples) : SampleStatistics.Empty,
            SecondaryMetrics = metrics,
            Series = series,
        };
    }

    private static BenchmarkRun Run(params TestResult[] tests) => new()
    {
        StartedAt = new DateTimeOffset(2026, 12, 11, 3, 55, 0, TimeSpan.Zero),
        Mode = BenchmarkMode.Quick,
        Device = new DeviceIdentity { Name = "Test device", Platform = "Linux", Architecture = "X64" },
        Tests = [.. tests],
    };
}
