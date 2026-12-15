package io.github.hardwarebenchmark.java.device;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.report.Json;

import org.junit.After;
import org.junit.Test;

import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;

/**
 * CPU topology, ARM features, GPU, memory and storage of a phone read from a fixture /proc and /sys tree, mirroring
 * the .NET LinuxMobileHardwareTests (layout of a Snapdragon 8 Gen 3, Galaxy S24 Ultra). The full fixture is also
 * written to build/xcheck so that the .NET provider can read the very same tree for a side-by-side comparison.
 */
public final class LinuxHardwareTest {
    private static final LinuxHardware.RuntimeIdentity RUNTIME = new LinuxHardware.RuntimeIdentity("X64", "X64", "test runtime", "test-rid", null);

    private final File root;

    public LinuxHardwareTest() throws IOException {
        root = Files.createTempDirectory("hb-sysfs-").toFile();
    }

    @After
    public void deleteFixture() {
        delete(root);
    }

    @Test
    public void snapdragon_CoresNumberedWithinEachCluster_CountAsEightPhysicalCores() throws IOException {
        int[][] cpus = {{0, 0, 314}, {0, 1, 314}, {1, 0, 773}, {1, 1, 773}, {1, 2, 773}, {2, 0, 900}, {2, 1, 900}, {3, 0, 1024}};
        for (int i = 0; i < cpus.length; i++) {
            writeCpu(root, i, 0, cpus[i][0], cpus[i][1], cpus[i][2]);
        }
        writeArmCpuInfo(root, cpus.length);

        HardwareSnapshot.CpuInfo cpu = capture(root).cpu;

        assertEquals(Integer.valueOf(8), cpu.physicalCores);
        assertEquals(8, cpu.logicalProcessors);
        assertEquals(Integer.valueOf(1), cpu.packages);
        assertEquals(Integer.valueOf(6), cpu.performanceCores);
        assertEquals(Integer.valueOf(2), cpu.efficiencyCores);
    }

    @Test
    public void smtSiblings_InTheSameCluster_StillCountAsOneCore() throws IOException {
        StringBuilder cpuinfo = new StringBuilder();
        for (int i = 0; i < 8; i++) {
            writeCpu(root, i, 0, i % 4 / 2, i % 4, null);
            cpuinfo.append("processor\t: ").append(i).append("\nvendor_id\t: GenuineIntel\nmodel name\t: Test CPU\nflags\t\t: fpu sse2 aes avx2\n\n");
        }
        write(root, "proc/cpuinfo", cpuinfo.toString());

        HardwareSnapshot.CpuInfo cpu = capture(root).cpu;

        assertEquals(Integer.valueOf(4), cpu.physicalCores);
        assertTrue(cpu.instructionSets.contains("AES-NI"));
    }

    @Test
    public void armAesFeature_IsNamedArmv8Aes_NotTheX86AesNi() throws IOException {
        writeCpu(root, 0, 0, 0, 0, null);
        writeArmCpuInfo(root, 1);

        HardwareSnapshot.CpuInfo cpu = capture(root).cpu;

        assertTrue(cpu.instructionSets.contains("ARMv8 AES"));
        assertTrue(cpu.instructionSets.contains("ARMv8 PMULL"));
        assertFalse(cpu.instructionSets.contains("AES-NI"));
    }

    @Test
    public void systemOnChipGpu_WithoutDrm_IsNamedFromItsDriver() throws IOException {
        String[][] cases = {
            {"sys/class/kgsl/kgsl-3d0/gpu_model", "Adreno750v2", "Qualcomm Adreno 750", "Qualcomm"},
            {"sys/class/misc/mali0/device/gpuinfo", "Mali-G715 10 cores r0p0 0xA862", "Arm Mali-G715 MC10", "Arm"},
        };
        for (String[] item : cases) {
            File fixture = Files.createTempDirectory("hb-sysfs-gpu-").toFile();
            try {
                writeCpu(fixture, 0, 0, 0, 0, null);
                writeArmCpuInfo(fixture, 1);
                write(fixture, item[0], item[1] + "\n");

                List<HardwareSnapshot.GpuInfo> gpus = capture(fixture).gpus;

                assertEquals(1, gpus.size());
                assertEquals(item[2], gpus.get(0).name);
                assertEquals(item[3], gpus.get(0).vendor);
                assertEquals(HardwareSnapshot.GpuType.Integrated, gpus.get(0).type);
            } finally {
                delete(fixture);
            }
        }
    }

    @Test
    public void noGpuDriverReadable_LeavesTheGpuListEmpty() throws IOException {
        writeCpu(root, 0, 0, 0, 0, null);
        writeArmCpuInfo(root, 1);

        assertTrue(capture(root).gpus.isEmpty());
    }

    @Test
    public void galaxyS24Fixture_IsDescribedCompletely_AndExportedForTheDotNetComparison() throws IOException {
        File fixture = new File("build/xcheck/sysfs-s24");
        delete(fixture);
        writeGalaxyS24(fixture);

        HardwareSnapshot snapshot = capture(fixture);
        HardwareSnapshot.CpuInfo cpu = snapshot.cpu;
        assertEquals("ARM", cpu.vendor);
        assertEquals("SM8650 (2× Cortex-A520 + 5× Cortex-A720 + 1× Cortex-X4)", cpu.model);
        assertEquals("Implementer 0x41, Part 0xd80, Variant 0x2, Revision 1", cpu.identification);
        assertEquals(Integer.valueOf(8), cpu.physicalCores);
        assertEquals(Integer.valueOf(6), cpu.performanceCores);
        assertEquals(Double.valueOf(3398.4), cpu.maxFrequencyMHz);
        assertEquals(4, cpu.caches.size());
        assertEquals("Qualcomm Adreno 750", snapshot.gpus.get(0).name);
        assertEquals(Long.valueOf(11_766_288L * 1024), snapshot.memory.totalBytes);
        assertEquals("CPU governor: walt", snapshot.power.powerMode);
        assertEquals(HardwareSnapshot.PowerSource.Ac, snapshot.power.source);
        assertEquals(1, snapshot.storage.size());
        assertEquals(HardwareSnapshot.StorageMediaType.Ufs, snapshot.storage.get(0).mediaType);
        assertEquals("6.1.75-android14-11-g1a2b3c4d5e6f", snapshot.system.kernelVersion);

        CacheSizes caches = new LinuxHardware(new LinuxPaths(fixture.getAbsolutePath()), RUNTIME).readCacheSizes();
        assertEquals(Long.valueOf(64 * 1024), caches.l1DataBytes);
        assertEquals(Long.valueOf(512 * 1024), caches.l2Bytes);
        assertEquals(Long.valueOf(12L << 20), caches.l3Bytes);

        // Side-by-side with the .NET provider: build/xcheck/java-hardware.json.
        DeviceIdentity identity = DeviceIdentity.create(snapshot);
        Json.Obj export = new Json.Obj()
                .add("fingerprint", identity.fingerprint)
                .add("name", identity.name)
                .add("cpu", snapshot.cpu.toJson())
                .add("gpus", HardwareSnapshot.list(snapshot.gpus))
                .add("memory", snapshot.memory.toJson())
                .add("storage", HardwareSnapshot.list(snapshot.storage))
                .add("power", snapshot.power.toJson())
                .add("diagnostics", new ArrayList<Object>(snapshot.diagnostics));
        Files.write(new File("build/xcheck/java-hardware.json").toPath(), Json.write(export).getBytes(StandardCharsets.UTF_8));
    }

    private static HardwareSnapshot capture(File fixture) {
        return new LinuxHardware(new LinuxPaths(fixture.getAbsolutePath()), RUNTIME).capture();
    }

    /** Snapdragon 8 Gen 3 for Galaxy: 2× A520 + 3× A720 + 2× A720 + 1× X4, Adreno 750, UFS 4.0, 12 GB. */
    public static void writeGalaxyS24(File fixture) throws IOException {
        int[][] topology = {{0, 0, 325}, {0, 1, 325}, {1, 0, 830}, {1, 1, 830}, {1, 2, 830}, {2, 0, 870}, {2, 1, 870}, {3, 0, 1024}};
        long[] maxKhz = {2265600, 2265600, 3148800, 3148800, 3148800, 2956800, 2956800, 3398400};
        long[] curKhz = {1017600, 1017600, 1555200, 1555200, 1555200, 1305600, 1305600, 2054400};
        String[] parts = {"0xd80", "0xd80", "0xd81", "0xd81", "0xd81", "0xd81", "0xd81", "0xd82"};
        String[] variants = {"0x2", "0x2", "0x0", "0x0", "0x0", "0x0", "0x0", "0x0"};
        StringBuilder cpuinfo = new StringBuilder();
        for (int i = 0; i < 8; i++) {
            writeCpu(fixture, i, 0, topology[i][0], topology[i][1], topology[i][2]);
            String dir = "sys/devices/system/cpu/cpu" + i;
            write(fixture, dir + "/cpufreq/cpuinfo_max_freq", maxKhz[i] + "\n");
            write(fixture, dir + "/cpufreq/scaling_cur_freq", curKhz[i] + "\n");
            write(fixture, dir + "/cpufreq/scaling_governor", "walt\n");
            String l2Shared = i < 2 ? "0-1" : i < 5 ? Integer.toString(i) : Integer.toString(i);
            writeCache(fixture, i, 0, 1, "Data", "64K", Integer.toString(i));
            writeCache(fixture, i, 1, 1, "Instruction", "64K", Integer.toString(i));
            writeCache(fixture, i, 2, 2, "Unified", "512K", l2Shared);
            writeCache(fixture, i, 3, 3, "Unified", "12288K", "0-7");
            cpuinfo.append("processor\t: ").append(i)
                    .append("\nBogoMIPS\t: 38.40\nFeatures\t: fp asimd evtstrm aes pmull sha1 sha2 crc32 atomics fphp asimdhp cpuid asimdrdm jscvt fcma lrcpc dcpop sha3 sm3 sm4 asimddp sha512 asimdfhm dit uscat ilrcpc flagm ssbs sb paca pacg dcpodp flagm2 frint i8mm bf16 bti\n")
                    .append("CPU implementer\t: 0x41\nCPU architecture: 8\nCPU variant\t: ").append(variants[i])
                    .append("\nCPU part\t: ").append(parts[i]).append("\nCPU revision\t: 1\n\n");
        }
        write(fixture, "proc/cpuinfo", cpuinfo.toString());
        write(fixture, "sys/devices/system/cpu/present", "0-7\n");
        write(fixture, "sys/devices/soc0/machine", "SM8650\n");
        write(fixture, "proc/meminfo", "MemTotal:       11766288 kB\nMemFree:          512000 kB\nMemAvailable:    5120000 kB\n");
        write(fixture, "sys/class/kgsl/kgsl-3d0/gpu_model", "Adreno750v2\n");
        write(fixture, "proc/uptime", "12345.67 98765.43\n");
        write(fixture, "proc/sys/kernel/osrelease", "6.1.75-android14-11-g1a2b3c4d5e6f\n");
        write(fixture, "sys/firmware/devicetree/base/model", "Qualcomm Technologies, Inc. Pineapple QRD\u0000");
        write(fixture, "sys/class/power_supply/battery/type", "Battery\n");
        write(fixture, "sys/class/power_supply/battery/status", "Charging\n");
        write(fixture, "sys/class/power_supply/usb/type", "USB\n");
        write(fixture, "sys/class/power_supply/usb/online", "1\n");
        // UFS disk: /sys/block/sda links into the UFS host controller, as on the phone.
        String disk = "sys/devices/platform/soc/1d84000.ufshc/host0/target0:0:0/0:0:0:0/block/sda";
        write(fixture, disk + "/size", "500170752\n");
        write(fixture, disk + "/removable", "0\n");
        write(fixture, disk + "/queue/rotational", "0\n");
        write(fixture, disk + "/device/model", "KLUFG8RHGB-B0E1\n");
        write(fixture, disk + "/device/vendor", "SAMSUNG \n");
        write(fixture, disk + "/sda34/partition", "34\n");
        new File(fixture, "sys/block").mkdirs();
        Files.createSymbolicLink(new File(fixture, "sys/block/sda").toPath(), new File(fixture, disk).getAbsoluteFile().toPath());
        write(fixture, "proc/self/mountinfo",
                "1 0 253:5 / / ro,relatime shared:1 - erofs /dev/block/dm-5 ro\n"
                        + "40 1 259:2 / /data rw,nosuid,nodev,noatime shared:30 - f2fs /dev/block/sda34 rw,lazytime\n");
    }

    private static void writeCache(File fixture, int cpu, int index, int level, String type, String size, String shared) throws IOException {
        String dir = "sys/devices/system/cpu/cpu" + cpu + "/cache/index" + index;
        write(fixture, dir + "/level", level + "\n");
        write(fixture, dir + "/type", type + "\n");
        write(fixture, dir + "/size", size + "\n");
        write(fixture, dir + "/shared_cpu_list", shared + "\n");
    }

    static void writeCpu(File fixture, int index, int pkg, int cluster, int core, Integer capacity) throws IOException {
        String dir = "sys/devices/system/cpu/cpu" + index;
        write(fixture, dir + "/topology/physical_package_id", pkg + "\n");
        write(fixture, dir + "/topology/cluster_id", cluster + "\n");
        write(fixture, dir + "/topology/core_id", core + "\n");
        if (capacity != null) {
            write(fixture, dir + "/cpu_capacity", capacity + "\n");
        }
    }

    static void writeArmCpuInfo(File fixture, int count) throws IOException {
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < count; i++) {
            text.append("processor\t: ").append(i)
                    .append("\nBogoMIPS\t: 38.40\nFeatures\t: fp asimd evtstrm aes pmull sha1 sha2 crc32 atomics\nCPU implementer\t: 0x41\nCPU architecture: 8\nCPU variant\t: 0x0\nCPU part\t: 0xd80\nCPU revision\t: 1\n\n");
        }
        write(fixture, "proc/cpuinfo", text.toString());
    }

    static void write(File fixture, String relativePath, String content) throws IOException {
        File file = new File(fixture, relativePath);
        file.getParentFile().mkdirs();
        Files.write(file.toPath(), content.getBytes(StandardCharsets.UTF_8));
    }

    public static void delete(File file) {
        if (Files.isSymbolicLink(file.toPath())) {
            file.delete();
            return;
        }
        File[] children = file.listFiles();
        if (children != null) {
            for (File child : children) {
                delete(child);
            }
        }
        file.delete();
    }
}
