package io.github.hardwarebenchmark.java.storage;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.TestEnvironments;
import io.github.hardwarebenchmark.java.gpu.GpuResolution;

import java.io.File;

import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

/** The storage options of the desktop and iOS apps (folder, file size, cache bypass) and the GPU resolution names. */
public final class StorageOptionsTest {
    @Rule
    public final TemporaryFolder folder = new TemporaryFolder();

    @Test
    public void defaults_AndBlankFolders() {
        StorageTestOptions defaults = StorageTestOptions.defaults();
        assertNull(defaults.targetDirectory);
        assertNull(defaults.fileSizeBytes);
        assertTrue(defaults.useDirectIo);
        assertNull(new StorageTestOptions("  ", null, false).targetDirectory);
        assertFalse(StorageTestOptions.withDirectIo(false).useDirectIo);
    }

    @Test
    public void customFolderAndSize() throws Exception {
        File target = folder.newFolder("usb");
        ExecutionProfile profile = ExecutionProfile.forTests(2);
        EngineEnvironment desktop = new EngineEnvironment(false, 4, 8L << 30, 4L << 30, CacheSizes.UNKNOWN, Runtime.getRuntime().maxMemory(),
                folder.newFolder("data"), 4096);
        try (StorageSession session = new StorageSession(profile, desktop, new JvmStorageIo(),
                new StorageTestOptions(target.getPath(), 130L << 20, true), null)) {
            assertTrue(session.customTarget);
            assertEquals(new File(target.getAbsoluteFile(), StorageSession.CUSTOM_FOLDER_NAME), session.directory);
            // Rounded down to 4 MiB.
            assertEquals(128L << 20, session.fileSizeBytes);
        }
        try (StorageSession session = new StorageSession(profile, desktop, new JvmStorageIo(), new StorageTestOptions(null, 1L << 20, true), null)) {
            assertFalse(session.customTarget);
            assertEquals(new File(desktop.storageDirectory, StorageSession.FOLDER_NAME), session.directory);
            assertEquals(StorageSession.MINIMUM_FILE_SIZE_BYTES, session.fileSizeBytes);
        }
        // Phones and tablets keep their cap.
        EngineEnvironment mobile = TestEnvironments.mobile(4L << 30, CacheSizes.UNKNOWN, folder.newFolder("mobile"));
        try (StorageSession session = new StorageSession(profile, mobile, new JvmStorageIo(), new StorageTestOptions(null, 1L << 30, true), null)) {
            assertEquals(StorageSession.MOBILE_MAX_FILE_SIZE_BYTES, session.fileSizeBytes);
        }
    }

    @Test
    public void gpuResolutionNames_AsTheDotNetTryParse() {
        assertEquals(GpuResolution.Uhd4K, GpuResolution.parse("4k"));
        assertEquals(GpuResolution.Uhd8K, GpuResolution.parse("8K"));
        assertEquals(GpuResolution.FullHd1080, GpuResolution.parse("1080P"));
        assertEquals(GpuResolution.Hd720, GpuResolution.parse("hd720"));
        assertNull(GpuResolution.parse("1920x1080"));
        assertNull(GpuResolution.parse(null));
    }
}
