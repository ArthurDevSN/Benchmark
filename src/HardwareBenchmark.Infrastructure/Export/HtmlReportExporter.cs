using System.Globalization;
using System.Net;
using System.Text;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Infrastructure.Export;

/// <summary>Self-contained HTML report (inline CSS and SVG charts, no scripts, no external resources).</summary>
public sealed class HtmlReportExporter : IReportExporter
{
    private const string Css = """
        :root { color-scheme: light dark; --bg:#f6f7fb; --card:#ffffff; --text:#1d2433; --muted:#667085; --line:#e3e7ef; --accent:#2f6fde; --accent2:#7aa7f0; --warn:#b54708; --good:#1a7f45; }
        @media (prefers-color-scheme: dark) { :root { --bg:#10141c; --card:#171c26; --text:#e6e9f0; --muted:#98a2b3; --line:#2a3242; --accent:#6ea0ff; --accent2:#3b5fa8; --warn:#f79009; --good:#47cd89; } }
        * { box-sizing: border-box; }
        body { margin:0; padding:32px; background:var(--bg); color:var(--text); font:14px/1.45 system-ui,-apple-system,"Segoe UI",Roboto,Ubuntu,sans-serif; }
        header { margin-bottom:24px; }
        h1 { font-size:22px; margin:28px 0 12px; }
        h2 { font-size:17px; margin:24px 0 10px; }
        h3 { font-size:14px; margin:18px 0 8px; color:var(--muted); text-transform:uppercase; letter-spacing:.04em; }
        .subtitle { color:var(--muted); }
        section { background:var(--card); border:1px solid var(--line); border-radius:12px; padding:8px 24px 20px; margin:20px 0; }
        dl { display:grid; grid-template-columns:minmax(160px,max-content) 1fr; gap:6px 18px; margin:0; }
        dt { color:var(--muted); }
        dd { margin:0; word-break:break-word; }
        table { width:100%; border-collapse:collapse; font-variant-numeric:tabular-nums; }
        th, td { padding:6px 8px; border-bottom:1px solid var(--line); text-align:left; vertical-align:top; }
        th { color:var(--muted); font-weight:600; font-size:12px; }
        td.r, th.r { text-align:right; }
        .muted { color:var(--muted); } .warning { color:var(--warn); } .good { color:var(--good); font-weight:600; }
        ul { margin:6px 0 0; padding-left:20px; }
        .chart { margin:10px 0 14px; }
        .chart-title { font-weight:600; margin-bottom:4px; }
        .chart-summary { color:var(--muted); font-size:12px; }
        svg text { fill:var(--text); font-size:12px; }
        svg text.axis { fill:var(--muted); }
        footer { color:var(--muted); font-size:12px; margin-top:24px; }
        """;

    public ReportFormat Format => ReportFormat.Html;
    public string FileExtension => ".html";
    public string MediaType => "text/html";

    public async Task ExportAsync(IReadOnlyList<BenchmarkRun> runs, Stream destination, ReportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var content = ReportBuilder.Build(runs, options);
        var html = Render(content);
        cancellationToken.ThrowIfCancellationRequested();
        await destination.WriteAsync(new UTF8Encoding(false).GetBytes(html), cancellationToken).ConfigureAwait(false);
    }

    internal static string Render(ReportContent content)
    {
        var sb = new StringBuilder(64 * 1024);
        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(E(content.Language)).Append("\">\n<head>\n<meta charset=\"utf-8\">\n")
          .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
          .Append("<meta name=\"generator\" content=\"HardwareBenchmark\">\n")
          .Append("<title>").Append(E(content.Title)).Append("</title>\n<style>").Append(Css).Append("</style>\n</head>\n<body>\n")
          .Append("<header><h1>").Append(E(content.Title)).Append("</h1><div class=\"subtitle\">").Append(E(content.Subtitle)).Append("</div></header>\n<section>\n");
        foreach (var block in content.Blocks)
        {
            switch (block)
            {
                case SectionBreakBlock:
                    sb.Append("</section>\n<section>\n");
                    break;
                case HeadingBlock h:
                    var level = Math.Clamp(h.Level, 1, 3);
                    sb.Append("<h").Append(level).Append('>').Append(E(h.Text)).Append("</h").Append(level).Append(">\n");
                    break;
                case ParagraphBlock p:
                    sb.Append("<p class=\"").Append(StyleClass(p.Style)).Append("\">").Append(E(p.Text)).Append("</p>\n");
                    break;
                case ListBlock list:
                    sb.Append("<ul class=\"").Append(StyleClass(list.Style)).Append("\">");
                    foreach (var item in list.Items)
                    {
                        sb.Append("<li>").Append(E(item)).Append("</li>");
                    }

                    sb.Append("</ul>\n");
                    break;
                case KeyValueBlock kv:
                    sb.Append("<dl>");
                    foreach (var (key, value) in kv.Items)
                    {
                        sb.Append("<dt>").Append(E(key)).Append("</dt><dd>").Append(E(value)).Append("</dd>");
                    }

                    sb.Append("</dl>\n");
                    break;
                case TableBlock table:
                    RenderTable(sb, table);
                    break;
                case BarChartBlock bars:
                    RenderBars(sb, bars);
                    break;
                case LineChartBlock line:
                    RenderLine(sb, line, Localizer.For(content.Language).Culture);
                    break;
            }
        }

        sb.Append("</section>\n<footer>").Append(E(content.Subtitle)).Append("</footer>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static void RenderTable(StringBuilder sb, TableBlock table)
    {
        sb.Append("<table><thead><tr>");
        foreach (var column in table.Columns)
        {
            sb.Append(column.Align == Align.Right ? "<th class=\"r\">" : "<th>").Append(E(column.Header)).Append("</th>");
        }

        sb.Append("</tr></thead><tbody>");
        foreach (var row in table.Rows)
        {
            sb.Append("<tr>");
            for (var i = 0; i < table.Columns.Count; i++)
            {
                var cell = i < row.Count ? row[i] : new TableCell(string.Empty);
                var classes = (table.Columns[i].Align == Align.Right ? "r " : string.Empty) + StyleClass(cell.Style);
                sb.Append("<td class=\"").Append(classes.Trim()).Append("\">").Append(E(cell.Text)).Append("</td>");
            }

            sb.Append("</tr>");
        }

        sb.Append("</tbody></table>\n");
    }

    private static void RenderBars(StringBuilder sb, BarChartBlock chart)
    {
        if (chart.Items.Count == 0)
        {
            return;
        }

        const int labelWidth = 230, barWidth = 420, rowHeight = 26, valueWidth = 90;
        var max = Math.Max(chart.Items.Max(i => i.Value), 1e-9);
        var height = (chart.Items.Count * rowHeight) + 6;
        sb.Append("<div class=\"chart\"><svg role=\"img\" aria-label=\"").Append(E(chart.Title)).Append("\" width=\"100%\" viewBox=\"0 0 ")
          .Append(labelWidth + barWidth + valueWidth).Append(' ').Append(height).Append("\" preserveAspectRatio=\"xMinYMin meet\">");
        for (var i = 0; i < chart.Items.Count; i++)
        {
            var item = chart.Items[i];
            var y = (i * rowHeight) + 4;
            var width = Math.Max(1, item.Value / max * barWidth);
            sb.Append("<text x=\"0\" y=\"").Append(y + 15).Append("\">").Append(E(item.Label)).Append("</text>")
              .Append("<rect x=\"").Append(labelWidth).Append("\" y=\"").Append(y + 2).Append("\" width=\"").Append(N(width)).Append("\" height=\"18\" rx=\"4\" fill=\"")
              .Append(item.Highlight ? "var(--accent)" : "var(--accent2)").Append("\"/>")
              .Append("<text x=\"").Append(N(labelWidth + width + 8)).Append("\" y=\"").Append(y + 15).Append("\">").Append(E(item.Display)).Append("</text>");
        }

        sb.Append("</svg></div>\n");
    }

    private static void RenderLine(StringBuilder sb, LineChartBlock chart, CultureInfo culture)
    {
        const double width = 740, height = 150, left = 56, bottom = 22, top = 8;
        var points = chart.Points;
        var log = UseLogX(chart);
        double X(double value) => log ? Math.Log10(value) : value;

        // The value axis starts at zero (unless values are negative) so that small variations are not magnified.
        double xMin = points.Min(p => p.X), xMax = points.Max(p => p.X), yMin = Math.Min(0, points.Min(p => p.Y)), yMax = points.Max(p => p.Y);
        if (yMax - yMin < 1e-9)
        {
            yMax = yMin + 1;
        }

        string Short(double value) => Math.Abs(value) >= 1000 ? value.ToString("N0", culture) : value.ToString("0.##", culture);
        var xRange = Math.Max(1e-9, X(xMax) - X(xMin));
        var plotW = width - left - 8;
        var plotH = height - bottom - top;
        var path = new StringBuilder();
        foreach (var p in Downsample(points, 600))
        {
            var x = left + ((X(p.X) - X(xMin)) / xRange * plotW);
            var y = top + plotH - ((p.Y - yMin) / (yMax - yMin) * plotH);
            path.Append(path.Length == 0 ? "M" : " L").Append(N(x)).Append(' ').Append(N(y));
        }

        sb.Append("<div class=\"chart\"><div class=\"chart-title\">").Append(E(chart.Title)).Append(" (").Append(E(chart.Unit)).Append(")</div>")
          .Append("<svg role=\"img\" aria-label=\"").Append(E(chart.Title)).Append("\" width=\"100%\" viewBox=\"0 0 ").Append(N(width)).Append(' ').Append(N(height)).Append("\">")
          .Append("<line x1=\"").Append(N(left)).Append("\" y1=\"").Append(N(top + plotH)).Append("\" x2=\"").Append(N(width - 8)).Append("\" y2=\"").Append(N(top + plotH)).Append("\" stroke=\"var(--line)\"/>")
          .Append("<line x1=\"").Append(N(left)).Append("\" y1=\"").Append(N(top)).Append("\" x2=\"").Append(N(left)).Append("\" y2=\"").Append(N(top + plotH)).Append("\" stroke=\"var(--line)\"/>")
          .Append("<text x=\"").Append(N(left - 6)).Append("\" y=\"").Append(N(top + 10)).Append("\" text-anchor=\"end\">").Append(E(Short(yMax))).Append("</text>")
          .Append("<text x=\"").Append(N(left - 6)).Append("\" y=\"").Append(N(top + plotH)).Append("\" text-anchor=\"end\">").Append(E(Short(yMin))).Append("</text>")
          .Append("<text x=\"").Append(N(left)).Append("\" y=\"").Append(N(height - 4)).Append("\">").Append(E(Short(xMin))).Append("</text>")
          .Append("<text class=\"axis\" x=\"").Append(N(left + (plotW / 2))).Append("\" y=\"").Append(N(height - 4)).Append("\" text-anchor=\"middle\">").Append(E(chart.XAxis)).Append("</text>")
          .Append("<text x=\"").Append(N(width - 8)).Append("\" y=\"").Append(N(height - 4)).Append("\" text-anchor=\"end\">").Append(E(Short(xMax))).Append("</text>")
          .Append("<path d=\"").Append(path).Append("\" fill=\"none\" stroke=\"var(--accent)\" stroke-width=\"1.6\" stroke-linejoin=\"round\"/>")
          .Append("</svg>");
        if (!string.IsNullOrEmpty(chart.Summary))
        {
            sb.Append("<div class=\"chart-summary\">").Append(E(chart.Summary)).Append("</div>");
        }

        sb.Append("</div>\n");
    }

    /// <summary>A logarithmic X axis needs positive values; otherwise the chart falls back to a linear axis.</summary>
    internal static bool UseLogX(LineChartBlock chart) => chart.LogX && chart.Points.All(p => p.X > 0);

    /// <summary>Keeps at most <paramref name="max"/> points (min/max per bucket, so spikes stay visible).</summary>
    internal static IEnumerable<DataPoint> Downsample(IReadOnlyList<DataPoint> points, int max)
    {
        if (points.Count <= max)
        {
            return points;
        }

        var result = new List<DataPoint>(max);
        var bucket = (double)points.Count / (max / 2);
        for (var start = 0.0; start < points.Count; start += bucket)
        {
            var from = (int)start;
            var to = Math.Min(points.Count, (int)(start + bucket));
            if (to <= from)
            {
                continue;
            }

            var lo = points[from];
            var hi = points[from];
            for (var i = from; i < to; i++)
            {
                if (points[i].Y < lo.Y)
                {
                    lo = points[i];
                }

                if (points[i].Y > hi.Y)
                {
                    hi = points[i];
                }
            }

            result.Add(lo.X <= hi.X ? lo : hi);
            result.Add(lo.X <= hi.X ? hi : lo);
        }

        return result;
    }

    private static string StyleClass(TextStyle style) => style switch
    {
        TextStyle.Muted => "muted",
        TextStyle.Warning => "warning",
        TextStyle.Good => "good",
        _ => string.Empty,
    };


    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
}
