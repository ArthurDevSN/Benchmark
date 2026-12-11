using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Scoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.Infrastructure.Persistence;

/// <summary>
/// History stored in a local SQLite database (WAL mode, so the GUI and the CLI can use it at the same time). Short
/// lived contexts from a factory keep it safe to use from any thread.
/// </summary>
public sealed class SqliteRunRepository : IRunRepository
{
    private readonly IDbContextFactory<HistoryDbContext> _factory;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _initialization = new(1, 1);
    private volatile bool _initialized;

    public SqliteRunRepository(IDbContextFactory<HistoryDbContext> factory, ILogger<SqliteRunRepository>? logger = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>Creates or upgrades the database (migrations) and enables WAL. Called automatically on first use.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _initialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            _initialized = true;
            _logger.LogInformation("History database ready");
        }
        finally
        {
            _initialization.Release();
        }
    }

    public async Task SaveAsync(BenchmarkRun run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var fingerprint = string.IsNullOrEmpty(run.Device.Fingerprint) ? "unknown" : run.Device.Fingerprint;
        var device = await context.Devices.FindAsync([fingerprint], cancellationToken).ConfigureAwait(false);
        if (device is null)
        {
            device = new DeviceEntity
            {
                Fingerprint = fingerprint,
                Name = string.IsNullOrWhiteSpace(run.Device.Name) ? "Unknown device" : run.Device.Name,
                Platform = run.Device.Platform,
                Architecture = run.Device.Architecture,
                FirstSeen = run.StartedAt,
                LastSeen = run.StartedAt,
            };
            context.Devices.Add(device);
        }
        else
        {
            if (!device.HasCustomName && !string.IsNullOrWhiteSpace(run.Device.Name) && !run.IsImported)
            {
                device.Name = run.Device.Name;
            }

            device.FirstSeen = run.StartedAt < device.FirstSeen ? run.StartedAt : device.FirstSeen;
            device.LastSeen = run.StartedAt > device.LastSeen ? run.StartedAt : device.LastSeen;
        }

        var existing = await context.Runs.FirstOrDefaultAsync(r => r.Id == run.Id, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            context.Runs.Remove(existing);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        context.Runs.Add(ToEntity(run, fingerprint));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<BenchmarkRun?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await context.Runs.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new { r.Payload, r.Notes, r.IsImported, r.ImportSource, DeviceName = r.Device!.Name })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        // Local metadata (notes, device name, import flags) lives in columns; the payload keeps the measurements.
        return ReportSerializer.Deserialize(row.Payload, node =>
        {
            node["notes"] = row.Notes;
            node["isImported"] = row.IsImported;
            node["importSource"] = row.ImportSource;
            if (node["device"] is System.Text.Json.Nodes.JsonObject device)
            {
                device["name"] = row.DeviceName;
            }
        });
    }

    public async Task<IReadOnlyList<RunSummary>> QueryAsync(RunQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        IQueryable<RunEntity> runs = context.Runs.AsNoTracking().Include(r => r.Device);
        if (query.Kind is { } kind)
        {
            runs = runs.Where(r => r.Kind == kind);
        }

        if (!string.IsNullOrEmpty(query.DeviceFingerprint))
        {
            runs = runs.Where(r => r.DeviceFingerprint == query.DeviceFingerprint);
        }

        if (query.Mode is { } mode)
        {
            runs = runs.Where(r => r.Mode == mode);
        }

        if (query.Status is { } status)
        {
            runs = runs.Where(r => r.Status == status);
        }

        if (query.Category is { } category)
        {
            var name = category.ToString();
            runs = runs.Where(r => r.Categories.Contains(name));
        }

        if (query.From is { } from)
        {
            runs = runs.Where(r => r.StartedAt >= from);
        }

        if (query.To is { } to)
        {
            runs = runs.Where(r => r.StartedAt <= to);
        }

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var pattern = $"%{query.Text.Trim().Replace("%", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal)}%";
            runs = runs.Where(r => EF.Functions.Like(r.Device!.Name, pattern)
                || (r.Notes != null && EF.Functions.Like(r.Notes, pattern))
                || (r.CpuModel != null && EF.Functions.Like(r.CpuModel, pattern))
                || (r.GpuModel != null && EF.Functions.Like(r.GpuModel, pattern)));
        }

        var rows = await runs.OrderByDescending(r => r.StartedAt).Skip(Math.Max(0, query.Skip)).Take(Math.Clamp(query.Take, 1, 10_000))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(ToSummary).ToList();
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var deleted = await context.Runs.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await context.Devices.Where(d => !d.Runs.Any()).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return deleted > 0;
    }

    public async Task<int> DeleteAllAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var deleted = await context.Runs.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await context.Devices.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await context.Database.ExecuteSqlRawAsync("VACUUM;", cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    public async Task UpdateNotesAsync(Guid id, string? notes, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var value = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        await context.Runs.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Notes, value), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DeviceSummary>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var devices = await context.Devices.AsNoTracking()
            .Select(d => new { d.Fingerprint, d.Name, d.Platform, d.Architecture, d.FirstSeen, d.LastSeen, Count = d.Runs.Count })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return devices.OrderByDescending(d => d.LastSeen)
            .Select(d => new DeviceSummary(d.Fingerprint, d.Name, d.Platform, d.Architecture, d.FirstSeen, d.LastSeen, d.Count))
            .ToList();
    }

    public async Task RenameDeviceAsync(string fingerprint, string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var trimmed = name.Trim();
        if (trimmed.Length > 200)
        {
            trimmed = trimmed[..200];
        }

        await context.Devices.Where(d => d.Fingerprint == fingerprint)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Name, trimmed).SetProperty(d => d.HasCustomName, true), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TestHistoryPoint>> GetTestHistoryAsync(string testId, string? deviceFingerprint = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(testId);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var context = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = from test in context.TestResults.AsNoTracking()
                   join run in context.Runs.AsNoTracking() on test.RunId equals run.Id
                   where test.TestId == testId && test.Outcome == TestOutcome.Completed && test.Value != null
                   select new { run.Id, run.StartedAt, test.TestKey, test.Value, test.Unit, test.Score, run.Mode, run.DeviceFingerprint };
        if (!string.IsNullOrEmpty(deviceFingerprint))
        {
            rows = rows.Where(r => r.DeviceFingerprint == deviceFingerprint);
        }

        var list = await rows.OrderBy(r => r.StartedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        return list.Select(r => new TestHistoryPoint(r.Id, r.StartedAt, r.TestKey, r.Value!.Value, r.Unit, r.Score, r.Mode, r.DeviceFingerprint)).ToList();
    }

    private static RunEntity ToEntity(BenchmarkRun run, string fingerprint)
    {
        double? Score(ScoreKind kind) => run.GetScore(kind)?.Value;
        return new RunEntity
        {
            Id = run.Id,
            DeviceFingerprint = fingerprint,
            Kind = run.Kind,
            StartedAt = run.StartedAt,
            FinishedAt = run.FinishedAt,
            DurationSeconds = run.Duration.TotalSeconds,
            Mode = run.Mode,
            Status = run.Status,
            Categories = string.Join(',', run.Categories),
            SuiteVersion = run.SuiteVersion,
            ScoringModelVersion = run.ScoringModelVersion,
            AppVersion = run.AppVersion,
            Platform = run.Device.Platform,
            CpuModel = run.Hardware.Cpu.Model,
            GpuModel = run.Hardware.Gpus.FirstOrDefault(g => g.Type != Domain.Hardware.GpuType.Software)?.Name ?? run.Hardware.Gpus.FirstOrDefault()?.Name,
            OverallScore = Score(ScoreKind.Overall),
            CpuScore = Score(ScoreKind.Cpu),
            CpuSingleCoreScore = Score(ScoreKind.CpuSingleCore),
            CpuMultiCoreScore = Score(ScoreKind.CpuMultiCore),
            GpuScore = Score(ScoreKind.Gpu),
            GpuComputeScore = Score(ScoreKind.GpuCompute),
            MemoryScore = Score(ScoreKind.Memory),
            StorageScore = Score(ScoreKind.Storage),
            StressKind = run.Stress?.Kind,
            StressVerdict = run.Stress?.Verdict,
            IsImported = run.IsImported,
            ImportSource = run.ImportSource,
            Notes = run.Notes,
            IntegrityHash = run.IntegrityHash,
            TestCount = run.Tests.Count,
            Payload = ReportSerializer.Serialize(run),
            Tests = run.Tests.Select(t => new TestResultEntity
            {
                RunId = run.Id,
                TestId = t.TestId,
                TestVersion = t.TestVersion,
                TestKey = ScoringModel.TestComparabilityKey(t),
                Category = t.Category,
                Name = t.Name,
                Unit = t.Unit,
                Direction = t.Direction,
                Class = t.Class,
                Outcome = t.Outcome,
                Validation = t.Validation,
                Value = t.Statistics.Count > 0 ? t.Value : null,
                Score = t.Score,
                CoefficientOfVariation = t.Statistics.Count > 1 ? t.Statistics.CoefficientOfVariation : null,
            }).ToList(),
        };
    }

    private static RunSummary ToSummary(RunEntity r)
    {
        var scores = new Dictionary<ScoreKind, double>();
        void Add(ScoreKind kind, double? value)
        {
            if (value is { } v)
            {
                scores[kind] = v;
            }
        }

        Add(ScoreKind.Overall, r.OverallScore);
        Add(ScoreKind.Cpu, r.CpuScore);
        Add(ScoreKind.CpuSingleCore, r.CpuSingleCoreScore);
        Add(ScoreKind.CpuMultiCore, r.CpuMultiCoreScore);
        Add(ScoreKind.Gpu, r.GpuScore);
        Add(ScoreKind.GpuCompute, r.GpuComputeScore);
        Add(ScoreKind.Memory, r.MemoryScore);
        Add(ScoreKind.Storage, r.StorageScore);
        return new RunSummary
        {
            Id = r.Id,
            Kind = r.Kind,
            StartedAt = r.StartedAt,
            Duration = TimeSpan.FromSeconds(r.DurationSeconds),
            Mode = r.Mode,
            Status = r.Status,
            DeviceFingerprint = r.DeviceFingerprint,
            DeviceName = r.Device?.Name ?? string.Empty,
            Platform = r.Platform,
            CpuModel = r.CpuModel,
            GpuModel = r.GpuModel,
            Categories = r.Categories.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(c => Enum.TryParse<BenchmarkCategory>(c, out var value) ? value : (BenchmarkCategory?)null)
                .Where(c => c is not null).Select(c => c!.Value).ToList(),
            Scores = scores,
            ScoringModelVersion = r.ScoringModelVersion,
            SuiteVersion = r.SuiteVersion,
            AppVersion = r.AppVersion,
            IsImported = r.IsImported,
            Notes = r.Notes,
            StressKind = r.StressKind,
            StressVerdict = r.StressVerdict,
            TestCount = r.TestCount,
        };
    }
}
