using Serilog;
using Serilog.Events;

namespace HardwareBenchmark.Infrastructure.Logging;

/// <summary>Serilog configuration shared by the GUI and the CLI: daily rolling files, kept for 7 days, on this device only.</summary>
public static class LoggingSetup
{
    public const string OutputTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

    public static LoggerConfiguration CreateConfiguration(string logDirectory, LogEventLevel minimumLevel = LogEventLevel.Information)
    {
        ArgumentException.ThrowIfNullOrEmpty(logDirectory);
        Directory.CreateDirectory(logDirectory);
        return new LoggerConfiguration()
            .MinimumLevel.Is(minimumLevel)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(logDirectory, "hardwarebenchmark-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                fileSizeLimitBytes: 10L << 20,
                rollOnFileSizeLimit: true,
                shared: true,
                outputTemplate: OutputTemplate);
    }
}
