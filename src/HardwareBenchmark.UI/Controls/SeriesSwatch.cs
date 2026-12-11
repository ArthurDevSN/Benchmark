using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace HardwareBenchmark.UI.Controls;

/// <summary>Small key of a series color (legend of a run in tables), drawn from the same palette as the charts.</summary>
public sealed class SeriesSwatch : Control
{
    public static readonly StyledProperty<int> SlotProperty = AvaloniaProperty.Register<SeriesSwatch, int>(nameof(Slot));

    private ChartTheme? _theme;

    static SeriesSwatch()
    {
        AffectsRender<SeriesSwatch>(SlotProperty);
    }

    public SeriesSwatch()
    {
        Width = 10;
        Height = 10;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        ActualThemeVariantChanged += (_, _) =>
        {
            _theme = null;
            InvalidateVisual();
        };
    }

    public int Slot
    {
        get => GetValue(SlotProperty);
        set => SetValue(SlotProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var theme = _theme ??= ChartTheme.For(this);
        context.DrawRectangle(theme.SeriesBrush(Slot), null, new Rect(Bounds.Size), 2, 2);
    }
}
