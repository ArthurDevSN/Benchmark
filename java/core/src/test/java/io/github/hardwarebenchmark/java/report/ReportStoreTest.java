package io.github.hardwarebenchmark.java.report;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.text.SimpleDateFormat;
import java.util.Arrays;
import java.util.Date;
import java.util.List;
import java.util.Locale;

import org.junit.After;
import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

/** The saved-report folder of the apps, and the user paths removed from what they store. */
public final class ReportStoreTest {
    @Rule
    public final TemporaryFolder folder = new TemporaryFolder();

    @After
    public void resetPaths() {
        ReportSerializer.setUserDirectory(null);
    }

    @Test
    public void save_NamesByStartTimeAndMode_WithoutOverwriting() throws Exception {
        ReportStore store = new ReportStore(new File(folder.getRoot(), "reports/nested"));
        assertTrue(store.list().isEmpty());
        BenchmarkRun run = new BenchmarkRun();
        run.startedAtMillis = 1_765_000_000_000L;
        run.finishedAtMillis = run.startedAtMillis + 4000;
        run.mode = BenchmarkMode.Quick;
        String stamp = new SimpleDateFormat("yyyyMMdd-HHmmss", Locale.ROOT).format(new Date(run.startedAtMillis));

        File first = store.save(run, "HardwareBenchmark Java test");
        File second = store.save(run, "HardwareBenchmark Java test");
        assertEquals("hb-java-" + stamp + "-quick.json", first.getName());
        assertEquals("hb-java-" + stamp + "-quick-2.json", second.getName());
        assertTrue(second.setLastModified(first.lastModified() + 2000));

        Json.Obj document = (Json.Obj) Json.parse(new String(Files.readAllBytes(first.toPath()), StandardCharsets.UTF_8));
        assertEquals("hb-report", document.getString("format"));
        assertEquals("HardwareBenchmark Java test", document.getString("generator"));
        assertEquals(1, document.getList("runs").size());

        // Newest first; temporary files and other names are not reports.
        assertTrue(new File(store.directory(), "hb-java-x.json.tmp").createNewFile());
        assertTrue(new File(store.directory(), "notes.txt").createNewFile());
        assertEquals(Arrays.asList(second, first), store.list());

        assertEquals(first, store.find(first.getName()));
        assertNull(store.find("missing.json"));
        assertNull(store.find("../" + first.getName()));

        ByteArrayOutputStream copy = new ByteArrayOutputStream();
        ReportStore.copy(first, copy);
        assertTrue(Arrays.equals(Files.readAllBytes(first.toPath()), copy.toByteArray()));
    }

    @Test
    public void reportNames_AreSafeFileNames() {
        for (String name : new String[] {"hb-java-20261215-125523-quick.json", "hb-20261215.json", "a.json", "x_y-z.1.json"}) {
            assertTrue(name, ReportStore.isReportName(name));
        }
        for (String name : new String[] {null, "", ".json", ".hidden.json", "../a.json", "a/b.json", "a\\b.json", "a.json.tmp", "a.txt",
                "relatório.json"}) {
            assertFalse(String.valueOf(name), ReportStore.isReportName(name));
        }
    }

    @Test
    public void userPaths_LinuxRules() {
        ReportSerializer.setUserPaths("/home/ana/", "ana", false);
        assertEquals("~/Benchmarks/StorageTest", ReportSerializer.redactUserPaths("/home/ana/Benchmarks/StorageTest"));
        assertEquals("/media/~/USB/HardwareBenchmark-StorageTest", ReportSerializer.redactUserPaths("/media/ana/USB/HardwareBenchmark-StorageTest"));
        assertEquals("/run/media/~/SD", ReportSerializer.redactUserPaths("/run/media/ana/SD"));
        // Linux paths keep their case: another directory is not the home directory.
        assertEquals("/HOME/ANA/x", ReportSerializer.redactUserPaths("/HOME/ANA/x"));
        assertEquals("/media/anabela/USB", ReportSerializer.redactUserPaths("/media/anabela/USB"));
    }

    @Test
    public void userPaths_WindowsAndMacIgnoreCase() {
        ReportSerializer.setUserPaths("C:\\Users\\Ana", "Ana", true);
        assertEquals("~\\AppData\\Local\\HardwareBenchmark and ~\\Desktop",
                ReportSerializer.redactUserPaths("c:\\users\\ana\\AppData\\Local\\HardwareBenchmark and C:\\USERS\\ANA\\Desktop"));
        ReportSerializer.setUserPaths("/Users/ana", "ana", true);
        assertEquals("~/Library and /Volumes/~", ReportSerializer.redactUserPaths("/users/Ana/Library and /Volumes/ANA"));
    }

    @Test
    public void userPaths_ShortValuesAreIgnored() {
        // As .NET: a home of three characters or fewer (a drive root) and a one-letter user name are not replaced.
        ReportSerializer.setUserPaths("C:\\", "a", true);
        assertEquals("C:\\Data /media/a/x", ReportSerializer.redactUserPaths("C:\\Data /media/a/x"));
        ReportSerializer.setUserPaths(null, null, false);
        assertEquals("/home/ana", ReportSerializer.redactUserPaths("/home/ana"));
        ReportSerializer.setUserDirectory("/data/user/0/io.github.hardwarebenchmark.java/files/");
        List<String> texts = Arrays.asList(ReportSerializer.redactUserPaths("/data/user/0/io.github.hardwarebenchmark.java/files/StorageTest"),
                ReportSerializer.redactUserPaths("/DATA/user/0/io.github.hardwarebenchmark.java/files"));
        assertEquals(Arrays.asList("~/StorageTest", "/DATA/user/0/io.github.hardwarebenchmark.java/files"), texts);
    }
}
