package io.github.hardwarebenchmark.java.desktop.platform;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.List;
import java.util.Map;

import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

/** Property lists as diskutil and ioreg print them. */
public final class PlistTest {
    @Rule
    public final TemporaryFolder folder = new TemporaryFolder();

    private static final String DISKUTIL = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n"
            + "<plist version=\"1.0\">\n"
            + "<dict>\n"
            + "\t<key>APFSPhysicalStores</key>\n"
            + "\t<array>\n"
            + "\t\t<dict>\n"
            + "\t\t\t<key>APFSPhysicalStore</key>\n"
            + "\t\t\t<string>disk0s2</string>\n"
            + "\t\t</dict>\n"
            + "\t</array>\n"
            + "\t<key>Size</key>\n"
            + "\t<integer>494384795648</integer>\n"
            + "\t<key>SolidState</key>\n"
            + "\t<true/>\n"
            + "\t<key>WholeDisk</key>\n"
            + "\t<false/>\n"
            + "\t<key>Ratio</key>\n"
            + "\t<real>2.75</real>\n"
            + "\t<key>Unsigned</key>\n"
            + "\t<integer>18446744073709551615</integer>\n"
            + "\t<key>Model</key>\n"
            + "\t<data>QXBwbGUgU1NEIEFQMDUxMlEAAA==</data>\n"
            + "\t<key>Blank</key>\n"
            + "\t<string>   </string>\n"
            + "</dict>\n"
            + "</plist>\n";

    @Test
    public void readsTheValuesDiskutilPrints() {
        // The DOCTYPE names Apple's DTD: the parser must not fetch it.
        Map<String, Object> info = Plist.dict(Plist.parse(DISKUTIL));
        List<Object> stores = Plist.array(info.get("APFSPhysicalStores"));
        assertEquals(1, stores.size());
        assertEquals("disk0s2", Plist.string(Plist.dict(stores.get(0)), "APFSPhysicalStore"));
        assertEquals(Long.valueOf(494384795648L), Plist.number(info, "Size"));
        assertEquals(Boolean.TRUE, Plist.bool(info, "SolidState"));
        assertEquals(Boolean.FALSE, Plist.bool(info, "WholeDisk"));
        assertEquals(Long.valueOf(2), Plist.number(info, "Ratio"));
        // Unsigned 64-bit values wrap as two's complement.
        assertEquals(Long.valueOf(-1), Plist.number(info, "Unsigned"));
        // IOKit names are NUL-terminated data.
        assertEquals("Apple SSD AP0512Q", Plist.string(info, "Model"));
        assertNull(Plist.string(info, "Blank"));
        assertNull(Plist.string(info, "Missing"));
        assertNull(Plist.number(info, "Model"));
        assertNull(Plist.bool(info, "Size"));
    }

    @Test
    public void textThatIsNotAPropertyList_GivesNull() {
        assertNull(Plist.parse(null));
        assertNull(Plist.parse(""));
        assertNull(Plist.parse("diskutil: could not find disk: disk9"));
        assertNull(Plist.parse("<plist version=\"1.0\"></plist>"));
        assertTrue(Plist.dict(null).isEmpty());
        assertTrue(Plist.array("text").isEmpty());
    }

    @Test
    public void externalEntitiesAreNotRead() throws Exception {
        File secret = folder.newFile("secret.txt");
        Files.write(secret.toPath(), "SECRET-CONTENT".getBytes(StandardCharsets.UTF_8));
        String xml = "<?xml version=\"1.0\"?>\n<!DOCTYPE plist [<!ENTITY leak SYSTEM \"" + secret.toURI() + "\">]>\n"
                + "<plist version=\"1.0\"><dict><key>Name</key><string>&leak;</string></dict></plist>";
        Object parsed = Plist.parse(xml);
        String name = parsed == null ? null : Plist.string(Plist.dict(parsed), "Name");
        assertFalse(String.valueOf(name), name != null && name.contains("SECRET"));
    }
}
