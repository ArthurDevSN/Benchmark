using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace HardwareBenchmark.UI.Controls;

/// <summary>
/// Colors and text of the charts, read from the theme resources (<c>ChartSeries1Color</c>..<c>ChartSeries8Color</c>,
/// grid, axis and text colors), so they follow the light and dark themes. The series colors are the validated
/// categorical palette documented in ARCHITECTURE.md, always assigned in the same order.
/// </summary>
internal sealed class ChartTheme
{
    public const int SeriesSlots = 8;

    private static readonly Color[] FallbackSeries =
    [
        Color.Parse("#257de0"), Color.Parse("#f47230"), Color.Parse("#00b894"), Color.Parse("#f2a600"),
        Color.Parse("#ee7fac"), Color.Parse("#008a17"), Color.Parse("#6a4ce2"), Color.Parse("#ec4647"),
    ];

    private ChartTheme(Control owner)
    {
        Series = new IBrush[SeriesSlots];
        for (var i = 0; i < SeriesSlots; i++)
        {
            Series[i] = new ImmutableSolidColorBrush(ColorOf(owner, $"ChartSeries{i + 1}Color", FallbackSeries[i]));
        }

        Grid = new ImmutableSolidColorBrush(ColorOf(owner, "ChartGridColor", Color.Parse("#e7e7e7")));
        Axis = new ImmutableSolidColorBrush(ColorOf(owner, "ChartAxisColor", Color.Parse("#c2c2c2")));
        Text = new ImmutableSolidColorBrush(ColorOf(owner, "ChartTextColor", Color.Parse("#191919")));
        SecondaryText = new ImmutableSolidColorBrush(ColorOf(owner, "ChartSecondaryTextColor", Color.Parse("#666666")));
        Surface = new ImmutableSolidColorBrush(ColorOf(owner, "ChartSurfaceColor", Colors.White));
        TooltipBackground = new ImmutableSolidColorBrush(ColorOf(owner, "ChartTooltipColor", Colors.White));
        TooltipBorder = new ImmutableSolidColorBrush(ColorOf(owner, "ChartTooltipBorderColor", Color.Parse("#c2c2c2")));
        Typeface = new Typeface(TextElement.GetFontFamily(owner));
        Regular = Typeface;
        Bold = new Typeface(Typeface.FontFamily, FontStyle.Normal, FontWeight.SemiBold);
    }

    public IBrush[] Series { get; }

    public IBrush Grid { get; }

    public IBrush Axis { get; }

    public IBrush Text { get; }

    public IBrush SecondaryText { get; }

    public IBrush Surface { get; }

    public IBrush TooltipBackground { get; }

    public IBrush TooltipBorder { get; }

    public Typeface Typeface { get; }

    public Typeface Regular { get; }

    public Typeface Bold { get; }

    public static ChartTheme For(Control owner) => new(owner);

    public IBrush SeriesBrush(int slot) => Series[((slot % SeriesSlots) + SeriesSlots) % SeriesSlots];

    public FormattedText Format(string text, double size, IBrush brush, bool bold = false) =>
        new(text, Localization.Tr.Instance.Culture, FlowDirection.LeftToRight, bold ? Bold : Regular, size, brush);

    private static Color ColorOf(Control owner, string key, Color fallback) =>
        owner.TryFindResource(key, owner.ActualThemeVariant, out var value) && value is Color color ? color : fallback;
}
