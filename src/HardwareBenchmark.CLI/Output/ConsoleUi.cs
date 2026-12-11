using System.Globalization;
using System.Text;

namespace HardwareBenchmark.Cli.Output;

/// <summary>
/// Console helpers. Results go to stdout; progress, warnings and errors go to stderr so that stdout can be piped.
/// Live progress lines are only redrawn on interactive terminals (no CI variable, stderr not redirected).
/// </summary>
internal static class ConsoleUi
{
    private static readonly Lock Gate = new();
    private static int _statusLength;

    public static bool Interactive { get; } = !Console.IsErrorRedirected && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"));

    public static bool UseColor { get; } = Interactive && !Console.IsOutputRedirected && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

    public static string Unavailable => "unavailable";

    public static void Initialize()
    {
        // The output is English with invariant numbers (see Formats): interpolated text must not mix in the decimal
        // separator of the system's regional format ("7.7 GiB" next to "87,7 Wh"). The UI culture is kept: it picks
        // the default language of HTML and PDF reports.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
        }
    }

    public static void Heading(string text)
    {
        lock (Gate)
        {
            ClearStatus();
            Console.Out.WriteLine();
            Console.Out.WriteLine(UseColor ? $"\u001b[1m{text}\u001b[0m" : text);
        }
    }

    public static void Line(string text = "")
    {
        lock (Gate)
        {
            ClearStatus();
            Console.Out.WriteLine(text);
        }
    }

    public static void KeyValue(string key, string? value, int width = 24)
    {
        Line($"  {(key + " ").PadRight(width, '.')} {value ?? Unavailable}");
    }

    public static void Warning(string text) => Error(text, "warning");

    public static void Error(string text, string prefix = "error")
    {
        lock (Gate)
        {
            ClearStatus();
            var color = prefix == "error" ? "\u001b[31m" : "\u001b[33m";
            Console.Error.WriteLine(UseColor ? $"{color}{prefix}:\u001b[0m {text}" : $"{prefix}: {text}");
        }
    }

    /// <summary>Progress note on stderr (always printed).</summary>
    public static void Note(string text)
    {
        lock (Gate)
        {
            ClearStatus();
            Console.Error.WriteLine(text);
        }
    }

    /// <summary>Transient status line (redrawn in place on terminals, not printed otherwise).</summary>
    public static void Status(string text)
    {
        if (!Interactive)
        {
            return;
        }

        lock (Gate)
        {
            var width = SafeWidth() - 1;
            if (text.Length > width)
            {
                text = text[..Math.Max(0, width - 1)] + "…";
            }

            Console.Error.Write("\r" + text.PadRight(Math.Max(_statusLength, text.Length)));
            _statusLength = text.Length;
        }
    }

    public static void ClearStatus()
    {
        if (_statusLength > 0)
        {
            Console.Error.Write("\r" + new string(' ', _statusLength) + "\r");
            _statusLength = 0;
        }
    }

    public static void Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, ISet<int>? rightAligned = null)
    {
        var data = rows.ToList();
        var widths = headers.Select(h => h.Length).ToArray();
        foreach (var row in data)
        {
            for (var i = 0; i < widths.Length && i < row.Count; i++)
            {
                widths[i] = Math.Max(widths[i], row[i].Length);
            }
        }

        string Format(IReadOnlyList<string> cells) => "  " + string.Join("  ", widths.Select((w, i) =>
        {
            var cell = i < cells.Count ? cells[i] : string.Empty;
            return rightAligned?.Contains(i) == true ? cell.PadLeft(w) : cell.PadRight(w);
        })).TrimEnd();

        Line(Format(headers));
        Line("  " + string.Join("  ", widths.Select(w => new string('-', w))));
        foreach (var row in data)
        {
            Line(Format(row));
        }
    }

    public static bool Confirm(string question)
    {
        if (Console.IsInputRedirected)
        {
            return false;
        }

        Console.Error.Write($"{question} [y/N] ");
        var answer = Console.ReadLine();
        return answer is not null && (answer.Trim().Equals("y", StringComparison.OrdinalIgnoreCase) || answer.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase)
            || answer.Trim().Equals("s", StringComparison.OrdinalIgnoreCase) || answer.Trim().Equals("sim", StringComparison.OrdinalIgnoreCase));
    }

    private static int SafeWidth()
    {
        try
        {
            return Console.WindowWidth > 20 ? Console.WindowWidth : 120;
        }
        catch (IOException)
        {
            return 120;
        }
    }
}
