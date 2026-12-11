using CommunityToolkit.Mvvm.ComponentModel;
using HardwareBenchmark.UI.Localization;

namespace HardwareBenchmark.UI.ViewModels;

/// <summary>Item of a selection list (combo box). The title follows the interface language.</summary>
public abstract class Choice : ObservableObject
{
    private readonly Func<string> _title;

    protected Choice(Func<string> title, bool localized)
    {
        _title = title;
        if (localized)
        {
            // Choices of the singleton pages live as long as the application.
            Tr.Instance.LanguageChanged += (_, _) => OnPropertyChanged(nameof(Title));
        }
    }

    public string Title => _title();

    public override string ToString() => Title;
}

public sealed class Choice<T>(T value, Func<string> title, bool localized = true) : Choice(title, localized)
{
    public T Value { get; } = value;

    public static Choice<T> Key(T value, string key) => new(value, () => Tr.T(key));

    public static Choice<T> Fixed(T value, string title) => new(value, () => title, localized: false);
}

public static class ChoiceExtensions
{
    public static Choice<T>? Find<T>(this IEnumerable<Choice<T>> choices, T value) =>
        choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value));
}
