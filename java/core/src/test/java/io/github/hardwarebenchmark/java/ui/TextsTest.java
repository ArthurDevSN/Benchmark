package io.github.hardwarebenchmark.java.ui;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNotEquals;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestEnvironments;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.cpu.CpuTestCatalog;
import io.github.hardwarebenchmark.java.gpu.GpuQualityPreset;
import io.github.hardwarebenchmark.java.gpu.GpuTestCatalog;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.memory.MemoryTestCatalog;
import io.github.hardwarebenchmark.java.run.RunStatus;
import io.github.hardwarebenchmark.java.storage.JvmStorageIo;
import io.github.hardwarebenchmark.java.storage.StorageTestCatalog;

import org.junit.Test;

import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Locale;

public final class TextsTest {
    private static Map<String, String> load(String name) throws IOException {
        File file = new File(System.getProperty("hb.repositoryRoot"), "src/HardwareBenchmark.Application/Localization/" + name);
        try (InputStream stream = new FileInputStream(file)) {
            return Texts.parse(stream);
        }
    }

    /** Id → English name of every test the Java app can run (Extended mode, every category). */
    private static Map<String, String> allTests() throws IOException {
        File storage = Files.createTempDirectory("hb-texts-").toFile();
        EngineEnvironment environment = TestEnvironments.mobile(null, CacheSizes.UNKNOWN, storage);
        ExecutionProfile profile = ExecutionProfile.of(BenchmarkMode.Extended);
        List<BenchmarkTest> tests = new ArrayList<>(CpuTestCatalog.create(profile));
        tests.addAll(MemoryTestCatalog.create(profile, environment));
        tests.addAll(GpuTestCatalog.plan(environment, GpuTestOptions.defaults(), message -> { }).tests);
        StorageTestCatalog.Plan plan = StorageTestCatalog.create(profile, environment, new JvmStorageIo(), false, null);
        try {
            tests.addAll(plan.tests);
        } finally {
            plan.close();
            //noinspection ResultOfMethodCallIgnored
            storage.delete();
        }
        Map<String, String> names = new LinkedHashMap<>();
        for (BenchmarkTest test : tests) {
            names.put(test.definition().id, test.definition().name);
        }
        return names;
    }

    @Test
    public void everyJavaTestHasAPortugueseName_AndTheOverridesAreJavaTests() throws IOException {
        Map<String, String> english = load("Strings.en.json");
        Map<String, String> portuguese = load("Strings.pt-BR.json");
        Texts texts = new Texts(english, portuguese, true, Locale.forLanguageTag("pt-BR"));
        Map<String, String> tests = allTests();
        assertTrue("the catalog has " + tests.size() + " tests", tests.size() >= 60);
        for (Map.Entry<String, String> test : tests.entrySet()) {
            String name = texts.testName(test.getKey(), null);
            assertNotEquals("no Portuguese name for " + test.getKey(), test.getKey(), name);
            assertTrue(test.getKey(), Texts.PORTUGUESE_OVERRIDES.containsKey(test.getKey()) || portuguese.containsKey("test." + test.getKey()));
        }
        for (String id : Texts.PORTUGUESE_OVERRIDES.keySet()) {
            assertTrue("override of an unknown test " + id, tests.containsKey(id));
        }
        assertEquals("Matemática vetorial SIMD (autovetorizada) (single-core)", texts.testName("cpu.st.simd", "SIMD vector math (auto-vectorized) (single-core)"));
        assertEquals("Aritmética de inteiros (single-core)", texts.testName("cpu.st.integer", "Integer arithmetic (single-core)"));
    }

    @Test
    public void englishUsesTheJavaDefinitionNames_AndBothLanguagesNameScoresAsTheDotNetApp() throws IOException {
        Map<String, String> english = load("Strings.en.json");
        Texts en = new Texts(english, english, false, Locale.US);
        assertEquals("SIMD vector math (auto-vectorized) (single-core)", en.testName("cpu.st.simd", "SIMD vector math (auto-vectorized) (single-core)"));
        assertEquals("Overall", en.score(ScoreKind.Overall));
        assertEquals("Not supported", en.outcome(TestOutcome.Unsupported));
        assertEquals("partial: 3 of 4 tests", en.partial(3, 4));

        Texts pt = new Texts(english, load("Strings.pt-BR.json"), true, Locale.forLanguageTag("pt-BR"));
        assertEquals("Geral", pt.score(ScoreKind.Overall));
        assertEquals("CPU single-core", pt.score(ScoreKind.CpuSingleCore));
        assertEquals("Rápido", pt.mode(BenchmarkMode.Quick));
        assertEquals("Parcial", pt.status(RunStatus.Partial));
        assertEquals("Armazenamento", pt.category(BenchmarkCategory.Storage));
        assertEquals("Extremo", pt.preset(GpuQualityPreset.Extreme));
        assertEquals("parcial: 3 de 4 testes", pt.partial(3, 4));
    }

    @Test
    public void storedEnglishMessagesAreTranslatedAsTheDotNetAppDoes() throws IOException {
        Map<String, String> english = load("Strings.en.json");
        Texts pt = new Texts(english, load("Strings.pt-BR.json"), true, Locale.forLanguageTag("pt-BR"));
        assertEquals("Funcionando na bateria: a política de energia pode limitar o desempenho.",
                pt.message("Running on battery: the power policy may limit performance."));
        // Numbers in this locale with the stored decimals, known values translated.
        assertEquals("Resultado inconsistente: o coeficiente de variação de 12,5 % excede 5,0 %.",
                pt.message("Inconsistent result: coefficient of variation 12.5 % exceeds 5.0 %."));
        assertEquals("O sistema operacional informa pressão térmica (" + pt.get("thermal.Serious", null) + ") antes da execução.",
                pt.message("The operating system reports thermal pressure (Serious) before the run."));
        // Messages only the Java app stores.
        assertTrue(pt.message("This is a debuggable (Debug) build of the app: ART runs it with reduced optimizations, results are not representative.")
                .startsWith("Este é um build de depuração"));
        // The iOS app's GPU note, the .NET iOS app's message word for word.
        assertEquals("Os testes de GPU precisam de um backend Metal no iOS, que ainda não foi implementado (o OpenGL ES está obsoleto lá).",
                pt.message("The GPU tests need a Metal backend on iOS, which is not implemented yet (OpenGL ES is deprecated there)."));
        // Unknown messages are shown as they are; English is never changed.
        assertEquals("Something new.", pt.message("Something new."));
        Texts en = new Texts(english, english, false, Locale.US);
        assertEquals("Running on battery: the power policy may limit performance.", en.message("Running on battery: the power policy may limit performance."));
    }

    @Test
    public void formatsAsTheDotNetApp() {
        Locale br = Locale.forLanguageTag("pt-BR");
        assertEquals("1.234", Format.measurement(1234.4, br));
        assertEquals("123,5", Format.measurement(123.45, br));
        assertEquals("12,35", Format.measurement(12.345678, br));
        assertEquals("0,123", Format.measurement(0.1234, br));
        assertEquals("1,234", Format.measurement(1234.4, Locale.US));
        assertEquals("—", Format.measurement(Double.NaN, Locale.US));
        assertEquals("0:05", Format.duration(4.6));
        assertEquals("12:34", Format.duration(754));
        assertEquals("1:02:03", Format.duration(3723));
        assertEquals("12 GiB", Format.bytes(12L << 30, Locale.US));
        assertEquals("1.50 GiB", Format.bytes(3L << 29, Locale.US));
        assertEquals("512 B", Format.bytes(512, Locale.US));
    }
}
