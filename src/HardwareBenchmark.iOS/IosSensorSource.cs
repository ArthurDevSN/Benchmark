using HardwareBenchmark.Application.Abstractions;

namespace HardwareBenchmark.iOS;

/// <summary>
/// Real-time sensors on iOS: only the battery level is available to apps. Temperatures, clocks, power and per-core
/// load need private interfaces, which the app does not use; the stress tests rely on the system thermal state.
/// </summary>
internal sealed class IosSensorSource : ISensorSource
{
    private readonly IosBatteryMonitor _battery;
    private readonly SensorDescriptor[] _sensors;

    public IosSensorSource(IosBatteryMonitor battery)
    {
        _battery = battery ?? throw new ArgumentNullException(nameof(battery));
        _sensors = battery.ChargePercent is null
            ? []
            : [new SensorDescriptor("battery.charge", "Battery charge", SensorKind.BatteryCharge, "%", "UIDevice") { Device = "Battery" }];
    }

    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    public IReadOnlyList<string> Diagnostics { get; } =
    [
        "iOS gives apps no temperature, clock frequency, power or per-core load readings without private interfaces: only the battery level is monitored, and the stress tests rely on the system thermal state.",
    ];

    public void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default)
    {
        if (_sensors.Length == 0)
        {
            return;
        }

        if (values.Length < _sensors.Length)
        {
            throw new ArgumentException("The span must hold one value per sensor.", nameof(values));
        }

        values[0] = enabled.IsEmpty || enabled[0] ? _battery.ChargePercent ?? double.NaN : double.NaN;
    }

    public void Dispose()
    {
    }
}
