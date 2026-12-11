using System.Runtime.InteropServices;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Engine.Runtime;
using HardwareBenchmark.UI.Localization;
using HardwareBenchmark.UI.Services;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Versions, methodology notes, privacy statement and third-party components.</summary>
public sealed class AboutViewModel : PageViewModel
{
    private readonly BenchmarkSession _session;
    private readonly SettingsService _settings;

    public AboutViewModel(BenchmarkSession session, SettingsService settings)
    {
        _session = session;
        _settings = settings;
        Versions = BuildVersions();
        Tr.Instance.LanguageChanged += (_, _) =>
        {
            Versions = BuildVersions();
            OnPropertyChanged(nameof(Versions));
        };
    }

    public IReadOnlyList<InfoRow> Versions { get; private set; }

    /// <summary>Third-party components distributed with the application and their licenses.</summary>
    public IReadOnlyList<InfoRow> Components { get; } =
    [
        new(".NET runtime and libraries", "MIT"),
        new("Avalonia UI, Fluent 2 theme", "MIT"),
        new("Inter font", "SIL Open Font License 1.1"),
        new("CommunityToolkit.Mvvm", "MIT"),
        new("Microsoft.Extensions (DI, logging)", "MIT"),
        new("Entity Framework Core (SQLite provider)", "MIT"),
        new("SQLite", "Public domain"),
        new("Serilog", "Apache-2.0"),
        new("Silk.NET", "MIT"),
        new("System.CommandLine", "MIT"),
    ];

    private List<InfoRow> BuildVersions() =>
    [
        new(Tr.T("report.appVersion"), RuntimeInfo.AppVersion),
        new(Tr.T("report.suite"), BenchmarkOrchestrator.SuiteVersion),
        new(Tr.T("report.scoringModel"), _session.ScoringModelVersion + " — " + Tr.T(_session.IsScoringCalibrated ? "about.calibrated" : "about.uncalibrated")),
        new(Tr.T("cond.runtime"), $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.RuntimeIdentifier})"),
        new(Tr.T("cond.codeGeneration"), RuntimeInfo.CodeGeneration),
        new(Tr.T("info.os"), RuntimeInformation.OSDescription),
        new(Tr.T("info.architecture"), $"{RuntimeInformation.OSArchitecture} ({Tr.T("info.process")}: {RuntimeInformation.ProcessArchitecture})"),
        new(Tr.T("about.dataFolder"), _settings.DataDirectory),
    ];
}
