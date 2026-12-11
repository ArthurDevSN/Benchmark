using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.UI.Services;

/// <summary>History operations of the screens. Every change raises <see cref="Changed"/> so the lists refresh.</summary>
public sealed class HistoryService(IRunRepository repository)
{
    public event EventHandler? Changed;

    public Task<IReadOnlyList<RunSummary>> QueryAsync(RunQuery query, CancellationToken cancellationToken = default) =>
        repository.QueryAsync(query, cancellationToken);

    public Task<BenchmarkRun?> GetAsync(Guid id, CancellationToken cancellationToken = default) => repository.GetAsync(id, cancellationToken);

    public Task<IReadOnlyList<DeviceSummary>> GetDevicesAsync(CancellationToken cancellationToken = default) => repository.GetDevicesAsync(cancellationToken);

    public async Task<IReadOnlyList<BenchmarkRun>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var runs = new List<BenchmarkRun>();
        foreach (var id in ids)
        {
            if (await repository.GetAsync(id, cancellationToken).ConfigureAwait(true) is { } run)
            {
                runs.Add(run);
            }
        }

        return runs;
    }

    public async Task SaveAsync(BenchmarkRun run)
    {
        await repository.SaveAsync(run).ConfigureAwait(true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<Guid> ids)
    {
        var deleted = 0;
        foreach (var id in ids)
        {
            if (await repository.DeleteAsync(id).ConfigureAwait(true))
            {
                deleted++;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return deleted;
    }

    public async Task<int> DeleteAllAsync()
    {
        var deleted = await repository.DeleteAllAsync().ConfigureAwait(true);
        Changed?.Invoke(this, EventArgs.Empty);
        return deleted;
    }

    public async Task UpdateNotesAsync(Guid id, string? notes)
    {
        await repository.UpdateNotesAsync(id, string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()).ConfigureAwait(true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task RenameDeviceAsync(string fingerprint, string name)
    {
        await repository.RenameDeviceAsync(fingerprint, name.Trim()).ConfigureAwait(true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<IReadOnlyList<ImportOutcome>> ImportAsync(IReadOnlyList<ImportedRun> runs, string source, bool replaceExisting, bool allowModified)
    {
        var outcomes = await RunImporter.ImportAsync(repository, runs, source, replaceExisting, allowModified, CancellationToken.None).ConfigureAwait(true);
        if (outcomes.Any(o => o.Stored))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return outcomes;
    }

    public Task<IReadOnlyList<HardwareBenchmark.Application.Comparison.PerformanceChange>> DetectChangesAsync(BenchmarkRun run) =>
        HardwareBenchmark.Application.Comparison.RegressionDetector.DetectAsync(repository, run, CancellationToken.None);
}
