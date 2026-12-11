using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Scoring;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Cpu;
using HardwareBenchmark.Engine.Memory;
using HardwareBenchmark.Engine.Storage;

namespace HardwareBenchmark.UnitTests.Scoring;

/// <summary>
/// The embedded HBS-1 calibration must stay consistent with the test catalog: a reference whose test was renamed,
/// re-versioned or changed unit would silently stop scoring, and a scored test without a reference would always
/// make its group partial.
/// </summary>
public sealed class ReferenceSetTests
{
    private static readonly ScoringReferenceSet References = ScoringModel.Default.References;

    [Fact]
    public void EmbeddedReferences_AreTheCurrentModelAndSuite()
    {
        Assert.Equal(ScoringModel.CurrentVersion, References.ModelVersion);
        Assert.Equal(BenchmarkOrchestrator.SuiteVersion, References.SuiteVersion);
        Assert.True(References.IsCalibrated);
    }

    [Fact]
    public void ReferenceSystem_IsDocumented()
    {
        var system = References.ReferenceSystem;

        Assert.False(string.IsNullOrWhiteSpace(system.Id));
        Assert.False(string.IsNullOrWhiteSpace(system.Description));
        Assert.False(string.IsNullOrWhiteSpace(system.Cpu));
        Assert.False(string.IsNullOrWhiteSpace(system.OperatingSystem));
        Assert.False(string.IsNullOrWhiteSpace(system.Runtime));
        Assert.Equal(nameof(BenchmarkMode.Standard), system.Mode);
        Assert.NotNull(system.CalibratedAt);
    }

    [Fact]
    public void EveryReference_IsAPositiveMedianOfSeveralRuns()
    {
        Assert.All(References.Tests, pair =>
        {
            Assert.True(double.IsFinite(pair.Value.Value) && pair.Value.Value > 0, pair.Key);
            Assert.True(pair.Value.Runs >= 3, pair.Key);
            Assert.InRange(pair.Value.RunToRunCv, 0, 1);
        });
    }

    [Fact]
    public void EveryReference_MatchesAScoredPortableTestWithTheSameUnit()
    {
        var catalog = ScoredDefinitions();

        Assert.All(References.Tests, pair =>
        {
            Assert.True(catalog.TryGetValue(pair.Key, out var definition), $"{pair.Key} is not a scored test of the catalog.");
            Assert.Equal(definition!.Unit, pair.Value.Unit);
            Assert.Equal(WorkloadClass.Portable, definition.Class);
        });
    }

    [Fact]
    public void EveryScoredCpuMemoryAndStorageTest_HasAReference()
    {
        var missing = ScoredDefinitions().Keys.Where(id => !References.Tests.ContainsKey(id)).ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void Json_RoundTripsWithoutLoss()
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(References.ToJson()));

        var copy = ScoringReferenceSet.Load(stream);

        Assert.Equal(References.Tests.Count, copy.Tests.Count);
        Assert.All(References.Tests, pair => Assert.Equal(pair.Value, copy.Tests[pair.Key]));
        Assert.Equal(References.ReferenceSystem.CalibratedAt, copy.ReferenceSystem.CalibratedAt);
    }

    /// <summary>Scored tests of the CPU, memory and storage catalogs (every mode), by versioned id.</summary>
    private static Dictionary<string, TestDefinition> ScoredDefinitions()
    {
        var environment = EngineEnvironment.Detect();
        var definitions = new Dictionary<string, TestDefinition>(StringComparer.Ordinal);
        foreach (var profile in new[] { ExecutionProfile.Quick, ExecutionProfile.Standard, ExecutionProfile.Extended })
        {
            var tests = CpuTestCatalog.Create(profile).Concat(MemoryTestCatalog.Create(profile, environment)).ToList();

            // Creating the storage plan only probes the target folder; disposing it deletes anything it created.
            using var storage = StorageTestCatalog.Create(profile, environment, new StorageTestOptions { TargetDirectory = Path.GetTempPath() });
            tests.AddRange(storage.Tests);
            foreach (var definition in tests.Select(t => t.Definition).Where(d => d.ScoreKind is not null))
            {
                definitions.TryAdd(definition.VersionedId, definition);
            }
        }

        return definitions;
    }
}
