using Avalonia;
using Avalonia.Controls;

namespace HardwareBenchmark.UI.Controls;

/// <summary>
/// Lays its children out in as many equal columns as fit (at least <see cref="MinColumnWidth"/> each, at most
/// <see cref="MaxColumns"/>): one column on phones, two or three on desktops. With <see cref="IsMasonry"/> each child
/// goes to the shortest column (cards of different heights without gaps); otherwise children fill rows in order.
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(MinColumnWidth), 320);

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<AdaptiveGrid, int>(nameof(MaxColumns), 3);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(ColumnSpacing), 16);

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(RowSpacing), 16);

    public static readonly StyledProperty<bool> IsMasonryProperty =
        AvaloniaProperty.Register<AdaptiveGrid, bool>(nameof(IsMasonry));

    private readonly List<Rect> _slots = [];

    static AdaptiveGrid()
    {
        AffectsMeasure<AdaptiveGrid>(MinColumnWidthProperty, MaxColumnsProperty, ColumnSpacingProperty, RowSpacingProperty, IsMasonryProperty);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    public bool IsMasonry
    {
        get => GetValue(IsMasonryProperty);
        set => SetValue(IsMasonryProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? MinColumnWidth : availableSize.Width;
        return Layout(width, measure: true);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, measure: false);
        var visible = Children.Where(c => c.IsVisible).ToList();
        for (var i = 0; i < visible.Count && i < _slots.Count; i++)
        {
            visible[i].Arrange(_slots[i]);
        }

        foreach (var hidden in Children.Where(c => !c.IsVisible))
        {
            hidden.Arrange(default);
        }

        return finalSize;
    }

    /// <summary>Computes the slot of every visible child for <paramref name="width"/>; returns the size used.</summary>
    private Size Layout(double width, bool measure)
    {
        _slots.Clear();
        var visible = Children.Where(c => c.IsVisible).ToList();
        if (visible.Count == 0)
        {
            return default;
        }

        var spacing = ColumnSpacing;
        var columns = (int)Math.Floor((width + spacing) / (MinColumnWidth + spacing));
        columns = Math.Clamp(columns, 1, Math.Max(1, Math.Min(MaxColumns, visible.Count)));
        var columnWidth = Math.Max(0, (width - (spacing * (columns - 1))) / columns);

        if (measure)
        {
            foreach (var child in visible)
            {
                child.Measure(new Size(columnWidth, double.PositiveInfinity));
            }
        }

        if (IsMasonry)
        {
            var heights = new double[columns];
            foreach (var child in visible)
            {
                var column = Array.IndexOf(heights, heights.Min());
                var top = heights[column] > 0 ? heights[column] + RowSpacing : 0;
                var height = child.DesiredSize.Height;
                _slots.Add(new Rect(column * (columnWidth + spacing), top, columnWidth, height));
                heights[column] = top + height;
            }

            return new Size(width, heights.Max());
        }

        var y = 0.0;
        for (var start = 0; start < visible.Count; start += columns)
        {
            var row = visible.Skip(start).Take(columns).ToList();
            var height = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Count; i++)
            {
                _slots.Add(new Rect(i * (columnWidth + spacing), y, columnWidth, height));
            }

            y += height + RowSpacing;
        }

        return new Size(width, Math.Max(0, y - RowSpacing));
    }
}
