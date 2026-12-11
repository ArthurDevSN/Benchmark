using System.Text.Json;
using System.Text.Json.Serialization;

namespace HardwareBenchmark.Domain.Scoring;

/// <summary>
/// Reference throughput of every scored test on the documented reference system. By definition the reference
/// system scores <see cref="ScoringModel.BaseScore"/> points on each test. Values come from real calibration runs
/// (see docs/BENCHMARK_METHODOLOGY.md) and are embedded in the assembly so they cannot drift at runtime.
/// </summary>
public sealed class ScoringReferenceSet
{
    public required string ModelVersion { get; init; }
    public required string SuiteVersion { get; init; }
    public required ReferenceSystemDescription ReferenceSystem { get; init; }

    /// <summary>Keyed by versioned test id ("cpu.st.aes@1").</summary>
    public required Dictionary<string, ReferenceValue> Tests { get; init; }

    public bool IsCalibrated => Tests.Count > 0;

    public static ScoringReferenceSet LoadEmbedded(string modelVersion)
    {
        var assembly = typeof(ScoringReferenceSet).Assembly;
        var resourceName = $"HardwareBenchmark.Domain.Scoring.{modelVersion.ToLowerInvariant()}.references.json";
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded scoring reference '{resourceName}' not found.");
        return Load(stream);
    }

    public static ScoringReferenceSet Load(Stream stream) =>
        JsonSerializer.Deserialize(stream, ScoringJsonContext.Default.ScoringReferenceSet)
        ?? throw new InvalidDataException("Invalid scoring reference document.");

    public string ToJson() => JsonSerializer.Serialize(this, ScoringJsonContext.Default.ScoringReferenceSet);
}

public sealed record ReferenceValue
{
    public required double Value { get; init; }
    public required string Unit { get; init; }

    /// <summary>Number of calibration runs whose medians were combined.</summary>
    public int Runs { get; init; }

    /// <summary>Coefficient of variation between calibration runs.</summary>
    public double RunToRunCv { get; init; }
}

public sealed record ReferenceSystemDescription
{
    public required string Id { get; init; }
    public required string Description { get; init; }
    public string Cpu { get; init; } = string.Empty;
    public string Memory { get; init; } = string.Empty;
    public string Storage { get; init; } = string.Empty;
    public string Gpu { get; init; } = string.Empty;
    public string OperatingSystem { get; init; } = string.Empty;
    public string Runtime { get; init; } = string.Empty;
    public string Mode { get; init; } = string.Empty;
    public DateTimeOffset? CalibratedAt { get; init; }
    public List<string> Notes { get; init; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ScoringReferenceSet))]
internal sealed partial class ScoringJsonContext : JsonSerializerContext;
