using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UnitTests;

namespace HardwareBenchmark.IntegrationTests.Reports;

/// <summary>Export to every format, then import into a fresh history: integrity, tampering, duplicates, privacy.</summary>
public sealed class ExportImportTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly InfrastructureHost _source;
    private readonly InfrastructureHost _target;

    public ExportImportTests()
    {
        _source = new InfrastructureHost(Path.Combine(_directory.Path, "source"));
        _target = new InfrastructureHost(Path.Combine(_directory.Path, "target"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _source.Dispose();
        _target.Dispose();
        _directory.Dispose();
    }

    private static BenchmarkRun WithHostName(BenchmarkRun run) =>
        Runs.Seal(ReportSerializer.Transform(run, root => root["hardware"]!["system"]!.AsObject()["hostName"] = "my-desktop"));

    private async Task<byte[]> ExportAsync(ReportFormat format, IReadOnlyList<BenchmarkRun> runs, ReportOptions? options = null)
    {
        using var stream = new MemoryStream();
        await _source.Exporter(format).ExportAsync(runs, stream, options ?? new ReportOptions(), Ct);
        return stream.ToArray();
    }

    [Fact]
    public async Task JsonExport_ImportsIntoAnotherHistory_MarkedAsImported_WithAValidHash()
    {
        var runs = new[] { Runs.Sealed(TestData.Start, withMemory: true), Runs.Sealed(TestData.Start.AddDays(1), factor: 1.2) };
        var json = await ExportAsync(ReportFormat.Json, runs);

        var read = ReportSerializer.Read(new MemoryStream(json));
        Assert.All(read, r => Assert.Equal(IntegrityStatus.Valid, r.Integrity));
        var outcomes = await RunImporter.ImportAsync(_target.Repository, read, "results.json", replaceExisting: false, allowModified: false, Ct);

        Assert.All(outcomes, o => Assert.Equal(ImportDecision.Imported, o.Decision));
        foreach (var original in runs)
        {
            var imported = await _target.Repository.GetAsync(original.Id, Ct);
            Assert.NotNull(imported);
            Assert.True(imported.IsImported);
            Assert.Equal("results.json", imported.ImportSource);
            Assert.Equal(IntegrityStatus.Valid, ReportSerializer.VerifyIntegrity(imported));
            Assert.Equal(original.Tests.Select(t => t.Value), imported.Tests.Select(t => t.Value));
            Assert.Equal(original.Scores.Select(s => s.Value), imported.Scores.Select(s => s.Value));
        }
    }

    [Fact]
    public async Task ChangedMeasurement_IsDetected_AndRefusedUnlessAllowed()
    {
        var run = Runs.Sealed(TestData.Start);
        var document = JsonNode.Parse(await ExportAsync(ReportFormat.Json, [run]))!;
        var test = document["runs"]![0]!["tests"]![0]!.AsObject();
        test["samples"]![1] = test["samples"]![1]!.GetValue<double>() * 2;
        var tampered = Encoding.UTF8.GetBytes(document.ToJsonString());

        var read = ReportSerializer.Read(new MemoryStream(tampered));
        Assert.Equal(IntegrityStatus.Mismatch, Assert.Single(read).Integrity);

        var refused = await RunImporter.ImportAsync(_target.Repository, read, "edited.json", replaceExisting: false, allowModified: false, Ct);
        Assert.Equal(ImportDecision.RejectedModified, Assert.Single(refused).Decision);
        Assert.Null(await _target.Repository.GetAsync(run.Id, Ct));

        var allowed = await RunImporter.ImportAsync(_target.Repository, read, "edited.json", replaceExisting: false, allowModified: true, Ct);
        Assert.Equal(ImportDecision.Imported, Assert.Single(allowed).Decision);
        var stored = await _target.Repository.GetAsync(run.Id, Ct);
        Assert.Equal(IntegrityStatus.Mismatch, ReportSerializer.VerifyIntegrity(stored!));
    }

    [Fact]
    public async Task ImportingTwice_KeepsOneCopy_UnlessReplacing()
    {
        var read = ReportSerializer.Read(new MemoryStream(await ExportAsync(ReportFormat.Json, [Runs.Sealed(TestData.Start)])));

        await RunImporter.ImportAsync(_target.Repository, read, "a.json", replaceExisting: false, allowModified: false, Ct);
        var again = await RunImporter.ImportAsync(_target.Repository, read, "a.json", replaceExisting: false, allowModified: false, Ct);
        var replaced = await RunImporter.ImportAsync(_target.Repository, read, "b.json", replaceExisting: true, allowModified: false, Ct);

        Assert.Equal(ImportDecision.AlreadyInHistory, Assert.Single(again).Decision);
        Assert.Equal(ImportDecision.Replaced, Assert.Single(replaced).Decision);
        Assert.Single(await _target.Repository.QueryAsync(new RunQuery(), Ct));
    }

    [Fact]
    public async Task HostName_IsRemovedFromExports_UnlessRequested_WithoutChangingTheHash()
    {
        var run = WithHostName(Runs.Sealed(TestData.Start));

        var withoutName = Encoding.UTF8.GetString(await ExportAsync(ReportFormat.Json, [run]));
        var withName = Encoding.UTF8.GetString(await ExportAsync(ReportFormat.Json, [run], new ReportOptions { IncludeHostName = true }));

        Assert.DoesNotContain("my-desktop", withoutName, StringComparison.Ordinal);
        Assert.Contains("my-desktop", withName, StringComparison.Ordinal);
        Assert.Equal(IntegrityStatus.Valid, Assert.Single(ReportSerializer.Read(new MemoryStream(Encoding.UTF8.GetBytes(withoutName)))).Integrity);
        foreach (var format in new[] { ReportFormat.Csv, ReportFormat.Html })
        {
            Assert.DoesNotContain("my-desktop", Encoding.UTF8.GetString(await ExportAsync(format, [run])), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BareRunObjects_AreReadToo()
    {
        var run = Runs.Sealed(TestData.Start);
        var read = ReportSerializer.Read(new MemoryStream(Encoding.UTF8.GetBytes(ReportSerializer.Serialize(run))));
        Assert.Equal(run.Id, Assert.Single(read).Run.Id);
        Assert.Equal(IntegrityStatus.Valid, read[0].Integrity);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{\"something\": \"else\"}")]
    [InlineData("{\"format\": \"other-report\", \"formatVersion\": 1, \"runs\": []}")]
    [InlineData("{\"format\": \"hb-report\", \"formatVersion\": 99, \"runs\": []}")]
    [InlineData("{\"format\": \"hb-report\", \"formatVersion\": 1, \"runs\": [{\"startedAt\": \"yesterday\"}]}")]
    public void FilesThatAreNotReports_AreRejectedWithAClearError(string content)
    {
        var error = Assert.Throws<InvalidDataException>(() => ReportSerializer.Read(new MemoryStream(Encoding.UTF8.GetBytes(content))));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task Csv_HasAHeaderAndOneRowPerTestOfEveryRun()
    {
        var runs = new[] { Runs.Sealed(TestData.Start, withMemory: true), Runs.Sealed(TestData.Start.AddDays(1)) };
        var lines = Encoding.UTF8.GetString(await ExportAsync(ReportFormat.Csv, runs)).TrimStart('﻿')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.StartsWith("record_type,run_id,", lines[0], StringComparison.Ordinal);
        foreach (var run in runs)
        {
            foreach (var test in run.Tests)
            {
                Assert.Contains(lines, l => l.Contains(run.Id.ToString(), StringComparison.OrdinalIgnoreCase) && l.Contains(test.TestId, StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public async Task Html_IsOneSelfContainedPage_ThatEscapesUserText()
    {
        var run = Runs.Sealed(TestData.Start, withMemory: true);
        run.Notes = "<script>alert('x')</script>";

        var html = Encoding.UTF8.GetString(await ExportAsync(ReportFormat.Html, [run]));

        Assert.StartsWith("<!DOCTYPE html>", html.TrimStart('﻿'), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("</html>", html.TrimEnd(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script>alert", html, StringComparison.Ordinal);
        Assert.DoesNotContain("src=\"http", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"http", html, StringComparison.OrdinalIgnoreCase);
        var english = Localizer.For("en");
        Assert.All(run.Tests, t => Assert.Contains(WebUtility.HtmlEncode(english.TestName(t.TestId, t.Name)), html, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Pdf_IsAStructurallyValidDocument()
    {
        var bytes = await ExportAsync(ReportFormat.Pdf, [Runs.Sealed(TestData.Start, withMemory: true), Runs.Sealed(TestData.Start.AddDays(1))]);
        var text = Encoding.Latin1.GetString(bytes);

        Assert.StartsWith("%PDF-1.", text, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF", text.TrimEnd(), StringComparison.Ordinal);

        // startxref points at the cross-reference table, and every in-use entry points at "n 0 obj".
        var start = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var xrefOffset = int.Parse(text[(start + "startxref".Length)..].Trim().Split('\n')[0].Trim(), CultureInfo.InvariantCulture);
        Assert.StartsWith("xref", text[xrefOffset..], StringComparison.Ordinal);
        var lines = text[xrefOffset..].Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var count = int.Parse(lines[1].Split(' ')[1], CultureInfo.InvariantCulture);
        Assert.True(count > 3, $"{count} objects.");
        for (var i = 1; i < count; i++)
        {
            var entry = lines[2 + i].Split(' ');
            if (entry[2] == "n")
            {
                var offset = int.Parse(entry[0], CultureInfo.InvariantCulture);
                Assert.StartsWith($"{i} 0 obj", text[offset..], StringComparison.Ordinal);
            }
        }
    }
}
