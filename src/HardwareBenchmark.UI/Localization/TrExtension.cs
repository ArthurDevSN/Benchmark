using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace HardwareBenchmark.UI.Localization;

/// <summary><c>Text="{l:Tr nav.dashboard}"</c>: localized text that follows language changes.</summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Tr.Instance, Mode = BindingMode.OneWay };
}
