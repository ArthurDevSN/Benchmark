using System.Globalization;

namespace HardwareBenchmark.Platform.Common;

/// <summary>Defensive readers for small pseudo-files (/proc, /sys) and configuration files.</summary>
internal static class TextFile
{
    /// <summary>Trimmed content, or <c>null</c> when the file is missing, unreadable (permissions) or empty.</summary>
    public static string? Read(string path)
    {
        try
        {
            var text = File.ReadAllText(path).Trim().TrimEnd('\0');
            return text.Length == 0 ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public static string[] ReadLines(string path)
    {
        try
        {
            return File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return [];
        }
    }

    public static long? ReadLong(string path) =>
        long.TryParse(Read(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    public static double? ReadDouble(string path) =>
        double.TryParse(Read(path), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>Parses hexadecimal ids such as "0x10de" or "10de".</summary>
    public static int? ParseHex(string? text) =>
        text is not null
        && int.TryParse(text.Trim().Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    /// <summary>Parses KEY=value / KEY="value" files such as /etc/os-release.</summary>
    public static Dictionary<string, string> ReadKeyValues(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in ReadLines(path))
        {
            var index = line.IndexOf('=', StringComparison.Ordinal);
            if (index <= 0 || line.StartsWith('#'))
            {
                continue;
            }

            result[line[..index].Trim()] = line[(index + 1)..].Trim().Trim('"', '\'');
        }

        return result;
    }

    /// <summary>Parses kernel CPU lists such as "0-3,8,10-11".</summary>
    public static List<int> ParseCpuList(string? list)
    {
        var cpus = new List<int>();
        if (string.IsNullOrWhiteSpace(list))
        {
            return cpus;
        }

        foreach (var part in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = part.IndexOf('-', StringComparison.Ordinal);
            if (dash > 0
                && int.TryParse(part[..dash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var first)
                && int.TryParse(part[(dash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var last))
            {
                for (var cpu = first; cpu <= last; cpu++)
                {
                    cpus.Add(cpu);
                }
            }
            else if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var single))
            {
                cpus.Add(single);
            }
        }

        return cpus;
    }

    /// <summary>Parses sizes such as "48K", "2048K", "32M" (sysfs cache sizes).</summary>
    public static long? ParseSize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        text = text.Trim();
        var multiplier = char.ToUpperInvariant(text[^1]) switch
        {
            'K' => 1024L,
            'M' => 1024L * 1024,
            'G' => 1024L * 1024 * 1024,
            _ => 1L,
        };
        var number = multiplier == 1 ? text : text[..^1];
        return long.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value * multiplier : null;
    }
}
