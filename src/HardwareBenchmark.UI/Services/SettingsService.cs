using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.UI.Services;

/// <summary>Current user preferences. Every change is normalized, saved at once and announced through <see cref="Changed"/>.</summary>
public sealed class SettingsService
{
    private readonly ISettingsStore _store;
    private readonly ILogger _logger;

    public SettingsService(ISettingsStore store, ILogger<SettingsService>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        AppSettings loaded;
        try
        {
            loaded = store.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Settings could not be read; defaults are used");
            loaded = new AppSettings();
        }

        Current = loaded.Normalize();
    }

    public event EventHandler<AppSettings>? Changed;

    public AppSettings Current { get; private set; }

    /// <summary>Folder of the database, the settings file and the logs.</summary>
    public string DataDirectory => _store.DataDirectory;

    /// <summary>Error of the last save, or null. The new values stay in effect for this session either way.</summary>
    public string? LastSaveError { get; private set; }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var next = change(Current).Normalize();
        if (next == Current)
        {
            return;
        }

        Current = next;
        try
        {
            _store.Save(next);
            LastSaveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastSaveError = ex.Message;
            _logger.LogWarning(ex, "Settings could not be saved");
        }

        Changed?.Invoke(this, next);
    }
}
