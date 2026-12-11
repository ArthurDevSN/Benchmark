using HardwareBenchmark.Application.Settings;

namespace HardwareBenchmark.Application.Abstractions;

public interface ISettingsStore
{
    AppSettings Load();

    void Save(AppSettings settings);

    /// <summary>Folder of the application data (database, settings, logs).</summary>
    string DataDirectory { get; }
}
