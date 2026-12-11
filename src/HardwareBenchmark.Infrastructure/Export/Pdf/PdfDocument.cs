using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace HardwareBenchmark.Infrastructure.Export.Pdf;

internal enum PdfFont
{
    Regular,
    Bold,
}

internal readonly record struct PdfColor(double R, double G, double B)
{
    public static PdfColor Text { get; } = new(0.11, 0.14, 0.20);
    public static PdfColor Muted { get; } = new(0.40, 0.44, 0.52);
    public static PdfColor Warning { get; } = new(0.71, 0.28, 0.03);
    public static PdfColor Good { get; } = new(0.10, 0.50, 0.27);
    public static PdfColor Accent { get; } = new(0.18, 0.44, 0.87);
    public static PdfColor AccentLight { get; } = new(0.48, 0.65, 0.94);
    public static PdfColor Line { get; } = new(0.85, 0.87, 0.91);
    public static PdfColor HeaderBackground { get; } = new(0.95, 0.96, 0.98);
}

/// <summary>
/// Minimal PDF 1.4 writer: A4 pages, the standard Helvetica fonts (WinAnsi encoding, not embedded), text, filled
/// rectangles and lines, Flate-compressed content streams. Enough for tabular reports with no third-party library.
/// Coordinates are in points from the top-left corner.
/// </summary>
internal sealed class PdfDocument
{
    public const double PageWidth = 595.28;
    public const double PageHeight = 841.89;

    private readonly List<PdfPage> _pages = [];

    public IReadOnlyList<PdfPage> Pages => _pages;

    public PdfPage AddPage()
    {
        var page = new PdfPage();
        _pages.Add(page);
        return page;
    }

    public void Save(Stream output, string title)
    {
        ArgumentNullException.ThrowIfNull(output);
        var offsets = new List<long>();
        var buffer = new MemoryStream();
        void Write(string text) => buffer.Write(Encoding.ASCII.GetBytes(text));
        void BeginObject(int number)
        {
            while (offsets.Count < number)
            {
                offsets.Add(0);
            }

            offsets[number - 1] = buffer.Position;
            Write(string.Create(CultureInfo.InvariantCulture, $"{number} 0 obj\n"));
        }

        Write("%PDF-1.4\n");
        buffer.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
        const int fontRegular = 3, fontBold = 4, info = 5, firstPage = 6;
        BeginObject(1);
        Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        BeginObject(2);
        var kids = string.Join(' ', Enumerable.Range(0, _pages.Count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{firstPage + (2 * i)} 0 R")));
        Write(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Pages /Kids [{kids}] /Count {_pages.Count} >>\nendobj\n"));
        BeginObject(fontRegular);
        Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");
        BeginObject(fontBold);
        Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");
        BeginObject(info);
        var now = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        Write($"<< /Title {TextString(title)} /Producer {TextString("HardwareBenchmark")} /CreationDate (D:{now}Z) >>\nendobj\n");
        for (var i = 0; i < _pages.Count; i++)
        {
            var pageObject = firstPage + (2 * i);
            BeginObject(pageObject);
            Write(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth:0.##} {PageHeight:0.##}] /Resources << /Font << /F1 {fontRegular} 0 R /F2 {fontBold} 0 R >> >> /Contents {pageObject + 1} 0 R >>\nendobj\n"));
            var compressed = Compress(Encoding.ASCII.GetBytes(_pages[i].Content));
            BeginObject(pageObject + 1);
            Write(string.Create(CultureInfo.InvariantCulture, $"<< /Length {compressed.Length} /Filter /FlateDecode >>\nstream\n"));
            buffer.Write(compressed);
            Write("\nendstream\nendobj\n");
        }

        var xref = buffer.Position;
        Write(string.Create(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets)
        {
            Write(string.Create(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n"));
        }

        Write(string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        buffer.Position = 0;
        buffer.CopyTo(output);
    }

    private static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

    /// <summary>PDF text string in UTF-16BE (hex), valid for any Unicode title.</summary>
    private static string TextString(string text)
    {
        var bytes = Encoding.BigEndianUnicode.GetBytes(text);
        return "<FEFF" + Convert.ToHexString(bytes) + ">";
    }
}

internal sealed class PdfPage
{
    private readonly StringBuilder _content = new();

    public string Content => _content.ToString();

    public bool IsEmpty => _content.Length == 0;

    public void Text(double x, double top, string text, PdfFont font, double size, PdfColor color)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var baseline = PdfDocument.PageHeight - top - (size * 0.8);
        _content.Append("BT /").Append(font == PdfFont.Bold ? "F2 " : "F1 ").Append(F(size)).Append(" Tf ")
            .Append(Color(color, fill: true)).Append(" 1 0 0 1 ").Append(F(x)).Append(' ').Append(F(baseline)).Append(" Tm (")
            .Append(PdfFontMetrics.EscapeEncoded(text)).Append(") Tj ET\n");
    }

    public void Rectangle(double x, double top, double width, double height, PdfColor fill)
    {
        _content.Append(Color(fill, fill: true)).Append(' ').Append(F(x)).Append(' ').Append(F(PdfDocument.PageHeight - top - height)).Append(' ')
            .Append(F(width)).Append(' ').Append(F(height)).Append(" re f\n");
    }

    public void Line(double x1, double top1, double x2, double top2, PdfColor stroke, double width = 0.5)
    {
        _content.Append(Color(stroke, fill: false)).Append(' ').Append(F(width)).Append(" w ").Append(F(x1)).Append(' ').Append(F(PdfDocument.PageHeight - top1))
            .Append(" m ").Append(F(x2)).Append(' ').Append(F(PdfDocument.PageHeight - top2)).Append(" l S\n");
    }

    public void Polyline(IReadOnlyList<(double X, double Top)> points, PdfColor stroke, double width = 1)
    {
        if (points.Count < 2)
        {
            return;
        }

        _content.Append(Color(stroke, fill: false)).Append(' ').Append(F(width)).Append(" w 1 j ");
        for (var i = 0; i < points.Count; i++)
        {
            _content.Append(F(points[i].X)).Append(' ').Append(F(PdfDocument.PageHeight - points[i].Top)).Append(i == 0 ? " m " : " l ");
        }

        _content.Append("S\n");
    }

    private static string Color(PdfColor c, bool fill) =>
        string.Create(CultureInfo.InvariantCulture, $"{c.R:0.###} {c.G:0.###} {c.B:0.###} {(fill ? "rg" : "RG")}");

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
