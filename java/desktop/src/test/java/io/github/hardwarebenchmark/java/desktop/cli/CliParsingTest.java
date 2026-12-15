package io.github.hardwarebenchmark.java.desktop.cli;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;
import static org.junit.Assert.fail;

import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuQualityPreset;
import io.github.hardwarebenchmark.java.gpu.GpuResolution;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;

import java.util.Arrays;
import java.util.Collections;

import org.junit.Test;

/** Command-line parsing and the number formats of the .NET CLI. */
public final class CliParsingTest {
    private static Arguments runOptions() {
        return new Arguments()
                .option("--preset", "--mode")
                .option("--output", "-o")
                .option("--filter")
                .option("--threads")
                .option("--gpu-api")
                .flag("--no-save");
    }

    @Test
    public void options_Aliases_Repeats_AndPositionals() throws UsageException {
        Arguments arguments = runOptions().parse(Arguments.list("cpu", "--mode", "quick", "--filter=cpu.st.integer,mem.latency",
                "--filter", " cpu.mt.sha256 ,", "-o", "out.json", "--no-save", "-", "--", "--literal"));
        assertEquals(Arrays.asList("cpu", "-", "--literal"), arguments.positional());
        assertEquals("quick", arguments.value("--preset"));
        assertEquals("out.json", arguments.value("--output"));
        assertEquals(Arrays.asList("cpu.st.integer", "mem.latency", "cpu.mt.sha256"), arguments.values("--filter"));
        assertTrue(arguments.has("--no-save"));
        assertFalse(arguments.has("--threads"));
        assertNull(arguments.value("--threads"));
        assertEquals(Collections.emptyList(), arguments.values("--threads"));
    }

    @Test
    public void usageErrors_AsSystemCommandLineWordsThem() {
        expectUsage("Unrecognized option '--nope'.", "--nope");
        expectUsage("The option '--no-save' takes no value.", "--no-save=yes");
        expectUsage("Required argument missing for option: '--preset'.", "--preset");
    }

    @Test
    public void choicesAndRanges() throws UsageException {
        assertEquals("opengles", runOptions().parse(Arguments.list("--gpu-api", "OpenGLES")).choice("--gpu-api", "auto", "opengl", "opengles"));
        assertNull(runOptions().parse(Arguments.list()).choice("--gpu-api", "auto", "opengl"));
        try {
            runOptions().parse(Arguments.list("--gpu-api", "vulkan")).choice("--gpu-api", "auto", "opengl", "opengles");
            fail();
        } catch (UsageException expected) {
            assertEquals("Argument 'vulkan' not recognized for --gpu-api. Must be one of: auto, opengl, opengles.", expected.getMessage());
        }
        assertEquals(Integer.valueOf(8), runOptions().parse(Arguments.list("--threads", "8")).integer("--threads", 1, 4096));
        for (String bad : new String[] {"0", "4097", "eight"}) {
            try {
                runOptions().parse(Arguments.list("--threads", bad)).integer("--threads", 1, 4096);
                fail(bad);
            } catch (UsageException expected) {
                assertEquals("--threads must be between 1 and 4096.", expected.getMessage());
            }
        }
    }

    @Test
    public void globalOptions_AreTakenFromAnywhere() throws UsageException {
        Cli.Globals globals = Cli.globals(new String[] {"--data-dir", "/tmp/hb", "run", "-v", "--language=pt-br", "cpu", "--preset", "quick"});
        assertEquals("/tmp/hb", globals.dataDirectory);
        assertTrue(globals.verbose);
        assertEquals("pt-BR", globals.language);
        assertEquals(Arrays.asList("run", "cpu", "--preset", "quick"), globals.rest);

        Cli.Globals plain = Cli.globals(new String[] {"info", "--json"});
        assertNull(plain.dataDirectory);
        assertFalse(plain.verbose);
        assertNull(plain.language);
        assertEquals(Arrays.asList("info", "--json"), new Cli.Globals(plain, plain.rest).rest);

        try {
            Cli.globals(new String[] {"--language", "fr"});
            fail();
        } catch (UsageException expected) {
            assertEquals("Argument 'fr' not recognized for --language. Must be one of: en, pt-BR.", expected.getMessage());
        }
        try {
            Cli.globals(new String[] {"run", "--data-dir"});
            fail();
        } catch (UsageException expected) {
            assertEquals("Required argument missing for option: '--data-dir'.", expected.getMessage());
        }
    }

    @Test
    public void gpuOptions() throws UsageException {
        Arguments gpu = new Arguments().option("--gpu-preset").option("--resolution").option("--gpu-api").flag("--allow-software-renderer");
        GpuTestOptions options = Cli.gpuOptions(gpu.parse(Arguments.list("--gpu-preset", "Ultra", "--resolution", "4k", "--gpu-api", "opengles",
                "--allow-software-renderer")));
        assertEquals(GpuQualityPreset.Ultra, options.preset);
        assertEquals(GpuResolution.Uhd4K, options.resolution);
        assertEquals(GpuApi.OpenGLES, options.preferredApi);
        assertTrue(options.allowSoftwareRenderer);

        GpuTestOptions defaults = Cli.gpuOptions(new Arguments().option("--gpu-preset").option("--resolution").option("--gpu-api")
                .flag("--allow-software-renderer").parse(Arguments.list("--gpu-api", "auto")));
        assertEquals(GpuTestOptions.defaults().preset, defaults.preset);
        assertEquals(GpuTestOptions.defaults().resolution, defaults.resolution);
        assertNull(defaults.preferredApi);
        assertFalse(defaults.allowSoftwareRenderer);

        try {
            Cli.gpuOptions(new Arguments().option("--gpu-preset").option("--resolution").option("--gpu-api").flag("--allow-software-renderer")
                    .parse(Arguments.list("--resolution", "5k")));
            fail();
        } catch (UsageException expected) {
            assertEquals("--resolution must be 720p, 1080p, 1440p, 4k or 8k.", expected.getMessage());
        }
    }

    @Test
    public void numberFormats_AsTheInvariantCulture() {
        // .NET rounds half away from zero, on the exact binary value.
        assertEquals("1,235", Formats.number(1234.5, 0));
        assertEquals("3", Formats.number(2.5, 0));
        assertEquals("-3", Formats.number(-2.5, 0));
        assertEquals("0.13", Formats.number(0.125, 2));
        assertEquals("1.00", Formats.number(1.005, 2));
        assertEquals("1,234,567.89", Formats.number(1234567.891, 2));

        assertEquals("1,235", Formats.measurement(1234.56));
        assertEquals("123.5", Formats.measurement(123.456));
        assertEquals("12.35", Formats.measurement(12.3456));
        assertEquals("0.123", Formats.measurement(0.12345));
        assertEquals("-", Formats.measurement(Double.NaN));

        assertEquals(ConsoleUi.UNAVAILABLE, Formats.bytes(null));
        assertEquals("512 B", Formats.bytes(512L));
        assertEquals("1.5 KiB", Formats.bytes(1536L));
        assertEquals("16.0 GiB", Formats.bytes(16L << 30));
        assertEquals("150 GiB", Formats.bytes(150L << 30));

        assertEquals("0:59", Formats.duration(59.9));
        assertEquals("1:01", Formats.duration(61));
        assertEquals("1:00:00", Formats.duration(3600));
        assertEquals("0:00", Formats.duration(-5));
        assertEquals("26%", Formats.percent(0.256));
    }

    private static void expectUsage(String message, String... tokens) {
        try {
            runOptions().parse(Arguments.list(tokens));
            fail(String.join(" ", tokens));
        } catch (UsageException expected) {
            assertEquals(message, expected.getMessage());
        }
    }
}
