using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Application.Stress;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.UnitTests.Stress;

/// <summary>
/// Messages of the stress safety policy: the English text is what results store and the command line prints; the user
/// interface shows the translation, which must exist in every language and say the same thing in English.
/// </summary>
public sealed class StressNoticeTests
{
    private static readonly EngineEnvironment Desktop = EngineEnvironment.Detect() with { IsMobile = false };

    private static readonly Dictionary<StressComponent, TestAvailability> Workloads = new()
    {
        [StressComponent.Cpu] = TestAvailability.Supported,
        [StressComponent.Memory] = TestAvailability.Supported,
        [StressComponent.Gpu] = TestAvailability.Unsupported("no OpenGL driver"),
    };

    public static TheoryData<string, int, OsThermalState, double?> RefusalCases => new()
    {
        { "notice.minDuration", 5, OsThermalState.Unknown, null },
        { "notice.maxDurationNoThermal", 1800, OsThermalState.Unknown, null },
        { "notice.confirmLong", 900, OsThermalState.Nominal, null },
        { "notice.thermalSerious", 300, OsThermalState.Serious, null },
        { "notice.thermalCritical", 300, OsThermalState.Critical, null },
        { "notice.lowBattery", 300, OsThermalState.Nominal, 12 },
    };

    [Fact]
    public void Warnings_AreRecordedInEnglish_AndTranslated()
    {
        var request = new StressTestRequest { Kind = StressTestKind.Combined, Duration = TimeSpan.FromMinutes(5) };

        var preflight = StressSafetyPolicy.Evaluate(request, [], new PowerInfo { Source = PowerSource.Battery }, null, Desktop, Workloads);

        Assert.True(preflight.Allowed);
        Assert.Equal(["notice.noThermalInfo", "notice.onBattery", "notice.gpuUnavailable"], preflight.Warnings.Select(w => w.Key));
        Assert.All(preflight.Warnings, AssertTranslated);
        Assert.Contains("limited to 10 minutes", preflight.Warnings[0].Text, StringComparison.Ordinal);
        Assert.Contains("10 minutos", Localizer.For(Localizer.Portuguese).Text(preflight.Warnings[0]), StringComparison.Ordinal);
        Assert.Contains("(no OpenGL driver)", Localizer.For(Localizer.Portuguese).Text(preflight.Warnings[2]), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(RefusalCases))]
    public void Refusals_AreRecordedInEnglish_AndTranslated(string key, int seconds, OsThermalState thermal, double? batteryPercent)
    {
        var request = new StressTestRequest { Kind = StressTestKind.Cpu, Duration = TimeSpan.FromSeconds(seconds) };
        var battery = batteryPercent is { } charge ? new BatteryInfo { ChargePercent = charge, State = BatteryState.Discharging } : null;

        var preflight = StressSafetyPolicy.Evaluate(request, [], new PowerInfo { ThermalState = thermal }, battery, Desktop, Workloads);

        Assert.False(preflight.Allowed);
        Assert.Equal(key, preflight.Reason?.Key);
        AssertTranslated(preflight.Reason!);
    }

    [Fact]
    public void Refusal_FromTheWorkload_IsShownAsGiven()
    {
        var request = new StressTestRequest { Kind = StressTestKind.Gpu, Duration = TimeSpan.FromMinutes(5) };

        var preflight = StressSafetyPolicy.Evaluate(request, [], new PowerInfo(), null, Desktop, Workloads);

        Assert.False(preflight.Allowed);
        Assert.Null(preflight.Reason?.Key);
        Assert.Equal("no OpenGL driver", Localizer.For(Localizer.Portuguese).Text(preflight.Reason!));
    }

    private static void AssertTranslated(Notice notice)
    {
        // English: the translation reproduces the recorded text exactly.
        Assert.Equal(notice.Text, Localizer.For(Localizer.English).Text(notice));

        // Portuguese: a translation of its own (a missing key would fall back to the English template).
        var portuguese = Localizer.For(Localizer.Portuguese).Text(notice);
        Assert.NotEqual(notice.Text, portuguese);
        Assert.DoesNotContain("{", portuguese, StringComparison.Ordinal);
    }
}
