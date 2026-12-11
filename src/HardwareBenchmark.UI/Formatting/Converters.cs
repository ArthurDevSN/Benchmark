using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HardwareBenchmark.UI.ViewModels;

namespace HardwareBenchmark.UI.Formatting;

/// <summary>Value converters used by the views.</summary>
public static class Converters
{
    private static readonly IBrush Good = new ImmutableSolidColorBrush(Color.Parse("#0AAC23"));
    private static readonly IBrush Warning = new ImmutableSolidColorBrush(Color.Parse("#FBB315"));
    private static readonly IBrush Serious = new ImmutableSolidColorBrush(Color.Parse("#F18A59"));
    private static readonly IBrush Critical = new ImmutableSolidColorBrush(Color.Parse("#DC3C3D"));
    private static readonly IBrush Neutral = new ImmutableSolidColorBrush(Color.Parse("#9C9C9C"));

    /// <summary>Status color of a <see cref="StatusKind"/> (the badge also shows a word).</summary>
    public static IValueConverter StatusBrush { get; } = new FuncValueConverter<StatusKind, IBrush>(kind => kind switch
    {
        StatusKind.Good => Good,
        StatusKind.Warning => Warning,
        StatusKind.Serious => Serious,
        StatusKind.Critical => Critical,
        _ => Neutral,
    });

    /// <summary>True when a collection-like value has items.</summary>
    public static IValueConverter HasItems { get; } = new FuncValueConverter<System.Collections.IEnumerable?, bool>(items => items is not null && items.GetEnumerator().MoveNext());

    /// <summary>True when an integer is at least the parameter (default 1).</summary>
    public static IValueConverter AtLeast { get; } = new AtLeastConverter();

    private sealed class AtLeastConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is int count && count >= (parameter is string text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var min) ? min : 1);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
