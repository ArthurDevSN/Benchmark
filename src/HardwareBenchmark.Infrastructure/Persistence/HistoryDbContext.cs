using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HardwareBenchmark.Infrastructure.Persistence;

/// <summary>
/// SQLite history. Each run is stored whole as its canonical JSON document (exact round trip, no lossy mapping) plus
/// indexed summary columns for filtering and sorting; per-test rows support trend queries.
/// </summary>
public sealed class HistoryDbContext(DbContextOptions<HistoryDbContext> options) : DbContext(options)
{
    public DbSet<DeviceEntity> Devices => Set<DeviceEntity>();
    public DbSet<RunEntity> Runs => Set<RunEntity>();
    public DbSet<TestResultEntity> TestResults => Set<TestResultEntity>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no native date type: store UTC ticks so that ordering and range filters run in SQL.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeviceEntity>(device =>
        {
            device.ToTable("Devices");
            device.HasKey(d => d.Fingerprint);
            device.Property(d => d.Fingerprint).HasMaxLength(64);
            device.Property(d => d.Name).HasMaxLength(200);
        });

        modelBuilder.Entity<RunEntity>(run =>
        {
            run.ToTable("Runs");
            run.HasKey(r => r.Id);
            run.HasOne(r => r.Device).WithMany(d => d.Runs).HasForeignKey(r => r.DeviceFingerprint).OnDelete(DeleteBehavior.Cascade);
            run.HasMany(r => r.Tests).WithOne().HasForeignKey(t => t.RunId).OnDelete(DeleteBehavior.Cascade);
            run.HasIndex(r => r.StartedAt);
            run.HasIndex(r => new { r.DeviceFingerprint, r.StartedAt });
            run.Property(r => r.Payload).IsRequired();
        });

        modelBuilder.Entity<TestResultEntity>(test =>
        {
            test.ToTable("TestResults");
            test.HasKey(t => t.Id);
            test.HasIndex(t => new { t.TestId, t.RunId });
        });
    }
}

public sealed class DeviceEntity
{
    public string Fingerprint { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>The user renamed the device: new runs do not overwrite the name.</summary>
    public bool HasCustomName { get; set; }

    public string Platform { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public List<RunEntity> Runs { get; set; } = [];
}

public sealed class RunEntity
{
    public Guid Id { get; set; }
    public string DeviceFingerprint { get; set; } = string.Empty;
    public DeviceEntity? Device { get; set; }
    public RunKind Kind { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public double DurationSeconds { get; set; }
    public BenchmarkMode Mode { get; set; }
    public RunStatus Status { get; set; }

    /// <summary>Comma separated <see cref="BenchmarkCategory"/> names.</summary>
    public string Categories { get; set; } = string.Empty;

    public string SuiteVersion { get; set; } = string.Empty;
    public string ScoringModelVersion { get; set; } = string.Empty;
    public string AppVersion { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string? CpuModel { get; set; }
    public string? GpuModel { get; set; }
    public double? OverallScore { get; set; }
    public double? CpuScore { get; set; }
    public double? CpuSingleCoreScore { get; set; }
    public double? CpuMultiCoreScore { get; set; }
    public double? GpuScore { get; set; }
    public double? GpuComputeScore { get; set; }
    public double? MemoryScore { get; set; }
    public double? StorageScore { get; set; }
    public StressTestKind? StressKind { get; set; }
    public StressVerdict? StressVerdict { get; set; }
    public bool IsImported { get; set; }
    public string? ImportSource { get; set; }
    public string? Notes { get; set; }
    public string? IntegrityHash { get; set; }
    public int TestCount { get; set; }

    /// <summary>The complete run as JSON (hb-report run object).</summary>
    public string Payload { get; set; } = string.Empty;

    public List<TestResultEntity> Tests { get; set; } = [];
}

public sealed class TestResultEntity
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    public string TestId { get; set; } = string.Empty;
    public int TestVersion { get; set; }

    /// <summary>Comparability key (id, version and workload parameters).</summary>
    public string TestKey { get; set; } = string.Empty;

    public BenchmarkCategory Category { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public MetricDirection Direction { get; set; }
    public WorkloadClass Class { get; set; }
    public TestOutcome Outcome { get; set; }
    public ValidationStatus Validation { get; set; }
    public double? Value { get; set; }
    public double? Score { get; set; }
    public double? CoefficientOfVariation { get; set; }
}
