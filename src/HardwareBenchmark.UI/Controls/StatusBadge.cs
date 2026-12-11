using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using HardwareBenchmark.UI.Formatting;
using HardwareBenchmark.UI.ViewModels;

namespace HardwareBenchmark.UI.Controls;

/// <summary>State of a run, test or renderer: a colored dot and a word (the color is never the only signal).</summary>
public sealed class StatusBadge : Border
{
    public static readonly StyledProperty<StatusKind> KindProperty = AvaloniaProperty.Register<StatusBadge, StatusKind>(nameof(Kind));

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StatusBadge, string?>(nameof(Text));

    private readonly Ellipse _dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

    public StatusBadge()
    {
        Classes.Add("badge");
        Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _dot, _text } };
        Update();
    }

    public StatusKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Styled as a <see cref="Border"/> (<c>Border.badge</c> in AppStyles).</summary>
    protected override Type StyleKeyOverride => typeof(Border);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty || change.Property == TextProperty)
        {
            Update();
        }
    }

    private void Update()
    {
        _dot.Fill = Converters.StatusBrush.Convert(Kind, typeof(IBrush), null, Localization.Tr.Instance.Culture) as IBrush;
        _text.Text = Text;
    }
}
