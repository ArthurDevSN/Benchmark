using System.Text;

namespace HardwareBenchmark.Infrastructure.Export.Pdf;

/// <summary>Widths (1/1000 em) of Helvetica and Helvetica-Bold in WinAnsiEncoding (codes 32–255, Adobe AFM).</summary>
internal static class PdfFontMetrics
{
    private static readonly short[] Regular = Expand(
        "278 278 355 556 556 889 667 191 333 333 389 584 278 333 278 278 556 556 556 556 556 556 556 556 556 556 278 278 584 584 584 556 " +
        "1015 667 667 722 722 667 611 778 722 278 500 667 556 833 722 778 667 778 722 667 611 722 667 944 667 667 611 278 278 278 469 556 " +
        "333 556 556 500 556 556 278 556 556 222 222 500 222 833 556 556 556 556 333 500 278 556 500 722 500 500 500 334 260 334 584 350 " +
        "556 350 222 556 333 1000 556 556 333 1000 667 333 1000 350 611 350 350 222 222 333 333 350 556 1000 333 1000 500 333 944 350 500 667 " +
        "278 333 556 556 556 556 260 556 333 737 370 556 584 333 737 333 400 584 333 333 333 556 537 278 333 333 365 556 834 834 834 611 " +
        "667 667 667 667 667 667 1000 722 667 667 667 667 278 278 278 278 722 722 778 778 778 778 778 584 778 722 722 722 722 667 667 611 " +
        "556 556 556 556 556 556 889 500 556 556 556 556 278 278 278 278 556 556 556 556 556 556 556 584 611 556 556 556 556 500 556 500");

    private static readonly short[] Bold = Expand(
        "278 333 474 556 556 889 722 238 333 333 389 584 278 333 278 278 556 556 556 556 556 556 556 556 556 556 333 333 584 584 584 611 " +
        "975 722 722 722 722 667 611 778 722 278 556 722 611 833 722 778 667 778 722 667 611 722 667 944 667 667 611 333 278 333 584 556 " +
        "333 556 611 556 611 556 333 611 611 278 278 556 278 889 611 611 611 611 389 556 333 611 556 778 556 556 500 389 280 389 584 350 " +
        "556 350 278 556 500 1000 556 556 333 1000 667 333 1000 350 611 350 350 278 278 500 500 350 556 1000 333 1000 556 333 944 350 500 667 " +
        "278 333 556 556 556 556 280 556 333 737 370 556 584 333 737 333 400 584 333 333 333 611 556 278 333 333 365 556 834 834 834 611 " +
        "722 722 722 722 722 722 1000 722 667 667 667 667 278 278 278 278 722 722 778 778 778 778 778 584 778 722 722 722 722 667 667 611 " +
        "556 556 556 556 556 556 889 556 556 556 556 556 278 278 278 278 611 611 611 611 611 611 611 584 611 611 611 611 611 556 611 556");

    // Windows-1252 characters of 0x80–0x9F, at their code positions (null = unused code).
    private static readonly char?[] Cp1252High =
    [
        '€', null, '‚', 'ƒ', '„', '…', '†', '‡', 'ˆ', '‰', 'Š', '‹', 'Œ', null, 'Ž', null,
        null, '‘', '’', '“', '”', '•', '–', '—', '˜', '™', 'š', '›', 'œ', null, 'ž', 'Ÿ',
    ];

    private static readonly Dictionary<char, byte> HighMap = BuildHighMap();

    public static double Width(string text, PdfFont font, double size)
    {
        var table = font == PdfFont.Bold ? Bold : Regular;
        double total = 0;
        foreach (var b in Encode(text))
        {
            total += b >= 32 ? table[b - 32] : 0;
        }

        return total * size / 1000.0;
    }

    /// <summary>Text as WinAnsi bytes; characters outside it become ASCII look-alikes or '?'.</summary>
    public static byte[] Encode(string text)
    {
        var bytes = new List<byte>(text.Length);
        foreach (var ch in text)
        {
            if (ch is >= ' ' and <= '~')
            {
                bytes.Add((byte)ch);
            }
            else if (ch is >= ' ' and <= 'ÿ')
            {
                bytes.Add((byte)ch);
            }
            else if (HighMap.TryGetValue(ch, out var b))
            {
                bytes.Add(b);
            }
            else
            {
                foreach (var c in Fallback(ch))
                {
                    bytes.Add((byte)c);
                }
            }
        }

        return [.. bytes];
    }

    /// <summary>Encoded bytes as a PDF literal string body (escapes and octal for non-ASCII).</summary>
    public static string EscapeEncoded(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var b in Encode(text))
        {
            switch (b)
            {
                case (byte)'(' or (byte)')' or (byte)'\\':
                    sb.Append('\\').Append((char)b);
                    break;
                case < 32 or > 126:
                    sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                    break;
                default:
                    sb.Append((char)b);
                    break;
            }
        }

        return sb.ToString();
    }

    private static string Fallback(char ch) => ch switch
    {
        '≥' => ">=",
        '≤' => "<=",
        '≈' => "~",
        '→' => "->",
        '←' => "<-",
        '−' or '‑' => "-",

        // Includes the narrow no-break space that ICU puts before AM/PM in English times.
        _ when char.IsWhiteSpace(ch) => " ",
        _ => "?",
    };

    private static Dictionary<char, byte> BuildHighMap()
    {
        var map = new Dictionary<char, byte>();
        for (var i = 0; i < Cp1252High.Length; i++)
        {
            if (Cp1252High[i] is { } c)
            {
                map[c] = (byte)(0x80 + i);
            }
        }

        return map;
    }

    private static short[] Expand(string widths)
    {
        var values = widths.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(short.Parse).ToArray();
        if (values.Length != 224)
        {
            throw new InvalidOperationException($"Font width table must have 224 entries, found {values.Length}.");
        }

        return values;
    }
}
