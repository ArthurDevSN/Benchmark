using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Infrastructure.Export;

/// <summary>Format-neutral report layout shared by the HTML and PDF renderers.</summary>
internal sealed record ReportContent(string Title, string Subtitle, IReadOnlyList<ReportBlock> Blocks, string Language);

internal abstract record ReportBlock;

internal sealed record HeadingBlock(int Level, string Text) : ReportBlock;

internal enum TextStyle
{
    Normal,
    Muted,
    Warning,
    Good,
}

internal sealed record ParagraphBlock(string Text, TextStyle Style = TextStyle.Normal) : ReportBlock;

internal sealed record ListBlock(IReadOnlyList<string> Items, TextStyle Style = TextStyle.Normal) : ReportBlock;

internal sealed record KeyValueBlock(IReadOnlyList<KeyValuePair<string, string>> Items) : ReportBlock;

internal enum Align
{
    Left,
    Right,
}

internal sealed record TableColumn(string Header, Align Align = Align.Left, double Weight = 1);

internal sealed record TableCell(string Text, TextStyle Style = TextStyle.Normal);

internal sealed record TableBlock(IReadOnlyList<TableColumn> Columns, IReadOnlyList<IReadOnlyList<TableCell>> Rows) : ReportBlock;

internal sealed record BarItem(string Label, double Value, string Display, bool Highlight = false);

internal sealed record BarChartBlock(string Title, IReadOnlyList<BarItem> Items) : ReportBlock;

/// <summary>
/// Line chart of <paramref name="Points"/> (Y in <paramref name="Unit"/>). <paramref name="XAxis"/> names the horizontal
/// axis with its unit; <see cref="LogX"/> plots it on a logarithmic scale (sweeps from KiB to GiB). An empty
/// <paramref name="Summary"/> is not shown.
/// </summary>
internal sealed record LineChartBlock(string Title, string Unit, IReadOnlyList<DataPoint> Points, string Summary, string XAxis) : ReportBlock
{
    public bool LogX { get; init; }
}

/// <summary>Starts a new page in paged formats; a separator elsewhere.</summary>
internal sealed record SectionBreakBlock : ReportBlock;
