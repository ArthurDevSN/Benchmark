using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Application.Localization;

/// <summary>
/// Texts of the user interface and reports in English and Brazilian Portuguese. Strings live in embedded JSON files
/// (Localization/Strings.*.json); a missing translation falls back to English, then to the key.
/// </summary>
public sealed class Localizer
{
    public const string English = "en";
    public const string Portuguese = "pt-BR";

    private static readonly ConcurrentDictionary<string, Localizer> Instances = new(StringComparer.Ordinal);
    private static readonly Lazy<IReadOnlyDictionary<string, string>> EnglishStrings = new(() => Load(English));
    private readonly IReadOnlyDictionary<string, string> _strings;
    private readonly Lazy<IReadOnlyList<(Regex Pattern, string Key)>> _messages;

    private Localizer(string language)
    {
        Language = language;
        Culture = CultureInfo.GetCultureInfo(language == Portuguese ? "pt-BR" : "en-US");
        _strings = language == English ? EnglishStrings.Value : Load(language);
        _messages = new(MessagePatterns);
    }

    public static IReadOnlyList<string> SupportedLanguages { get; } = [English, Portuguese];

    public string Language { get; }

    /// <summary>Culture for numbers and dates shown to the user (reports use it too; data files stay invariant).</summary>
    public CultureInfo Culture { get; }

    public string this[string key] => TryGet(key) ?? key;

    /// <summary>"system" (or anything unknown) follows the operating system's UI language.</summary>
    public static string ResolveLanguage(string? setting)
    {
        if (setting is English or Portuguese)
        {
            return setting;
        }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? Portuguese : English;
    }

    public static Localizer For(string? language) => Instances.GetOrAdd(ResolveLanguage(language), static l => new Localizer(l));

    public string? TryGet(string key) =>
        _strings.TryGetValue(key, out var value) ? value : EnglishStrings.Value.TryGetValue(key, out var english) ? english : null;

    public string Format(string key, params object?[] args) => string.Format(Culture, this[key], args);

    /// <summary>A notice in this language: its translation when there is one, otherwise its English text.</summary>
    public string Text(Notice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        return notice.Key is { } key && TryGet(key) is { } template ? string.Format(Culture, template, [.. notice.Arguments]) : notice.Text;
    }

    /// <summary>
    /// A message that results store in English (warnings, run conditions), in this language. Each "msg.*" key's English
    /// text is the message with its variable parts as {0}, {1}...: a stored message that matches one is shown with the
    /// translation, its numbers in this culture and known values (presets, thermal states) translated. Any other
    /// message is shown as it is.
    /// </summary>
    public string Message(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Language == English)
        {
            return text;
        }

        foreach (var (pattern, key) in _messages.Value)
        {
            var match = pattern.Match(text);
            if (match.Success && _strings.TryGetValue(key, out var template))
            {
                var arguments = match.Groups.Cast<Group>().Skip(1).Select(g => (object)Argument(g.Value)).ToArray();
                return string.Format(Culture, template, arguments);
            }
        }

        return text;
    }

    private IReadOnlyList<(Regex Pattern, string Key)> MessagePatterns()
    {
        var patterns = new List<(Regex, string)>();
        foreach (var (key, english) in EnglishStrings.Value.Where(p => p.Key.StartsWith("msg.", StringComparison.Ordinal)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var regex = "^" + Regex.Replace(Regex.Escape(english), @"\\\{\d+}|\{\d+}", "(.+?)") + "$";
            patterns.Add((new Regex(regex, RegexOptions.CultureInvariant | RegexOptions.Singleline), key));
        }

        // A longer template first, so that a message is not taken by a shorter one that also matches it.
        return [.. patterns.OrderByDescending(p => EnglishStrings.Value[p.Item2].Length)];
    }

    private string Argument(string value)
    {
        // Numbers are stored invariant ("5.2 %", "1.5"): shown with this culture's separator and the same decimals.
        var number = Regex.Match(value, @"^(-?\d+)(?:\.(\d+))?( ?%)?$", RegexOptions.CultureInvariant);
        if (number.Success && double.TryParse(number.Groups[1].Value + (number.Groups[2].Success ? "." + number.Groups[2].Value : string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed.ToString($"F{number.Groups[2].Value.Length}", Culture) + number.Groups[3].Value;
        }

        return TryGet($"preset.{value}") ?? TryGet($"thermal.{value}") ?? TryGet($"category.{value}") ?? value;
    }

    public string Category(BenchmarkCategory category) => this[$"category.{category}"];

    public string Score(ScoreKind kind) => this[$"score.{kind}"];

    public string Mode(BenchmarkMode mode) => this[$"mode.{mode}"];

    public string Status(RunStatus status) => this[$"status.{status}"];

    public string Outcome(TestOutcome outcome) => this[$"outcome.{outcome}"];

    public string Validation(ValidationStatus status) => this[$"validation.{status}"];

    public string Verdict(StressVerdict verdict) => this[$"verdict.{verdict}"];

    public string StressKind(StressTestKind kind) => this[$"stressKind.{kind}"];

    /// <summary>Localized test name ("test.&lt;id&gt;" key), or the English name of the definition.</summary>
    public string TestName(string testId, string englishName) => TryGet($"test.{testId}") ?? englishName;

    /// <summary>
    /// Localized name of a secondary metric: "metric.&lt;key&gt;"; for keys with a variable part ("efficiency.8",
    /// "block.4k") the pattern "metric.&lt;prefix&gt;.*" formatted with that part (a part such as "4k" is a size in KiB);
    /// otherwise the English name recorded by the engine.
    /// </summary>
    public string MetricName(SecondaryMetric metric)
    {
        ArgumentNullException.ThrowIfNull(metric);
        if (TryGet($"metric.{metric.Key}") is { } exact)
        {
            return exact;
        }

        var dot = metric.Key.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && TryGet($"metric.{metric.Key[..dot]}.*") is { } pattern
            ? string.Format(Culture, pattern, KeyPart(metric.Key[(dot + 1)..]))
            : metric.Name;
    }

    /// <summary>
    /// Localized name of a test's data series ("series.&lt;key&gt;"), or the English name recorded by the engine. Frame-time
    /// series reduced to the slowest frame of every N frames (points N frames apart) use "series.frametimes.bucketed".
    /// </summary>
    public string SeriesName(DataSeries series)
    {
        ArgumentNullException.ThrowIfNull(series);
        if (series.Key == "frametimes" && series.Points.Count >= 2 && series.Points[1].X - series.Points[0].X > 1)
        {
            return TryGet("series.frametimes.bucketed") is { } bucketed
                ? string.Format(Culture, bucketed, (int)Math.Round(series.Points[1].X - series.Points[0].X))
                : series.Name;
        }

        return TryGet($"series.{series.Key}") ?? series.Name;
    }

    /// <summary>
    /// Name of a sensor in this language. Sensors that every platform reports under the same id (CPU usage, memory load,
    /// per-core usage, GPU temperature...) have translations: "sensor.&lt;id&gt;", or a pattern whose argument is the core
    /// number, the battery or the power domain. Any other sensor keeps the name its platform gives it (hardware labels).
    /// </summary>
    public string SensorName(string sensorId, string platformName)
    {
        ArgumentNullException.ThrowIfNull(sensorId);
        if (TryGet($"sensor.{sensorId}") is { } exact)
        {
            return exact;
        }

        var translated = sensorId.Split('.') switch
        {
            ["cpu", "power", var domain] => TryGet("sensor.cpu.power") is { } power ? string.Format(Culture, power, domain) : null,
            ["cpu", var core, var what] when core.StartsWith("core", StringComparison.Ordinal) =>
                TryGet($"sensor.cpu.core.{what}") is { } perCore ? string.Format(Culture, perCore, core[4..]) : null,
            ["gpu", _, var what] => TryGet($"sensor.gpu.{what}"),
            ["battery", var battery, var what] => TryGet($"sensor.battery.named.{what}") is { } named ? string.Format(Culture, named, battery) : null,
            _ => null,
        };
        return translated ?? platformName;
    }

    /// <summary>Caption of a chart axis measured in <paramref name="unit"/> ("axis.&lt;unit&gt;"), or the unit itself.</summary>
    public string AxisName(string unit) => TryGet($"axis.{unit}") ?? unit;

    public string Number(double value, int decimals) => value.ToString($"N{decimals}", Culture);

    /// <summary>Significant-digit formatting for measured values (3 to 4 significant digits, thousands separators).</summary>
    public string Measurement(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "—";
        }

        var magnitude = Math.Abs(value);
        var decimals = magnitude >= 1000 ? 0 : magnitude >= 100 ? 1 : magnitude >= 10 ? 2 : magnitude >= 1 ? 2 : 3;
        return value.ToString($"N{decimals}", Culture);
    }

    public string Date(DateTimeOffset value) => value.ToLocalTime().ToString("g", Culture);

    public string Duration(TimeSpan value) =>
        value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : value.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private static string KeyPart(string part)
    {
        if (part.Length > 1 && part[^1] == 'k' && long.TryParse(part.AsSpan(0, part.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var kib))
        {
            return kib >= 1024 && kib % 1024 == 0 ? $"{kib / 1024} MiB" : $"{kib} KiB";
        }

        return part;
    }

    private static IReadOnlyDictionary<string, string> Load(string language)
    {
        var assembly = typeof(Localizer).Assembly;
        using var stream = assembly.GetManifestResourceStream($"HardwareBenchmark.Application.Localization.Strings.{language}.json");
        if (stream is null)
        {
            return new Dictionary<string, string>();
        }

        return JsonSerializer.Deserialize(stream, LocalizationJsonContext.Default.DictionaryStringString) ?? new Dictionary<string, string>();
    }
}

[JsonSourceGenerationOptions(ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class LocalizationJsonContext : JsonSerializerContext;
