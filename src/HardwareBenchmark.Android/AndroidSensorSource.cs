using Android.Content;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Platform.Linux;

namespace HardwareBenchmark.Android;

/// <summary>
/// Real-time sensors on Android: the sysfs sensors the app sandbox can read (CPU frequencies, thermal zones; Android 8+
/// hides /proc/stat, so CPU usage is unavailable) plus the battery charge, temperature and power from the battery
/// broadcast. Battery sensors found in sysfs are replaced by the broadcast ones, so each appears once. Not thread-safe
/// (one sampling thread), like every sensor source.
/// </summary>
internal sealed class AndroidSensorSource : ISensorSource
{
    private readonly Context _context;
    private readonly LinuxSensorSource _linux = new();
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<string> _diagnostics = [];

    /// <summary>Position in the Linux source of each Linux sensor kept, in output order.</summary>
    private readonly int[] _linuxIndex;

    private readonly double[] _linuxValues;
    private readonly bool[] _linuxEnabled;
    private readonly int _charge = -1;
    private readonly int _temperature = -1;
    private readonly int _power = -1;
    private bool _disposed;

    public AndroidSensorSource(Context context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        var kept = new List<int>();
        for (var i = 0; i < _linux.Sensors.Count; i++)
        {
            if (_linux.Sensors[i].Kind is not (SensorKind.BatteryCharge or SensorKind.BatteryPower))
            {
                kept.Add(i);
                _sensors.Add(_linux.Sensors[i]);
            }
        }

        _linuxIndex = [.. kept];
        _linuxValues = new double[_linux.Sensors.Count];
        _linuxEnabled = new bool[_linux.Sensors.Count];
        _diagnostics.AddRange(_linux.Diagnostics);

        if (AndroidBattery.Read(context) is { Present: true } battery)
        {
            const string source = "Android battery broadcast";
            if (battery.ChargePercent is not null)
            {
                _charge = Add(new SensorDescriptor("battery.charge", "Battery charge", SensorKind.BatteryCharge, "%", source) { Device = "Battery" });
            }

            if (battery.TemperatureCelsius is not null)
            {
                _temperature = Add(new SensorDescriptor("battery.temperature", "Battery temperature", SensorKind.Temperature, "°C", source) { Device = "Battery" });
            }

            if (battery.PowerWatts is not null)
            {
                _power = Add(new SensorDescriptor("battery.power", "Battery power", SensorKind.BatteryPower, "W", "BatteryManager") { Device = "Battery" });
            }
            else
            {
                _diagnostics.Add("Battery power: this device does not report a plausible battery current.");
            }
        }

        if (!_sensors.Any(s => s.Kind == SensorKind.CpuTemperature))
        {
            _diagnostics.Add("CPU temperature: no CPU thermal zone is readable by apps on this device; the stress tests use Android's thermal status instead (Android 10 and later).");
        }
    }

    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    public IReadOnlyList<string> Diagnostics => _diagnostics;

    public void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (values.Length < _sensors.Count)
        {
            throw new ArgumentException("The span must hold one value per sensor.", nameof(values));
        }

        var all = enabled.IsEmpty;
        if (!all && enabled.Length < _sensors.Count)
        {
            throw new ArgumentException("The mask must hold one flag per sensor.", nameof(enabled));
        }

        // Only the Linux sensors that are kept and enabled are read.
        Array.Clear(_linuxEnabled);
        for (var i = 0; i < _linuxIndex.Length; i++)
        {
            _linuxEnabled[_linuxIndex[i]] = all || enabled[i];
        }

        _linux.Sample(_linuxValues, _linuxEnabled);
        for (var i = 0; i < _linuxIndex.Length; i++)
        {
            values[i] = _linuxValues[_linuxIndex[i]];
        }

        var wantBattery = Wanted(_charge, all, enabled) || Wanted(_temperature, all, enabled) || Wanted(_power, all, enabled);
        var battery = wantBattery ? AndroidBattery.Read(_context) : null;
        Write(values, _charge, battery?.ChargePercent);
        Write(values, _temperature, battery?.TemperatureCelsius);
        Write(values, _power, battery?.PowerWatts);

        static bool Wanted(int index, bool all, ReadOnlySpan<bool> enabled) => index >= 0 && (all || enabled[index]);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _linux.Dispose();
        }
    }

    private static void Write(Span<double> values, int index, double? value)
    {
        if (index >= 0)
        {
            values[index] = value ?? double.NaN;
        }
    }

    private int Add(SensorDescriptor sensor)
    {
        _sensors.Add(sensor);
        return _sensors.Count - 1;
    }
}
