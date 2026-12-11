namespace HardwareBenchmark.Application.Localization;

/// <summary>
/// A message for the user. <see cref="Text"/> is the English text: it is what results store and what the command line
/// prints. <see cref="Key"/> names its translation, which the user interface shows in its own language with
/// <see cref="Arguments"/> (see <see cref="Localizer.Text(Notice)"/>). A message that comes from elsewhere, such as the
/// reason given by a workload, has no key and is shown as it is.
/// </summary>
public sealed record Notice(string? Key, string Text, IReadOnlyList<object> Arguments)
{
    /// <summary>A message without a translation.</summary>
    public static Notice Of(string text) => new(null, text, []);

    /// <summary>A message with the translation <paramref name="key"/>, whose placeholders take <paramref name="arguments"/>.</summary>
    public static Notice Keyed(string key, string text, params object[] arguments) => new(key, text, arguments);

    public override string ToString() => Text;
}
