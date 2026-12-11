using System.ComponentModel;
using System.Globalization;
using HardwareBenchmark.Application.Localization;

namespace HardwareBenchmark.UI.Localization;

/// <summary>
/// Current language of the user interface. XAML binds to the indexer (<c>{l:Tr key}</c>), so switching the language
/// updates every visible text; view models listen to <see cref="LanguageChanged"/> to refresh their formatted values.
/// </summary>
public sealed class Tr : INotifyPropertyChanged
{
    private Localizer _localizer = Localizer.For(null);

    private Tr()
    {
    }

    public static Tr Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? LanguageChanged;

    public Localizer Localizer => _localizer;

    public string Language => _localizer.Language;

    public CultureInfo Culture => _localizer.Culture;

    public string this[string key] => _localizer[key];

    /// <summary>Text of <paramref name="key"/> in the current language.</summary>
    public static string T(string key) => Instance._localizer[key];

    /// <summary>Formatted text of <paramref name="key"/> (composite format, current culture).</summary>
    public static string F(string key, params object?[] args) => Instance._localizer.Format(key, args);

    /// <param name="setting">"system", "en" or "pt-BR".</param>
    public void SetLanguage(string? setting)
    {
        var next = Localizer.For(setting);
        if (ReferenceEquals(next, _localizer))
        {
            return;
        }

        _localizer = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}
