using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.UnitTests;

namespace HardwareBenchmark.IntegrationTests.Persistence;

/// <summary>The SQLite history on a real database file (migrations, WAL, queries, concurrent writers).</summary>
public sealed class RunRepositoryTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly InfrastructureHost _host;
    private readonly IRunRepository _repository;

    public RunRepositoryTests()
    {
        _host = new InfrastructureHost(_directory.Path);
        _repository = _host.Repository;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _host.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task SavedRun_ReadsBackIdentical_WithAValidIntegrityHash()
    {
        var run = Runs.Sealed(TestData.Start, withMemory: true);

        await _repository.SaveAsync(run, Ct);
        var loaded = await _repository.GetAsync(run.Id, Ct);

        Assert.NotNull(loaded);
        Assert.Equal(ReportSerializer.Serialize(run), ReportSerializer.Serialize(loaded));
        Assert.Equal(IntegrityStatus.Valid, ReportSerializer.VerifyIntegrity(loaded));
        Assert.Null(await _repository.GetAsync(Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task Query_FiltersByDeviceModeCategoryAndText_NewestFirst()
    {
        var first = Runs.Sealed(TestData.Start);
        first.Notes = "after the BIOS update";
        var second = Runs.Sealed(TestData.Start.AddDays(1), factor: 1.1, withMemory: true);
        var third = Runs.Sealed(TestData.Start.AddDays(2), fingerprint: "device-b", mode: BenchmarkMode.Quick);
        foreach (var run in new[] { second, third, first })
        {
            await _repository.SaveAsync(run, Ct);
        }

        Assert.Equal([third.Id, second.Id, first.Id], (await _repository.QueryAsync(new RunQuery(), Ct)).Select(r => r.Id));
        Assert.Equal([second.Id, first.Id], (await _repository.QueryAsync(new RunQuery { DeviceFingerprint = "device-a" }, Ct)).Select(r => r.Id));
        Assert.Equal([third.Id], (await _repository.QueryAsync(new RunQuery { Mode = BenchmarkMode.Quick }, Ct)).Select(r => r.Id));
        Assert.Equal([second.Id], (await _repository.QueryAsync(new RunQuery { Category = BenchmarkCategory.Memory }, Ct)).Select(r => r.Id));
        Assert.Equal([first.Id], (await _repository.QueryAsync(new RunQuery { Text = "bios" }, Ct)).Select(r => r.Id));
        Assert.Equal([second.Id], (await _repository.QueryAsync(new RunQuery { From = TestData.Start.AddHours(12), To = TestData.Start.AddHours(36) }, Ct)).Select(r => r.Id));

        var summary = Assert.Single(await _repository.QueryAsync(new RunQuery { Category = BenchmarkCategory.Memory }, Ct));
        Assert.Equal(second.GetScore(ScoreKind.CpuSingleCore)!.Value, summary.Scores[ScoreKind.CpuSingleCore]);
        Assert.Equal(second.GetScore(ScoreKind.Memory)!.Value, summary.Scores[ScoreKind.Memory]);
        Assert.Equal(second.Tests.Count, summary.TestCount);
    }

    [Fact]
    public async Task NotesAndDeviceNames_AreLocalMetadata_ThatKeepTheIntegrityHashValid()
    {
        var run = Runs.Sealed(TestData.Start);
        await _repository.SaveAsync(run, Ct);

        await _repository.UpdateNotesAsync(run.Id, "  new thermal paste  ", Ct);
        await _repository.RenameDeviceAsync("device-a", "Workstation", Ct);
        var loaded = await _repository.GetAsync(run.Id, Ct);

        Assert.Equal("new thermal paste", loaded!.Notes);
        Assert.Equal("Workstation", loaded.Device.Name);
        Assert.Equal(IntegrityStatus.Valid, ReportSerializer.VerifyIntegrity(loaded));

        // A later run of the same device keeps the name the user chose.
        await _repository.SaveAsync(Runs.Sealed(TestData.Start.AddDays(1)), Ct);
        var device = Assert.Single(await _repository.GetDevicesAsync(Ct));
        Assert.Equal("Workstation", device.Name);
        Assert.Equal(2, device.RunCount);
        Assert.Equal(TestData.Start, device.FirstSeen);
        Assert.Equal(TestData.Start.AddDays(1), device.LastSeen);
    }

    [Fact]
    public async Task SavingTheSameRunAgain_ReplacesIt()
    {
        var run = Runs.Sealed(TestData.Start);
        await _repository.SaveAsync(run, Ct);
        run.Notes = "second save";
        await _repository.SaveAsync(run, Ct);

        var summary = Assert.Single(await _repository.QueryAsync(new RunQuery(), Ct));
        Assert.Equal("second save", summary.Notes);
    }

    [Fact]
    public async Task Deleting_RemovesTheRun_AndDevicesLeftWithoutRuns()
    {
        var a = Runs.Sealed(TestData.Start);
        var b = Runs.Sealed(TestData.Start.AddDays(1), fingerprint: "device-b");
        await _repository.SaveAsync(a, Ct);
        await _repository.SaveAsync(b, Ct);

        Assert.True(await _repository.DeleteAsync(b.Id, Ct));
        Assert.False(await _repository.DeleteAsync(b.Id, Ct));
        Assert.Null(await _repository.GetAsync(b.Id, Ct));
        Assert.Equal("device-a", Assert.Single(await _repository.GetDevicesAsync(Ct)).Fingerprint);
        Assert.Empty(await _repository.GetTestHistoryAsync("cpu.st.integer", "device-b", Ct));

        Assert.Equal(1, await _repository.DeleteAllAsync(Ct));
        Assert.Empty(await _repository.QueryAsync(new RunQuery(), Ct));
        Assert.Empty(await _repository.GetDevicesAsync(Ct));
    }

    [Fact]
    public async Task TestHistory_ListsTheCompletedValuesOfOneTest_OldestFirst()
    {
        await _repository.SaveAsync(Runs.Sealed(TestData.Start.AddDays(2), factor: 0.9), Ct);
        await _repository.SaveAsync(Runs.Sealed(TestData.Start), Ct);
        await _repository.SaveAsync(Runs.Sealed(TestData.Start.AddDays(1), factor: 1.1), Ct);
        await _repository.SaveAsync(Runs.Sealed(TestData.Start.AddDays(3), fingerprint: "device-b"), Ct);
        var failed = TestData.Run(TestData.Start.AddDays(4), [TestData.Result("cpu.st.integer", 0, "Mops/s", outcome: TestOutcome.Failed)]);
        await _repository.SaveAsync(Runs.Seal(failed), Ct);

        var history = await _repository.GetTestHistoryAsync("cpu.st.integer", "device-a", Ct);

        Assert.Equal([1000, 1100, 900], history.Select(p => Math.Round(p.Value, 6)));
        Assert.All(history, p => Assert.Equal("Mops/s", p.Unit));
        Assert.All(history, p => Assert.StartsWith("cpu.st.integer@1", p.TestKey, StringComparison.Ordinal));
        Assert.Equal(4, (await _repository.GetTestHistoryAsync("cpu.st.integer", cancellationToken: Ct)).Count);
    }

    [Fact]
    public async Task ConcurrentSaves_FromSeveralThreads_AreAllStored()
    {
        var runs = Enumerable.Range(0, 24)
            .Select(i => Runs.Sealed(TestData.Start.AddMinutes(i), factor: 1 + (i / 100.0), fingerprint: $"device-{i % 3}"))
            .ToList();

        await Parallel.ForEachAsync(runs, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = Ct }, (run, token) => new ValueTask(_repository.SaveAsync(run, token)));

        Assert.Equal(runs.Select(r => r.Id).Order(), (await _repository.QueryAsync(new RunQuery(), Ct)).Select(r => r.Id).Order());
        var devices = await _repository.GetDevicesAsync(Ct);
        Assert.Equal(3, devices.Count);
        Assert.All(devices, d => Assert.Equal(8, d.RunCount));
    }

    [Fact]
    public async Task TwoInstancesSharingTheDatabase_SeeEachOthersRuns()
    {
        // The GUI and the CLI can use the same history at the same time (WAL mode).
        using var other = new InfrastructureHost(_directory.Path);
        var mine = Runs.Sealed(TestData.Start);
        var theirs = Runs.Sealed(TestData.Start.AddDays(1));

        await _repository.SaveAsync(mine, Ct);
        await other.Repository.SaveAsync(theirs, Ct);

        Assert.NotNull(await other.Repository.GetAsync(mine.Id, Ct));
        Assert.NotNull(await _repository.GetAsync(theirs.Id, Ct));
    }
}
