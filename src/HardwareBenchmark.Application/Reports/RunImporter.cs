using HardwareBenchmark.Application.Abstractions;

namespace HardwareBenchmark.Application.Reports;

public enum ImportDecision
{
    Imported,

    /// <summary>The run was already in the history and was replaced.</summary>
    Replaced,

    /// <summary>The run is already in the history and replacing was not allowed.</summary>
    AlreadyInHistory,

    /// <summary>The run was modified after it was recorded (integrity hash mismatch) and modified runs were not allowed.</summary>
    RejectedModified,
}

public sealed record ImportOutcome(ImportedRun Item, ImportDecision Decision)
{
    public bool Stored => Decision is ImportDecision.Imported or ImportDecision.Replaced;
}

/// <summary>
/// Stores runs read from report files in the local history, marked as imported. Runs whose integrity hash does not
/// match are refused unless explicitly allowed (they keep failing the integrity check, so they stay identifiable).
/// </summary>
public static class RunImporter
{
    public static async Task<IReadOnlyList<ImportOutcome>> ImportAsync(
        IRunRepository repository,
        IReadOnlyList<ImportedRun> runs,
        string source,
        bool replaceExisting,
        bool allowModified,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(runs);
        var outcomes = new List<ImportOutcome>(runs.Count);
        foreach (var item in runs)
        {
            if (item.Integrity == IntegrityStatus.Mismatch && !allowModified)
            {
                outcomes.Add(new ImportOutcome(item, ImportDecision.RejectedModified));
                continue;
            }

            var exists = await repository.GetAsync(item.Run.Id, cancellationToken).ConfigureAwait(false) is not null;
            if (exists && !replaceExisting)
            {
                outcomes.Add(new ImportOutcome(item, ImportDecision.AlreadyInHistory));
                continue;
            }

            item.Run.IsImported = true;
            item.Run.ImportSource = source;
            await repository.SaveAsync(item.Run, cancellationToken).ConfigureAwait(false);
            outcomes.Add(new ImportOutcome(item, exists ? ImportDecision.Replaced : ImportDecision.Imported));
        }

        return outcomes;
    }
}
