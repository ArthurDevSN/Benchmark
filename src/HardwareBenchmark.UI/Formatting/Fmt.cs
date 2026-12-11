using System.Globalization;
using HardwareBenchmark.UI.Localization;

namespace HardwareBenchmark.UI.Formatting;

/// <summary>Display formatting in the culture of the user interface. Missing values show as the localized "unavailable".</summary>
public static class Fmt
{
    private static readonly string[] ByteUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    public static string Unavailable => Tr.T("report.unavailable");

    private static CultureInfo Culture => Tr.Instance.Culture;

    public static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? Unavailable : value.Trim();

    public static string Number(double? value, int decimals = 0) =>
        value is { } v && double.IsFinite(v) ? v.ToString($"N{decimals}", Culture) : Unavailable;

    public static string Integer(long? value) => value is { } v ? v.ToString("N0", Culture) : Unavailable;

    /// <summary>Measured values with 3 to 4 significant digits.</summary>
    public static string Measurement(double value) => Tr.Instance.Localizer.Measurement(value);

    public static string Measurement(double? value, string unit) =>
        value is { } v && double.IsFinite(v) ? $"{Measurement(v)} {unit}".TrimEnd() : Unavailable;

    public static string Bytes(long? bytes) => bytes is { } value ? Bytes((double)value) : Unavailable;

    public static string Bytes(long bytes) => Bytes((double)bytes);

    /// <summary>Binary units (1 KiB = 1024 bytes); exact sizes without decimals ("4 KiB", "16 GiB", "1.50 MiB").</summary>
    public static string Bytes(double bytes)
    {
        var unit = 0;
        var value = Math.Abs(bytes);
        while (value >= 1024 && unit < ByteUnits.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var decimals = unit == 0 || value >= 100 || value == Math.Floor(value) ? 0 : value >= 10 ? 1 : 2;
        return (Math.Sign(bytes) * value).ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), Culture) + " " + ByteUnits[unit];
    }

    /// <summary>Sizes measured in KiB (memory and storage sweeps): 4 KiB, 1 MiB, 2 GiB...</summary>
    public static string KibiBytes(double kib) => Bytes(kib * 1024);

    public static string Duration(TimeSpan value) => Tr.Instance.Localizer.Duration(value);

    public static string Duration(TimeSpan? value) => value is { } v ? Duration(v) : Unavailable;

    /// <summary>Sampling intervals: "250 ms", "1 s", "1.5 s".</summary>
    public static string Interval(TimeSpan value) =>
        value.TotalMilliseconds < 1000
            ? Tr.Instance.Localizer.Number(value.TotalMilliseconds, 0) + " ms"
            : Tr.Instance.Localizer.Number(value.TotalSeconds, value.TotalSeconds % 1 == 0 ? 0 : 1) + " s";

    /// <summary>Durations of minutes or more in words ("5 min", "1 h 30 min").</summary>
    public static string Minutes(TimeSpan value) =>
        value.TotalHours >= 1
            ? value.Minutes == 0 ? $"{(int)value.TotalHours} h" : $"{(int)value.TotalHours} h {value.Minutes} min"
            : value.TotalMinutes >= 1 ? $"{(int)Math.Round(value.TotalMinutes)} min" : $"{(int)Math.Round(value.TotalSeconds)} s";

    public static string Percent(double? fraction, int decimals = 0) =>
        fraction is { } f && double.IsFinite(f) ? (f * 100).ToString($"N{decimals}", Culture) + " %" : Unavailable;

    /// <summary>Signed percentage change ("+4.2 %", "−3.0 %").</summary>
    public static string SignedPercent(double percent, int decimals = 1) =>
        (percent > 0 ? "+" : percent < 0 ? "−" : string.Empty) + Math.Abs(percent).ToString($"N{decimals}", Culture) + " %";

    public static string Frequency(double? mhz) => mhz switch
    {
        null => Unavailable,
        >= 1000 => (mhz.Value / 1000).ToString("N2", Culture) + " GHz",
        _ => mhz.Value.ToString("N0", Culture) + " MHz",
    };

    public static string Temperature(double? celsius) => celsius is { } c && double.IsFinite(c) ? c.ToString("N0", Culture) + " °C" : Unavailable;

    public static string Date(DateTimeOffset value) => Tr.Instance.Localizer.Date(value);

    public static string YesNo(bool? value) => value is null ? Unavailable : Tr.T(value.Value ? "common.yes" : "common.no");

    /// <summary>Value of a sensor in its unit (NaN = no reading).</summary>
    public static string Sensor(double value, string unit) => double.IsFinite(value)
        ? unit switch
        {
            "MHz" => Frequency(value),
            "°C" => Temperature(value),
            "%" => value.ToString("N1", Culture) + " %",
            "W" => value.ToString(value >= 100 ? "N0" : "N1", Culture) + " W",
            "RPM" => value.ToString("N0", Culture) + " RPM",
            "B/s" => Bytes(value) + "/s",
            "B" => Bytes(value),
            _ => $"{Measurement(value)} {unit}".TrimEnd(),
        }
        : "—";
}
