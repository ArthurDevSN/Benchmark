using System.Text.Json;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Infrastructure.Export;
using TestResult = HardwareBenchmark.Domain.Results.TestResult;

namespace HardwareBenchmark.UnitTests.Export;

/// <summary>Warnings that results store in English, shown in the report's language; the GPU named by the GPU tests.</summary>
public sealed class StoredMessageTests
{
    private static readonly Localizer Pt = Localizer.For(Localizer.Portuguese);

    public static TheoryData<string, string> Messages => new()
    {
        // As a Galaxy S24 Ultra run stored them (GPU tests, Extreme preset at 8K, on battery).
        {
            "GPU scores are defined for the High preset at 1080p; this Extreme 8K result is informational (compare it with results of the same preset and resolution).",
            "As pontuações de GPU são definidas para o preset Alto em 1080p; este resultado Extremo 8K é informativo (compare-o com resultados do mesmo preset e resolução)."
        },
        { "Inconsistent result: coefficient of variation 5.2 % exceeds 5 %.", "Resultado inconsistente: o coeficiente de variação de 5,2 % excede 5 %." },
        { "1 outlier iteration(s) detected (median is used for scoring).", "1 iteração(ões) discrepante(s) detectada(s) (a pontuação usa a mediana)." },
        { "Running on battery: the power policy may limit performance.", "Funcionando na bateria: a política de energia pode limitar o desempenho." },
        { "The operating system reports thermal pressure (Fair) before the run.", "O sistema operacional informa pressão térmica (Moderado) antes da execução." },
        { "Running in a virtual machine (KVM): results depend on the host and on other guests.", "Executando em uma máquina virtual (KVM): os resultados dependem do host e de outras máquinas virtuais." },
        { "Running in a virtual machine: results depend on the host and on other guests.", "Executando em uma máquina virtual: os resultados dependem do host e de outras máquinas virtuais." },
        { "The memory budget (512 MiB) is less than twice the last-level cache (384 MiB): results may include cache hits.", "O orçamento de memória (512 MiB) é menor que o dobro do último nível de cache (384 MiB): os resultados podem incluir acertos de cache." },
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public void Message_TranslatesStoredEnglishWarnings(string english, string portuguese)
    {
        Assert.Equal(portuguese, Pt.Message(english));
        Assert.Equal(english, Localizer.For(Localizer.English).Message(english));
    }

    [Fact]
    public void Message_LeavesUnknownTextAsItIs()
    {
        const string Text = "A reason given by a workload that has no translation.";
        Assert.Equal(Text, Pt.Message(Text));
    }

    [Fact]
    public void EveryMessageTemplate_HasAPortugueseTranslationWithTheSamePlaceholders()
    {
        var en = Load("en");
        var pt = Load("pt-BR");
        foreach (var (key, english) in en.Where(p => p.Key.StartsWith("msg.", StringComparison.Ordinal)))
        {
            Assert.True(pt.TryGetValue(key, out var portuguese), $"{key} has no Portuguese translation.");
            Assert.Equal(Placeholders(english), Placeholders(portuguese!));
        }
    }

    [Fact]
    public void Report_NamesTheGpuFromTheGpuTests_WhenTheSystemListsNone_AndTranslatesWarnings()
    {
        var test = new TestResult
        {
            TestId = "gpu.scene.sprites",
            TestVersion = 1,
            Category = BenchmarkCategory.Gpu,
            Name = "2D sprites",
            Unit = "FPS",
            Outcome = TestOutcome.Completed,
            Samples = [8.7, 8.8, 8.6],
            Statistics = SampleStatistics.Compute([8.7, 8.8, 8.6]),
            Warnings = ["1 outlier iteration(s) detected (median is used for scoring)."],
            Info = new Dictionary<string, string> { ["renderer"] = "Adreno (TM) 750" },
        };
        var run = new BenchmarkRun
        {
            StartedAt = new DateTimeOffset(2026, 12, 14, 10, 33, 0, TimeSpan.Zero),
            Mode = BenchmarkMode.Standard,
            Device = new DeviceIdentity { Name = "samsung SM-S928B", Platform = "Android", Architecture = "Arm64" },
            Tests = [test],
            Conditions = new ExecutionConditions { Warnings = ["Running on battery: the power policy may limit performance."] },
        };

        var content = ReportBuilder.Build([run], new ReportOptions { Language = Localizer.Portuguese, IncludeTelemetry = false });
        var values = content.Blocks.OfType<KeyValueBlock>().SelectMany(b => b.Items).ToList();
        var lists = content.Blocks.OfType<ListBlock>().SelectMany(b => b.Items).ToList();

        Assert.Contains(new KeyValuePair<string, string>("Gráficos", "Adreno (TM) 750 (renderizador usado nos testes de GPU)"), values);
        Assert.Contains(lists, i => i.EndsWith(": 1 iteração(ões) discrepante(s) detectada(s) (a pontuação usa a mediana).", StringComparison.Ordinal));
        Assert.Contains("Funcionando na bateria: a política de energia pode limitar o desempenho.", lists);
    }

    private static Dictionary<string, string> Load(string language)
    {
        var assembly = typeof(Localizer).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith($"Strings.{language}.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    private static string Placeholders(string template) =>
        string.Join(",", System.Text.RegularExpressions.Regex.Matches(template, @"\{\d+\}").Select(m => m.Value).Order(StringComparer.Ordinal));
}
