using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Application.Reports;

/// <summary>Envelope of the "hb-report" JSON format (one or more runs).</summary>
public sealed class ReportDocument
{
    public const string FormatName = "hb-report";
    public const int CurrentFormatVersion = 1;

    public string Format { get; init; } = FormatName;
    public int FormatVersion { get; init; } = CurrentFormatVersion;
    public string Generator { get; init; } = string.Empty;
    public DateTimeOffset ExportedAt { get; init; }
    public List<BenchmarkRun> Runs { get; init; } = [];
}

public enum IntegrityStatus
{
    /// <summary>The stored hash matches the content.</summary>
    Valid,

    /// <summary>The content was changed after the hash was computed (edited or corrupted file).</summary>
    Mismatch,

    /// <summary>The run carries no hash.</summary>
    Missing,
}

public sealed record ImportedRun(BenchmarkRun Run, IntegrityStatus Integrity);

/// <summary>
/// Reads and writes the JSON report format and computes integrity hashes. The hash is the SHA-256 of a canonical
/// JSON form (sorted keys, no whitespace) of the measurement content; local metadata that the user may change
/// (notes, device name, import flags) and the host name (removed from exports for privacy) are excluded, so the
/// hash survives export, import and renaming. It detects accidental or manual modification; it is not a signature.
/// </summary>
public static class ReportSerializer
{
    public const string HashPrefix = "sha256:";

    private static readonly ReportJsonContext Context = new(new JsonSerializerOptions(ReportJsonContext.Default.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    private static readonly string[][] ExcludedFromHash =
    [
        ["integrityHash"],
        ["isImported"],
        ["importSource"],
        ["notes"],
        ["device", "name"],
        ["hardware", "system", "hostName"],
    ];

    public static string Generator => $"HardwareBenchmark {RuntimeInfo.AppVersion}";

    public static void Write(Stream destination, IReadOnlyList<BenchmarkRun> runs)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(runs);
        var document = new ReportDocument
        {
            Generator = Generator,
            ExportedAt = DateTimeOffset.UtcNow,
            Runs = [.. runs],
        };
        JsonSerializer.Serialize(destination, document, Context.ReportDocument);
    }

    public static string Serialize(BenchmarkRun run) => JsonSerializer.Serialize(run, Context.BenchmarkRun);

    /// <summary>Hardware description as indented JSON (same conventions as the report format).</summary>
    public static string Serialize(HardwareSnapshot hardware) => JsonSerializer.Serialize(hardware, Context.HardwareSnapshot);

    public static BenchmarkRun Deserialize(string json) =>
        JsonSerializer.Deserialize(json, Context.BenchmarkRun) ?? throw new InvalidDataException("Empty run document.");

    /// <summary>Deserializes a run after applying <paramref name="transform"/> to its JSON tree (used to apply local metadata).</summary>
    public static BenchmarkRun Deserialize(string json, Action<JsonObject> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        if (JsonNode.Parse(json) is not JsonObject node)
        {
            throw new InvalidDataException("Invalid run document.");
        }

        transform(node);
        return node.Deserialize(Context.BenchmarkRun) ?? throw new InvalidDataException("Empty run document.");
    }

    /// <summary>Reads a report document (or a bare run object) and verifies the integrity hash of each run.</summary>
    public static IReadOnlyList<ImportedRun> Read(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(source, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The file is not valid JSON: {ex.Message}", ex);
        }

        if (root is not JsonObject obj)
        {
            throw new InvalidDataException("The file does not contain a HardwareBenchmark report.");
        }

        List<BenchmarkRun> runs;
        try
        {
            if (obj["format"]?.GetValue<string>() is { } format)
            {
                if (!string.Equals(format, ReportDocument.FormatName, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Unknown report format '{format}'.");
                }

                var version = obj["formatVersion"]?.GetValue<int>() ?? 0;
                if (version is < 1 or > ReportDocument.CurrentFormatVersion)
                {
                    throw new InvalidDataException($"Unsupported report format version {version} (this version reads up to {ReportDocument.CurrentFormatVersion}).");
                }

                runs = obj.Deserialize(Context.ReportDocument)?.Runs ?? [];
            }
            else if (obj.ContainsKey("tests") && obj.ContainsKey("startedAt"))
            {
                runs = [obj.Deserialize(Context.BenchmarkRun)!];
            }
            else
            {
                throw new InvalidDataException("The file does not contain a HardwareBenchmark report.");
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"The report could not be read: {ex.Message}", ex);
        }

        return runs.Select(run => new ImportedRun(run, VerifyIntegrity(run))).ToList();
    }

    public static IntegrityStatus VerifyIntegrity(BenchmarkRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (string.IsNullOrEmpty(run.IntegrityHash))
        {
            return IntegrityStatus.Missing;
        }

        return string.Equals(run.IntegrityHash, ComputeIntegrityHash(run), StringComparison.OrdinalIgnoreCase)
            ? IntegrityStatus.Valid
            : IntegrityStatus.Mismatch;
    }

    public static string ComputeIntegrityHash(BenchmarkRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var node = JsonSerializer.SerializeToNode(run, Context.BenchmarkRun)!.AsObject();
        foreach (var path in ExcludedFromHash)
        {
            JsonObject? parent = node;
            for (var i = 0; i < path.Length - 1 && parent is not null; i++)
            {
                parent = parent[path[i]] as JsonObject;
            }

            parent?.Remove(path[^1]);
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            WriteCanonical(writer, node);
        }

        return HashPrefix + Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
    }

    /// <summary>Deep copy through the JSON representation, with an optional transformation of the JSON tree.</summary>
    public static BenchmarkRun Transform(BenchmarkRun run, Action<JsonObject> transform)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(transform);
        var node = JsonSerializer.SerializeToNode(run, Context.BenchmarkRun)!.AsObject();
        transform(node);
        return node.Deserialize(Context.BenchmarkRun)!;
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var property in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Key);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(ReportDocument))]
[JsonSerializable(typeof(BenchmarkRun))]
[JsonSerializable(typeof(HardwareSnapshot))]
internal sealed partial class ReportJsonContext : JsonSerializerContext;
