package io.github.hardwarebenchmark.java.gpu;

import static org.junit.Assert.assertArrayEquals;
import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import org.junit.Test;

import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.Fmt;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestEnvironments;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import io.github.hardwarebenchmark.java.core.WorkloadClass;

/**
 * GPU engine logic that needs no graphics driver (the .NET GpuLogicTests), plus a cross-check against values printed
 * by the .NET engine's own code (src/test/resources/dotnet-gpu-reference.txt): integer hash, N-body initial state,
 * matrices and the ray-tracing CPU reference.
 */
public class GpuLogicTest {
    @Test
    public void frameStatisticsGroupsFramesIntoIterationsAndComputesLows() {
        double[] frames = new double[100];
        Arrays.fill(frames, 0.010);
        frames[60] = 0.040;

        FrameStatistics statistics = FrameStatistics.compute(frames, 4);

        assertEquals(4, statistics.iterationRates.length);
        assertEquals(100, statistics.iterationRates[0], 1e-9);
        assertEquals(25 / 0.28, statistics.iterationRates[2], 1e-9);
        assertEquals(100 / 1.03, statistics.averageRate, 1e-9);
        assertEquals(10, statistics.p50Ms, 1e-9);
        assertEquals(40, statistics.maxMs, 1e-9);
        assertEquals(25, statistics.onePercentLow, 1e-9);
        assertNull(statistics.pointOnePercentLow);
        for (SecondaryMetric metric : statistics.frameMetrics()) {
            assertFalse(metric.key.equals("frametime.p999"));
        }
    }

    @Test
    public void frameStatisticsReportsLowsOnlyWithEnoughFrames() {
        double[] few = new double[99];
        Arrays.fill(few, 0.016);
        double[] many = new double[1000];
        Arrays.fill(many, 0.016);

        assertNull(FrameStatistics.compute(few, 3).onePercentLow);
        FrameStatistics enough = FrameStatistics.compute(many, 3);
        assertNotNull(enough.onePercentLow);
        assertNotNull(enough.pointOnePercentLow);
        boolean p999 = false;
        for (SecondaryMetric metric : enough.frameMetrics()) {
            p999 |= metric.key.equals("frametime.p999");
        }
        assertTrue(p999);
    }

    @Test
    public void frameStatisticsSeriesKeepsTheSlowestFrameOfEachBucket() {
        double[] frames = new double[2000];
        Arrays.fill(frames, 0.005);
        frames[1234] = 0.100;

        List<double[]> points = FrameStatistics.compute(frames, 5).frameTimeSeries.points;

        assertEquals(500, points.size());
        double max = 0;
        for (double[] point : points) {
            if (point[0] == 1232) {
                assertEquals(100, point[1], 1e-9);
            }
            max = Math.max(max, point[1]);
        }
        assertEquals(100, max, 1e-9);
    }

    @Test
    public void classifyRecognizesSoftwareAndVirtualRenderers() {
        String[][] cases = {
            {"llvmpipe (LLVM 20.1.2, 256 bits)", "false", "Software"},
            {"Google SwiftShader", "false", "Software"},
            {"GDI Generic", "false", "Software"},
            {"Android Emulator OpenGL ES Translator (Google SwiftShader)", "false", "Software"},
            {"Android Emulator OpenGL ES Translator (NVIDIA GeForce RTX 3060)", "false", "Virtual"},
            {"virgl (NVIDIA GeForce RTX 3060)", "false", "Virtual"},
            {"SVGA3D; build: RELEASE;", "false", "Virtual"},
            {"Adreno (TM) 750", "false", "Hardware"},
            {"Mali-G715", "false", "Hardware"},
            {"Some GPU", "true", "Software"},
        };
        for (String[] item : cases) {
            assertEquals(item[0], item[2], GpuApiInfo.classify(item[0], Boolean.parseBoolean(item[1]))[0]);
        }
    }

    @Test
    public void versionStringFallbackReadsTheEsVersion() {
        assertArrayEquals(new int[] {3, 2}, GpuApiInfo.parseVersionString("OpenGL ES 3.2 V@0615.0 (GIT@1234)"));
        assertArrayEquals(new int[] {3, 0}, GpuApiInfo.parseVersionString("OpenGL ES 3.0"));
        assertArrayEquals(new int[] {0, 0}, GpuApiInfo.parseVersionString("unknown"));
    }

    @Test
    public void availabilityWithoutContextExplainsWhy() {
        Availability result = GpuAvailability.check(new GpuProbe.Result(null, "no driver", Collections.emptyList(), 0),
                GpuTestOptions.defaults(), GpuFeature.GRAPHICS, null);

        assertFalse(result.supported);
        assertTrue(result.reason.contains("no driver"));
    }

    @Test
    public void availabilitySoftwareRendererRunsOnlyWhenAllowed() {
        GpuProbe.Result probe = probe(3, 2, GpuRendererClass.Software, 16384);
        int[] frame = {1920, 1080};

        Availability refused = GpuAvailability.check(probe, GpuTestOptions.defaults(), GpuFeature.GRAPHICS, frame);
        Availability allowed = GpuAvailability.check(probe,
                new GpuTestOptions(GpuQualityPreset.High, GpuResolution.FullHd1080, true), GpuFeature.GRAPHICS, frame);

        assertFalse(refused.supported);
        assertTrue(refused.reason.toLowerCase().contains("software"));
        assertTrue(allowed.supported);
    }

    @Test
    public void availabilityFollowsEsVersions() {
        Object[][] cases = {
            {2, 0, GpuFeature.GRAPHICS, false},
            {3, 0, GpuFeature.GRAPHICS, true},
            {3, 0, GpuFeature.COMPUTE, false},
            {3, 1, GpuFeature.COMPUTE, true},
            {3, 1, GpuFeature.TESSELLATION, false},
            {3, 2, GpuFeature.TESSELLATION, true},
        };
        for (Object[] item : cases) {
            Availability result = GpuAvailability.check(probe((int) item[0], (int) item[1], GpuRendererClass.Hardware, 16384),
                    GpuTestOptions.defaults(), (GpuFeature) item[2], null);
            assertEquals(Arrays.toString(item), item[3], result.supported);
        }
    }

    @Test
    public void availabilityFollowsDesktopVersions() {
        // macOS stops at OpenGL 4.1: graphics and tessellation, but no compute shaders (as in the .NET engine).
        Object[][] cases = {
            {3, 2, GpuFeature.GRAPHICS, false},
            {3, 3, GpuFeature.GRAPHICS, true},
            {3, 3, GpuFeature.TESSELLATION, false},
            {4, 1, GpuFeature.TESSELLATION, true},
            {4, 1, GpuFeature.COMPUTE, false},
            {4, 3, GpuFeature.COMPUTE, true},
            {4, 6, GpuFeature.COMPUTE, true},
        };
        for (Object[] item : cases) {
            Availability result = GpuAvailability.check(probe(GpuApi.OpenGL, (int) item[0], (int) item[1], GpuRendererClass.Hardware, 16384),
                    GpuTestOptions.defaults(), (GpuFeature) item[2], null);
            assertEquals(Arrays.toString(item), item[3], result.supported);
        }
        assertEquals("OpenGL 4.6", probe(GpuApi.OpenGL, 4, 6, GpuRendererClass.Hardware, 16384).info.versionLabel());
        assertArrayEquals(new int[] {4, 6}, GpuApiInfo.parseVersionString("4.6.0 NVIDIA 560.94"));
    }

    @Test
    public void availabilityRefusesFramesLargerThanTheDriverLimit() {
        Availability result = GpuAvailability.check(probe(3, 2, GpuRendererClass.Hardware, 4096), GpuTestOptions.defaults(),
                GpuFeature.GRAPHICS, new int[] {GpuResolution.Uhd8K.width, GpuResolution.Uhd8K.height});

        assertFalse(result.supported);
        assertEquals("7680×4320 exceeds the largest render target of this driver (4096 pixels).", result.reason);
    }

    @Test
    public void catalogMatchesTheDotNetDefinitionsAndCreatesUnavailableTestsWithoutContext() {
        List<BenchmarkTest> tests = GpuTestCatalog.create(TestEnvironments.mobile(null, CacheSizes.UNKNOWN, null), GpuTestOptions.defaults(),
                new GpuProbe.Result(null, "none", Collections.emptyList(), 0));

        List<String> ids = new ArrayList<>();
        Set<String> unique = new HashSet<>();
        for (BenchmarkTest test : tests) {
            TestDefinition definition = test.definition();
            ids.add(definition.id);
            assertTrue(unique.add(definition.id));
            assertEquals(BenchmarkCategory.Gpu, definition.category);
            assertEquals(WorkloadClass.Portable, definition.workloadClass);
            ScoreKind expected = definition.id.startsWith("gpu.compute.") ? ScoreKind.GpuCompute
                    : definition.id.startsWith("gpu.scene.") ? ScoreKind.Gpu : null;
            assertEquals(expected, definition.scoreKind);
            assertFalse(test.checkAvailability(null).supported);
        }
        assertEquals(Arrays.asList("gpu.scene.sprites", "gpu.scene.lighting", "gpu.scene.shadows", "gpu.scene.reflections",
                "gpu.scene.particles", "gpu.scene.raytracing", "gpu.scene.tessellation", "gpu.compute.nbody",
                "gpu.compute.bandwidth", "gpu.transfer"), ids);
    }

    @Test
    public void sceneTestRecordsTheComparabilityKeyAndTheNotScoredReason() {
        GpuTestOptions options = new GpuTestOptions(GpuQualityPreset.Extreme, GpuResolution.Uhd8K, false);
        GpuSceneTest test = (GpuSceneTest) GpuTestCatalog.create(TestEnvironments.mobile(null, CacheSizes.UNKNOWN, null), options,
                probe(3, 2, GpuRendererClass.Hardware, 16384)).get(0);

        assertEquals("Extreme", test.configurationParameters().get("preset"));
        assertEquals("7680x4320", test.configurationParameters().get("resolution"));
        assertFalse(test.isScoredConfiguration());
        assertEquals("GPU scores are defined for the High preset at 1080p; this Extreme 8K result is informational "
                + "(compare it with results of the same preset and resolution).", test.notScoredReason());
    }

    @Test
    public void integerHashMatchesTheDotNetEngine() throws IOException {
        for (String line : reference()) {
            if (line.startsWith("hash ")) {
                String[] parts = line.split(" ");
                int input = (int) Long.parseLong(parts[1]);
                assertEquals(line, Long.parseLong(parts[2]), GpuBuffers.hash(input) & 0xFFFFFFFFL);
            }
        }
    }

    @Test
    public void nbodyInitialStateMatchesTheDotNetEngine() throws Exception {
        NBodyWorkload workload = new NBodyWorkload();
        ByteBuffer bytes = ByteBuffer.allocate(workload.initialPositions.length * 4).order(ByteOrder.LITTLE_ENDIAN);
        bytes.asFloatBuffer().put(workload.initialPositions);
        String sha = toHex(MessageDigest.getInstance("SHA-256").digest(bytes.array()));

        assertEquals(line("nbody ").substring("nbody ".length()), sha);
    }

    @Test
    public void nbodyValidationAcceptsAnFp32StepAndRejectsAWrongOne() {
        NBodyWorkload workload = new NBodyWorkload();
        int bodies = NBodyWorkload.BODIES;
        float[] velocities = workload.initialVelocities.clone();
        for (int k = 0; k < 256; k++) {
            int i = k * (bodies / 256);
            float[] p = workload.initialPositions;
            float ax = 0;
            float ay = 0;
            float az = 0;
            for (int j = 0; j < bodies; j++) {
                float dx = p[j * 4] - p[i * 4];
                float dy = p[j * 4 + 1] - p[i * 4 + 1];
                float dz = p[j * 4 + 2] - p[i * 4 + 2];
                float r2 = dx * dx + dy * dy + dz * dz + 0.01f;
                float inv = (float) (1 / Math.sqrt(r2));
                float factor = p[j * 4 + 3] * inv * inv * inv;
                ax += dx * factor;
                ay += dy * factor;
                az += dz * factor;
            }
            velocities[i * 4] += ax * 0.0005f;
            velocities[i * 4 + 1] += ay * 0.0005f;
            velocities[i * 4 + 2] += az * 0.0005f;
        }

        GpuComputeWorkload.ComputeCheck passed = workload.check(velocities, "h");
        GpuComputeWorkload.ComputeCheck failed = workload.check(workload.initialVelocities, "h");

        assertEquals(passed.message, ValidationStatus.Passed, passed.status);
        assertTrue(passed.message.startsWith("256/256 sampled accelerations match the FP64 reference (largest relative error "));
        assertEquals(ValidationStatus.Failed, failed.status);
        assertTrue(failed.message, failed.message.startsWith("0/256"));
    }

    @Test
    public void matricesMatchSystemNumerics() throws IOException {
        float[] view = new float[16];
        float[] projection = new float[16];
        float[] product = new float[16];
        float time = GpuMath.time(90);
        float angle = time * 0.12f;
        GpuMath.lookAt(view, (float) Math.cos(angle) * 20f, 7f, (float) Math.sin(angle) * 20f, 0, 4f, 0, 0, 1, 0);
        GpuMath.perspective(projection, GpuMath.PI / 3f, 1920 / 1080f, 0.1f, 100f);
        GpuMath.multiply(product, view, projection);
        assertClose(bits(line("vp ")), product);

        GpuMath.lookAt(view, 3, 9, 4, 0, 0, 0, 0, 1, 0);
        GpuMath.orthographic(projection, -31.2f, 31.2f, -31.2f, 31.2f, 0.1f, 144f);
        GpuMath.multiply(product, view, projection);
        assertClose(bits(line("lv ")), product);
    }

    @Test
    public void rayTracingReferenceMatchesTheDotNetEngine() throws IOException {
        int compared = 0;
        int exact = 0;
        for (String line : reference()) {
            if (!line.startsWith("rt ")) {
                continue;
            }
            String[] parts = line.split(" ");
            GpuQualityPreset preset = GpuQualityPreset.valueOf(parts[1]);
            String[] size = parts[2].split("x");
            int width = Integer.parseInt(size[0]);
            int height = Integer.parseInt(size[1]);
            RayTraceScene.Reference scene = new RayTraceScene.Reference(RayTraceScene.Settings.of(preset))
                    .update(GpuMath.time(90), width, height);
            int index = 3;
            for (int row = 0; row < 16; row++) {
                for (int column = 0; column < 24; column++) {
                    int x = (int) ((column + 0.37) * width / 24);
                    int y = (int) ((row + 0.61) * height / 16);
                    String[] rgb = parts[index++].split(",");
                    int[] actual = scene.pixel(x, y);
                    for (int c = 0; c < 3; c++) {
                        int expected = Integer.parseInt(rgb[c]);
                        assertTrue(line.substring(0, 20) + " pixel " + x + "," + y, Math.abs(expected - actual[c]) <= 1);
                        exact += expected == actual[c] ? 1 : 0;
                        compared++;
                    }
                }
            }
        }
        assertEquals(6 * 384 * 3, compared);
        assertTrue("exact channels " + exact + "/" + compared, exact >= compared * 0.99);
    }

    @Test
    public void rayTracingCheckPassesOnTheReferenceAndFailsOnABlankFrame() {
        RayTraceScene.Reference scene = new RayTraceScene.Reference(RayTraceScene.Settings.of(GpuQualityPreset.High))
                .update(1.5f, 1920, 1080);

        GpuScene.SceneCheck passed = RayTraceScene.check(scene, 1920, 1080, scene::pixel);
        GpuScene.SceneCheck failed = RayTraceScene.check(scene, 1920, 1080, (x, y) -> new int[] {0, 0, 0});

        assertTrue(passed.passed);
        assertEquals("384/384 sampled pixels match the CPU reference within ±4/255 (largest difference 0).", passed.message);
        assertFalse(failed.passed);
    }

    @Test
    public void coverageCountsPixelsThatDifferFromTheBackground() {
        ByteBuffer pixels = ByteBuffer.allocate(100 * 4);
        for (int i = 0; i < 100; i++) {
            pixels.putInt(i * 4, i >= 30 && i < 55 ? 0x11223344 : 0x05060708);
        }

        assertEquals(0.25, RenderTarget.coverage(pixels), 1e-12);
        assertEquals("ba7816bf8f01cfea", RenderTarget.hex16(sha256("abc".getBytes(StandardCharsets.US_ASCII))));
    }

    @Test
    public void formatsFollowDotNet() {
        assertEquals("0.00268435", Fmt.g6(0.002684354));
        assertEquals("1.23457E+06", Fmt.g6(1234567));
        assertEquals("1E-05", Fmt.g6(0.00001));
        assertEquals("0.0001", Fmt.g6(0.0001));
        assertEquals("123457", Fmt.g6(123456.7));
        assertEquals("1.23E-005", Fmt.e2(0.0000123456));
        assertEquals("0.00E+000", Fmt.e2(0));
        assertEquals("Infinity", Fmt.e2(Double.POSITIVE_INFINITY));
    }

    @Test
    public void shaderStagesAreAssembledLikeTheDotNetLoader() {
        Path shaders = Paths.get(System.getProperty("hb.repositoryRoot"), "src", "HardwareBenchmark.Engine.Gpu", "Shaders");
        ShaderSources.install(name -> new String(Files.readAllBytes(shaders.resolve(name)), StandardCharsets.UTF_8));
        try {
            // Without a current context (Android's only API), the OpenGL ES header.
            String stage = ShaderSources.stage(ShaderSources.Level.TESSELLATION, "lighting.glsl+floor.frag.glsl");
            assertTrue(stage.startsWith("#version 320 es\n#define HB_GLES 1\nprecision highp float;\nprecision highp int;\n"
                    + "precision highp sampler2D;\nprecision highp sampler2DShadow;\n// Shared helpers"));
            assertTrue(stage.contains("\n#line 1\n"));
            assertTrue(stage.indexOf("uniform vec3 uCameraPos;") < stage.indexOf("uniform int uReflections;"));
            assertTrue(ShaderSources.header(GpuApi.OpenGLES, ShaderSources.Level.COMPUTE).startsWith("#version 310 es\n"));
            assertTrue(ShaderSources.header(GpuApi.OpenGLES, ShaderSources.Level.BASE).startsWith("#version 300 es\n"));

            // Desktop OpenGL: core profile versions, no precision statements (the .NET headers).
            String desktop = ShaderSources.stage(GpuApi.OpenGL, ShaderSources.Level.TESSELLATION, "lighting.glsl+floor.frag.glsl");
            assertTrue(desktop.startsWith("#version 400 core\n#define HB_GLES 0\n// Shared helpers"));
            assertEquals("#version 430 core\n#define HB_GLES 0\n", ShaderSources.header(GpuApi.OpenGL, ShaderSources.Level.COMPUTE));
            assertEquals("#version 330 core\n#define HB_GLES 0\n", ShaderSources.header(GpuApi.OpenGL, ShaderSources.Level.BASE));

            // Every file the scenes and workloads load exists.
            for (String file : new String[] {"sprites.vert.glsl", "sprites.frag.glsl", "objects.vert.glsl", "objects.frag.glsl",
                "floor.vert.glsl", "floor.frag.glsl", "lighting.glsl", "depth.frag.glsl", "particles.vert.glsl", "particles.frag.glsl",
                "fullscreen.vert.glsl", "raytrace.frag.glsl", "terrain.vert.glsl", "terrain.tesc.glsl", "terrain.tese.glsl",
                "terrain.frag.glsl", "nbody.comp.glsl", "copy.comp.glsl", "fill.comp.glsl"}) {
                assertFalse(file, ShaderSources.get(file).isEmpty());
            }
        } finally {
            ShaderSources.install(null);
        }
    }

    @Test
    public void spriteAtlasHasOpaqueAndTransparentTexels() {
        byte[] atlas = SpriteScene.createAtlas();
        int opaque = 0;
        int transparent = 0;
        for (int i = 3; i < atlas.length; i += 4) {
            opaque += (atlas[i] & 0xFF) == 255 ? 1 : 0;
            transparent += atlas[i] == 0 ? 1 : 0;
        }
        assertTrue(opaque > 0 && transparent > 0);
        assertEquals(512 * 512 * 4, atlas.length);
    }

    private static GpuProbe.Result probe(int major, int minor, GpuRendererClass rendererClass, int maxSize) {
        return probe(GpuApi.OpenGLES, major, minor, rendererClass, maxSize);
    }

    private static GpuProbe.Result probe(GpuApi api, int major, int minor, GpuRendererClass rendererClass, int maxSize) {
        GpuApiInfo info = new GpuApiInfo(api, major, minor, major + "." + minor, "test", "test",
                rendererClass == GpuRendererClass.Software ? "llvmpipe" : "Test GPU", "test", null, rendererClass, "test",
                maxSize, maxSize, 4, 64, 1024, 1L << 27, 16, null, new HashSet<>());
        return GpuProbe.Result.of(info);
    }

    private static List<String> reference() throws IOException {
        try (InputStream stream = GpuLogicTest.class.getResourceAsStream("/dotnet-gpu-reference.txt")) {
            String text = ShaderSources.readUtf8(stream);
            List<String> lines = new ArrayList<>();
            for (String line : text.split("\n")) {
                if (!line.trim().isEmpty()) {
                    lines.add(line.trim());
                }
            }
            return lines;
        }
    }

    private static String line(String prefix) throws IOException {
        for (String line : reference()) {
            if (line.startsWith(prefix)) {
                return line;
            }
        }
        throw new AssertionError("missing " + prefix);
    }

    private static float[] bits(String line) {
        String[] parts = line.split(" ");
        float[] values = new float[16];
        for (int i = 0; i < 16; i++) {
            values[i] = Float.intBitsToFloat(Integer.parseInt(parts[i + 1]));
        }
        return values;
    }

    private static void assertClose(float[] expected, float[] actual) {
        for (int i = 0; i < 16; i++) {
            float tolerance = Math.max(4 * Math.ulp(expected[i]), 1e-6f);
            assertEquals("element " + i, expected[i], actual[i], tolerance);
        }
    }

    private static byte[] sha256(byte[] data) {
        try {
            return MessageDigest.getInstance("SHA-256").digest(data);
        } catch (Exception e) {
            throw new AssertionError(e);
        }
    }

    private static String toHex(byte[] bytes) {
        StringBuilder text = new StringBuilder();
        for (byte value : bytes) {
            text.append(String.format("%02x", value));
        }
        return text.toString();
    }
}
