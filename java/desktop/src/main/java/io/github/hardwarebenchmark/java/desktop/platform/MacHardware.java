package io.github.hardwarebenchmark.java.desktop.platform;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CacheInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.DisplayInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuType;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.OsThermalState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerSource;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageMediaType;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.SystemInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.VolumeInfo;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.report.Json;
import java.io.IOException;
import java.nio.file.FileStore;
import java.nio.file.FileSystems;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.TreeSet;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * macOS hardware information from the system's own tools, as the .NET macOS provider reads it from sysctl, IOKit,
 * Metal and CoreGraphics: sysctl (processor, caches, memory, OS), vm_stat (memory in use), system_profiler (GPUs and
 * displays), diskutil (disks), ioreg (model and battery) and pmset (power source and low power mode).
 */
public final class MacHardware implements DesktopHardware {
    private static final String[][] ARM_FEATURES = {
        {"hw.optional.arm.FEAT_LSE", "ARMv8.1 LSE atomics"},
        {"hw.optional.arm.FEAT_CRC32", "ARMv8 CRC32"},
        {"hw.optional.arm.FEAT_SHA256", "ARMv8 SHA-256"},
        {"hw.optional.arm.FEAT_SHA512", "ARMv8.2 SHA-512"},
        {"hw.optional.arm.FEAT_SHA3", "ARMv8.2 SHA-3"},
        {"hw.optional.arm.FEAT_FP16", "ARMv8.2 FP16 (AdvSIMD)"},
        {"hw.optional.arm.FEAT_DotProd", "ARMv8.2 DotProd"},
        {"hw.optional.arm.FEAT_FHM", "ARMv8.2 FHM"},
        {"hw.optional.arm.FEAT_BF16", "BF16"},
        {"hw.optional.arm.FEAT_I8MM", "I8MM"},
        {"hw.optional.arm.FEAT_SME", "SME"},
        {"hw.optional.arm.FEAT_SME2", "SME2"},
    };
    private static final Pattern RESOLUTION = Pattern.compile("(\\d+)\\s*x\\s*(\\d+)(?:.*@\\s*([\\d.]+)\\s*Hz)?");
    private static final Pattern BOOT_TIME = Pattern.compile("sec\\s*=\\s*(\\d+)");
    private static final Pattern PERCENT = Pattern.compile("(\\d+)%");

    private final RuntimeDescription runtime;
    private Map<String, String> sysctl;

    public MacHardware(RuntimeDescription runtime) {
        this.runtime = runtime;
    }

    private synchronized Map<String, String> sysctl() {
        if (sysctl == null) {
            sysctl = parseSysctl(Commands.run(15_000, "/usr/sbin/sysctl", "-a"));
        }
        return sysctl;
    }

    static Map<String, String> parseSysctl(String output) {
        Map<String, String> values = new HashMap<>();
        if (output == null) {
            return values;
        }
        for (String line : output.split("\n")) {
            int colon = line.indexOf(": ");
            if (colon > 0 && line.substring(0, colon).matches("[A-Za-z0-9_.]+")) {
                values.put(line.substring(0, colon), line.substring(colon + 2).trim());
            }
        }
        return values;
    }

    private String sysctlString(String name) {
        String value = sysctl().get(name);
        return value == null || value.isEmpty() ? null : value;
    }

    private Long sysctlLong(String name) {
        String value = sysctl().get(name);
        if (value == null) {
            return null;
        }
        try {
            return Long.parseLong(value.trim());
        } catch (NumberFormatException e) {
            return null;
        }
    }

    @Override
    public HardwareSnapshot capture() {
        List<String> diagnostics = new ArrayList<>();
        HardwareSnapshot snapshot = new HardwareSnapshot();
        snapshot.cpu = readCpu();
        Json.Obj profile = systemProfiler();
        snapshot.gpus = readGpus(profile, diagnostics);
        snapshot.memory = readMemory();
        snapshot.storage = readStorage();
        diagnostics.add("Memory type, speed and modules are not exposed to applications by macOS public interfaces.");
        diagnostics.add("Temperatures, CPU/GPU power and fan speeds need the SMC or root access (powermetrics); they are not read.");
        diagnostics.add("Disk SMART data is not exposed by macOS public interfaces without a third-party driver.");
        snapshot.system = readSystem(snapshot.cpu.hypervisor != null);
        snapshot.displays = readDisplays(profile);
        snapshot.battery = readBattery();
        snapshot.power = readPowerState();
        snapshot.diagnostics = diagnostics;
        return snapshot;
    }

    // -------------------------------------------------------------------- CPU

    private boolean arm() {
        return runtime.osArchitecture.equals("Arm64");
    }

    private CpuInfo readCpu() {
        boolean isArm = arm();
        Long physical = sysctlLong("hw.physicalcpu");
        long levels = orElse(sysctlLong("hw.nperflevels"), 1L);
        Integer performance = null;
        Integer efficiency = null;
        List<CacheInfo> caches = new ArrayList<>();
        if (levels > 1) {
            performance = toInt(sysctlLong("hw.perflevel0.physicalcpu"));
            efficiency = toInt(sysctlLong("hw.perflevel1.physicalcpu"));
            addClusterCaches(caches, "hw.perflevel0.", performance, " (performance cores)");
            addClusterCaches(caches, "hw.perflevel1.", efficiency, " (efficiency cores)");
        } else {
            addClusterCaches(caches, sysctlLong("hw.perflevel0.l2cachesize") != null ? "hw.perflevel0." : "hw.", toInt(physical), "");
            Long l3 = sysctlLong("hw.l3cachesize");
            if (l3 != null && l3 > 0) {
                caches.add(new CacheInfo(3, "Unified", l3, 1));
            }
        }
        TreeSet<String> instructionSets = new TreeSet<>();
        if (isArm) {
            // What .NET's IsaSupport reports on Apple Silicon, from the same CPU feature flags.
            addIf(instructionSets, "hw.optional.AdvSIMD", "NEON (AdvSIMD)");
            addIf(instructionSets, "hw.optional.arm.FEAT_AES", "ARMv8 AES");
            addIf(instructionSets, "hw.optional.arm.FEAT_SHA256", "ARMv8 SHA-256");
            addIf(instructionSets, "hw.optional.armv8_crc32", "ARMv8 CRC32");
            addIf(instructionSets, "hw.optional.arm.FEAT_DotProd", "ARMv8.2 DotProd");
        } else {
            instructionSets.addAll(JvmCpuInfo.get().instructionSets(false));
        }
        for (String[] feature : ARM_FEATURES) {
            addIf(instructionSets, feature[0], feature[1]);
        }
        String hypervisor = Long.valueOf(1).equals(sysctlLong("kern.hv_vmm_present")) ? "Virtual machine (kern.hv_vmm_present)" : null;
        Long baseHz = sysctlLong("hw.cpufrequency");
        Long maxHz = sysctlLong("hw.cpufrequency_max");
        String identification;
        if (isArm) {
            Long family = sysctlLong("hw.cpufamily");
            identification = family == null ? null : String.format(Locale.ROOT, "CPU family 0x%08x", family & 0xFFFFFFFFL);
        } else {
            identification = JvmCpuInfo.get().signature();
            if (identification == null) {
                Long family = sysctlLong("machdep.cpu.family");
                Long model = sysctlLong("machdep.cpu.model");
                Long stepping = sysctlLong("machdep.cpu.stepping");
                identification = family == null || model == null || stepping == null ? null
                        : String.format(Locale.ROOT, "Family %d (0x%X), Model %d (0x%X), Stepping %d", family, family, model, model, stepping);
            }
        }
        String vendor = sysctlString("machdep.cpu.vendor");
        CpuInfo cpu = new CpuInfo();
        cpu.vendor = isArm ? "Apple" : "GenuineIntel".equals(vendor) ? "Intel" : "AuthenticAMD".equals(vendor) ? "AMD" : vendor;
        cpu.model = sysctlString("machdep.cpu.brand_string");
        cpu.architecture = runtime.osArchitecture;
        cpu.physicalCores = toInt(physical);
        Long logical = sysctlLong("hw.logicalcpu");
        cpu.logicalProcessors = logical != null ? logical.intValue() : Runtime.getRuntime().availableProcessors();
        cpu.packages = toInt(sysctlLong("hw.packages"));
        cpu.performanceCores = performance;
        cpu.efficiencyCores = efficiency;
        cpu.baseFrequencyMHz = baseHz != null && baseHz > 0 ? baseHz / 1e6 : null;
        cpu.maxFrequencyMHz = maxHz != null && maxHz > 0 ? maxHz / 1e6 : null;
        cpu.identification = identification;
        cpu.caches = caches;
        cpu.instructionSets = new ArrayList<>(instructionSets);
        cpu.hypervisor = hypervisor;
        cpu.source = "sysctl" + (!isArm && JvmCpuInfo.get().signature() != null ? ", CPUID (read by the JVM)" : "");
        return cpu;
    }

    private void addIf(TreeSet<String> names, String sysctlName, String name) {
        if (Long.valueOf(1).equals(sysctlLong(sysctlName))) {
            names.add(name);
        }
    }

    private void addClusterCaches(List<CacheInfo> caches, String prefix, Integer cores, String suffix) {
        Long l1d = sysctlLong(prefix + "l1dcachesize");
        if (l1d != null && l1d > 0) {
            caches.add(new CacheInfo(1, "Data" + suffix, l1d, cores));
        }
        Long l1i = sysctlLong(prefix + "l1icachesize");
        if (l1i != null && l1i > 0) {
            caches.add(new CacheInfo(1, "Instruction" + suffix, l1i, cores));
        }
        Long l2 = sysctlLong(prefix + "l2cachesize");
        if (l2 != null && l2 > 0) {
            Long perL2 = sysctlLong(prefix + "cpusperl2");
            Integer instances = cores != null && perL2 != null && perL2 > 0 ? (int) Math.max(1, cores / perL2) : null;
            caches.add(new CacheInfo(2, "Unified" + suffix, l2, instances));
        }
    }

    @Override
    public CacheSizes readCacheSizes() {
        boolean hybrid = orElse(sysctlLong("hw.nperflevels"), 1L) > 1;
        String prefix = hybrid || sysctlLong("hw.perflevel0.l2cachesize") != null ? "hw.perflevel0." : "hw.";
        Long l3 = sysctlLong("hw.l3cachesize");
        Long l1 = sysctlLong(prefix + "l1dcachesize");
        Long l2 = sysctlLong(prefix + "l2cachesize");
        return new CacheSizes(l1 != null ? l1 : sysctlLong("hw.l1dcachesize"), l2 != null ? l2 : sysctlLong("hw.l2cachesize"),
                l3 != null && l3 > 0 ? l3 : null);
    }

    // ----------------------------------------------------------------- memory

    @Override
    public MemoryInfo readMemory() {
        Long total = sysctlLong("hw.memsize");
        long page = orElse(sysctlLong("hw.pagesize"), 4096L);
        Long available = null;
        Map<String, Long> vm = vmStat(Commands.run(10_000, "/usr/bin/vm_stat"));
        Long internal = vm.get("Anonymous pages");
        Long purgeable = vm.get("Pages purgeable");
        Long wired = vm.get("Pages wired down");
        Long compressed = vm.get("Pages occupied by compressor");
        if (total != null && internal != null && purgeable != null && wired != null && compressed != null) {
            // "Memory Used" as Activity Monitor defines it: app memory (anonymous minus purgeable) + wired + compressed.
            long used = (internal - purgeable + wired + compressed) * page;
            available = Math.max(0, Math.min(total, total - used));
        }
        MemoryInfo memory = new MemoryInfo();
        memory.totalBytes = total;
        memory.availableBytes = available;
        memory.source = "sysctl hw.memsize, vm_stat";
        return memory;
    }

    static Map<String, Long> vmStat(String output) {
        Map<String, Long> values = new HashMap<>();
        if (output == null) {
            return values;
        }
        for (String line : output.split("\n")) {
            int colon = line.lastIndexOf(':');
            if (colon <= 0) {
                continue;
            }
            String number = line.substring(colon + 1).trim().replace(".", "");
            try {
                values.put(line.substring(0, colon).trim().replace("\"", ""), Long.parseLong(number));
            } catch (NumberFormatException ignored) {
                // Header line.
            }
        }
        return values;
    }

    // -------------------------------------------------------- GPUs / displays

    private static Json.Obj systemProfiler() {
        String output = Commands.run(30_000, "/usr/sbin/system_profiler", "-json", "SPDisplaysDataType");
        try {
            Object parsed = output == null ? null : Json.parse(output);
            return parsed instanceof Json.Obj ? (Json.Obj) parsed : new Json.Obj();
        } catch (RuntimeException e) {
            return new Json.Obj();
        }
    }

    private static List<Json.Obj> adapters(Json.Obj profile) {
        List<Json.Obj> result = new ArrayList<>();
        List<Object> list = profile.getList("SPDisplaysDataType");
        if (list != null) {
            for (Object item : list) {
                if (item instanceof Json.Obj) {
                    result.add((Json.Obj) item);
                }
            }
        }
        return result;
    }

    private List<GpuInfo> readGpus(Json.Obj profile, List<String> diagnostics) {
        List<GpuInfo> gpus = new ArrayList<>();
        for (Json.Obj adapter : adapters(profile)) {
            String name = adapter.getString("sppci_model");
            if (name == null) {
                name = adapter.getString("_name");
            }
            if (name == null) {
                continue;
            }
            boolean appleSilicon = name.startsWith("Apple");
            String bus = adapter.getString("sppci_bus");
            boolean external = bus != null && bus.contains("thunderbolt");
            Long vram = megabytes(adapter.getString("spdisplays_vram") != null ? adapter.getString("spdisplays_vram") : adapter.getString("sppci_vram"));
            String family = adapter.getString("spdisplays_mtlgpufamilysupport");
            GpuInfo gpu = new GpuInfo();
            gpu.name = name;
            gpu.vendor = vendorFromName(name);
            gpu.type = external ? GpuType.Discrete : appleSilicon || bus != null && bus.contains("builtin") ? GpuType.Integrated : GpuType.Discrete;
            gpu.typeSource = external ? "system_profiler: external GPU" : appleSilicon ? "system_profiler: unified memory (Apple silicon)"
                    : bus != null && bus.contains("builtin") ? "system_profiler: built-in GPU" : "system_profiler: PCIe GPU";
            gpu.dedicatedMemoryBytes = appleSilicon ? null : vram;
            if (family != null) {
                gpu.supportedApis.add(family.contains("metal3") || family.contains("metal4") ? "Metal 3" : "Metal");
            }
            gpu.source = "system_profiler SPDisplaysDataType";
            gpus.add(gpu);
        }
        if (gpus.isEmpty()) {
            diagnostics.add("system_profiler reported no GPU.");
        }
        return gpus;
    }

    private static List<DisplayInfo> readDisplays(Json.Obj profile) {
        List<DisplayInfo> displays = new ArrayList<>();
        for (Json.Obj adapter : adapters(profile)) {
            List<Object> screens = adapter.getList("spdisplays_ndrvs");
            if (screens == null) {
                continue;
            }
            for (Object item : screens) {
                if (!(item instanceof Json.Obj)) {
                    continue;
                }
                Json.Obj screen = (Json.Obj) item;
                Matcher pixels = RESOLUTION.matcher(orElse(screen.getString("_spdisplays_pixels"), ""));
                Matcher points = RESOLUTION.matcher(orElse(screen.getString("_spdisplays_resolution"), ""));
                if (!pixels.find()) {
                    continue;
                }
                int width = Integer.parseInt(pixels.group(1));
                int height = Integer.parseInt(pixels.group(2));
                Double refresh = null;
                Double scale = null;
                if (points.find()) {
                    int pointWidth = Integer.parseInt(points.group(1));
                    scale = pointWidth > 0 ? (double) width / pointWidth : null;
                    refresh = points.group(3) != null ? Double.valueOf(points.group(3)) : null;
                }
                boolean builtIn = "spdisplays_internal".equals(screen.getString("spdisplays_connection_type"));
                String name = builtIn ? "Built-in display" : orElse(screen.getString("_name"), "Display");
                displays.add(new DisplayInfo(name, width, height, refresh, scale, "spdisplays_yes".equals(screen.getString("spdisplays_main"))));
            }
        }
        return displays;
    }

    static String vendorFromName(String name) {
        if (name == null) {
            return null;
        }
        if (name.startsWith("Apple")) {
            return "Apple";
        }
        if (name.contains("AMD") || name.contains("Radeon")) {
            return "AMD";
        }
        if (name.contains("Intel")) {
            return "Intel";
        }
        return name.toUpperCase(Locale.ROOT).contains("NVIDIA") ? "NVIDIA" : null;
    }

    /** "1536 MB" / "8 GB" from system_profiler. */
    static Long megabytes(String text) {
        if (text == null) {
            return null;
        }
        Matcher matcher = Pattern.compile("([\\d.]+)\\s*(MB|GB)").matcher(text);
        if (!matcher.find()) {
            return null;
        }
        double value = Double.parseDouble(matcher.group(1));
        return (long) (value * (matcher.group(2).equals("GB") ? 1L << 30 : 1L << 20));
    }

    // ---------------------------------------------------------------- storage

    private List<StorageDeviceInfo> readStorage() {
        Map<String, StorageDeviceInfo> byDisk = new LinkedHashMap<>();
        for (FileStore store : FileSystems.getDefault().getFileStores()) {
            String device = store.name();
            String mount = mountPoint(store);
            if (device == null || !device.startsWith("/dev/disk") || mount == null
                    || mount.startsWith("/System/Volumes/") && !mount.equals("/System/Volumes/Data")) {
                continue;
            }
            String physical = physicalDisk(device.substring("/dev/".length()));
            if (physical == null) {
                continue;
            }
            StorageDeviceInfo disk = byDisk.get(physical);
            if (disk == null) {
                disk = describe(physical);
                if (disk == null) {
                    continue;
                }
                byDisk.put(physical, disk);
            }
            try {
                disk.volumes.add(new VolumeInfo(mount, store.type(), store.getTotalSpace(), store.getUsableSpace()));
            } catch (IOException ignored) {
                // Volume not readable.
            }
        }
        return new ArrayList<>(byDisk.values());
    }

    /** "/System/Volumes/Data (/dev/disk3s5)" is how the JDK names a store: the mount point comes first. */
    private static String mountPoint(FileStore store) {
        String text = store.toString();
        int open = text.lastIndexOf(" (");
        return open > 0 ? text.substring(0, open) : null;
    }

    private static Map<String, Object> diskutil(String target) {
        return Plist.dict(Plist.parse(Commands.run(15_000, "/usr/sbin/diskutil", "info", "-plist", target)));
    }

    /** The whole physical disk under a volume (APFS volumes live in a container whose physical store is a partition). */
    static String physicalDisk(String bsdName) {
        String current = bsdName;
        for (int depth = 0; depth < 4 && current != null; depth++) {
            Map<String, Object> info = diskutil(current);
            if (info.isEmpty()) {
                return null;
            }
            List<Object> stores = Plist.array(info.get("APFSPhysicalStores"));
            if (!stores.isEmpty()) {
                String store = Plist.string(Plist.dict(stores.get(0)), "APFSPhysicalStore");
                current = store;
                continue;
            }
            Boolean whole = Plist.bool(info, "WholeDisk");
            if (Boolean.TRUE.equals(whole)) {
                return current;
            }
            current = Plist.string(info, "ParentWholeDisk");
        }
        return null;
    }

    private static StorageDeviceInfo describe(String bsdName) {
        Map<String, Object> info = diskutil(bsdName);
        if (info.isEmpty()) {
            return null;
        }
        String product = Plist.string(info, "MediaName");
        String protocol = Plist.string(info, "BusProtocol");
        Boolean solid = Plist.bool(info, "SolidState");
        Boolean internal = Plist.bool(info, "Internal");
        boolean virtual = "Virtual".equals(Plist.string(info, "VirtualOrPhysical")) || "Virtual Interface".equals(protocol)
                || "Disk Image".equals(protocol);
        StorageMediaType media = virtual ? StorageMediaType.Virtual
                : ("PCI-Express".equals(protocol) || "PCI".equals(protocol) || "Apple Fabric".equals(protocol)) && Boolean.TRUE.equals(solid)
                        ? StorageMediaType.Nvme
                : "Secure Digital".equals(protocol) || "SD".equals(protocol) ? StorageMediaType.SdCard
                : Boolean.TRUE.equals(solid) ? StorageMediaType.Ssd
                : Boolean.FALSE.equals(solid) ? StorageMediaType.Hdd : StorageMediaType.Unknown;
        Long size = Plist.number(info, "TotalSize");
        if (size == null) {
            size = Plist.number(info, "Size");
        }
        StorageDeviceInfo disk = new StorageDeviceInfo();
        disk.model = product;
        disk.deviceName = "/dev/" + bsdName;
        disk.capacityBytes = size != null && size > 0 ? size : null;
        disk.mediaType = media;
        disk.interfaceName = protocol;
        disk.isRemovable = internal == null ? null : !internal;
        disk.source = "diskutil info";
        return disk;
    }

    @Override
    public StorageDeviceInfo resolveStorageDevice(String path) {
        try {
            FileStore store = Files.getFileStore(nearestExisting(path));
            String device = store.name();
            if (device == null) {
                return null;
            }
            if (!device.startsWith("/dev/disk")) {
                if (device.contains(":") || device.startsWith("//")) {
                    StorageDeviceInfo network = new StorageDeviceInfo();
                    network.model = "Network volume";
                    network.mediaType = StorageMediaType.Network;
                    network.interfaceName = "network";
                    network.source = "statfs";
                    return network;
                }
                return null;
            }
            String physical = physicalDisk(device.substring("/dev/".length()));
            return physical == null ? null : describe(physical);
        } catch (IOException | RuntimeException e) {
            return null;
        }
    }

    private static java.nio.file.Path nearestExisting(String path) {
        java.nio.file.Path current = Paths.get(path).toAbsolutePath();
        while (current != null && !Files.exists(current)) {
            current = current.getParent();
        }
        return current != null ? current : Paths.get("/");
    }

    // ----------------------------------------------------------------- system

    private SystemInfo readSystem(boolean virtualMachine) {
        Map<String, Object> platform = Plist.dict(Plist.array(Plist.parse(Commands.run(10_000, "/usr/sbin/ioreg", "-a", "-r", "-d", "1", "-c",
                "IOPlatformExpertDevice"))).stream().findFirst().orElse(null));
        String product = Plist.string(platform, "product-name");
        String manufacturer = Plist.string(platform, "manufacturer");
        String model = sysctlString("hw.model");
        String productVersion = sysctlString("kern.osproductversion");
        String build = sysctlString("kern.osversion");
        String release = sysctlString("kern.osrelease");
        Long uptime = null;
        String boot = sysctlString("kern.boottime");
        Matcher seconds = boot == null ? null : BOOT_TIME.matcher(boot);
        if (seconds != null && seconds.find()) {
            long elapsed = System.currentTimeMillis() / 1000 - Long.parseLong(seconds.group(1));
            uptime = elapsed >= 0 ? elapsed * 10_000_000L : null;
        }
        SystemInfo system = new SystemInfo();
        system.osName = "macOS";
        system.osVersion = productVersion == null ? null : build == null ? productVersion : productVersion + " (" + build + ")";
        system.kernelVersion = release == null ? null : "Darwin " + release;
        system.osArchitecture = runtime.osArchitecture;
        system.processArchitecture = runtime.processArchitecture;
        system.deviceManufacturer = manufacturer;
        system.deviceModel = product == null ? model : model == null ? product : product + " (" + model + ")";
        system.firmwareType = arm() ? "iBoot" : "EFI";
        system.uptimeTicks = uptime;
        system.runtimeVersion = runtime.frameworkDescription;
        system.runtimeIdentifier = runtime.runtimeIdentifier;
        system.isVirtualMachine = virtualMachine;
        system.hostName = null; // never collected
        return system;
    }

    // ------------------------------------------------------------------ power

    @Override
    public PowerInfo readPowerState() {
        String batt = Commands.run(10_000, "/usr/bin/pmset", "-g", "batt");
        PowerInfo power = new PowerInfo();
        power.source = batt == null ? PowerSource.Unknown
                : batt.contains("'AC Power'") || batt.contains("'UPS Power'") ? PowerSource.Ac
                : batt.contains("'Battery Power'") ? PowerSource.Battery : PowerSource.Unknown;
        Boolean lowPower = null;
        String settings = Commands.run(10_000, "/usr/bin/pmset", "-g");
        if (settings != null) {
            for (String line : settings.split("\n")) {
                String[] parts = line.trim().split("\\s+");
                if (parts.length == 2 && (parts[0].equals("lowpowermode") || parts[0].equals("powermode"))) {
                    lowPower = parts[1].equals("1");
                }
            }
        }
        power.lowPowerMode = lowPower;
        power.powerMode = Boolean.TRUE.equals(lowPower) ? "Low Power Mode" : null;
        power.thermalState = OsThermalState.Unknown;
        return power;
    }

    private static BatteryInfo readBattery() {
        String batt = Commands.run(10_000, "/usr/bin/pmset", "-g", "batt");
        if (batt == null || !batt.contains("InternalBattery")) {
            return null;
        }
        String line = "";
        for (String candidate : batt.split("\n")) {
            if (candidate.contains("InternalBattery")) {
                line = candidate;
                break;
            }
        }
        BatteryInfo battery = new BatteryInfo();
        Matcher percent = PERCENT.matcher(line);
        battery.chargePercent = percent.find() ? Double.valueOf(percent.group(1)) : null;
        String lower = line.toLowerCase(Locale.ROOT);
        battery.state = lower.contains("discharging") ? BatteryState.Discharging
                : lower.contains("charged") ? BatteryState.Full
                : lower.contains("charging") ? BatteryState.Charging
                : lower.contains("ac attached") || lower.contains("not charging") ? BatteryState.NotCharging : BatteryState.Unknown;
        Map<String, Object> smart = Plist.dict(Plist.array(Plist.parse(Commands.run(10_000, "/usr/sbin/ioreg", "-a", "-r", "-c",
                "AppleSmartBattery"))).stream().findFirst().orElse(null));
        Long cycles = Plist.number(smart, "CycleCount");
        Long amperage = Plist.number(smart, "InstantAmperage");
        if (amperage == null) {
            amperage = Plist.number(smart, "Amperage");
        }
        Long voltage = Plist.number(smart, "Voltage");
        battery.cycleCount = cycles != null && cycles > 0 ? cycles.intValue() : null;
        battery.powerDrawWatts = amperage != null && voltage != null && amperage != 0 ? Math.abs((double) amperage * voltage) / 1e6 : null;
        return battery;
    }

    @Override
    public long pageSize() {
        return orElse(sysctlLong("hw.pagesize"), 4096L);
    }

    private static Integer toInt(Long value) {
        return value == null ? null : value.intValue();
    }

    private static <T> T orElse(T value, T fallback) {
        return value != null ? value : fallback;
    }
}
