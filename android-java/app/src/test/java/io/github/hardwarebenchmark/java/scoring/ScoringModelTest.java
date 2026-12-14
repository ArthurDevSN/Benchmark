package io.github.hardwarebenchmark.java.scoring;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ThreadingMode;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import io.github.hardwarebenchmark.java.core.WorkloadClass;
import io.github.hardwarebenchmark.java.run.CategoryScore;

import org.junit.Test;

import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.EnumSet;
import java.util.List;

public final class ScoringModelTest {
    static ScoringReferenceSet references() throws IOException {
        File file = new File(System.getProperty("hb.repositoryRoot"), "src/HardwareBenchmark.Domain/Scoring/hbs-1.references.json");
        try (InputStream stream = new FileInputStream(file)) {
            return ScoringReferenceSet.load(stream);
        }
    }

    private static TestResult result(String id, String unit, MetricDirection direction, ScoreKind kind, double value) {
        TestDefinition definition = new TestDefinition(id, BenchmarkCategory.Cpu, id, unit, direction, WorkloadClass.Portable,
                ThreadingMode.SingleThread, kind, "test");
        TestResult result = new TestResult(definition);
        result.setSamples(new double[] {value, value, value});
        result.validation = ValidationStatus.Passed;
        return result;
    }

    @Test
    public void referenceSet_IsTheCalibratedHbs1File() throws IOException {
        ScoringReferenceSet set = references();
        assertEquals("HBS-1", set.modelVersion);
        assertEquals("HB-SUITE-1", set.suiteVersion);
        assertEquals(36, set.tests.size());
        assertTrue(set.isCalibrated());
        assertEquals("Mops/s", set.tests.get("cpu.st.integer@1").unit);
        assertNull("GPU tests have no reference in HBS-1", set.tests.get("gpu.scene.sprites@1"));
    }

    @Test
    public void testScore_IsTheRatioToTheReference() throws IOException {
        ScoringReferenceSet set = references();
        ScoringModel model = new ScoringModel(set);
        double integer = set.tests.get("cpu.st.integer@1").value;
        assertEquals(1000, model.scoreTest(result("cpu.st.integer", "Mops/s", MetricDirection.HigherIsBetter, ScoreKind.CpuSingleCore, integer)), 1e-9);
        assertEquals(2000, model.scoreTest(result("cpu.st.integer", "Mops/s", MetricDirection.HigherIsBetter, ScoreKind.CpuSingleCore, integer * 2)), 1e-9);

        // Lower is better: half the reference latency is twice the score.
        ScoringReferenceSet.ReferenceValue latency = set.tests.get("mem.latency@1");
        assertEquals(2000, model.scoreTest(result("mem.latency", latency.unit, MetricDirection.LowerIsBetter, ScoreKind.Memory, latency.value / 2)), 1e-9);

        // Another unit, a failed validation or an informational test are not scored.
        assertNull(model.scoreTest(result("cpu.st.integer", "ops/s", MetricDirection.HigherIsBetter, ScoreKind.CpuSingleCore, integer)));
        TestResult invalid = result("cpu.st.integer", "Mops/s", MetricDirection.HigherIsBetter, ScoreKind.CpuSingleCore, integer);
        invalid.validation = ValidationStatus.Failed;
        assertNull(model.scoreTest(invalid));
        assertNull(model.scoreTest(result("cpu.st.integer", "Mops/s", MetricDirection.HigherIsBetter, null, integer)));
        TestResult suppressed = result("cpu.st.integer", "Mops/s", MetricDirection.HigherIsBetter, ScoreKind.CpuSingleCore, integer);
        suppressed.scoreKindSuppressed = true;
        assertNull(model.scoreTest(suppressed));
    }

    @Test
    public void groups_AreGeometricMeans_WithMissingComponentsListed() throws IOException {
        ScoringReferenceSet set = references();
        ScoringModel model = new ScoringModel(set);
        List<TestResult> tests = new ArrayList<>();
        tests.add(result("cpu.st.integer", "Mops/s", MetricDirection.HigherIsBetter, ScoreKind.CpuSingleCore, set.tests.get("cpu.st.integer@1").value * 2));
        tests.add(result("cpu.st.aes", set.tests.get("cpu.st.aes@1").unit, MetricDirection.HigherIsBetter, ScoreKind.CpuSingleCore,
                set.tests.get("cpu.st.aes@1").value * 8));
        tests.add(TestResult.notExecuted(new TestDefinition("cpu.st.sort", BenchmarkCategory.Cpu, "Sort", "Melem/s", MetricDirection.HigherIsBetter,
                WorkloadClass.Portable, ThreadingMode.SingleThread, ScoreKind.CpuSingleCore, "sort"), TestOutcome.Failed, "boom"));

        List<CategoryScore> scores = model.computeScores(tests, BenchmarkMode.Standard, EnumSet.of(BenchmarkCategory.Cpu));
        assertEquals(2, scores.size()); // single-core group and overall (no multi-core group, so no CPU score)
        CategoryScore st = scores.get(0);
        assertEquals(ScoreKind.CpuSingleCore, st.kind);
        assertEquals(4000, st.value, 1e-9); // sqrt(2000 × 8000)
        assertTrue(st.isPartial);
        assertEquals(2, st.componentsIncluded);
        long expected = set.tests.keySet().stream().filter(k -> k.startsWith("cpu.st.")).count();
        assertEquals(expected, st.componentsExpected);
        assertTrue(st.notes.get(0).startsWith("Missing: cpu.st."));
        assertFalse(st.notes.get(0).contains("cpu.st.aes@1"));
        assertTrue(st.comparabilityKey.matches("HBS-1/CpuSingleCore/Standard/[0-9a-f]{12}"));

        CategoryScore overall = scores.get(1);
        assertEquals(ScoreKind.Overall, overall.kind);
        assertEquals(4000, overall.value, 1e-9);
        assertTrue(overall.isPartial);
        assertEquals("Missing groups: CpuMultiCore, Gpu, Memory, Storage", overall.notes.get(0));
        assertEquals(5, overall.componentsExpected);
        assertNotNull(tests.get(0).score);
        assertNull(tests.get(2).score);
    }

    @Test
    public void comparabilityKey_ListsTheParametersInOrdinalOrder() {
        TestResult result = result("mem.read.st", "GB/s", MetricDirection.HigherIsBetter, ScoreKind.Memory, 10);
        result.parameters.put("size", "64MiB");
        result.parameters.put("Pattern", "seq");
        assertEquals("mem.read.st@1|Pattern=seq|size=64MiB", ScoringModel.testComparabilityKey(result));
    }

    @Test
    public void expectedKinds_FollowTheTestIdPrefixes() {
        for (String[] pair : Arrays.asList(
                new String[] {"cpu.st.aes@1", "CpuSingleCore"}, new String[] {"cpu.mt.aes@1", "CpuMultiCore"},
                new String[] {"gpu.compute.nbody@1", "GpuCompute"}, new String[] {"gpu.scene.sprites@1", "Gpu"},
                new String[] {"mem.latency@1", "Memory"}, new String[] {"storage.seq.read@1", "Storage"})) {
            assertEquals(pair[1], ScoringModel.expectedKindOf(pair[0]).name());
        }
        assertNull(ScoringModel.expectedKindOf("other.test@1"));
    }
}
