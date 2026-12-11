using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace HardwareBenchmark.UI.Controls;

/// <summary>One line of a <see cref="LineChart"/>. <see cref="Slot"/> picks the color, so an entity keeps its color.</summary>
public sealed class ChartSeries(string name, double[] x, double[] y, int slot = 0)
{
    public string Name { get; } = name;

    public double[] X { get; } = x;

    public double[] Y { get; } = y;

    public int Slot { get; } = slot;

    public int Count => Math.Min(X.Length, Y.Length);
}

/// <summary>Horizontal reference (limit, threshold) drawn dashed and labelled with its name and value.</summary>
public sealed record ChartReferenceLine(string Label, double Value);

/// <summary>
/// Line chart drawn directly (no chart library): one Y axis, nice ticks, optional logarithmic X axis, legend for two or
/// more series, a crosshair that snaps to the nearest X with a read-out of every series, and min/max decimation so
/// long series (frame times, hour-long monitoring) stay cheap to draw.
/// </summary>
/// <remarks>
/// Every tick of a linear axis is a plain number written with the decimals of the tick step ("0, 50, 100, 150"), and the
/// unit is the axis title. <see cref="XFormat"/> and <see cref="YFormat"/> write single values (crosshair, reference
/// lines) and the ticks of a logarithmic or time axis, whose notation is the same for every tick.
/// </remarks>
public sealed class LineChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<ChartSeries>?> SeriesProperty =
        AvaloniaProperty.Register<LineChart, IReadOnlyList<ChartSeries>?>(nameof(Series));

    public static readonly StyledProperty<IReadOnlyList<ChartReferenceLine>?> ReferenceLinesProperty =
        AvaloniaProperty.Register<LineChart, IReadOnlyList<ChartReferenceLine>?>(nameof(ReferenceLines));

    public static readonly StyledProperty<string?> XTitleProperty = AvaloniaProperty.Register<LineChart, string?>(nameof(XTitle));

    public static readonly StyledProperty<string?> YTitleProperty = AvaloniaProperty.Register<LineChart, string?>(nameof(YTitle));

    public static readonly StyledProperty<bool> LogXProperty = AvaloniaProperty.Register<LineChart, bool>(nameof(LogX));

    public static readonly StyledProperty<bool> IncludeZeroProperty = AvaloniaProperty.Register<LineChart, bool>(nameof(IncludeZero), true);

    /// <summary>Upper bound the Y axis always shows (100 for percentages).</summary>
    public static readonly StyledProperty<double?> YMaximumProperty = AvaloniaProperty.Register<LineChart, double?>(nameof(YMaximum));

    /// <summary>Shows only the last <c>XWindow</c> units of X (live charts).</summary>
    public static readonly StyledProperty<double?> XWindowProperty = AvaloniaProperty.Register<LineChart, double?>(nameof(XWindow));

    public static readonly StyledProperty<Func<double, string>?> XFormatProperty =
        AvaloniaProperty.Register<LineChart, Func<double, string>?>(nameof(XFormat));

    public static readonly StyledProperty<Func<double, string>?> YFormatProperty =
        AvaloniaProperty.Register<LineChart, Func<double, string>?>(nameof(YFormat));

    /// <summary>X is elapsed time in seconds: ticks fall on round times (10 s, 1 min, 5 min...) written with <see cref="XFormat"/>.</summary>
    public static readonly StyledProperty<bool> XIsTimeProperty = AvaloniaProperty.Register<LineChart, bool>(nameof(XIsTime));

    private const double FontSize = 11;
    private const double LegendFontSize = 12;

    /// <summary>Steps of a time axis, in seconds.</summary>
    private static readonly double[] TimeSteps = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 10_800, 21_600, 43_200, 86_400];

    private ChartTheme? _theme;
    private Point? _pointer;

    static LineChart()
    {
        AffectsRender<LineChart>(SeriesProperty, ReferenceLinesProperty, XTitleProperty, YTitleProperty, LogXProperty, IncludeZeroProperty, YMaximumProperty, XWindowProperty, XFormatProperty, YFormatProperty, XIsTimeProperty);
        FocusableProperty.OverrideDefaultValue<LineChart>(false);
    }

    public LineChart()
    {
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) =>
        {
            _theme = null;
            InvalidateVisual();
        };
    }

    public IReadOnlyList<ChartSeries>? Series
    {
        get => GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public IReadOnlyList<ChartReferenceLine>? ReferenceLines
    {
        get => GetValue(ReferenceLinesProperty);
        set => SetValue(ReferenceLinesProperty, value);
    }

    public string? XTitle
    {
        get => GetValue(XTitleProperty);
        set => SetValue(XTitleProperty, value);
    }

    public string? YTitle
    {
        get => GetValue(YTitleProperty);
        set => SetValue(YTitleProperty, value);
    }

    public bool LogX
    {
        get => GetValue(LogXProperty);
        set => SetValue(LogXProperty, value);
    }

    public bool IncludeZero
    {
        get => GetValue(IncludeZeroProperty);
        set => SetValue(IncludeZeroProperty, value);
    }

    public double? YMaximum
    {
        get => GetValue(YMaximumProperty);
        set => SetValue(YMaximumProperty, value);
    }

    public double? XWindow
    {
        get => GetValue(XWindowProperty);
        set => SetValue(XWindowProperty, value);
    }

    public Func<double, string>? XFormat
    {
        get => GetValue(XFormatProperty);
        set => SetValue(XFormatProperty, value);
    }

    public Func<double, string>? YFormat
    {
        get => GetValue(YFormatProperty);
        set => SetValue(YFormatProperty, value);
    }

    public bool XIsTime
    {
        get => GetValue(XIsTimeProperty);
        set => SetValue(XIsTimeProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, double.IsNaN(Height) ? 220 : Height);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var theme = _theme ??= ChartTheme.For(this);
        var bounds = new Rect(Bounds.Size);
        var series = (Series ?? []).Where(s => s.Count > 0).ToList();
        if (series.Count == 0 || bounds.Width < 80 || bounds.Height < 60)
        {
            return;
        }

        var logX = LogX && series.All(s => s.X.Take(s.Count).All(x => x > 0));
        var xFormat = XFormat ?? (v => Localization.Tr.Instance.Localizer.Measurement(v));
        var yFormat = YFormat ?? (v => Localization.Tr.Instance.Localizer.Measurement(v));

        // X range (with the optional sliding window).
        var xMax = series.Max(s => s.X.Take(s.Count).Max());
        var xMin = series.Min(s => s.X.Take(s.Count).Min());
        if (XWindow is { } window && window > 0)
        {
            xMin = Math.Max(xMin, xMax - window);
            if (xMax - xMin < window)
            {
                xMax = Math.Max(xMax, xMin + window);
            }
        }

        if (xMax <= xMin)
        {
            xMax = xMin + 1;
        }

        // Y range of the visible points.
        double yMin = double.PositiveInfinity, yMax = double.NegativeInfinity;
        foreach (var s in series)
        {
            for (var i = 0; i < s.Count; i++)
            {
                if (s.X[i] >= xMin && s.X[i] <= xMax && double.IsFinite(s.Y[i]))
                {
                    yMin = Math.Min(yMin, s.Y[i]);
                    yMax = Math.Max(yMax, s.Y[i]);
                }
            }
        }

        foreach (var line in ReferenceLines ?? [])
        {
            yMin = Math.Min(yMin, line.Value);
            yMax = Math.Max(yMax, line.Value);
        }

        if (!double.IsFinite(yMin))
        {
            return;
        }

        if (IncludeZero)
        {
            yMin = Math.Min(0, yMin);
            yMax = Math.Max(0, yMax);
        }

        if (YMaximum is { } forced)
        {
            yMax = Math.Max(yMax, forced);
        }

        if (yMax - yMin < 1e-12)
        {
            var pad = Math.Abs(yMax) > 0 ? Math.Abs(yMax) * 0.1 : 1;
            yMin -= IncludeZero && yMin >= 0 ? 0 : pad;
            yMax += pad;
        }

        var yTicks = NiceTicks(yMin, yMax, Math.Clamp((int)(bounds.Height / 48), 3, 7));
        yMin = Math.Min(yMin, yTicks[0]);
        yMax = Math.Max(yMax, yTicks[^1]);

        // Layout: legend (2+ series), Y title, plot, X ticks, X title.
        var top = 4.0;
        if (series.Count > 1)
        {
            top += DrawLegend(context, theme, series, bounds.Width) + 6;
        }

        if (!string.IsNullOrEmpty(YTitle))
        {
            var title = theme.Format(YTitle, FontSize, theme.SecondaryText);
            context.DrawText(title, new Point(0, top));
            top += title.Height + 4;
        }

        var yLabels = yTicks.Select(t => theme.Format(TickLabel(t, yTicks), FontSize, theme.SecondaryText)).ToList();
        var left = Math.Ceiling(yLabels.Max(l => l.Width)) + 8;
        var bottomBand = 18 + (string.IsNullOrEmpty(XTitle) ? 0 : 16);
        var plot = new Rect(left, top + 6, Math.Max(10, bounds.Width - left - 12), Math.Max(10, bounds.Height - top - 6 - bottomBand));

        double MapX(double x) => logX
            ? plot.X + ((Math.Log10(x) - Math.Log10(xMin)) / Math.Max(1e-12, Math.Log10(xMax) - Math.Log10(xMin)) * plot.Width)
            : plot.X + ((x - xMin) / (xMax - xMin) * plot.Width);

        double MapY(double y) => plot.Bottom - ((y - yMin) / (yMax - yMin) * plot.Height);

        // Grid and Y ticks.
        var gridPen = new Pen(theme.Grid, 1);
        for (var i = 0; i < yTicks.Length; i++)
        {
            var y = Math.Round(MapY(yTicks[i])) + 0.5;
            context.DrawLine(gridPen, new Point(plot.X, y), new Point(plot.Right, y));
            context.DrawText(yLabels[i], new Point(left - 6 - yLabels[i].Width, y - (yLabels[i].Height / 2)));
        }

        var axisPen = new Pen(theme.Axis, 1);
        var baseline = Math.Round(MapY(Math.Max(yMin, Math.Min(0, yMax)))) + 0.5;
        context.DrawLine(axisPen, new Point(plot.X, baseline), new Point(plot.Right, baseline));

        // X ticks.
        var xTarget = Math.Clamp((int)(plot.Width / 90), 2, 10);
        var xTime = XIsTime && !logX;
        var xTicks = logX ? LogTicks(xMin, xMax, Math.Max(2, (int)(plot.Width / 70))) : xTime ? TimeTicks(xMin, xMax, xTarget) : NiceTicks(xMin, xMax, xTarget);
        var lastRight = double.NegativeInfinity;
        foreach (var tick in xTicks)
        {
            if (tick < xMin - 1e-9 || tick > xMax + 1e-9)
            {
                continue;
            }

            var x = MapX(tick);
            var label = theme.Format(logX || xTime ? xFormat(tick) : TickLabel(tick, xTicks), FontSize, theme.SecondaryText);
            var lx = Math.Clamp(x - (label.Width / 2), 0, bounds.Width - label.Width);
            if (lx < lastRight + 6)
            {
                continue;
            }

            context.DrawLine(axisPen, new Point(Math.Round(x) + 0.5, plot.Bottom), new Point(Math.Round(x) + 0.5, plot.Bottom + 4));
            context.DrawText(label, new Point(lx, plot.Bottom + 5));
            lastRight = lx + label.Width;
        }

        if (!string.IsNullOrEmpty(XTitle))
        {
            var title = theme.Format(XTitle, FontSize, theme.SecondaryText);
            context.DrawText(title, new Point(plot.X + ((plot.Width - title.Width) / 2), plot.Bottom + 21));
        }

        // Reference lines (under the data).
        var references = ReferenceLines ?? [];
        if (references.Count > 0)
        {
            var dashed = new Pen(theme.SecondaryText, 1.5, new DashStyle([4, 2.7], 0));
            foreach (var line in references)
            {
                var y = MapY(line.Value);
                context.DrawLine(dashed, new Point(plot.X, y), new Point(plot.Right, y));
                var label = theme.Format($"{line.Label} {yFormat(line.Value)}", FontSize, theme.SecondaryText);
                context.DrawText(label, new Point(plot.Right - label.Width, y - label.Height - 2));
            }
        }

        // Data.
        using (context.PushClip(plot.Inflate(2)))
        {
            foreach (var s in series)
            {
                DrawSeries(context, s, theme.SeriesBrush(s.Slot), plot, xMin, xMax, MapX, MapY);
            }
        }

        if (_pointer is { } pointer && plot.Inflate(new Thickness(0, 0, 0, 20)).Contains(pointer))
        {
            DrawCrosshair(context, theme, series, plot, pointer, xMin, xMax, MapX, MapY, xFormat, yFormat);
        }
    }

    private static void DrawSeries(DrawingContext context, ChartSeries s, IBrush brush, Rect plot, double xMin, double xMax, Func<double, double> mapX, Func<double, double> mapY)
    {
        var pen = new Pen(brush, 2, null, PenLineCap.Round, PenLineJoin.Round);
        var visible = new List<Point>(Math.Min(s.Count, 4096));
        var first = 0;
        while (first < s.Count - 1 && s.X[first + 1] < xMin)
        {
            first++;
        }

        // Min/max decimation per pixel column keeps peaks visible.
        var columnX = double.NaN;
        double colMin = 0, colMax = 0, colFirst = 0, colLast = 0;
        var decimate = s.Count > plot.Width * 2;
        for (var i = first; i < s.Count; i++)
        {
            var y = s.Y[i];
            if (!double.IsFinite(y))
            {
                Flush();
                Draw();
                continue;
            }

            if (i > first && s.X[i - 1] > xMax)
            {
                // One point past the right edge is drawn (clipped) so the line reaches the edge.
                break;
            }

            var px = mapX(s.X[i]);
            var py = mapY(y);
            if (!decimate)
            {
                visible.Add(new Point(px, py));
                continue;
            }

            var column = Math.Floor(px);
            if (column != columnX)
            {
                Flush();
                columnX = column;
                colMin = colMax = colFirst = colLast = py;
            }
            else
            {
                colMin = Math.Min(colMin, py);
                colMax = Math.Max(colMax, py);
                colLast = py;
            }
        }

        Flush();
        Draw();

        void Flush()
        {
            if (double.IsNaN(columnX))
            {
                return;
            }

            visible.Add(new Point(columnX, colFirst));
            if (colMin != colMax)
            {
                visible.Add(new Point(columnX, colFirst <= colLast ? colMin : colMax));
                visible.Add(new Point(columnX, colFirst <= colLast ? colMax : colMin));
            }

            visible.Add(new Point(columnX, colLast));
            columnX = double.NaN;
        }

        void Draw()
        {
            if (visible.Count == 1)
            {
                context.DrawEllipse(brush, null, visible[0], 3, 3);
            }
            else if (visible.Count > 1)
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(visible[0], false);
                    for (var i = 1; i < visible.Count; i++)
                    {
                        g.LineTo(visible[i], true);
                    }

                    g.EndFigure(false);
                }

                context.DrawGeometry(null, pen, geometry);
            }

            visible.Clear();
        }
    }

    private static double DrawLegend(DrawingContext context, ChartTheme theme, IReadOnlyList<ChartSeries> series, double width)
    {
        double x = 0, y = 4, rowHeight = 0;
        foreach (var s in series)
        {
            var label = theme.Format(s.Name, LegendFontSize, theme.Text);
            var itemWidth = 18 + label.Width + 14;
            if (x > 0 && x + itemWidth > width)
            {
                x = 0;
                y += rowHeight + 4;
            }

            var mid = y + (label.Height / 2);
            context.DrawLine(new Pen(theme.SeriesBrush(s.Slot), 2.5, null, PenLineCap.Round), new Point(x + 1, mid), new Point(x + 13, mid));
            context.DrawText(label, new Point(x + 18, y));
            x += itemWidth;
            rowHeight = Math.Max(rowHeight, label.Height);
        }

        return y + rowHeight;
    }

    private static void DrawCrosshair(
        DrawingContext context,
        ChartTheme theme,
        IReadOnlyList<ChartSeries> series,
        Rect plot,
        Point pointer,
        double xMin,
        double xMax,
        Func<double, double> mapX,
        Func<double, double> mapY,
        Func<double, string> xFormat,
        Func<double, string> yFormat)
    {
        // Snap to the data X closest to the pointer (first series that has points in range).
        double? snapped = null;
        var best = double.PositiveInfinity;
        foreach (var s in series)
        {
            for (var i = 0; i < s.Count; i++)
            {
                if (s.X[i] < xMin || s.X[i] > xMax)
                {
                    continue;
                }

                var distance = Math.Abs(mapX(s.X[i]) - pointer.X);
                if (distance < best)
                {
                    best = distance;
                    snapped = s.X[i];
                }
            }
        }

        if (snapped is not { } x)
        {
            return;
        }

        var px = Math.Round(mapX(x)) + 0.5;
        context.DrawLine(new Pen(theme.SecondaryText, 1), new Point(px, plot.Top), new Point(px, plot.Bottom));

        var rows = new List<(FormattedText Value, FormattedText Name, IBrush Brush)>();
        foreach (var s in series)
        {
            var index = Nearest(s, x);
            if (index < 0 || !double.IsFinite(s.Y[index]))
            {
                continue;
            }

            var py = mapY(s.Y[index]);
            context.DrawEllipse(theme.Surface, null, new Point(mapX(s.X[index]), py), 6, 6);
            context.DrawEllipse(theme.SeriesBrush(s.Slot), null, new Point(mapX(s.X[index]), py), 4, 4);
            rows.Add((theme.Format(yFormat(s.Y[index]), FontSize + 1, theme.Text, bold: true), theme.Format(s.Name, FontSize, theme.SecondaryText), theme.SeriesBrush(s.Slot)));
        }

        if (rows.Count == 0)
        {
            return;
        }

        var header = theme.Format(xFormat(x), FontSize, theme.SecondaryText);
        var valueWidth = rows.Max(r => r.Value.Width);
        var width = Math.Max(header.Width, 14 + valueWidth + 8 + rows.Max(r => r.Name.Width)) + 16;
        var height = header.Height + 6 + rows.Sum(r => Math.Max(r.Value.Height, r.Name.Height) + 2) + 12;
        var boxX = px + 12 + width > plot.Right ? px - 12 - width : px + 12;
        var box = new Rect(Math.Max(plot.X, boxX), plot.Top + 4, width, height);
        context.DrawRectangle(theme.TooltipBackground, new Pen(theme.TooltipBorder, 1), box, 6, 6, default);
        context.DrawText(header, new Point(box.X + 8, box.Y + 6));
        var y = box.Y + 6 + header.Height + 4;
        foreach (var (value, name, brush) in rows)
        {
            var mid = y + (value.Height / 2);
            context.DrawLine(new Pen(brush, 2.5, null, PenLineCap.Round), new Point(box.X + 8, mid), new Point(box.X + 18, mid));
            context.DrawText(value, new Point(box.X + 22, y));
            context.DrawText(name, new Point(box.X + 22 + valueWidth + 8, y + ((value.Height - name.Height) / 2)));
            y += Math.Max(value.Height, name.Height) + 2;
        }
    }

    private static int Nearest(ChartSeries s, double x)
    {
        var index = -1;
        var best = double.PositiveInfinity;
        for (var i = 0; i < s.Count; i++)
        {
            var d = Math.Abs(s.X[i] - x);
            if (d < best)
            {
                best = d;
                index = i;
            }
        }

        return index;
    }

    /// <summary>A tick of a linear axis: a plain number with as many decimals as the tick step needs, the same for every tick.</summary>
    internal static string TickLabel(double value, double[] ticks) =>
        Localization.Tr.Instance.Localizer.Number(value, TickDecimals(ticks.Length > 1 ? ticks[1] - ticks[0] : Math.Abs(value)));

    /// <summary>Decimals that write a step of 1, 2 or 5 × 10^n exactly: 0 for 50, 1 for 0.5, 2 for 0.05.</summary>
    internal static int TickDecimals(double step) =>
        step > 0 && double.IsFinite(step) ? Math.Clamp((int)-Math.Floor(Math.Log10(step) + 1e-9), 0, 10) : 0;

    /// <summary>Elapsed-time ticks (seconds) at round times: 1, 2, 5, 10, 15, 30 s, 1, 2, 5, 10, 15, 30 min, 1, 2, 3, 6, 12 h, days.</summary>
    internal static double[] TimeTicks(double min, double max, int target)
    {
        var range = max - min;
        if (!(range > 0) || !double.IsFinite(range))
        {
            return [min];
        }

        var rough = range / Math.Max(1, target);
        var step = Array.Find(TimeSteps, s => s >= rough);
        if (step == 0)
        {
            step = Math.Ceiling(rough / 86_400) * 86_400;
        }

        var ticks = new List<double>();
        for (var v = Math.Floor(min / step) * step; v <= max + (step / 2); v += step)
        {
            ticks.Add(v);
        }

        return [.. ticks];
    }

    /// <summary>Ticks at 1, 2 or 5 × 10^n covering [min, max].</summary>
    internal static double[] NiceTicks(double min, double max, int target)
    {
        var range = max - min;
        if (!(range > 0) || !double.IsFinite(range))
        {
            return [min];
        }

        var rough = range / Math.Max(1, target);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var residual = rough / magnitude;
        var step = (residual > 5 ? 10 : residual > 2 ? 5 : residual > 1 ? 2 : 1) * magnitude;
        var start = Math.Floor(min / step) * step;
        var end = Math.Ceiling(max / step) * step;
        var ticks = new List<double>();
        for (var v = start; v <= end + (step / 2); v += step)
        {
            ticks.Add(Math.Abs(v) < step * 1e-9 ? 0 : Math.Round(v, 12));
        }

        return [.. ticks];
    }

    /// <summary>Powers of two (sizes) or of ten (wide ranges) for a logarithmic axis.</summary>
    internal static double[] LogTicks(double min, double max, int target)
    {
        var ticks = new List<double>();
        var octaves = Math.Log2(max / min);
        var step = Math.Max(1, (int)Math.Ceiling(octaves / Math.Max(1, target)));
        for (var e = Math.Ceiling(Math.Log2(min)); e <= Math.Floor(Math.Log2(max)) + 1e-9; e += step)
        {
            ticks.Add(Math.Pow(2, e));
        }

        if (ticks.Count < 2)
        {
            ticks.Clear();
            ticks.Add(min);
            ticks.Add(max);
        }

        return [.. ticks];
    }
}
