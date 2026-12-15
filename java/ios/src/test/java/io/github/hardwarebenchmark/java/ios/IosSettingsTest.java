package io.github.hardwarebenchmark.java.ios;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;

public class IosSettingsTest {
    @Rule
    public TemporaryFolder folder = new TemporaryFolder();

    @Test
    public void valuesSurviveARestart() throws IOException {
        File file = new File(folder.newFolder("data"), "nested/settings.properties");
        IosSettings settings = new IosSettings(file);
        assertNull(settings.get("mode"));
        assertTrue(settings.getBoolean("category.Cpu", true));
        settings.put("mode", "Extended");
        settings.put("category.Cpu", "false");
        settings.save();
        assertTrue(file.isFile());
        assertFalse(new File(file.getPath() + ".new").exists());

        IosSettings reloaded = new IosSettings(file);
        assertEquals("Extended", reloaded.get("mode"));
        assertFalse(reloaded.getBoolean("category.Cpu", true));
        reloaded.put("mode", null);
        reloaded.save();
        assertNull(new IosSettings(file).get("mode"));
    }

    @Test
    public void anUnreadableFileGivesTheDefaults() throws IOException {
        File file = folder.newFile("settings.properties");
        try (OutputStream output = new FileOutputStream(file)) {
            // A malformed \\u escape makes Properties.load fail.
            output.write("mode=\\u12".getBytes("ISO-8859-1"));
        }
        IosSettings settings = new IosSettings(file);
        assertNull(settings.get("mode"));
        assertTrue(settings.getBoolean("storage.directIo", true));
    }
}
