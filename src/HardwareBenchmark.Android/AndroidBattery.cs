using Android.Content;
using Android.OS;
using HardwareBenchmark.Domain.Hardware;

namespace HardwareBenchmark.Android;

/// <summary>
/// Battery state from the sticky <see cref="Intent.ActionBatteryChanged"/> broadcast and <see cref="BatteryManager"/>:
/// public APIs that need no permission. Reading the sticky broadcast does not register a receiver.
/// </summary>
internal readonly record struct AndroidBattery(
    bool Present,
    double? ChargePercent,
    BatteryState State,
    bool ExternalPower,
    double? TemperatureCelsius,
    double? PowerWatts,
    int? CycleCount)
{
    /// <summary>Plausible battery power of a phone or tablet; outside this range the reading is not trusted.</summary>
    private const double MinimumPlausibleWatts = 0.01;
    private const double MaximumPlausibleWatts = 150;

    public static AndroidBattery? Read(Context context)
    {
        using var filter = new IntentFilter(Intent.ActionBatteryChanged);
        using var intent = context.RegisterReceiver(null, filter);
        if (intent is null)
        {
            return null;
        }

        var level = intent.GetIntExtra(BatteryManager.ExtraLevel, -1);
        var scale = intent.GetIntExtra(BatteryManager.ExtraScale, -1);
        var status = intent.GetIntExtra(BatteryManager.ExtraStatus, -1);
        var plugged = intent.GetIntExtra(BatteryManager.ExtraPlugged, -1);
        var tenthsCelsius = intent.GetIntExtra(BatteryManager.ExtraTemperature, int.MinValue);
        var millivolts = intent.GetIntExtra(BatteryManager.ExtraVoltage, -1);
        int? cycles = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            var count = intent.GetIntExtra(BatteryManager.ExtraCycleCount, -1);
            cycles = count > 0 ? count : null;
        }

        double? percent = level >= 0 && scale > 0 ? Math.Clamp(level * 100.0 / scale, 0, 100) : null;
        return new AndroidBattery(
            Present: intent.GetBooleanExtra(BatteryManager.ExtraPresent, true),
            ChargePercent: percent,
            State: status switch
            {
                (int)BatteryStatus.Charging => BatteryState.Charging,
                (int)BatteryStatus.Discharging => BatteryState.Discharging,
                (int)BatteryStatus.Full => BatteryState.Full,
                (int)BatteryStatus.NotCharging => BatteryState.NotCharging,
                _ => BatteryState.Unknown,
            },
            ExternalPower: plugged > 0,
            TemperatureCelsius: tenthsCelsius is > -400 and < 1500 ? tenthsCelsius / 10.0 : null,
            PowerWatts: Power(context, millivolts),
            CycleCount: cycles);
    }

    /// <summary>
    /// Instantaneous battery power from <see cref="BatteryProperty.CurrentNow"/> (microamperes) and the voltage.
    /// Devices disagree on the sign of the current, and a few report milliamperes: the magnitude is used, and a value
    /// outside the plausible range is reported as unavailable instead of being rescaled by guesswork.
    /// </summary>
    private static double? Power(Context context, int millivolts)
    {
        if (millivolts <= 0 || context.GetSystemService(Context.BatteryService) is not BatteryManager manager)
        {
            return null;
        }

        var microamperes = manager.GetLongProperty((int)BatteryProperty.CurrentNow);
        if (microamperes is 0 or long.MinValue)
        {
            return null;
        }

        var watts = Math.Abs(microamperes) / 1e6 * (millivolts / 1e3);
        return watts is >= MinimumPlausibleWatts and <= MaximumPlausibleWatts ? watts : null;
    }
}
