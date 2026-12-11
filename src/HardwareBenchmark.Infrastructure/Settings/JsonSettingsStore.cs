using System.Text.Json;
using System.Text.Json.Serialization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.Infrastructure.Settings;

/// <summary>Settings in a local JSON file, written atomically. A damaged file is kept aside and defaults are used.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private AppSettings? _cached;

    public JsonSettingsStore(string dataDirectory, ILogger<JsonSettingsStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        DataDirectory = dataDirectory;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string DataDirectory { get; }

    private string FilePath => AppPaths.SettingsPath(DataDirectory);

    public AppSettings Load()
    {
        lock (_gate)
        {
            if (_cached is not null)
            {
                return _cached;
            }

            var settings = new AppSettings();
            try
            {
                if (File.Exists(FilePath))
                {
                    using var stream = File.OpenRead(FilePath);
                    settings = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _logger.LogWarning(ex, "Settings file is unreadable; defaults are used");
                TryKeepDamagedFile();
            }

            _cached = settings.Normalize();
            return _cached;
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            var normalized = settings.Normalize();
            Directory.CreateDirectory(DataDirectory);
            var temporary = FilePath + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, normalized, SettingsJsonContext.Default.AppSettings);
            }

            File.Move(temporary, FilePath, overwrite: true);
            _cached = normalized;
        }
    }

    private void TryKeepDamagedFile()
    {
        try
        {
            File.Move(FilePath, FilePath + ".damaged", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not rename the damaged settings file");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
