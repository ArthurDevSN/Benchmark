package io.github.hardwarebenchmark.java.device;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CacheInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.DisplayInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuType;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerSource;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.SystemInfo;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Objects;
import java.util.Set;
import java.util.TreeSet;
import java.util.function.Supplier;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * What the kernel exposes in /proc and /sys inside the app sandbox: a line-by-line port of the .NET Linux provider
 * that the .NET Android app uses, so that both apps describe (and fingerprint) the same phone identically. Every
 * read is defensive: files that SELinux hides simply leave the value null.
 *
 * <p>On a Linux desktop ({@link #forDesktop}) the .NET app reads the processor through CPUID and counts processors as
 * its runtime does; the desktop flavor gives the same strings from the CPUID fields the kernel publishes.
 */
public final class LinuxHardware {
    private static final List<String> PLACEHOLDER_VALUES = Arrays.asList(
            "To Be Filled By O.E.M.", "To be filled by O.E.M.", "Default string", "System Product Name", "System manufacturer",
            "Not Applicable", "Not Specified", "None", "N/A", "0123456789", "Unknown", "OEM", "O.E.M.", "Type1ProductConfigId");

    private static final Pattern ADRENO = Pattern.compile("^Adreno\\s*(\\d+)", Pattern.CASE_INSENSITIVE);
    private static final Pattern MALI = Pattern.compile("^(Mali-\\S+)(?:\\s+(\\d+)\\s+cores?)?", Pattern.CASE_INSENSITIVE);

    private final LinuxPaths paths;
    private final LinuxBlockDevices blocks;
    private final RuntimeIdentity runtime;
    /** Desktop flavor: the hypervisor's name (null when it cannot be told); null on Android. */
    private Supplier<String> desktopHypervisor;

    /** Architecture and runtime strings the kernel files do not contain. */
    public static final class RuntimeIdentity {
        public final String osArchitecture;
        public final String processArchitecture;
        public final String runtimeVersion;
        public final String runtimeIdentifier;
        public final String hostName;

        public RuntimeIdentity(String osArchitecture, String processArchitecture, String runtimeVersion, String runtimeIdentifier, String hostName) {
            this.osArchitecture = osArchitecture;
            this.processArchitecture = processArchitecture;
            this.runtimeVersion = runtimeVersion;
            this.runtimeIdentifier = runtimeIdentifier;
            this.hostName = hostName;
        }
    }

    public LinuxHardware(LinuxPaths paths, RuntimeIdentity runtime) {
        this.paths = Objects.requireNonNull(paths);
        this.blocks = new LinuxBlockDevices(paths);
        this.runtime = Objects.requireNonNull(runtime);
    }

    /**
     * The reader of a Linux desktop or server as the .NET Linux provider on a live x86 system: vendor, brand and
     * signature as CPUID gives them ("Family 6 (0x6), Model 207 (0xCF), Stepping 2"), the hypervisor by name, and the
     * logical processors this process may use.
     *
     * @param hypervisor names the hypervisor when the CPU reports one (the .NET app reads CPUID leaf 0x40000000)
     */
    public static LinuxHardware forDesktop(LinuxPaths paths, RuntimeIdentity runtime, Supplier<String> hypervisor) {
        LinuxHardware hardware = new LinuxHardware(paths, runtime);
        hardware.desktopHypervisor = Objects.requireNonNull(hypervisor);
        return hardware;
    }

    private boolean desktop() {
        return desktopHypervisor != null;
    }

    public HardwareSnapshot capture() {
        List<String> diagnostics = new ArrayList<>();
        HardwareSnapshot snapshot = new HardwareSnapshot();
        snapshot.cpu = readCpu(diagnostics);
        snapshot.gpus = readGpus(diagnostics);
        snapshot.memory = readMemory();
        diagnostics.add("Memory type, speed and modules: the firmware (SMBIOS/DMI) tables are readable by root only on Linux.");
        List<LinuxBlockDevices.Mount> mounts = blocks.mounts();
        List<StorageDeviceInfo> storage = new ArrayList<>();
        for (String disk : blocks.diskNames()) {
            StorageDeviceInfo device = blocks.describe(disk, mounts);
            if (device != null) {
                storage.add(device);
            }
        }
        if (!storage.isEmpty()) {
            diagnostics.add("Disk SMART data requires root access on Linux (NVMe temperature is read from hwmon when available).");
        }
        snapshot.storage = storage;
        snapshot.system = readSystem(snapshot.cpu.hypervisor, diagnostics);
        if (desktop()) {
            // Android apps read both through Android's own services (the Android reader fills them in).
            snapshot.displays = readDisplays();
            snapshot.battery = readBattery();
        }
        snapshot.power = readPowerState();
        snapshot.diagnostics = diagnostics;
        return snapshot;
    }

    public MemoryInfo readMemory() {
        MemoryInfo memory = new MemoryInfo();
        for (String line : TextFile.readLines(paths.get("/proc/meminfo"))) {
            if (line.startsWith("MemTotal:")) {
                memory.totalBytes = kiloBytes(line);
            } else if (line.startsWith("MemAvailable:")) {
                memory.availableBytes = kiloBytes(line);
            }
        }
        memory.source = "/proc/meminfo";
        return memory;
    }

    public PowerInfo readPowerState() {
        List<String[]> supplies = powerSupplies();
        String[] battery = null;
        boolean externalOnline = false;
        for (String[] supply : supplies) {
            if (battery == null && supply[1].equals("Battery")) {
                battery = supply;
            }
            if (Arrays.asList("Mains", "USB", "USB_C", "USB_PD").contains(supply[1])) {
                Long online = TextFile.readLong(new File(supply[0], "online"));
                externalOnline |= online != null && online == 1;
            }
        }
        PowerInfo power = new PowerInfo();
        if (externalOnline) {
            power.source = PowerSource.Ac;
        } else if (battery != null) {
            String status = TextFile.read(new File(battery[0], "status"));
            power.source = "Discharging".equals(status) ? PowerSource.Battery
                    : "Charging".equals(status) || "Full".equals(status) ? PowerSource.Ac : PowerSource.Unknown;
        } else {
            power.source = PowerSource.Ac; // no battery at all: the machine can only run on external power
        }
        String profile = TextFile.read(paths.get("/sys/firmware/acpi/platform_profile"));
        String governor = TextFile.read(paths.get("/sys/devices/system/cpu/cpu0/cpufreq/scaling_governor"));
        String preference = TextFile.read(paths.get("/sys/devices/system/cpu/cpu0/cpufreq/energy_performance_preference"));
        power.powerMode = profile != null ? "Platform profile: " + profile
                : governor != null ? "CPU governor: " + governor + (preference == null ? "" : " (" + preference + ")") : null;
        power.lowPowerMode = profile == null ? null : profile.equals("low-power") || profile.equals("quiet") || profile.equals("cool");
        return power;
    }

    /** The system battery from /sys/class/power_supply (as the .NET Linux provider), or null without one. */
    public BatteryInfo readBattery() {
        String[] battery = null;
        for (String[] supply : powerSupplies()) {
            if (supply[1].equals("Battery")) {
                battery = supply;
                break;
            }
        }
        if (battery == null) {
            return null;
        }
        File dir = new File(battery[0]);
        String status = TextFile.read(new File(dir, "status"));
        Double power = micro(dir, "power_now");
        Double amps = micro(dir, "current_now");
        Double volts = micro(dir, "voltage_now");
        if (power == null && amps != null && volts != null) {
            power = amps * volts;
        }
        Double designWh = micro(dir, "energy_full_design");
        Double fullWh = micro(dir, "energy_full");
        Double designAh = micro(dir, "charge_full_design");
        Double designV = micro(dir, "voltage_min_design");
        if (designWh == null && designAh != null && designV != null) {
            designWh = designAh * designV;
            Double fullAh = micro(dir, "charge_full");
            fullWh = fullAh != null ? fullAh * designV : null;
        }
        BatteryInfo info = new BatteryInfo();
        info.chargePercent = TextFile.readDouble(new File(dir, "capacity"));
        info.state = "Charging".equals(status) ? BatteryState.Charging
                : "Discharging".equals(status) ? BatteryState.Discharging
                : "Full".equals(status) ? BatteryState.Full
                : "Not charging".equals(status) ? BatteryState.NotCharging : BatteryState.Unknown;
        info.powerDrawWatts = power != null && power > 0 ? power : null;
        info.designCapacityWh = designWh != null && designWh > 0 ? designWh : null;
        info.fullChargeCapacityWh = fullWh != null && fullWh > 0 ? fullWh : null;
        Long cycles = TextFile.readLong(new File(dir, "cycle_count"));
        info.cycleCount = cycles != null && cycles > 0 ? (int) (long) cycles : null;
        return info;
    }

    private static Double micro(File dir, String name) {
        Long value = TextFile.readLong(new File(dir, name));
        return value == null ? null : value / 1e6;
    }

    /** Connected outputs from DRM, named and sized from their EDID (as the .NET Linux provider). */
    public List<DisplayInfo> readDisplays() {
        List<DisplayInfo> displays = new ArrayList<>();
        for (File connector : paths.directories("/sys/class/drm", "card*-*")) {
            if (!"connected".equals(TextFile.read(new File(connector, "status")))) {
                continue;
            }
            Edid.Info edid = Edid.parse(readBytes(new File(connector, "edid")));
            String connectorName = connector.getName();
            connectorName = connectorName.substring(connectorName.indexOf('-') + 1);
            if (edid != null && edid.width > 0) {
                displays.add(new DisplayInfo(edid.name == null ? connectorName : edid.name + " (" + connectorName + ")", edid.width, edid.height,
                        edid.refreshRateHz, null, false));
                continue;
            }
            List<String> modes = TextFile.readLines(new File(connector, "modes"));
            String[] parts = modes.isEmpty() ? null : modes.get(0).split("x");
            if (parts != null && parts.length == 2) {
                Integer width = TextFile.parseInt(parts[0]);
                Integer height = TextFile.parseInt(parts[1].endsWith("i") ? parts[1].substring(0, parts[1].length() - 1) : parts[1]);
                if (width != null && height != null) {
                    displays.add(new DisplayInfo(connectorName, width, height, null, null, false));
                }
            }
        }
        return displays;
    }

    private static byte[] readBytes(File file) {
        try (InputStream stream = new FileInputStream(file)) {
            ByteArrayOutputStream buffer = new ByteArrayOutputStream();
            byte[] chunk = new byte[4096];
            int read;
            while ((read = stream.read(chunk)) > 0) {
                buffer.write(chunk, 0, read);
            }
            return buffer.toByteArray();
        } catch (IOException | RuntimeException e) {
            return null;
        }
    }

    public StorageDeviceInfo resolveStorageDevice(String path) {
        return blocks.resolve(path);
    }

    /** Cache sizes for the engine (L1 data and L2 per core, last level in total). */
    public CacheSizes readCacheSizes() {
        List<CacheInfo> caches = readCaches();
        CacheInfo lastLevel = null;
        for (CacheInfo cache : caches) {
            if (cache.level >= 3 && (lastLevel == null || cache.level > lastLevel.level)) {
                lastLevel = cache;
            }
        }
        Long l3 = lastLevel == null ? null : lastLevel.sizeBytes * Math.max(1, lastLevel.instances == null ? 1 : lastLevel.instances);
        return new CacheSizes(cacheSize(caches, 1), cacheSize(caches, 2), l3);
    }

    private static Long cacheSize(List<CacheInfo> caches, int level) {
        for (CacheInfo cache : caches) {
            if (cache.level == level && !cache.type.equals("Instruction")) {
                return cache.sizeBytes;
            }
        }
        return null;
    }

    /**
     * Logical processors as the .NET runtime counts them: on Android Mono reads /sys/devices/system/cpu/present
     * ("0-7" = 8, so that cores powered off to save energy are still counted); on a desktop CoreCLR counts the
     * processors this process may run on.
     */
    public int logicalProcessors() {
        if (desktop()) {
            // CoreCLR's Environment.ProcessorCount: the processors of the affinity mask, within the cgroup quota.
            return Math.max(1, Runtime.getRuntime().availableProcessors());
        }
        String present = TextFile.read(paths.get("/sys/devices/system/cpu/present"));
        if (present != null && present.startsWith("0-")) {
            Integer last = TextFile.parseInt(present.substring(2));
            if (last != null && last > 0) {
                return last + 1;
            }
        }
        return Math.max(1, Runtime.getRuntime().availableProcessors());
    }

    // -------------------------------------------------------------------- CPU

    CpuInfo readCpu(List<String> diagnostics) {
        List<Map<String, String>> processors = parseCpuInfo();
        Map<String, String> first = processors.isEmpty() ? new HashMap<>() : processors.get(0);
        List<File> cpuDirs = cpuDirectories();
        int logical = paths.isLiveSystem() ? logicalProcessors() : Math.max(processors.size(), cpuDirs.size());

        // Topology: distinct (package, cluster, core) triples are physical cores. ARM kernels number core_id within
        // each cluster (a phone SoC with four clusters has several cores 0), so the cluster is part of the key.
        Map<Integer, List<Long>> coreOf = new LinkedHashMap<>();
        for (File dir : cpuDirs) {
            int index = TextFile.parseInt(dir.getName().substring(3));
            Long pkg = TextFile.readLong(new File(dir, "topology/physical_package_id"));
            Long cluster = TextFile.readLong(new File(dir, "topology/cluster_id"));
            Long core = TextFile.readLong(new File(dir, "topology/core_id"));
            if (pkg != null && core != null) {
                coreOf.put(index, Arrays.asList(pkg, cluster == null ? -1L : cluster, core));
            }
        }
        Integer physical = coreOf.isEmpty() ? null : new HashSet<>(coreOf.values()).size();
        Integer packages = null;
        if (!coreOf.isEmpty()) {
            Set<Long> distinct = new HashSet<>();
            for (List<Long> value : coreOf.values()) {
                distinct.add(value.get(0));
            }
            packages = distinct.size();
        }
        Object[] hybrid = hybridCores(coreOf, cpuDirs);

        String vendor;
        String model;
        String identification;
        boolean cpuId = desktop() && first.containsKey("vendor_id") && (runtime.processArchitecture.equals("X64") || runtime.processArchitecture.equals("X86"));
        if (cpuId) {
            // The kernel publishes the CPUID fields: vendor string, brand string (leaves 0x80000002-4) and the display
            // family / model / stepping of leaf 1, with the extended fields applied.
            vendor = vendorName(first.get("vendor_id"));
            model = collapseSpaces(first.get("model name"));
            Integer family = TextFile.parseInt(first.get("cpu family"));
            Integer number = TextFile.parseInt(first.get("model"));
            Integer stepping = TextFile.parseInt(first.get("stepping"));
            identification = family != null && number != null && stepping != null
                    ? String.format(Locale.ROOT, "Family %d (0x%X), Model %d (0x%X), Stepping %d", family, family, number, number, stepping)
                    : null;
        } else if (first.containsKey("vendor_id")) {
            vendor = vendorName(first.get("vendor_id"));
            model = first.get("model name");
            identification = first.containsKey("cpu family") && first.containsKey("model") && first.containsKey("stepping")
                    ? "Family " + first.get("cpu family") + ", Model " + first.get("model") + ", Stepping " + first.get("stepping")
                    : null;
        } else {
            String[] identity = armIdentity(processors);
            vendor = identity[0];
            model = identity[1];
            identification = identity[2];
        }

        Double[] frequencies = frequencies(cpuDirs, model);
        // x86 kernels list "flags", ARM kernels "Features": a few names (aes) exist in both with different meanings.
        boolean armFeatures = !first.containsKey("flags") && first.containsKey("Features");
        String flagText = first.containsKey("flags") ? first.get("flags") : first.containsKey("Features") ? first.get("Features") : "";
        List<String> flags = new ArrayList<>();
        for (String flag : flagText.split(" ")) {
            if (!flag.isEmpty()) {
                flags.add(flag);
            }
        }
        TreeSet<String> instructionSets = new TreeSet<>(); // ordinal order, like SortedSet with StringComparer.Ordinal
        if (!armFeatures && flags.contains("sse2")) {
            instructionSets.add("SSE2"); // the .NET runtime reports SSE2 on every x86-64 process
        }
        for (String flag : flags) {
            String name = armFeatures && ARM_FEATURE_NAMES.containsKey(flag) ? ARM_FEATURE_NAMES.get(flag) : FLAG_NAMES.get(flag);
            if (name != null) {
                instructionSets.add(name);
            }
        }
        String hypervisor = null;
        if (flags.contains("hypervisor")) {
            String name = cpuId ? desktopHypervisor.get() : null;
            hypervisor = name != null ? name : "Unknown hypervisor";
        }
        if (frequencies[2] == null) {
            diagnostics.add(hypervisor == null
                    ? "Current CPU frequency: cpufreq is not exposed by this kernel."
                    : "Current CPU frequency: not exposed inside this virtual machine (cpufreq unavailable).");
        }

        CpuInfo cpu = new CpuInfo();
        cpu.vendor = vendor;
        cpu.model = model;
        cpu.architecture = runtime.osArchitecture;
        cpu.physicalCores = physical;
        cpu.logicalProcessors = logical;
        cpu.packages = packages;
        cpu.performanceCores = (Integer) hybrid[0];
        cpu.efficiencyCores = (Integer) hybrid[1];
        cpu.baseFrequencyMHz = frequencies[0];
        cpu.maxFrequencyMHz = frequencies[1];
        cpu.currentFrequencyMHz = frequencies[2];
        cpu.identification = identification;
        cpu.caches = readCaches();
        cpu.instructionSets = new ArrayList<>(instructionSets);
        cpu.hypervisor = hypervisor;
        StringBuilder source = new StringBuilder(cpuId ? "/proc/cpuinfo (CPUID fields), sysfs topology/cpufreq/cache" : "/proc/cpuinfo, sysfs topology/cpufreq/cache");
        if (hybrid[2] != null) {
            source.append(", ").append(hybrid[2]);
        }
        cpu.source = source.toString();
        return cpu;
    }

    private List<File> cpuDirectories() {
        List<File> result = new ArrayList<>();
        for (File dir : paths.directories("/sys/devices/system/cpu", "cpu*")) {
            if (TextFile.parseInt(dir.getName().substring(3)) != null) {
                result.add(dir);
            }
        }
        return result;
    }

    private List<Map<String, String>> parseCpuInfo() {
        List<Map<String, String>> processors = new ArrayList<>();
        Map<String, String> global = new LinkedHashMap<>();
        Map<String, String> current = null;
        for (String line : TextFile.readLines(paths.get("/proc/cpuinfo"))) {
            int colon = line.indexOf(':');
            if (colon < 0) {
                continue;
            }
            String key = TextFile.trim(line.substring(0, colon));
            String value = TextFile.trim(line.substring(colon + 1));
            if (key.equals("processor")) {
                current = new LinkedHashMap<>();
                processors.add(current);
            }
            (current != null ? current : global).put(key, value);
        }
        // Some ARM kernels print shared fields (Hardware, Features) outside the per-processor blocks.
        for (Map<String, String> processor : processors) {
            for (Map.Entry<String, String> pair : global.entrySet()) {
                if (!processor.containsKey(pair.getKey())) {
                    processor.put(pair.getKey(), pair.getValue());
                }
            }
        }
        if (processors.isEmpty() && !global.isEmpty()) {
            processors.add(global);
        }
        return processors;
    }

    /** {vendor, model, identification} of an ARM CPU: core types per cluster and the system-on-chip name. */
    private String[] armIdentity(List<Map<String, String>> processors) {
        // Group by (implementer, part) in the order of first appearance, like LINQ GroupBy.
        LinkedHashMap<List<Integer>, List<Map<String, String>>> groups = new LinkedHashMap<>();
        for (Map<String, String> processor : processors) {
            List<Integer> key = Arrays.asList(TextFile.parseHex(processor.get("CPU implementer")), TextFile.parseHex(processor.get("CPU part")));
            List<Map<String, String>> group = groups.get(key);
            if (group == null) {
                group = new ArrayList<>();
                groups.put(key, group);
            }
            group.add(processor);
        }
        List<String> parts = new ArrayList<>();
        String vendor = null;
        String identification = null;
        for (Map.Entry<List<Integer>, List<Map<String, String>>> group : groups.entrySet()) {
            Integer implementer = group.getKey().get(0);
            Integer part = group.getKey().get(1);
            if (implementer == null) {
                continue;
            }
            if (vendor == null) {
                vendor = ArmCpuParts.implementerName(implementer);
            }
            String name;
            if (part != null) {
                String known = ArmCpuParts.partName(implementer, part);
                name = known != null ? known : "part 0x" + String.format(Locale.ROOT, "%03x", part);
            } else {
                name = "unknown part";
            }
            parts.add(group.getValue().size() + "× " + name);
            if (identification == null) {
                Map<String, String> firstOfGroup = group.getValue().get(0);
                identification = "Implementer 0x" + String.format(Locale.ROOT, "%02x", implementer)
                        + ", Part " + orEmpty(firstOfGroup.get("CPU part"))
                        + ", Variant " + orEmpty(firstOfGroup.get("CPU variant"))
                        + ", Revision " + orEmpty(firstOfGroup.get("CPU revision"));
            }
        }
        String soc = TextFile.read(paths.get("/sys/devices/soc0/machine"));
        if (soc == null && !processors.isEmpty()) {
            soc = processors.get(0).get("Hardware");
        }
        String model = !parts.isEmpty() ? String.join(" + ", parts) : processors.isEmpty() ? null : processors.get(0).get("model name");
        if (soc != null && model != null) {
            model = soc + " (" + model + ")";
        }
        return new String[] {vendor, model != null ? model : soc, identification};
    }

    /** {performance cores, efficiency cores, source}. */
    private Object[] hybridCores(Map<Integer, List<Long>> coreOf, List<File> cpuDirs) {
        // Intel hybrid: the perf PMUs list which logical CPUs are P-cores and E-cores.
        List<Integer> pCpus = TextFile.parseCpuList(TextFile.read(paths.get("/sys/devices/cpu_core/cpus")));
        List<Integer> eCpus = TextFile.parseCpuList(TextFile.read(paths.get("/sys/devices/cpu_atom/cpus")));
        if (!pCpus.isEmpty() && !eCpus.isEmpty()) {
            return new Object[] {distinctCores(pCpus, coreOf), distinctCores(eCpus, coreOf), "perf PMU (cpu_core/cpu_atom)"};
        }
        // ARM big.LITTLE / DynamIQ: cores with the smallest capacity are the efficiency cores.
        Map<Integer, Long> capacities = new LinkedHashMap<>();
        for (File dir : cpuDirs) {
            Long capacity = TextFile.readLong(new File(dir, "cpu_capacity"));
            if (capacity != null) {
                capacities.put(TextFile.parseInt(dir.getName().substring(3)), capacity);
            }
        }
        if (new HashSet<>(capacities.values()).size() > 1) {
            long minimum = Long.MAX_VALUE;
            for (long capacity : capacities.values()) {
                minimum = Math.min(minimum, capacity);
            }
            int efficiency = 0;
            for (long capacity : capacities.values()) {
                if (capacity == minimum) {
                    efficiency++;
                }
            }
            return new Object[] {capacities.size() - efficiency, efficiency, "cpu_capacity"};
        }
        return new Object[] {null, null, null};
    }

    private static int distinctCores(List<Integer> cpus, Map<Integer, List<Long>> coreOf) {
        Set<List<Long>> distinct = new HashSet<>();
        for (int cpu : cpus) {
            List<Long> core = coreOf.get(cpu);
            distinct.add(core != null ? core : Arrays.asList(-1L, -1L, (long) cpu));
        }
        return distinct.size();
    }

    /** {base, max, current} in MHz. */
    private Double[] frequencies(List<File> cpuDirs, String model) {
        Double max = null;
        Double base = null;
        double currentSum = 0;
        int currentCount = 0;
        for (File dir : cpuDirs) {
            Long maxKhz = TextFile.readLong(new File(dir, "cpufreq/cpuinfo_max_freq"));
            if (maxKhz != null) {
                max = Math.max(max == null ? 0 : max, maxKhz / 1000.0);
            }
            if (base == null) {
                Long baseKhz = TextFile.readLong(new File(dir, "cpufreq/base_frequency"));
                if (baseKhz != null) {
                    base = baseKhz / 1000.0;
                }
            }
            Long curKhz = TextFile.readLong(new File(dir, "cpufreq/scaling_cur_freq"));
            if (curKhz != null) {
                currentSum += curKhz / 1000.0;
                currentCount++;
            }
        }
        // Intel brand strings state the base frequency ("... @ 2.30GHz").
        if (base == null && model != null) {
            int at = model.lastIndexOf('@');
            if (at >= 0) {
                String text = TextFile.trim(model.substring(at + 1));
                if (text.toLowerCase(Locale.ROOT).endsWith("ghz")) {
                    try {
                        base = Double.parseDouble(text.substring(0, text.length() - 3)) * 1000;
                    } catch (NumberFormatException ignored) {
                        // not a frequency
                    }
                }
            }
        }
        return new Double[] {base, max, currentCount > 0 ? currentSum / currentCount : null};
    }

    private List<CacheInfo> readCaches() {
        List<CacheInfo> result = new ArrayList<>();
        List<File> cpuDirs = cpuDirectories();
        if (cpuDirs.isEmpty()) {
            return result;
        }
        for (File index : LinuxPaths.entries(new File(cpuDirs.get(0), "cache"), "index*")) {
            Long level = TextFile.readLong(new File(index, "level"));
            String type = TextFile.read(new File(index, "type"));
            Long size = TextFile.parseSize(TextFile.read(new File(index, "size")));
            if (level == null || type == null || size == null) {
                continue;
            }
            Set<String> shared = new HashSet<>();
            for (File dir : cpuDirs) {
                String list = TextFile.read(new File(dir, "cache/" + index.getName() + "/shared_cpu_list"));
                if (list != null) {
                    shared.add(list);
                }
            }
            result.add(new CacheInfo((int) (long) level, type, size, shared.isEmpty() ? null : shared.size()));
        }
        return result;
    }

    // -------------------------------------------------------------------- GPU

    List<GpuInfo> readGpus(List<String> diagnostics) {
        List<GpuInfo> gpus = new ArrayList<>();
        for (LinuxGpus.Device device : LinuxGpus.enumerate(paths)) {
            Long vram = null;
            String driverVersion = device.driver == null ? null : TextFile.read(paths.get("/sys/module/" + device.driver + "/version"));
            if (device.vendorId != null && device.vendorId == 0x10de && "nvidia".equals(device.driver)) {
                diagnostics.add("NVIDIA GPU details (VRAM, exact name) need NVML (libnvidia-ml), which ships with the proprietary driver.");
            }
            if ("amdgpu".equals(device.driver)) {
                vram = TextFile.readLong(new File(device.deviceDirectory, "mem_info_vram_total"));
            }
            Object[] classification = LinuxGpus.classify(device, vram);
            GpuInfo gpu = new GpuInfo();
            gpu.name = LinuxGpus.name(device);
            gpu.vendor = LinuxGpus.vendor(device);
            gpu.vendorId = device.vendorId == null ? null : LinuxGpus.hex4(device.vendorId);
            gpu.deviceId = device.deviceId == null ? null : LinuxGpus.hex4(device.deviceId);
            gpu.driverVersion = driverVersion == null ? device.driver : device.driver + " " + driverVersion;
            gpu.dedicatedMemoryBytes = vram;
            gpu.type = (GpuType) classification[0];
            gpu.typeSource = (String) classification[1];
            gpu.source = "DRM sysfs";
            gpus.add(gpu);
        }
        if (gpus.isEmpty()) {
            GpuInfo mobile = mobileGpu();
            if (mobile != null) {
                gpus.add(mobile);
            }
        }
        if (gpus.isEmpty()) {
            diagnostics.add("No GPU found through DRM (/sys/class/drm): no display driver loaded, a headless server or a container. The graphics benchmark reports the renderer it actually uses.");
        }
        return gpus;
    }

    /**
     * The GPU of a phone without a DRM card that apps can see: Qualcomm Adreno (kgsl, "Adreno750v2") or Arm Mali
     * ("Mali-G715 10 cores r0p0 0xA862"). Both are part of the system-on-chip.
     */
    private GpuInfo mobileGpu() {
        String adreno = TextFile.read(paths.get("/sys/class/kgsl/kgsl-3d0/gpu_model"));
        if (adreno != null && !TextFile.trim(adreno).isEmpty()) {
            adreno = TextFile.trim(adreno);
            Matcher model = ADRENO.matcher(adreno);
            GpuInfo gpu = new GpuInfo();
            gpu.name = model.find() ? "Qualcomm Adreno " + model.group(1) : "Qualcomm " + adreno;
            gpu.vendor = "Qualcomm";
            gpu.type = GpuType.Integrated;
            gpu.typeSource = "system-on-chip GPU";
            gpu.source = "kgsl sysfs (gpu_model)";
            return gpu;
        }
        String mali = TextFile.read(paths.get("/sys/class/misc/mali0/device/gpuinfo"));
        if (mali != null && !TextFile.trim(mali).isEmpty()) {
            mali = TextFile.trim(mali);
            Matcher model = MALI.matcher(mali);
            GpuInfo gpu = new GpuInfo();
            if (!model.find()) {
                gpu.name = mali;
            } else {
                gpu.name = model.group(2) != null ? "Arm " + model.group(1) + " MC" + model.group(2) : "Arm " + model.group(1);
            }
            gpu.vendor = "Arm";
            gpu.type = GpuType.Integrated;
            gpu.typeSource = "system-on-chip GPU";
            gpu.source = "Mali sysfs (gpuinfo)";
            return gpu;
        }
        return null;
    }

    // ----------------------------------------------------------------- system

    SystemInfo readSystem(String hypervisor, List<String> diagnostics) {
        Map<String, String> osRelease = TextFile.readKeyValues(paths.get("/etc/os-release"));
        String dtModel = TextFile.read(paths.get("/sys/firmware/devicetree/base/model"));
        dtModel = meaningful(dtModel != null ? dtModel : TextFile.read(paths.get("/proc/device-tree/model")));
        String manufacturer = dmi("sys_vendor");
        String productName = dmi("product_name");
        String product = productName != null ? productName : dtModel;
        if (manufacturer == null && product == null) {
            diagnostics.add("Device model and firmware: no DMI or device-tree information is exposed (common in virtual machines and containers).");
        }
        String firmwareType = paths.get("/sys/firmware/efi").isDirectory()
                ? "UEFI"
                : (runtime.osArchitecture.equals("X64") || runtime.osArchitecture.equals("X86")) && paths.get("/sys/firmware").isDirectory() ? "BIOS (legacy)" : null;
        Long uptime = null;
        String up = TextFile.read(paths.get("/proc/uptime"));
        if (up != null) {
            try {
                uptime = io.github.hardwarebenchmark.java.report.Json.ticksFromSeconds(Double.parseDouble(up.split(" ")[0]));
            } catch (NumberFormatException ignored) {
                // unreadable uptime
            }
        }
        String text = (manufacturer == null ? "" : manufacturer) + " " + (product == null ? "" : product);
        boolean productLooksVirtual = TextFile.containsIgnoreCase(text, "QEMU") || TextFile.containsIgnoreCase(text, "KVM")
                || TextFile.containsIgnoreCase(text, "VirtualBox") || TextFile.containsIgnoreCase(text, "VMware")
                || TextFile.containsIgnoreCase(text, "Virtual Machine");

        SystemInfo system = new SystemInfo();
        String prettyName = osRelease.get("PRETTY_NAME");
        system.osName = prettyName != null ? prettyName : osRelease.containsKey("NAME") ? osRelease.get("NAME") : "Linux";
        system.osVersion = osRelease.get("VERSION_ID");
        system.kernelVersion = TextFile.read(paths.get("/proc/sys/kernel/osrelease"));
        system.osArchitecture = runtime.osArchitecture;
        system.processArchitecture = runtime.processArchitecture;
        system.deviceManufacturer = manufacturer;
        system.deviceModel = product;
        system.motherboardVendor = dmi("board_vendor");
        system.motherboardModel = dmi("board_name");
        system.firmwareType = firmwareType;
        system.firmwareVendor = dmi("bios_vendor");
        system.firmwareVersion = dmi("bios_version");
        system.firmwareDate = dmi("bios_date");
        system.uptimeTicks = uptime;
        system.runtimeVersion = runtime.runtimeVersion;
        system.runtimeIdentifier = runtime.runtimeIdentifier;
        system.isVirtualMachine = hypervisor != null || productLooksVirtual;
        system.hostName = paths.isLiveSystem() ? runtime.hostName : null;
        return system;
    }

    private String dmi(String name) {
        return meaningful(TextFile.read(paths.get("/sys/class/dmi/id/" + name)));
    }

    /** {path, type} of the power supplies, peripheral batteries (scope "Device") excluded. */
    private List<String[]> powerSupplies() {
        List<String[]> supplies = new ArrayList<>();
        for (File path : paths.directories("/sys/class/power_supply")) {
            String type = TextFile.read(new File(path, "type"));
            if (type == null || "Device".equals(TextFile.read(new File(path, "scope")))) {
                continue;
            }
            supplies.add(new String[] {path.getPath(), type});
        }
        return supplies;
    }

    private static String vendorName(String cpuidVendor) {
        if (cpuidVendor == null) {
            return null;
        }
        switch (cpuidVendor) {
            case "GenuineIntel":
                return "Intel";
            case "AuthenticAMD":
                return "AMD";
            case "HygonGenuine":
                return "Hygon";
            case "CentaurHauls":
                return "Centaur / Zhaoxin";
            case "  Shanghai  ":
            case "Shanghai":
                return "Zhaoxin";
            default:
                return cpuidVendor;
        }
    }

    /** The brand string with runs of spaces reduced to one, as the .NET CPUID reader returns it. */
    static String collapseSpaces(String value) {
        if (value == null) {
            return null;
        }
        String result = TextFile.trim(value);
        while (result.contains("  ")) {
            result = result.replace("  ", " ");
        }
        return result.isEmpty() ? null : result;
    }

    static String meaningful(String value) {
        if (value == null) {
            return null;
        }
        String trimmed = TextFile.trim(value);
        for (String placeholder : PLACEHOLDER_VALUES) {
            if (placeholder.equalsIgnoreCase(trimmed)) {
                return null;
            }
        }
        return trimmed;
    }

    private static Long kiloBytes(String line) {
        List<String> parts = new ArrayList<>();
        for (String part : line.split(" ")) {
            if (!part.isEmpty()) {
                parts.add(part);
            }
        }
        Long kb = parts.size() >= 2 ? TextFile.parseLong(parts.get(1)) : null;
        return kb == null ? null : kb * 1024;
    }

    private static String orEmpty(String value) {
        return value == null ? "" : value;
    }

    /** ARM "Features" whose name means something else among the x86 flags of {@link #FLAG_NAMES}. */
    private static final Map<String, String> ARM_FEATURE_NAMES = new HashMap<>();
    private static final Map<String, String> FLAG_NAMES = new HashMap<>();

    static {
        ARM_FEATURE_NAMES.put("aes", "ARMv8 AES");
        String[][] names = {
            {"sse3", "SSE3"}, {"pni", "SSE3"}, {"ssse3", "SSSE3"}, {"sse4_1", "SSE4.1"}, {"sse4_2", "SSE4.2"}, {"avx", "AVX"},
            {"avx2", "AVX2"}, {"fma", "FMA3"}, {"f16c", "F16C"}, {"bmi1", "BMI1"}, {"bmi2", "BMI2"}, {"popcnt", "POPCNT"},
            {"aes", "AES-NI"}, {"vaes", "VAES"}, {"pclmulqdq", "PCLMULQDQ"}, {"sha_ni", "SHA-NI"}, {"adx", "ADX"},
            {"rdrand", "RDRAND"}, {"rdseed", "RDSEED"}, {"avx512f", "AVX-512F"}, {"avx512dq", "AVX-512DQ"},
            {"avx512cd", "AVX-512CD"}, {"avx512bw", "AVX-512BW"}, {"avx512vl", "AVX-512VL"}, {"avx512_vnni", "AVX-512 VNNI"},
            {"avx512_bf16", "AVX-512 BF16"}, {"avx512_fp16", "AVX-512 FP16"}, {"avx_vnni", "AVX-VNNI"}, {"amx_tile", "AMX-TILE"},
            {"amx_bf16", "AMX-BF16"}, {"amx_int8", "AMX-INT8"}, {"vmx", "VT-x"}, {"svm", "AMD-V"}, {"asimd", "NEON (AdvSIMD)"},
            {"sha1", "ARMv8 SHA-1"}, {"sha2", "ARMv8 SHA-256"}, {"sha3", "ARMv8.2 SHA-3"}, {"sha512", "ARMv8.2 SHA-512"},
            {"crc32", "ARMv8 CRC32"}, {"pmull", "ARMv8 PMULL"}, {"atomics", "ARMv8.1 LSE atomics"},
            {"asimdhp", "ARMv8.2 FP16 (AdvSIMD)"}, {"asimddp", "ARMv8.2 DotProd"}, {"asimdfhm", "ARMv8.2 FHM"}, {"sve", "SVE"},
            {"sve2", "SVE2"}, {"i8mm", "I8MM"}, {"bf16", "BF16"}, {"sme", "SME"},
        };
        for (String[] pair : names) {
            FLAG_NAMES.put(pair[0], pair[1]);
        }
    }
}
