package io.github.hardwarebenchmark.java.desktop.platform;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNull;

import java.io.File;
import java.util.Collections;
import java.util.HashMap;
import java.util.Map;

import org.junit.Test;

/** Hypervisor names, data folders and the macOS command outputs. */
public final class DesktopPlatformParsersTest {
    @Test
    public void hypervisors_FromSystemd() {
        assertEquals("KVM", Hypervisors.fromSystemd("kvm"));
        assertEquals("KVM", Hypervisors.fromSystemd("amazon"));
        assertEquals("KVM", Hypervisors.fromSystemd("google"));
        assertEquals("QEMU (TCG)", Hypervisors.fromSystemd("qemu"));
        assertEquals("Microsoft Hyper-V", Hypervisors.fromSystemd("microsoft"));
        assertEquals("VMware", Hypervisors.fromSystemd("VMware"));
        assertEquals("VirtualBox", Hypervisors.fromSystemd("oracle"));
        assertEquals("Xen", Hypervisors.fromSystemd("xen"));
        assertNull(Hypervisors.fromSystemd("none"));
        assertNull(Hypervisors.fromSystemd("wsl"));
    }

    @Test
    public void hypervisors_FromFirmware() {
        assertEquals("KVM", Hypervisors.fromFirmware("QEMU", "Standard PC (Q35 + ICH9, 2009)"));
        assertEquals("KVM", Hypervisors.fromFirmware("Amazon EC2", "m7i.large"));
        assertEquals("VirtualBox", Hypervisors.fromFirmware("innotek GmbH", "VirtualBox"));
        assertEquals("VMware", Hypervisors.fromFirmware("VMware, Inc.", "VMware20,1"));
        assertEquals("Microsoft Hyper-V", Hypervisors.fromFirmware("Microsoft Corporation", "Virtual Machine"));
        assertNull(Hypervisors.fromFirmware("Microsoft Corporation", "Surface Laptop 5"));
        assertNull(Hypervisors.fromFirmware("Dell Inc.", "XPS 15 9520"));
        assertNull(Hypervisors.fromFirmware(null, null));
    }

    @Test
    public void localApplicationData_AsDotNet() {
        Map<String, String> windows = new HashMap<>();
        windows.put("LOCALAPPDATA", "D:\\Profiles\\ana\\AppData\\Local");
        assertEquals("D:\\Profiles\\ana\\AppData\\Local",
                DesktopPaths.localApplicationData(HostOs.WINDOWS, windows, "C:\\Users\\ana").getPath());
        assertEquals(new File("C:\\Users\\ana", "AppData\\Local").getPath(),
                DesktopPaths.localApplicationData(HostOs.WINDOWS, Collections.<String, String>emptyMap(), "C:\\Users\\ana").getPath());

        assertEquals(new File("/Users/ana/Library/Application Support"),
                DesktopPaths.localApplicationData(HostOs.MACOS, Collections.<String, String>emptyMap(), "/Users/ana"));

        Map<String, String> xdg = new HashMap<>();
        xdg.put("XDG_DATA_HOME", "/data/xdg");
        assertEquals(new File("/data/xdg"), DesktopPaths.localApplicationData(HostOs.LINUX, xdg, "/home/ana"));
        // .NET ignores a relative XDG_DATA_HOME.
        xdg.put("XDG_DATA_HOME", "relative/dir");
        assertEquals(new File("/home/ana/.local/share"), DesktopPaths.localApplicationData(HostOs.LINUX, xdg, "/home/ana"));
        assertEquals(new File("/home/ana/.local/share"),
                DesktopPaths.localApplicationData(HostOs.OTHER_UNIX, Collections.<String, String>emptyMap(), "/home/ana"));
    }

    @Test
    public void hostOs_FromTheOsName() {
        assertEquals(HostOs.WINDOWS, HostOs.detect("Windows 11"));
        assertEquals(HostOs.MACOS, HostOs.detect("Mac OS X"));
        assertEquals(HostOs.LINUX, HostOs.detect("Linux"));
        assertEquals(HostOs.OTHER_UNIX, HostOs.detect("FreeBSD"));
    }

    @Test
    public void mac_Sysctl() {
        Map<String, String> values = MacHardware.parseSysctl("hw.memsize: 17179869184\n"
                + "machdep.cpu.brand_string: Apple M2 Pro\n"
                + "hw.perflevel0.physicalcpu: 8\n"
                + "hw.optional.arm.FEAT_DotProd: 1\n"
                + "kern.osproductversion: 14.5\n"
                + "this line: is not a sysctl\n"
                + ": nothing\n"
                + "hw.cachelinesize: 128\n");
        assertEquals("17179869184", values.get("hw.memsize"));
        assertEquals("Apple M2 Pro", values.get("machdep.cpu.brand_string"));
        assertEquals("1", values.get("hw.optional.arm.FEAT_DotProd"));
        assertEquals("14.5", values.get("kern.osproductversion"));
        assertEquals("128", values.get("hw.cachelinesize"));
        assertEquals(6, values.size());
        assertEquals(0, MacHardware.parseSysctl(null).size());
    }

    @Test
    public void mac_VmStat() {
        Map<String, Long> pages = MacHardware.vmStat("Mach Virtual Memory Statistics: (page size of 16384 bytes)\n"
                + "Pages free:                               12345.\n"
                + "Pages active:                            234567.\n"
                + "Pages inactive:                          230000.\n"
                + "Pages speculative:                         1234.\n"
                + "Pages wired down:                         98765.\n"
                + "\"Translation faults\":                 123456789.\n");
        assertEquals(Long.valueOf(12345), pages.get("Pages free"));
        assertEquals(Long.valueOf(230000), pages.get("Pages inactive"));
        assertEquals(Long.valueOf(98765), pages.get("Pages wired down"));
        assertEquals(Long.valueOf(123456789), pages.get("Translation faults"));
        assertNull(pages.get("Mach Virtual Memory Statistics"));
        assertEquals(0, MacHardware.vmStat(null).size());
    }

    @Test
    public void mac_GpuVendorAndMemory() {
        assertEquals("Apple", MacHardware.vendorFromName("Apple M2 Pro"));
        assertEquals("AMD", MacHardware.vendorFromName("AMD Radeon Pro 5500M"));
        assertEquals("Intel", MacHardware.vendorFromName("Intel UHD Graphics 630"));
        assertEquals("NVIDIA", MacHardware.vendorFromName("NVIDIA GeForce GT 750M"));
        assertNull(MacHardware.vendorFromName("Display adapter"));
        assertNull(MacHardware.vendorFromName(null));

        assertEquals(Long.valueOf(1536L << 20), MacHardware.megabytes("1536 MB"));
        assertEquals(Long.valueOf(8L << 30), MacHardware.megabytes("8 GB"));
        assertEquals(Long.valueOf(3L << 29), MacHardware.megabytes("1.5 GB"));
        assertNull(MacHardware.megabytes("Dynamic, Max"));
        assertNull(MacHardware.megabytes(null));
    }
}
