using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Cli.Output;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Cli.Commands;

/// <summary>Resolves command arguments that name runs: report files, or run ids (or unique id prefixes) of the history.</summary>
internal static class RunSources
{
    private const int MinimumPrefixLength = 4;

    /// <summary>Finds a run of the history by full id or unique prefix. Prints an error and returns null otherwise.</summary>
    public static async Task<BenchmarkRun?> FindInHistoryAsync(IRunRepository repository, string text, CancellationToken cancellationToken)
    {
        if (Guid.TryParse(text, out var id))
        {
            var run = await repository.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (run is null)
            {
                ConsoleUi.Error($"No run with id {id} in the history.");
            }

            return run;
        }

        var prefix = text.Trim().ToLowerInvariant();
        if (prefix.Length < MinimumPrefixLength || !prefix.All(c => char.IsAsciiHexDigit(c) || c == '-'))
        {
            ConsoleUi.Error($"'{text}' is neither a file nor a run id (use at least {MinimumPrefixLength} characters of the id shown by 'history list').");
            return null;
        }

        var all = await repository.QueryAsync(new RunQuery { Take = int.MaxValue }, cancellationToken).ConfigureAwait(false);
        var matches = all.Where(r => r.Id.ToString("D").StartsWith(prefix, StringComparison.Ordinal)).ToList();
        switch (matches.Count)
        {
            case 0:
                ConsoleUi.Error($"No run of the history starts with '{text}'.");
                return null;
            case > 1:
                ConsoleUi.Error($"'{text}' matches {matches.Count} runs: use more characters of the id.");
                return null;
            default:
                return await repository.GetAsync(matches[0].Id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads every run of a report file. Prints an error and returns null when the file cannot be read.</summary>
    public static IReadOnlyList<ImportedRun>? ReadFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return ReportSerializer.Read(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ConsoleUi.Error($"{path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Describes an integrity problem, or returns null when the hash is valid.</summary>
    public static string? DescribeIntegrity(ImportedRun imported, string source) => imported.Integrity switch
    {
        IntegrityStatus.Mismatch => $"{source}: run {imported.Run.Id} was modified after it was recorded (integrity hash mismatch).",
        IntegrityStatus.Missing => $"{source}: run {imported.Run.Id} has no integrity hash; its origin cannot be verified.",
        _ => null,
    };
}
