using System.Globalization;
using HardwareBenchmark.Application.Abstractions;

namespace HardwareBenchmark.Cli.Output;

internal static class Formats
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Number(double value, int decimals = 0) => value.ToString($"N{decimals}", Invariant);

    /// <summary>
    /// Sensor name with its device when the name does not include it, as the app shows it: with two GPUs, both
    /// report "GPU usage" ("GPU usage — Intel(R) Graphics").
    /// </summary>
    public static string SensorLabel(SensorDescriptor sensor) =>
        sensor.Device is { } device && !sensor.Name.Contains(device, StringComparison.OrdinalIgnoreCase) ? $"{sensor.Name} — {device}" : sensor.Name;

    /// <summary>3–4 significant digits, invariant culture.</summary>
    public static string Measurement(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "-";
        }

        var magnitude = Math.Abs(value);
        var decimals = magnitude >= 1000 ? 0 : magnitude >= 100 ? 1 : magnitude >= 1 ? 2 : 3;
        return value.ToString($"N{decimals}", Invariant);
    }

    public static string Bytes(long? bytes)
    {
        if (bytes is not { } b)
        {
            return ConsoleUi.Unavailable;
        }

        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = b;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(value >= 100 || unit == 0 ? "N0" : "N1", Invariant) + " " + units[unit];
    }

    public static string Duration(TimeSpan value) =>
        value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss", Invariant) : value.ToString(@"m\:ss", Invariant);

    public static string Percent(double fraction) => (fraction * 100).ToString("0", Invariant) + "%";

    /// <summary>Longest duration accepted (a cancellation timer cannot wait more than about 49 days).</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(30);

    /// <summary>"90s", "5m", "1h", "1h30m"; a bare number is minutes. Positive and at most <see cref="MaxDuration"/>.</summary>
    public static bool TryParseDuration(string? text, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        text = text.Trim().ToLowerInvariant();
        double seconds;
        if (double.TryParse(text, NumberStyles.Float, Invariant, out var minutes))
        {
            seconds = minutes * 60;
        }
        else
        {
            seconds = 0;
            var number = string.Empty;
            foreach (var ch in text)
            {
                if (char.IsDigit(ch) || ch == '.')
                {
                    number += ch;
                    continue;
                }

                if (!double.TryParse(number, NumberStyles.Float, Invariant, out var value))
                {
                    return false;
                }

                seconds += ch switch
                {
                    's' => value,
                    'm' => value * 60,
                    'h' => value * 3600,
                    _ => double.NaN,
                };
                number = string.Empty;
            }

            if (number.Length > 0)
            {
                return false;
            }
        }

        // "nan" and "infinity" parse as numbers, and huge values overflow TimeSpan: only finite, positive durations
        // up to the limit are accepted (NaN fails the first comparison).
        if (!(seconds > 0) || seconds > MaxDuration.TotalSeconds)
        {
            return false;
        }

        duration = TimeSpan.FromSeconds(seconds);
        return true;
    }
}
