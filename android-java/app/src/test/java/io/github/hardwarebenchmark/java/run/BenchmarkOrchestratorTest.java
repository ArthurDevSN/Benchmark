package io.github.hardwarebenchmark.java.run;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestEnvironments;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.LinuxHardware;
import io.github.hardwarebenchmark.java.device.LinuxPaths;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.report.Json;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;
import io.github.hardwarebenchmark.java.scoring.ScoringReferenceSet;
import io.github.hardwarebenchmark.java.storage.JvmStorageIo;
import io.github.hardwarebenchmark.java.storage.StorageIo;

import org.junit.Test;

import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.EnumSet;
import java.util.List;

/**
 * A short real run on the JVM (a few CPU, memory and storage tests; the GPU is not available off-device) through the
 * orchestrator, scoring and report writer. The report is written to build/xcheck/java-run.json, which the .NET
 * ReportSerializer reads back to check the integrity hash and recompute the scores.
 */
public final class BenchmarkOrchestratorTest {
    private static final RuntimeDescription RUNTIME = new RuntimeDescription("0.1.0", "JVM test runtime", "linux-x64", "X64", "X64",
            "HotSpot JIT", "test GC", true);

    private static final class FakePlatform implements BenchmarkPlatform {
        private final File storage;

        FakePlatform(File storage) {
            this.storage = storage;
        }

        @Override
        public HardwareSnapshot captureHardware() {
            HardwareSnapshot snapshot = new LinuxHardware(new LinuxPaths(new File("build/xcheck/sysfs-s24").getAbsolutePath()), new LinuxHardware.RuntimeIdentity(
                    "X64", "X64", RUNTIME.frameworkDescription, RUNTIME.runtimeIdentifier, null)).capture();
            snapshot.system.osName = "Android";
            snapshot.system.osVersion = "14 (API 34)";
            snapshot.system.deviceManufacturer = "samsung";
            snapshot.system.deviceModel = "SM-S928B";
            return snapshot;
        }

        @Override
        public HardwareSnapshot.PowerInfo readPowerState() {
            HardwareSnapshot.PowerInfo power = new HardwareSnapshot.PowerInfo();
            power.source = HardwareSnapshot.PowerSource.Battery;
            power.lowPowerMode = false;
            power.thermalState = HardwareSnapshot.OsThermalState.Nominal;
            return power;
        }

        @Override
        public EngineEnvironment detectEnvironment() {
            return TestEnvironments.mobile(4L << 30, new CacheSizes(64L << 10, 512L << 10, 12L << 20), storage);
        }

        @Override
        public HardwareSnapshot.StorageDeviceInfo resolveStorageDevice(String path) {
            HardwareSnapshot.StorageDeviceInfo device = new HardwareSnapshot.StorageDeviceInfo();
            device.model = "test disk";
            device.mediaType = HardwareSnapshot.StorageMediaType.Ssd;
            return device;
        }

        @Override
        public StorageIo storageIo() {
            return new JvmStorageIo();
        }

        @Override
        public RuntimeDescription runtime() {
            return RUNTIME;
        }

        @Override
        public boolean debuggerAttached() {
            return false;
        }
    }

    @Test
    public void shortRun_IsScored_Sealed_AndExportedInTheDotNetFormat() throws Exception {
        File xcheck = new File("build/xcheck");
        if (!new File(xcheck, "sysfs-s24").isDirectory()) {
            io.github.hardwarebenchmark.java.device.LinuxHardwareTest.writeGalaxyS24(new File(xcheck, "sysfs-s24"));
        }
        File storage = Files.createTempDirectory("hb-run-").toFile();
        ScoringModel scoring;
        try (InputStream stream = new FileInputStream(new File(System.getProperty("hb.repositoryRoot"), "src/HardwareBenchmark.Domain/Scoring/hbs-1.references.json"))) {
            scoring = new ScoringModel(ScoringReferenceSet.load(stream));
        }
        ReportSerializer.setUserDirectory(storage.getAbsolutePath());
        List<BenchmarkProgress> progress = new ArrayList<>();
        BenchmarkRequest request = new BenchmarkRequest(EnumSet.allOf(BenchmarkCategory.class), BenchmarkMode.Quick, GpuTestOptions.defaults(), false,
                null, Arrays.asList("cpu.st.integer", "cpu.mt.integer", "cpu.st.sha256", "gpu.scene.sprites", "gpu.compute.nbody", "mem.latency",
                        "storage.rnd4k.read.qd1"),
                "a note");
        BenchmarkRun run;
        try {
            run = new BenchmarkOrchestrator(new FakePlatform(storage), scoring, null).run(request, progress::add, new CancellationToken());
        } finally {
            ReportSerializer.setUserDirectory(null);
        }

        // Plan order: CPU, GPU, memory, storage; the GPU cannot be created on the JVM and is unsupported.
        List<String> ids = new ArrayList<>();
        for (TestResult test : run.tests) {
            ids.add(test.definition.id);
        }
        assertEquals(Arrays.asList("cpu.st.integer", "cpu.st.sha256", "cpu.mt.integer", "gpu.scene.sprites", "gpu.compute.nbody", "mem.latency",
                "storage.rnd4k.read.qd1"), ids);
        for (TestResult test : run.tests) {
            if (test.definition.category == BenchmarkCategory.Gpu) {
                assertEquals(TestOutcome.Unsupported, test.outcome);
                assertNotNull(test.outcomeMessage);
            } else if (test.definition.category == BenchmarkCategory.Storage) {
                // As in .NET: without a cache bypass (no O_DIRECT on this JVM file API) the I/O test runs but is not scored.
                assertEquals(test.definition.id + ": " + test.outcomeMessage, TestOutcome.Completed, test.outcome);
                assertTrue(test.info.get("cacheBypass"), test.info.get("cacheBypass").startsWith("none"));
                assertNull(test.score);
            } else {
                assertEquals(test.definition.id + ": " + test.outcomeMessage, TestOutcome.Completed, test.outcome);
                assertNotNull(test.definition.id + " validation=" + test.validation + " value=" + test.value(), test.score);
            }
        }
        assertEquals(RunStatus.Partial, run.status); // no GPU result
        assertNotNull(run.score(ScoreKind.CpuSingleCore));
        assertNotNull(run.score(ScoreKind.CpuMultiCore));
        assertNotNull(run.score(ScoreKind.Cpu));
        assertNotNull(run.score(ScoreKind.Memory));
        assertNull(run.score(ScoreKind.Gpu));
        assertTrue(run.score(ScoreKind.Overall).isPartial);
        assertTrue(run.conditions.warnings.contains("Running on battery: the power policy may limit performance."));
        assertEquals("samsung SM-S928B", run.device.name);
        assertEquals(BenchmarkProgress.Phase.Completed, progress.get(progress.size() - 1).phase);

        // The hash covers the content, not the notes or the device name.
        String hash = run.integrityHash;
        assertTrue(hash.matches("sha256:[0-9a-f]{64}"));
        run.notes = "another note";
        assertEquals(hash, ReportSerializer.computeIntegrityHash(run));
        run.tests.get(0).info.put("tampered", "yes");
        assertTrue(!hash.equals(ReportSerializer.computeIntegrityHash(run)));
        run.tests.get(0).info.remove("tampered");

        String document = ReportSerializer.write(Arrays.asList(run), "HardwareBenchmark Java test", run.finishedAtMillis);
        Json.Obj parsed = (Json.Obj) Json.parse(document);
        assertEquals("hb-report", parsed.getString("format"));
        Json.Obj first = (Json.Obj) parsed.getList("runs").get(0);
        assertEquals(hash, ReportSerializer.hashOf(first));
        assertTrue("the private directory is written as ~", !document.contains(storage.getAbsolutePath()));
        Files.write(new File(xcheck, "java-run.json").toPath(), document.getBytes(StandardCharsets.UTF_8));
        LinuxHardwareTestAccess.delete(storage);
    }

    /** Fixture helpers of the device tests, reachable from this package. */
    static final class LinuxHardwareTestAccess {
        static void delete(File file) {
            File[] children = file.listFiles();
            if (children != null) {
                for (File child : children) {
                    delete(child);
                }
            }
            file.delete();
        }
    }
}
