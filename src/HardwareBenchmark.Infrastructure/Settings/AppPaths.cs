namespace HardwareBenchmark.Infrastructure.Settings;

/// <summary>Location of the application data (history database, settings, logs). Everything stays on this device.</summary>
public static class AppPaths
{
    /// <summary>Overrides the data folder (portable installs, automation, tests).</summary>
    public const string DataDirectoryVariable = "HARDWAREBENCHMARK_DATA_DIR";

    public static string DefaultDataDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable(DataDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return Path.GetFullPath(overridden);
        }

        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "HardwareBenchmark");
    }

    public static string DatabasePath(string dataDirectory) => Path.Combine(dataDirectory, "history.db");

    public static string SettingsPath(string dataDirectory) => Path.Combine(dataDirectory, "settings.json");

    public static string LogDirectory(string dataDirectory) => Path.Combine(dataDirectory, "logs");
}
