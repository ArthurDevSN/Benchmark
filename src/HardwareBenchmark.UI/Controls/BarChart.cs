using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace HardwareBenchmark.UI.Controls;

/// <param name="Label">Row label (run or device).</param>
/// <param name="Value">Bar length (relative performance, values must be ≥ 0).</param>
/// <param name="ValueText">Number printed at the bar tip.</param>
/// <param name="Slot">Color slot of the entity (the same run keeps the same color everywhere).</param>
/// <param name="Note">Short text after the value ("best"...), in the secondary text color.</param>
public sealed record BarItem(string Label, double Value, string ValueText, int Slot, string? Note = null);

/// <summary>Horizontal bars from a common baseline: thin bars, rounded data end, value at the tip, labels on the left.</summary>
public sealed class BarChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<BarItem>?> ItemsProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<BarItem>?>(nameof(Items));

    /// <summary>Value of a full-width bar (null = the largest value).</summary>
    public static readonly StyledProperty<double?> MaximumProperty = AvaloniaProperty.Register<BarChart, double?>(nameof(Maximum));

    private const double FontSize = 12;
    private const double RowHeight = 26;
    private const double BarThickness = 14;
    private ChartTheme? _theme;

    static BarChart()
    {
        AffectsRender<BarChart>(ItemsProperty, MaximumProperty);
        AffectsMeasure<BarChart>(ItemsProperty);
    }

    public BarChart()
    {
        ActualThemeVariantChanged += (_, _) =>
        {
            _theme = null;
            InvalidateVisual();
        };
    }

    public IReadOnlyList<BarItem>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public double? Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, (Items?.Count ?? 0) * RowHeight);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var items = Items;
        if (items is null || items.Count == 0 || Bounds.Width < 60)
        {
            return;
        }

        var theme = _theme ??= ChartTheme.For(this);
        var labels = items.Select(i => theme.Format(i.Label, FontSize, theme.Text)).ToList();
        var values = items.Select(i => theme.Format(i.ValueText, FontSize, theme.Text, bold: true)).ToList();
        var notes = items.Select(i => i.Note is null ? null : theme.Format(i.Note, FontSize - 1, theme.SecondaryText)).ToList();
        var labelWidth = Math.Min(Math.Ceiling(labels.Max(l => l.Width)) + 10, Bounds.Width * 0.35);
        var tail = values.Select((v, i) => v.Width + (notes[i] is { } n ? n.Width + 6 : 0)).Max() + 10;
        var trackWidth = Math.Max(20, Bounds.Width - labelWidth - tail);
        var maximum = Maximum ?? items.Max(i => i.Value);
        if (!(maximum > 0))
        {
            maximum = 1;
        }

        var axisPen = new Pen(theme.Axis, 1);
        context.DrawLine(axisPen, new Point(labelWidth - 0.5, 0), new Point(labelWidth - 0.5, items.Count * RowHeight));
        for (var i = 0; i < items.Count; i++)
        {
            var top = i * RowHeight;
            var label = labels[i];
            label.MaxTextWidth = labelWidth - 10;
            label.MaxLineCount = 1;
            label.Trimming = TextTrimming.CharacterEllipsis;
            context.DrawText(label, new Point(0, top + ((RowHeight - label.Height) / 2)));

            var length = Math.Max(0, Math.Min(1, items[i].Value / maximum)) * trackWidth;
            var barTop = top + ((RowHeight - BarThickness) / 2);
            if (length > 0.5)
            {
                // Square at the baseline, 4 px rounded data end.
                var radius = Math.Min(4, length / 2);
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    var x0 = labelWidth;
                    var x1 = labelWidth + length;
                    g.BeginFigure(new Point(x0, barTop), true);
                    g.LineTo(new Point(x1 - radius, barTop), true);
                    g.ArcTo(new Point(x1, barTop + radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true);
                    g.LineTo(new Point(x1, barTop + BarThickness - radius), true);
                    g.ArcTo(new Point(x1 - radius, barTop + BarThickness), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true);
                    g.LineTo(new Point(x0, barTop + BarThickness), true);
                    g.EndFigure(true);
                }

                context.DrawGeometry(theme.SeriesBrush(items[i].Slot), null, geometry);
            }

            var value = values[i];
            var vx = labelWidth + length + 6;
            context.DrawText(value, new Point(vx, top + ((RowHeight - value.Height) / 2)));
            if (notes[i] is { } note)
            {
                context.DrawText(note, new Point(vx + value.Width + 6, top + ((RowHeight - note.Height) / 2)));
            }
        }
    }
}
