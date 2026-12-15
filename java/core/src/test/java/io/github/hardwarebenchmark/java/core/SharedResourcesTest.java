package io.github.hardwarebenchmark.java.core;

import static org.junit.Assert.assertArrayEquals;
import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.ui.Texts;

import org.junit.Test;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.nio.file.Files;
import java.util.Locale;

/** The core library carries the .NET engine's own files, unchanged: every app reads the same bytes. */
public class SharedResourcesTest {
    private static final File DOTNET = new File(System.getProperty("hb.repositoryRoot"), "src");

    @Test
    public void everySharedFileIsTheDotNetFileByteForByte() throws IOException {
        File shaders = new File(DOTNET, "HardwareBenchmark.Engine.Gpu/Shaders");
        File[] glsl = shaders.listFiles((dir, name) -> name.endsWith(".glsl"));
        assertTrue(glsl != null && glsl.length >= 19);
        for (File shader : glsl) {
            assertSame(shader, "shaders/" + shader.getName());
        }
        assertSame(new File(DOTNET, "HardwareBenchmark.Domain/Scoring/hbs-1.references.json"), "scoring/hbs-1.references.json");
        assertSame(new File(DOTNET, "HardwareBenchmark.Application/Localization/Strings.en.json"), "localization/Strings.en.json");
        assertSame(new File(DOTNET, "HardwareBenchmark.Application/Localization/Strings.pt-BR.json"), "localization/Strings.pt-BR.json");
    }

    @Test
    public void textsLoadFromTheSharedFiles() throws IOException {
        Texts english = Texts.load(Locale.US);
        Texts portuguese = Texts.load(Locale.forLanguageTag("pt-BR"));

        assertEquals("CPU", english.category(BenchmarkCategory.Cpu));
        assertEquals("Memory", english.category(BenchmarkCategory.Memory));
        assertEquals("Memória", portuguese.category(BenchmarkCategory.Memory));
        assertEquals("Armazenamento", portuguese.category(BenchmarkCategory.Storage));
    }

    private static void assertSame(File expected, String path) throws IOException {
        try (InputStream stream = SharedResources.open(path)) {
            assertArrayEquals(path, Files.readAllBytes(expected.toPath()), readAll(stream));
        }
    }

    private static byte[] readAll(InputStream stream) throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = stream.read(buffer)) > 0) {
            bytes.write(buffer, 0, read);
        }
        return bytes.toByteArray();
    }
}
