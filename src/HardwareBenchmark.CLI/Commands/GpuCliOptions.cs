using System.CommandLine;
using HardwareBenchmark.Application.Settings;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Cli.Commands;

/// <summary>GPU options shared by <c>run</c> and <c>stress</c>. Unset options fall back to the settings.</summary>
internal sealed class GpuCliOptions
{
    public GpuCliOptions()
    {
        Preset.AcceptOnlyFromAmong("low", "medium", "high", "ultra", "extreme");
        Api.AcceptOnlyFromAmong("auto", "opengl", "opengles");
        Resolution.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<string?>() is { } text && !GpuResolutionExtensions.TryParse(text, out _))
            {
                r.AddError("--resolution must be 720p, 1080p, 1440p, 4k or 8k.");
            }
        });
    }

    public Option<string?> Preset { get; } = new("--gpu-preset")
    {
        Description = "GPU quality preset: low, medium, high, ultra or extreme (default: the setting, else high). Scores are defined for high at 1080p.",
    };

    public Option<string?> Resolution { get; } = new("--resolution")
    {
        Description = "GPU render resolution (offscreen): 720p, 1080p, 1440p, 4k or 8k (default: the setting, else 1080p).",
    };

    public Option<string?> Api { get; } = new("--gpu-api")
    {
        Description = "Graphics API: auto, opengl or opengles (default: the setting, else auto). An explicit API is never replaced by another one.",
    };

    public Option<bool> AllowSoftwareRenderer { get; } = new("--allow-software-renderer")
    {
        Description = "Run the GPU workloads even when only a software renderer (llvmpipe, WARP...) is available. Such results measure the CPU, are labelled as software rendered and are never scored.",
    };

    public IEnumerable<Option> All => [Preset, Resolution, Api, AllowSoftwareRenderer];

    public GpuTestOptions Read(ParseResult result, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(settings);
        var resolution = settings.GpuResolution;
        if (result.GetValue(Resolution) is { } text)
        {
            GpuResolutionExtensions.TryParse(text, out resolution);
        }

        return new GpuTestOptions
        {
            Preset = result.GetValue(Preset) is { } preset ? Enum.Parse<GpuQualityPreset>(preset, ignoreCase: true) : settings.GpuPreset,
            Resolution = resolution,
            PreferredApi = result.GetValue(Api) switch
            {
                "auto" => null,
                "opengl" => "OpenGL",
                "opengles" => "OpenGL ES",
                _ => settings.GpuApi,
            },
            AllowSoftwareRenderer = result.GetValue(AllowSoftwareRenderer) || settings.GpuAllowSoftwareRenderer,
        };
    }
}
