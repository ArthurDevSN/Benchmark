package io.github.hardwarebenchmark.java.desktop.platform;

import static org.junit.Assert.assertArrayEquals;
import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNull;

import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuType;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CacheInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageMediaType;
import io.github.hardwarebenchmark.java.report.Json;

import java.io.ByteArrayOutputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

import org.junit.Test;

/** The Windows readers that run without Windows: firmware names, the processor topology buffer, WMI values. */
public final class WindowsHardwareParsersTest {
    @Test
    public void guestHypervisorFromTheFirmwareStrings() {
        assertEquals("Microsoft Hyper-V", WindowsHardware.guestHypervisor("Microsoft Corporation", "Virtual Machine"));
        assertEquals("VMware", WindowsHardware.guestHypervisor("VMware, Inc.", "VMware7,1"));
        assertEquals("VirtualBox", WindowsHardware.guestHypervisor("innotek GmbH", "VirtualBox"));
        assertEquals("KVM", WindowsHardware.guestHypervisor("QEMU", "Standard PC (Q35 + ICH9, 2009)"));
        assertNull(WindowsHardware.guestHypervisor("Microsoft Corporation", "Surface Pro 9"));
        assertNull(WindowsHardware.guestHypervisor(null, null));
    }

    /** A hybrid CPU: 2 performance cores with 2 threads, 4 efficiency cores, one package, four caches. */
    @Test
    public void topology_HybridCpu() {
        ByteArrayOutputStream data = new ByteArrayOutputStream();
        core(data, 1, 0b11L);
        core(data, 1, 0b1100L);
        for (int i = 0; i < 4; i++) {
            core(data, 0, 1L << (4 + i));
        }
        processorPackage(data);
        for (int i = 0; i < 6; i++) {
            cache(data, 1, 2, 49152);
            cache(data, 1, 1, 32768);
        }
        for (int i = 0; i < 3; i++) {
            cache(data, 2, 0, 1310720);
        }
        cache(data, 3, 0, 12582912);

        WindowsHardware.Topology topology = WindowsHardware.Topology.parse(data.toByteArray());
        assertEquals(Integer.valueOf(6), topology.cores);
        assertEquals(Integer.valueOf(1), topology.packages);
        assertEquals(8, topology.logical);
        assertEquals(Integer.valueOf(2), topology.performanceCores);
        assertEquals(Integer.valueOf(4), topology.efficiencyCores);
        List<String> caches = new ArrayList<>();
        for (CacheInfo cache : topology.caches) {
            caches.add("L" + cache.level + " " + cache.type + " " + cache.sizeBytes + " x" + cache.instances);
        }
        assertEquals(Arrays.asList("L1 Data 49152 x6", "L1 Instruction 32768 x6", "L2 Unified 1310720 x3", "L3 Unified 12582912 x1"), caches);
    }

    @Test
    public void topology_OneEfficiencyClass_HasNoHybridSplit() {
        ByteArrayOutputStream data = new ByteArrayOutputStream();
        for (int i = 0; i < 4; i++) {
            core(data, 0, 0b11L << (2 * i));
        }
        WindowsHardware.Topology topology = WindowsHardware.Topology.parse(data.toByteArray());
        assertEquals(Integer.valueOf(4), topology.cores);
        assertEquals(8, topology.logical);
        assertNull(topology.performanceCores);
        assertNull(topology.efficiencyCores);
        assertNull(topology.packages);
    }

    @Test
    public void topology_TruncatedOrEmpty_StopsSafely() {
        ByteArrayOutputStream data = new ByteArrayOutputStream();
        core(data, 0, 1L);
        core(data, 0, 2L);
        byte[] whole = data.toByteArray();
        WindowsHardware.Topology truncated = WindowsHardware.Topology.parse(Arrays.copyOf(whole, whole.length - 10));
        assertEquals(Integer.valueOf(1), truncated.cores);

        WindowsHardware.Topology empty = WindowsHardware.Topology.parse(new byte[0]);
        assertNull(empty.cores);
        assertEquals(Runtime.getRuntime().availableProcessors(), empty.logical);
        assertEquals(0, empty.caches.size());
    }

    @Test
    public void memoryTypes_GpuTypes_RegistrySizes() {
        assertEquals("DDR4", WindowsHardware.smbiosMemoryType(26.0));
        assertEquals("DDR5", WindowsHardware.smbiosMemoryType(34.0));
        assertEquals("LPDDR5", WindowsHardware.smbiosMemoryType(35.0));
        assertNull(WindowsHardware.smbiosMemoryType(0.0));
        assertNull(WindowsHardware.smbiosMemoryType(null));

        assertEquals(GpuType.Virtual, WindowsHardware.gpuType(0x1414, "Microsoft Basic Display Adapter", null)[0]);
        assertEquals(GpuType.Discrete, WindowsHardware.gpuType(0x1002, "AMD Radeon RX 7800 XT", 16L << 30)[0]);
        assertEquals(GpuType.Discrete, WindowsHardware.gpuType(0x10de, "NVIDIA GeForce MX450", 1L << 30)[0]);
        assertEquals(GpuType.Integrated, WindowsHardware.gpuType(0x8086, "Intel(R) Iris(R) Xe Graphics", 128L << 20)[0]);
        assertEquals(GpuType.Unknown, WindowsHardware.gpuType(null, "Display", null)[0]);

        // A QWORD arrives as a number; a REG_BINARY as its bytes, little-endian.
        assertEquals(Long.valueOf(8L << 30), WindowsHardware.registryBytes((double) (8L << 30)));
        assertEquals(Long.valueOf(8L << 30), WindowsHardware.registryBytes(Arrays.<Object>asList(0.0, 0.0, 0.0, 0.0, 2.0, 0.0, 0.0, 0.0)));
        assertEquals(Long.valueOf(1L << 31), WindowsHardware.registryBytes(Arrays.<Object>asList(0.0, 0.0, 0.0, 128.0)));
        assertNull(WindowsHardware.registryBytes(Arrays.<Object>asList(0.0, "x")));
        assertNull(WindowsHardware.registryBytes(0.0));
        assertNull(WindowsHardware.registryBytes("4294967296"));
    }

    @Test
    public void disks_FromGetPhysicalDisk() {
        assertEquals(17, WindowsHardware.busType("NVMe"));
        assertEquals(17, WindowsHardware.busType(17.0));
        assertEquals(11, WindowsHardware.busType(" SATA "));
        assertEquals(15, WindowsHardware.busType("File Backed Virtual"));
        assertEquals(0, WindowsHardware.busType("Fibre Channel"));
        assertEquals(0, WindowsHardware.busType(null));
        assertEquals(Boolean.TRUE, WindowsHardware.seekPenalty(3.0));
        assertEquals(Boolean.TRUE, WindowsHardware.seekPenalty("HDD"));
        assertEquals(Boolean.FALSE, WindowsHardware.seekPenalty("SSD"));
        assertEquals(Boolean.FALSE, WindowsHardware.seekPenalty(4.0));
        assertNull(WindowsHardware.seekPenalty(0.0));
        assertNull(WindowsHardware.seekPenalty("Unspecified"));

        StorageDeviceInfo nvme = WindowsHardware.describeDisk(disk("{\"FriendlyName\":\"Samsung SSD 980 PRO 1TB\",\"Manufacturer\":null,"
                + "\"BusType\":\"NVMe\",\"MediaType\":\"SSD\",\"Size\":1000204886016,\"DeviceId\":\"0\"}"), 0, new ArrayList<>());
        assertEquals("Samsung SSD 980 PRO 1TB", nvme.model);
        assertEquals(StorageMediaType.Nvme, nvme.mediaType);
        assertEquals("NVMe", nvme.interfaceName);
        assertEquals("\\\\.\\PhysicalDrive0", nvme.deviceName);
        assertEquals(Long.valueOf(1000204886016L), nvme.capacityBytes);
        assertNull(nvme.isRemovable);

        StorageDeviceInfo usb = WindowsHardware.describeDisk(disk("{\"FriendlyName\":\"Extreme SSD\",\"Manufacturer\":\"SanDisk\","
                + "\"BusType\":7,\"MediaType\":4,\"Size\":500107862016}"), 2, new ArrayList<>());
        assertEquals("SanDisk Extreme SSD", usb.model);
        assertEquals("SanDisk", usb.vendor);
        assertEquals(StorageMediaType.Ssd, usb.mediaType);
        assertEquals("USB", usb.interfaceName);
        assertEquals(Boolean.TRUE, usb.isRemovable);

        StorageDeviceInfo hyperV = WindowsHardware.describeDisk(disk("{\"FriendlyName\":\"Msft Virtual Disk\",\"Manufacturer\":\"Msft\","
                + "\"BusType\":\"SAS\",\"MediaType\":\"Unspecified\",\"Size\":137438953472}"), null, new ArrayList<>());
        assertEquals(StorageMediaType.Virtual, hyperV.mediaType);
        assertEquals("SAS", hyperV.interfaceName);
        assertNull(hyperV.deviceName);

        assertNull(WindowsHardware.meaningful("To Be Filled By O.E.M."));
        assertNull(WindowsHardware.meaningful("  default string "));
        assertNull(WindowsHardware.meaningful(" "));
        assertEquals("ASUSTeK COMPUTER INC.", WindowsHardware.meaningful(" ASUSTeK COMPUTER INC. "));
    }

    // ------------------------------------------------- SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX records

    private static void core(ByteArrayOutputStream out, int efficiencyClass, long mask) {
        ByteBuffer record = record(0, 48);
        record.put(9, (byte) efficiencyClass);
        record.putShort(30, (short) 1);
        record.putLong(32, mask);
        out.write(record.array(), 0, record.capacity());
    }

    private static void processorPackage(ByteArrayOutputStream out) {
        ByteBuffer record = record(3, 48);
        record.putShort(30, (short) 1);
        record.putLong(32, 0xFFL);
        out.write(record.array(), 0, record.capacity());
    }

    /** CACHE_RELATIONSHIP: Level, Associativity, LineSize, CacheSize, Type (0 unified, 1 instruction, 2 data). */
    private static void cache(ByteArrayOutputStream out, int level, int type, int size) {
        ByteBuffer record = record(2, 56);
        record.put(8, (byte) level);
        record.put(9, (byte) 8);
        record.putShort(10, (short) 64);
        record.putInt(12, size);
        record.putInt(16, type);
        out.write(record.array(), 0, record.capacity());
    }

    private static ByteBuffer record(int relationship, int size) {
        ByteBuffer record = ByteBuffer.allocate(size).order(ByteOrder.LITTLE_ENDIAN);
        record.putInt(0, relationship);
        record.putInt(4, size);
        return record;
    }

    private static Json.Obj disk(String json) {
        return (Json.Obj) Json.parse(json);
    }

    @Test
    public void recordHelpers_AreLittleEndian() {
        ByteBuffer record = record(2, 8);
        assertArrayEquals(new byte[] {2, 0, 0, 0, 8, 0, 0, 0}, record.array());
    }
}
