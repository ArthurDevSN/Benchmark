using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Application.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace HardwareBenchmark.Cli;

/// <summary>Services and user settings of one command invocation.</summary>
internal sealed class CliSession(ServiceProvider services, string? language) : IAsyncDisposable
{
    private AppSettings? _settings;

    public ServiceProvider Services { get; } = services;

    /// <summary>Settings saved by the desktop app (defaults when there are none). Command line options take precedence.</summary>
    public AppSettings Settings => _settings ??= Services.GetRequiredService<ISettingsStore>().Load();

    /// <summary>Report language: the --language option, else the settings, else the system language.</summary>
    public string Language => Localizer.ResolveLanguage(language ?? Settings.Language);

    public T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    public ValueTask DisposeAsync() => Services.DisposeAsync();
}
