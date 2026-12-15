package io.github.hardwarebenchmark.java.storage;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.TestEnvironments;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import java.io.File;
import java.nio.file.Files;
import java.util.HashSet;
import java.util.Set;
import org.junit.Test;

public class StorageTest {
    @Test
    public void histogramPercentilesStayWithinTheBucketError() {
        LatencyHistogram histogram = new LatencyHistogram();
        for (long v = 1; v <= 100_000; v++) {
            histogram.record(v * 1000);
        }
        assertEquals(50_000_000, histogram.percentile(50), 50_000_000 * 0.035);
        assertEquals(99_000_000, histogram.percentile(99), 99_000_000 * 0.035);
        assertEquals(100_000_000, histogram.maxNanoseconds);
        assertEquals(50_000_500, histogram.meanNanoseconds(), 1);
    }

    @Test
    public void reserveFollowsTheDotNetRule() {
        assertEquals(512L << 20, StorageSession.reserveBytes(4L << 30));
        assertEquals(10L << 30, StorageSession.reserveBytes(1L << 40));
        assertEquals((128L << 30) / 20, StorageSession.reserveBytes(128L << 30));
    }

    @Test
    public void runsEveryStorageTestAndDeletesItsFiles() throws Exception {
        File root = Files.createTempDirectory("hb-storage-test").toFile();
        try {
            ExecutionProfile profile = ExecutionProfile.forTests(2);
            EngineEnvironment environment = TestEnvironments.mobile(4L << 30, CacheSizes.UNKNOWN, root);
            try (StorageTestCatalog.Plan plan = StorageTestCatalog.create(profile, environment, new JvmStorageIo(), true, null)) {
                assertTrue(plan.session.availability().reason, plan.session.availability().supported);
                Set<String> ids = new HashSet<>();
                for (BenchmarkTest test : plan.tests) {
                    assertTrue(ids.add(test.definition().id));
                    TestResult result = test.run(TestEnvironments.context(profile, environment));
                    assertEquals(test.definition().id + ": " + result.outcomeMessage, TestOutcome.Completed, result.outcome);
                    assertEquals(test.definition().id + ": " + result.validationMessage, ValidationStatus.Passed, result.validation);
                    assertTrue(test.definition().id, result.value() > 0);
                    // Without cache bypass nothing is scored, as in the .NET engine.
                    assertNull(result.scoreKind());
                    assertFalse(result.warnings.isEmpty());
                }
                assertEquals(9, ids.size());
                assertTrue(plan.session.bytesWritten() <= plan.session.writeBudgetBytes);
            }
            String[] left = new File(root, StorageSession.FOLDER_NAME).list();
            assertTrue(left == null || left.length == 0);
        } finally {
            File[] files = root.listFiles();
            if (files != null) {
                for (File file : files) {
                    //noinspection ResultOfMethodCallIgnored
                    file.delete();
                }
            }
            //noinspection ResultOfMethodCallIgnored
            root.delete();
        }
    }
}
