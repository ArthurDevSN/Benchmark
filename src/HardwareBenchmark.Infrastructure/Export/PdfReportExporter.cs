using System.Globalization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Infrastructure.Export.Pdf;

namespace HardwareBenchmark.Infrastructure.Export;

/// <summary>A4 PDF report rendered with the built-in PDF writer (standard fonts, vector charts).</summary>
public sealed class PdfReportExporter : IReportExporter
{
    public ReportFormat Format => ReportFormat.Pdf;
    public string FileExtension => ".pdf";
    public string MediaType => "application/pdf";

    public Task ExportAsync(IReadOnlyList<BenchmarkRun> runs, Stream destination, ReportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var content = ReportBuilder.Build(runs, options);
        cancellationToken.ThrowIfCancellationRequested();
        var document = new PdfLayout(content).Render();
        document.Save(destination, content.Title);
        return Task.CompletedTask;
    }

    private sealed class PdfLayout(ReportContent content)
    {
        private const double Left = 42, Right = 42, Top = 46, Bottom = 50;
        private const double BodySize = 8.6, TableSize = 7.6, KeySize = 8.2;
        private static readonly double Width = PdfDocument.PageWidth - Left - Right;

        private readonly PdfDocument _document = new();
        private readonly Localizer _l = Localizer.For(content.Language);
        private PdfPage _page = null!;
        private double _y;

        public PdfDocument Render()
        {
            NewPage();
            Text(content.Title, PdfFont.Bold, 17, PdfColor.Text);
            _y += 4;
            Text(content.Subtitle, PdfFont.Regular, BodySize, PdfColor.Muted);
            _y += 8;
            foreach (var block in content.Blocks)
            {
                switch (block)
                {
                    case SectionBreakBlock:
                        if (_y > Top + 60)
                        {
                            NewPage();
                        }

                        break;
                    case HeadingBlock h:
                        Heading(h);
                        break;
                    case ParagraphBlock p:
                        _y += 2;
                        Wrapped(p.Text, Left, Width, PdfFont.Regular, BodySize, Color(p.Style));
                        _y += 4;
                        break;
                    case ListBlock list:
                        foreach (var item in list.Items)
                        {
                            EnsureSpace(BodySize * 1.4);
                            _page.Text(Left + 2, _y, "•", PdfFont.Regular, BodySize, Color(list.Style));
                            Wrapped(item, Left + 12, Width - 12, PdfFont.Regular, BodySize, Color(list.Style));
                        }

                        _y += 4;
                        break;
                    case KeyValueBlock kv:
                        KeyValues(kv);
                        break;
                    case TableBlock table:
                        Table(table);
                        break;
                    case BarChartBlock bars:
                        Bars(bars);
                        break;
                    case LineChartBlock line:
                        LineChart(line);
                        break;
                }
            }

            Footers();
            return _document;
        }

        private void NewPage()
        {
            _page = _document.AddPage();
            _y = Top;
        }

        private void EnsureSpace(double height)
        {
            if (_y + height > PdfDocument.PageHeight - Bottom)
            {
                NewPage();
            }
        }

        private void Text(string text, PdfFont font, double size, PdfColor color)
        {
            Wrapped(text, Left, Width, font, size, color);
        }

        private void Wrapped(string text, double x, double width, PdfFont font, double size, PdfColor color)
        {
            foreach (var line in Wrap(text, font, size, width))
            {
                EnsureSpace(size * 1.35);
                _page.Text(x, _y, line, font, size, color);
                _y += size * 1.35;
            }
        }

        private void Heading(HeadingBlock heading)
        {
            var (size, before, color) = heading.Level switch
            {
                1 => (14.0, 12.0, PdfColor.Text),
                2 => (11.5, 10.0, PdfColor.Text),
                _ => (8.6, 7.0, PdfColor.Muted),
            };
            _y += before;

            // Keep headings with at least a few lines of what follows.
            EnsureSpace((size * 1.4) + 40);
            var text = heading.Level >= 3 ? heading.Text.ToUpper(_l.Culture) : heading.Text;
            Wrapped(text, Left, Width, PdfFont.Bold, size, color);
            if (heading.Level == 1)
            {
                _page.Line(Left, _y + 1, Left + Width, _y + 1, PdfColor.Accent, 1.2);
                _y += 6;
            }
            else
            {
                _y += 2;
            }
        }

        private void KeyValues(KeyValueBlock block)
        {
            const double keyWidth = 150;
            foreach (var (key, value) in block.Items)
            {
                var lines = Wrap(value, PdfFont.Regular, KeySize, Width - keyWidth);
                EnsureSpace(KeySize * 1.4);
                _page.Text(Left, _y, Truncate(key, PdfFont.Bold, KeySize, keyWidth - 8), PdfFont.Bold, KeySize, PdfColor.Muted);
                foreach (var line in lines)
                {
                    EnsureSpace(KeySize * 1.4);
                    _page.Text(Left + keyWidth, _y, line, PdfFont.Regular, KeySize, PdfColor.Text);
                    _y += KeySize * 1.4;
                }
            }

            _y += 4;
        }

        private void Table(TableBlock table)
        {
            var totalWeight = table.Columns.Sum(c => c.Weight);
            var widths = table.Columns.Select(c => c.Weight / totalWeight * Width).ToArray();
            const double rowHeight = TableSize * 1.75, padding = 3;
            void Header()
            {
                EnsureSpace(rowHeight * 2);
                _page.Rectangle(Left, _y, Width, rowHeight, PdfColor.HeaderBackground);
                var x = Left;
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    Cell(table.Columns[i].Header, x, widths[i], table.Columns[i].Align, PdfFont.Bold, PdfColor.Muted);
                    x += widths[i];
                }

                _y += rowHeight;
            }

            void Cell(string text, double x, double width, Align align, PdfFont font, PdfColor color)
            {
                var fitted = Truncate(text, font, TableSize, width - (2 * padding));
                var textX = align == Align.Right ? x + width - padding - PdfFontMetrics.Width(fitted, font, TableSize) : x + padding;
                _page.Text(textX, _y + ((rowHeight - TableSize) / 2), fitted, font, TableSize, color);
            }

            Header();
            foreach (var row in table.Rows)
            {
                if (_y + rowHeight > PdfDocument.PageHeight - Bottom)
                {
                    NewPage();
                    Header();
                }

                var x = Left;
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var cell = i < row.Count ? row[i] : new TableCell(string.Empty);
                    Cell(cell.Text, x, widths[i], table.Columns[i].Align, cell.Style == TextStyle.Good ? PdfFont.Bold : PdfFont.Regular, Color(cell.Style));
                    x += widths[i];
                }

                _y += rowHeight;
                _page.Line(Left, _y, Left + Width, _y, PdfColor.Line, 0.4);
            }

            _y += 6;
        }

        private void Bars(BarChartBlock chart)
        {
            if (chart.Items.Count == 0)
            {
                return;
            }

            const double labelWidth = 170, valueWidth = 60, rowHeight = 15;
            var barArea = Width - labelWidth - valueWidth;
            var max = Math.Max(chart.Items.Max(i => i.Value), 1e-9);
            foreach (var item in chart.Items)
            {
                EnsureSpace(rowHeight);
                _page.Text(Left, _y + 3, Truncate(item.Label, PdfFont.Regular, BodySize, labelWidth - 6), item.Highlight ? PdfFont.Bold : PdfFont.Regular, BodySize, PdfColor.Text);
                var barWidth = Math.Max(1, item.Value / max * barArea);
                _page.Rectangle(Left + labelWidth, _y + 2, barWidth, rowHeight - 5, item.Highlight ? PdfColor.Accent : PdfColor.AccentLight);
                _page.Text(Left + labelWidth + barWidth + 5, _y + 3, item.Display, PdfFont.Bold, BodySize, PdfColor.Text);
                _y += rowHeight;
            }

            _y += 6;
        }

        private void LineChart(LineChartBlock chart)
        {
            const double height = 92, axisLeft = 46;
            EnsureSpace(height + 40);
            _page.Text(Left, _y, $"{chart.Title} ({chart.Unit})", PdfFont.Bold, BodySize, PdfColor.Text);
            _y += BodySize * 1.6;
            var points = HtmlReportExporter.Downsample(chart.Points, 400).ToList();
            var log = HtmlReportExporter.UseLogX(chart);
            double X(double value) => log ? Math.Log10(value) : value;

            // The value axis starts at zero (unless values are negative) so that small variations are not magnified.
            double xMin = points.Min(p => p.X), xMax = points.Max(p => p.X), yMin = Math.Min(0, points.Min(p => p.Y)), yMax = points.Max(p => p.Y);
            if (yMax - yMin < 1e-9)
            {
                yMax = yMin + 1;
            }

            var plotLeft = Left + axisLeft;
            var plotWidth = Width - axisLeft;
            var top = _y;
            _page.Line(plotLeft, top, plotLeft, top + height, PdfColor.Line, 0.6);
            _page.Line(plotLeft, top + height, plotLeft + plotWidth, top + height, PdfColor.Line, 0.6);
            _page.Text(Left, top, Short(yMax), PdfFont.Regular, 7, PdfColor.Muted);
            _page.Text(Left, top + height - 7, Short(yMin), PdfFont.Regular, 7, PdfColor.Muted);
            var xRange = Math.Max(1e-9, X(xMax) - X(xMin));
            var polyline = points.Select(p => (plotLeft + ((X(p.X) - X(xMin)) / xRange * plotWidth), top + height - ((p.Y - yMin) / (yMax - yMin) * height))).ToList();
            _page.Polyline(polyline, PdfColor.Accent, 0.9);
            _y = top + height + 3;
            _page.Text(plotLeft, _y, Short(xMin), PdfFont.Regular, 7, PdfColor.Muted);
            var axis = Truncate(chart.XAxis, PdfFont.Regular, 7, plotWidth * 0.6);
            _page.Text(plotLeft + ((plotWidth - PdfFontMetrics.Width(axis, PdfFont.Regular, 7)) / 2), _y, axis, PdfFont.Regular, 7, PdfColor.Muted);
            var endLabel = Short(xMax);
            _page.Text(plotLeft + plotWidth - PdfFontMetrics.Width(endLabel, PdfFont.Regular, 7), _y, endLabel, PdfFont.Regular, 7, PdfColor.Muted);
            _y += 10;
            if (!string.IsNullOrEmpty(chart.Summary))
            {
                Wrapped(chart.Summary, Left, Width, PdfFont.Regular, 7.5, PdfColor.Muted);
            }

            _y += 6;
        }

        private void Footers()
        {
            var pages = _document.Pages;
            for (var i = 0; i < pages.Count; i++)
            {
                var y = PdfDocument.PageHeight - Bottom + 18;
                pages[i].Line(Left, y - 4, Left + Width, y - 4, PdfColor.Line, 0.4);
                pages[i].Text(Left, y, Truncate(content.Title, PdfFont.Regular, 7, Width * 0.6), PdfFont.Regular, 7, PdfColor.Muted);
                var label = _l.Format("report.page", i + 1, pages.Count);
                pages[i].Text(Left + Width - PdfFontMetrics.Width(label, PdfFont.Regular, 7), y, label, PdfFont.Regular, 7, PdfColor.Muted);
            }
        }

        private string Short(double value) => Math.Abs(value) >= 1000 ? value.ToString("N0", _l.Culture) : value.ToString("0.##", _l.Culture);

        private static PdfColor Color(TextStyle style) => style switch
        {
            TextStyle.Muted => PdfColor.Muted,
            TextStyle.Warning => PdfColor.Warning,
            TextStyle.Good => PdfColor.Good,
            _ => PdfColor.Text,
        };

        private static List<string> Wrap(string text, PdfFont font, double size, double width)
        {
            var lines = new List<string>();
            foreach (var paragraph in (text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
            {
                var current = string.Empty;
                foreach (var word in paragraph.Split(' '))
                {
                    var candidate = current.Length == 0 ? word : current + " " + word;
                    if (PdfFontMetrics.Width(candidate, font, size) <= width)
                    {
                        current = candidate;
                        continue;
                    }

                    if (current.Length > 0)
                    {
                        lines.Add(current);
                    }

                    // Words longer than a line (hashes, paths) are broken by characters.
                    current = word;
                    while (PdfFontMetrics.Width(current, font, size) > width && current.Length > 1)
                    {
                        var cut = current.Length - 1;
                        while (cut > 1 && PdfFontMetrics.Width(current[..cut], font, size) > width)
                        {
                            cut--;
                        }

                        lines.Add(current[..cut]);
                        current = current[cut..];
                    }
                }

                lines.Add(current);
            }

            return lines;
        }

        private static string Truncate(string text, PdfFont font, double size, double width)
        {
            if (PdfFontMetrics.Width(text, font, size) <= width)
            {
                return text;
            }

            var end = text.Length;
            while (end > 0 && PdfFontMetrics.Width(string.Concat(text.AsSpan(0, end), "…"), font, size) > width)
            {
                end--;
            }

            return string.Concat(text.AsSpan(0, end), "…");
        }
    }

    internal static string Invariant(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
