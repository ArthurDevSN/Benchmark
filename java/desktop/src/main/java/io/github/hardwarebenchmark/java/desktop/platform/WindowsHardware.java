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
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryModuleInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.OsThermalState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerSource;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageMediaType;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.SystemInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.VolumeInfo;
import io.github.hardwarebenchmark.java.device.PciIds;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.report.Json;
import java.io.File;
import java.io.IOException;
import java.lang.management.ManagementFactory;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.IntBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.file.FileStore;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Base64;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import org.lwjgl.system.JNI;
import org.lwjgl.system.MemoryStack;
import org.lwjgl.system.MemoryUtil;
import org.lwjgl.system.windows.DEVMODE;
import org.lwjgl.system.windows.DISPLAY_DEVICE;
import org.lwjgl.system.windows.User32;
import org.lwjgl.system.windows.WinBase;

/**
 * Windows hardware information without administrator rights, as the .NET Windows provider gathers it. What .NET
 * reads with P/Invoke comes from the same sources where Java can reach them: the registry hardware description and
 * WMI through one PowerShell query (processor, firmware, memory modules, display adapters, physical disks, power
 * plan), GetLogicalProcessorInformationEx, GetSystemPowerStatus, GetFirmwareType and the power slider through LWJGL,
 * EnumDisplayDevices / EnumDisplaySettings for the displays, and the JVM's own CPUID read for the instruction sets.
 */
public final class WindowsHardware implements DesktopHardware {
    private static final List<String> PLACEHOLDER_VALUES = Arrays.asList(
            "To Be Filled By O.E.M.", "Default string", "System Product Name", "System manufacturer", "Not Applicable",
            "Not Specified", "None", "N/A", "0123456789", "Unknown", "OEM", "O.E.M.", "Type1ProductConfigId", "Base Board Product Name");
    private static final Pattern IDENTIFIER = Pattern.compile("Family (\\d+) Model (\\d+) Stepping (\\d+)");
    private static final Pattern PCI_IDS = Pattern.compile("VEN_([0-9A-Fa-f]{4})&DEV_([0-9A-Fa-f]{4})");

    /** One PowerShell run: registry values and WMI classes as JSON (UTF-8). */
    private static final String QUERY = String.join("\n",
            "$ErrorActionPreference = 'SilentlyContinue'",
            "$ProgressPreference = 'SilentlyContinue'",
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8",
            "$r = @{}",
            "$c = Get-ItemProperty -Path 'HKLM:\\HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0'",
            "$r.cpu = @{ name = $c.ProcessorNameString; vendor = $c.VendorIdentifier; identifier = $c.Identifier; mhz = $c.'~MHz' }",
            "$b = Get-ItemProperty -Path 'HKLM:\\HARDWARE\\DESCRIPTION\\System\\BIOS'",
            "$r.bios = @{ manufacturer = $b.SystemManufacturer; product = $b.SystemProductName; boardVendor = $b.BaseBoardManufacturer;"
                    + " boardProduct = $b.BaseBoardProduct; vendor = $b.BIOSVendor; version = $b.BIOSVersion; date = $b.BIOSReleaseDate }",
            "$v = Get-ItemProperty -Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion'",
            "$r.os = @{ product = $v.ProductName; display = $v.DisplayVersion; build = $v.CurrentBuildNumber; ubr = $v.UBR;"
                    + " major = $v.CurrentMajorVersionNumber; minor = $v.CurrentMinorVersionNumber }",
            "$r.computer = Get-CimInstance Win32_ComputerSystem | Select-Object HypervisorPresent, Manufacturer, Model",
            "$r.modules = @(Get-CimInstance Win32_PhysicalMemory | Select-Object Capacity, ConfiguredClockSpeed, Speed, Manufacturer,"
                    + " PartNumber, SMBIOSMemoryType, FormFactor, DeviceLocator)",
            "$r.arrays = @(Get-CimInstance Win32_PhysicalMemoryArray | Select-Object MemoryDevices)",
            "$r.gpus = @(Get-CimInstance Win32_VideoController | Select-Object Name, AdapterRAM, DriverVersion, PNPDeviceID)",
            "$r.vram = @(Get-ChildItem 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}' |"
                    + " ForEach-Object { $p = Get-ItemProperty $_.PSPath; if ($p.DriverDesc) { @{ name = $p.DriverDesc;"
                    + " bytes = $p.'HardwareInformation.qwMemorySize'; legacy = $p.'HardwareInformation.MemorySize' } } })",
            "$r.disks = @(Get-PhysicalDisk | Select-Object DeviceId, FriendlyName, Manufacturer, Model, MediaType, BusType, Size)",
            "$r.partitions = @(Get-Partition | Where-Object { $_.DriveLetter } | ForEach-Object { @{ letter = [string]$_.DriveLetter;"
                    + " disk = $_.DiskNumber } })",
            "$r.plan = (Get-CimInstance -Namespace root\\cimv2\\power -ClassName Win32_PowerPlan -Filter 'IsActive = TRUE').ElementName",
            "$r | ConvertTo-Json -Depth 5 -Compress");

    private final RuntimeDescription runtime;
    private final Object gate = new Object();
    private Json.Obj query;
    private boolean queried;

    public WindowsHardware(RuntimeDescription runtime) {
        this.runtime = runtime;
    }

    @Override
    public HardwareSnapshot capture() {
        List<String> diagnostics = new ArrayList<>();
        Json.Obj data = query(diagnostics);
        HardwareSnapshot snapshot = new HardwareSnapshot();
        snapshot.cpu = readCpu(data);
        snapshot.gpus = readGpus(data, diagnostics);
        snapshot.memory = readMemoryWithModules(data, diagnostics);
        snapshot.storage = readDisks(data);
        diagnostics.add("Disk SMART attributes and temperatures need administrator rights on Windows; they are not read.");
        diagnostics.add("CPU temperature and power on Windows need a kernel driver; the application does not install one.");
        snapshot.system = readSystem(data, snapshot.cpu.hypervisor);
        snapshot.displays = readDisplays();
        snapshot.battery = readBattery();
        snapshot.power = readPowerState();
        snapshot.diagnostics = diagnostics;
        return snapshot;
    }

    /** The PowerShell query, run once (WMI takes a second or two); null when PowerShell is not available. */
    private Json.Obj query(List<String> diagnostics) {
        synchronized (gate) {
            if (!queried) {
                queried = true;
                String encoded = Base64.getEncoder().encodeToString(QUERY.getBytes(StandardCharsets.UTF_16LE));
                String output = Commands.run(60_000, StandardCharsets.UTF_8, Arrays.asList(powerShell(), "-NoProfile", "-NonInteractive",
                        "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded));
                try {
                    Object parsed = output == null ? null : Json.parse(output.trim());
                    query = parsed instanceof Json.Obj ? (Json.Obj) parsed : null;
                } catch (RuntimeException e) {
                    query = null;
                }
            }
            if (query == null && diagnostics != null) {
                diagnostics.add("Windows PowerShell could not be run: processor, firmware, memory module, display adapter and disk details"
                        + " from the registry and WMI are missing.");
            }
            return query != null ? query : new Json.Obj();
        }
    }

    private static String powerShell() {
        String root = System.getenv("SystemRoot");
        File builtIn = new File(root != null ? root : "C:\\Windows", "System32\\WindowsPowerShell\\v1.0\\powershell.exe");
        return builtIn.isFile() ? builtIn.getPath() : "powershell.exe";
    }

    // -------------------------------------------------------------------- CPU

    private CpuInfo readCpu(Json.Obj data) {
        Json.Obj registry = obj(data, "cpu");
        Topology topology = Topology.read();
        JvmCpuInfo jvm = JvmCpuInfo.get();
        boolean x86 = runtime.processArchitecture.equals("X64") || runtime.processArchitecture.equals("X86");
        String vendor = text(registry, "vendor");
        String model = collapse(text(registry, "name"));
        String identification = text(registry, "identifier");
        if (x86) {
            // The .NET app reads CPUID: the registry holds the same vendor and brand strings and the display family,
            // model and stepping in its "Identifier" ("Intel64 Family 6 Model 207 Stepping 2").
            String signature = jvm.signature();
            if (signature == null && identification != null) {
                Matcher matcher = IDENTIFIER.matcher(identification);
                if (matcher.find()) {
                    int family = Integer.parseInt(matcher.group(1));
                    int number = Integer.parseInt(matcher.group(2));
                    signature = String.format(Locale.ROOT, "Family %d (0x%X), Model %d (0x%X), Stepping %d", family, family, number, number,
                            Integer.parseInt(matcher.group(3)));
                }
            }
            identification = signature != null ? signature : identification;
        }
        String hypervisor = null;
        Json.Obj computer = obj(data, "computer");
        boolean present = Boolean.TRUE.equals(computer.get("HypervisorPresent")) || x86 && jvm.hypervisorBit();
        if (present) {
            String guest = guestHypervisor(text(computer, "Manufacturer"), text(computer, "Model"));
            hypervisor = guest != null ? guest
                    : "Microsoft Hyper-V (this system is the host partition: Hyper-V or virtualization-based security is enabled)";
        }
        Double mhz = number(registry, "mhz");

        CpuInfo cpu = new CpuInfo();
        cpu.vendor = "GenuineIntel".equals(vendor) ? "Intel" : "AuthenticAMD".equals(vendor) ? "AMD" : vendor;
        cpu.model = model;
        cpu.architecture = runtime.osArchitecture;
        cpu.physicalCores = topology.cores;
        cpu.logicalProcessors = topology.logical > 0 ? topology.logical : Runtime.getRuntime().availableProcessors();
        cpu.packages = topology.packages;
        cpu.performanceCores = topology.performanceCores;
        cpu.efficiencyCores = topology.efficiencyCores;
        cpu.baseFrequencyMHz = mhz != null && mhz > 0 ? mhz : null;
        cpu.identification = identification;
        cpu.caches = topology.caches;
        cpu.instructionSets = jvm.instructionSets(!x86);
        cpu.hypervisor = hypervisor;
        cpu.source = "registry, GetLogicalProcessorInformationEx" + (jvm.signature() != null ? ", CPUID (read by the JVM)" : "");
        return cpu;
    }

    /** The hypervisor of a guest from the firmware strings the virtual machine presents. */
    static String guestHypervisor(String manufacturer, String model) {
        String text = ((manufacturer == null ? "" : manufacturer) + " " + (model == null ? "" : model)).toLowerCase(Locale.ROOT);
        if (text.contains("virtual machine") && text.contains("microsoft")) {
            return "Microsoft Hyper-V";
        }
        if (text.contains("vmware")) {
            return "VMware";
        }
        if (text.contains("virtualbox") || text.contains("innotek")) {
            return "VirtualBox";
        }
        if (text.contains("parallels")) {
            return "Parallels";
        }
        if (text.contains("qemu") || text.contains("kvm")) {
            return "KVM";
        }
        if (text.contains("xen")) {
            return "Xen";
        }
        return null;
    }

    /** Cores, packages, hybrid split and caches from GetLogicalProcessorInformationEx (the .NET parser). */
    static final class Topology {
        Integer cores;
        Integer packages;
        int logical;
        Integer performanceCores;
        Integer efficiencyCores;
        List<CacheInfo> caches = new ArrayList<>();

        private static final int RELATION_PROCESSOR_CORE = 0;
        private static final int RELATION_CACHE = 2;
        private static final int RELATION_PROCESSOR_PACKAGE = 3;
        private static final int RELATION_ALL = 0xFFFF;

        static Topology read() {
            try {
                long function = kernel32("GetLogicalProcessorInformationEx");
                if (function == 0) {
                    return new Topology();
                }
                try (MemoryStack stack = MemoryStack.stackPush()) {
                    IntBuffer length = stack.mallocInt(1);
                    length.put(0, 0);
                    JNI.invokePPI(RELATION_ALL, 0L, MemoryUtil.memAddress(length), function);
                    int size = length.get(0);
                    if (size <= 0) {
                        return new Topology();
                    }
                    ByteBuffer buffer = MemoryUtil.memAlloc(size);
                    try {
                        if (JNI.invokePPI(RELATION_ALL, MemoryUtil.memAddress(buffer), MemoryUtil.memAddress(length), function) == 0) {
                            return new Topology();
                        }
                        byte[] bytes = new byte[Math.min(size, length.get(0))];
                        buffer.get(0, bytes);
                        return parse(bytes);
                    } finally {
                        MemoryUtil.memFree(buffer);
                    }
                }
            } catch (RuntimeException | LinkageError e) {
                return new Topology();
            }
        }

        static Topology parse(byte[] data) {
            ByteBuffer record = ByteBuffer.wrap(data).order(ByteOrder.LITTLE_ENDIAN);
            List<int[]> coreList = new ArrayList<>(); // {efficiencyClass, threads}
            int packageCount = 0;
            Map<String, long[]> cacheMap = new TreeMap<>(); // "level|type" -> {size, count}
            int offset = 0;
            while (offset + 8 <= data.length) {
                int relationship = record.getInt(offset);
                int size = record.getInt(offset + 4);
                if (size <= 0 || offset + size > data.length) {
                    break;
                }
                switch (relationship) {
                    case RELATION_PROCESSOR_CORE: {
                        // PROCESSOR_RELATIONSHIP: Flags, EfficiencyClass, Reserved[20], GroupCount, GROUP_AFFINITY[] (16 bytes each).
                        int efficiencyClass = data[offset + 9] & 0xFF;
                        int groups = record.getShort(offset + 30) & 0xFFFF;
                        int threads = 0;
                        for (int g = 0; g < groups && offset + 32 + (g * 16) + 8 <= data.length; g++) {
                            threads += Long.bitCount(record.getLong(offset + 32 + (g * 16)));
                        }
                        coreList.add(new int[] {efficiencyClass, threads});
                        break;
                    }
                    case RELATION_PROCESSOR_PACKAGE:
                        packageCount++;
                        break;
                    case RELATION_CACHE: {
                        // CACHE_RELATIONSHIP: Level, Associativity, LineSize, CacheSize, Type.
                        int level = data[offset + 8] & 0xFF;
                        long cacheSize = record.getInt(offset + 12) & 0xFFFFFFFFL;
                        int typeCode = record.getInt(offset + 16);
                        String type = typeCode == 0 ? "Unified" : typeCode == 1 ? "Instruction" : typeCode == 2 ? "Data" : "Trace";
                        String key = level + "|" + type;
                        long[] existing = cacheMap.get(key);
                        if (existing == null) {
                            cacheMap.put(key, new long[] {cacheSize, 1});
                        } else {
                            existing[1]++;
                        }
                        break;
                    }
                    default:
                        break;
                }
                offset += size;
            }
            Topology topology = new Topology();
            Set<Integer> classes = new LinkedHashSet<>();
            int logical = 0;
            int top = 0;
            for (int[] core : coreList) {
                classes.add(core[0]);
                logical += core[1];
                top = Math.max(top, core[0]);
            }
            if (classes.size() > 1) {
                // Higher EfficiencyClass = higher performance (documented for PROCESSOR_RELATIONSHIP).
                int performance = 0;
                for (int[] core : coreList) {
                    performance += core[0] == top ? 1 : 0;
                }
                topology.performanceCores = performance;
                topology.efficiencyCores = coreList.size() - performance;
            }
            topology.cores = coreList.isEmpty() ? null : coreList.size();
            topology.packages = packageCount > 0 ? packageCount : null;
            topology.logical = logical > 0 ? logical : Runtime.getRuntime().availableProcessors();
            for (Map.Entry<String, long[]> entry : cacheMap.entrySet()) {
                String[] key = entry.getKey().split("\\|");
                topology.caches.add(new CacheInfo(Integer.parseInt(key[0]), key[1], entry.getValue()[0], (int) entry.getValue()[1]));
            }
            return topology;
        }
    }

    // ----------------------------------------------------------------- memory

    @Override
    public MemoryInfo readMemory() {
        MemoryInfo memory = new MemoryInfo();
        try {
            com.sun.management.OperatingSystemMXBean os = (com.sun.management.OperatingSystemMXBean) ManagementFactory.getOperatingSystemMXBean();
            memory.totalBytes = os.getTotalMemorySize(); // GlobalMemoryStatusEx ullTotalPhys
            memory.availableBytes = os.getFreeMemorySize(); // ullAvailPhys
            memory.source = "GlobalMemoryStatusEx";
        } catch (RuntimeException | LinkageError e) {
            memory.source = "GlobalMemoryStatusEx (failed)";
        }
        return memory;
    }

    private MemoryInfo readMemoryWithModules(Json.Obj data, List<String> diagnostics) {
        MemoryInfo memory = readMemory();
        List<MemoryModuleInfo> modules = new ArrayList<>();
        for (Json.Obj item : objects(data, "modules")) {
            Double configured = number(item, "ConfiguredClockSpeed");
            Double rated = number(item, "Speed");
            Double capacity = number(item, "Capacity");
            Double formFactor = number(item, "FormFactor");
            String form = formFactor == null ? null : formFactor == 8 ? "DIMM" : formFactor == 12 ? "SODIMM" : formFactor == 13 ? "SRIMM" : null;
            String partNumber = text(item, "PartNumber");
            modules.add(new MemoryModuleInfo(meaningful(text(item, "DeviceLocator")), capacity == null ? null : capacity.longValue(),
                    meaningful(text(item, "Manufacturer")), meaningful(partNumber == null ? null : partNumber.trim()),
                    configured != null && configured > 0 ? configured : rated != null && rated > 0 ? rated : null,
                    smbiosMemoryType(number(item, "SMBIOSMemoryType")), form));
        }
        Integer slots = null;
        for (Json.Obj item : objects(data, "arrays")) {
            Double devices = number(item, "MemoryDevices");
            if (devices != null) {
                slots = (slots == null ? 0 : slots) + devices.intValue();
            }
        }
        if (modules.isEmpty() && !data.has("modules")) {
            diagnostics.add("Memory modules (WMI Win32_PhysicalMemory) could not be read.");
        }
        Set<String> types = new LinkedHashSet<>();
        Double slowest = null;
        for (MemoryModuleInfo module : modules) {
            if (module.type != null) {
                types.add(module.type);
            }
            if (module.speedMTps != null) {
                slowest = slowest == null ? module.speedMTps : Math.min(slowest, module.speedMTps);
            }
        }
        memory.type = types.isEmpty() ? null : String.join(" / ", types);
        memory.speedMTps = slowest;
        memory.moduleCount = modules.isEmpty() ? null : modules.size();
        memory.slotCount = slots != null && slots > 0 ? slots : null;
        memory.modules = modules;
        if (!modules.isEmpty()) {
            memory.source = "GlobalMemoryStatusEx + WMI (SMBIOS)";
        }
        return memory;
    }

    static String smbiosMemoryType(Double type) {
        if (type == null) {
            return null;
        }
        switch (type.intValue()) {
            case 18: return "DDR";
            case 19: return "DDR2";
            case 24: return "DDR3";
            case 26: return "DDR4";
            case 27: return "LPDDR";
            case 28: return "LPDDR2";
            case 29: return "LPDDR3";
            case 30: return "LPDDR4";
            case 32: return "HBM";
            case 33: return "HBM2";
            case 34: return "DDR5";
            case 35: return "LPDDR5";
            case 36: return "HBM3";
            default: return null;
        }
    }

    @Override
    public CacheSizes readCacheSizes() {
        List<CacheInfo> caches = Topology.read().caches;
        Long l1 = null;
        Long l2 = null;
        CacheInfo last = null;
        for (CacheInfo cache : caches) {
            if (cache.level == 1 && !cache.type.equals("Instruction") && l1 == null) {
                l1 = cache.sizeBytes;
            }
            if (cache.level == 2 && !cache.type.equals("Instruction") && l2 == null) {
                l2 = cache.sizeBytes;
            }
            if (cache.level >= 3 && !cache.type.equals("Instruction") && (last == null || cache.level > last.level)) {
                last = cache;
            }
        }
        return new CacheSizes(l1, l2, last == null ? null : last.sizeBytes * (last.instances == null ? 1 : last.instances));
    }

    // -------------------------------------------------------------------- GPU

    private List<GpuInfo> readGpus(Json.Obj data, List<String> diagnostics) {
        List<GpuInfo> gpus = new ArrayList<>();
        List<Json.Obj> memory = objects(data, "vram");
        for (Json.Obj adapter : objects(data, "gpus")) {
            String name = text(adapter, "Name");
            if (name == null || name.trim().isEmpty() || name.contains("Microsoft Basic Render Driver")) {
                continue;
            }
            name = name.trim();
            Integer vendorId = null;
            Integer deviceId = null;
            String pnp = text(adapter, "PNPDeviceID");
            Matcher ids = pnp == null ? null : PCI_IDS.matcher(pnp);
            if (ids != null && ids.find()) {
                vendorId = Integer.parseInt(ids.group(1), 16);
                deviceId = Integer.parseInt(ids.group(2), 16);
            }
            Long dedicated = null;
            for (Json.Obj entry : memory) {
                if (name.equals(text(entry, "name"))) {
                    dedicated = registryBytes(entry.get("bytes"));
                    if (dedicated == null) {
                        dedicated = registryBytes(entry.get("legacy"));
                    }
                    break;
                }
            }
            Double adapterRam = number(adapter, "AdapterRAM");
            if (dedicated == null && adapterRam != null && adapterRam > 0) {
                dedicated = adapterRam.longValue(); // a 32-bit value: capped at 4 GiB
            }
            GpuInfo gpu = new GpuInfo();
            gpu.name = name;
            gpu.vendor = vendorId != null ? PciIds.vendorName(vendorId) : null;
            gpu.vendorId = vendorId != null ? String.format(Locale.ROOT, "%04x", vendorId) : null;
            gpu.deviceId = deviceId != null ? String.format(Locale.ROOT, "%04x", deviceId) : null;
            gpu.driverVersion = text(adapter, "DriverVersion");
            gpu.dedicatedMemoryBytes = dedicated != null && dedicated > 0 ? dedicated : null;
            Object[] type = gpuType(vendorId, name, gpu.dedicatedMemoryBytes);
            gpu.type = (GpuType) type[0];
            gpu.typeSource = (String) type[1];
            gpu.source = "WMI Win32_VideoController, display adapter registry";
            gpus.add(gpu);
        }
        if (gpus.isEmpty()) {
            diagnostics.add("No display adapter was reported by WMI (Win32_VideoController).");
        }
        return gpus;
    }

    /** Integrated or discrete without DXGI / Direct3D 12 (which Java cannot query): vendor and dedicated memory. */
    static Object[] gpuType(Integer vendorId, String name, Long dedicated) {
        if (vendorId != null && PciIds.isVirtualVendor(vendorId)) {
            return new Object[] {GpuType.Virtual, "virtual adapter vendor"};
        }
        if (dedicated != null && dedicated >= (2L << 30)) {
            return new Object[] {GpuType.Discrete, "dedicated memory of 2 GiB or more"};
        }
        if (vendorId != null && vendorId == 0x10de) {
            return new Object[] {GpuType.Discrete, "NVIDIA adapter"};
        }
        if (dedicated != null) {
            return new Object[] {GpuType.Integrated, "less than 2 GiB of dedicated memory"};
        }
        return new Object[] {GpuType.Unknown, "unknown (Direct3D 12 is not available to Java)"};
    }

    /** HardwareInformation.qwMemorySize: a QWORD, or a REG_BINARY on some drivers (bytes, little-endian). */
    static Long registryBytes(Object value) {
        if (value instanceof Double) {
            double bytes = (Double) value;
            return bytes > 0 ? (long) bytes : null;
        }
        if (value instanceof List) {
            List<?> list = (List<?>) value;
            long bytes = 0;
            for (int i = Math.min(8, list.size()) - 1; i >= 0; i--) {
                Object item = list.get(i);
                if (!(item instanceof Double)) {
                    return null;
                }
                bytes = (bytes << 8) | (((Double) item).longValue() & 0xFF);
            }
            return bytes > 0 ? bytes : null;
        }
        return null;
    }

    // ---------------------------------------------------------------- storage

    private List<StorageDeviceInfo> readDisks(Json.Obj data) {
        Map<Integer, List<VolumeInfo>> volumes = new TreeMap<>();
        for (Json.Obj partition : objects(data, "partitions")) {
            String letter = text(partition, "letter");
            Double disk = number(partition, "disk");
            if (letter == null || letter.trim().isEmpty() || disk == null) {
                continue;
            }
            String root = letter.trim().substring(0, 1) + ":\\";
            try {
                FileStore store = Files.getFileStore(Paths.get(root));
                volumes.computeIfAbsent(disk.intValue(), k -> new ArrayList<>())
                        .add(new VolumeInfo(root, store.type(), store.getTotalSpace(), store.getUsableSpace()));
            } catch (IOException | RuntimeException ignored) {
                // Not ready (card reader without a card...).
            }
        }
        List<StorageDeviceInfo> disks = new ArrayList<>();
        for (Json.Obj disk : objects(data, "disks")) {
            Double number = disk.get("DeviceId") instanceof String ? parseDouble((String) disk.get("DeviceId")) : number(disk, "DeviceId");
            disks.add(describeDisk(disk, number == null ? null : number.intValue(),
                    number == null ? new ArrayList<>() : volumes.getOrDefault(number.intValue(), new ArrayList<>())));
        }
        return disks;
    }

    static StorageDeviceInfo describeDisk(Json.Obj disk, Integer number, List<VolumeInfo> volumes) {
        int bus = busType(disk.get("BusType"));
        Boolean seekPenalty = seekPenalty(disk.get("MediaType"));
        StorageMediaType byPenalty = seekPenalty == null ? StorageMediaType.Unknown : seekPenalty ? StorageMediaType.Hdd : StorageMediaType.Ssd;
        String interfaceName;
        StorageMediaType media;
        switch (bus) {
            case 17: interfaceName = "NVMe"; media = StorageMediaType.Nvme; break;
            case 11: interfaceName = "SATA"; media = byPenalty; break;
            case 3:
            case 2: interfaceName = "ATA"; media = byPenalty; break;
            case 7: interfaceName = "USB"; media = byPenalty; break;
            case 12: interfaceName = "SD"; media = StorageMediaType.SdCard; break;
            case 13: interfaceName = "MMC"; media = StorageMediaType.Emmc; break;
            case 19: interfaceName = "UFS"; media = StorageMediaType.Ufs; break;
            case 14:
            case 15: interfaceName = "Virtual"; media = StorageMediaType.Virtual; break;
            case 16: interfaceName = "Storage Spaces"; media = StorageMediaType.Unknown; break;
            case 8: interfaceName = "RAID"; media = byPenalty; break;
            case 1: interfaceName = "SCSI"; media = byPenalty; break;
            case 10: interfaceName = "SAS"; media = byPenalty; break;
            default: interfaceName = "Unknown"; media = byPenalty; break;
        }
        String vendor = meaningful(text(disk, "Manufacturer"));
        String product = text(disk, "FriendlyName");
        if (product == null || product.trim().isEmpty()) {
            product = text(disk, "Model");
        }
        product = product == null ? null : product.trim();
        String model = vendor != null && product != null && !product.startsWith(vendor) ? vendor + " " + product : product != null ? product : vendor;
        if ((media == StorageMediaType.Ssd || media == StorageMediaType.Hdd || media == StorageMediaType.Unknown) && model != null) {
            String lower = model.toLowerCase(Locale.ROOT);
            if (lower.contains("virtual") || lower.contains("vmware") || lower.contains("qemu") || lower.contains("vbox")) {
                media = StorageMediaType.Virtual;
            }
        }
        Double size = number(disk, "Size");
        StorageDeviceInfo info = new StorageDeviceInfo();
        info.model = model;
        info.vendor = vendor;
        info.deviceName = number == null ? null : "\\\\.\\PhysicalDrive" + number;
        info.capacityBytes = size != null && size > 0 ? size.longValue() : null;
        info.mediaType = media;
        info.interfaceName = interfaceName;
        info.isRemovable = bus == 7 || bus == 12 ? Boolean.TRUE : null;
        info.volumes = volumes;
        info.source = "WMI MSFT_PhysicalDisk";
        return info;
    }

    /** STORAGE_BUS_TYPE, given by Get-PhysicalDisk as a number or as its name. */
    static int busType(Object value) {
        if (value instanceof Double) {
            return ((Double) value).intValue();
        }
        if (!(value instanceof String)) {
            return 0;
        }
        switch (((String) value).trim().toLowerCase(Locale.ROOT)) {
            case "nvme": return 17;
            case "sata": return 11;
            case "ata": return 3;
            case "atapi": return 2;
            case "usb": return 7;
            case "sd": return 12;
            case "mmc": return 13;
            case "ufs": return 19;
            case "virtual": return 14;
            case "file backed virtual": return 15;
            case "storage spaces": return 16;
            case "raid": return 8;
            case "scsi": return 1;
            case "sas": return 10;
            default: return 0;
        }
    }

    /** MSFT_PhysicalDisk.MediaType: 3 = HDD, 4 = SSD, 5 = SCM; 0 = unspecified. */
    static Boolean seekPenalty(Object value) {
        String text = value instanceof Double ? String.valueOf(((Double) value).intValue()) : value instanceof String ? ((String) value).trim() : "";
        switch (text.toUpperCase(Locale.ROOT)) {
            case "3":
            case "HDD":
                return Boolean.TRUE;
            case "4":
            case "5":
            case "SSD":
            case "SCM":
                return Boolean.FALSE;
            default:
                return null;
        }
    }

    @Override
    public StorageDeviceInfo resolveStorageDevice(String path) {
        File absolute = new File(path).getAbsoluteFile();
        String full = absolute.getPath();
        if (full.startsWith("\\\\")) {
            StorageDeviceInfo share = new StorageDeviceInfo();
            share.model = "Network share";
            share.mediaType = StorageMediaType.Network;
            share.interfaceName = "network";
            share.source = "path";
            return share;
        }
        if (full.length() < 2 || full.charAt(1) != ':') {
            return null;
        }
        String letter = full.substring(0, 1).toUpperCase(Locale.ROOT);
        Json.Obj data = query(null);
        Integer diskNumber = null;
        for (Json.Obj partition : objects(data, "partitions")) {
            String value = text(partition, "letter");
            Double disk = number(partition, "disk");
            if (value != null && disk != null && value.trim().toUpperCase(Locale.ROOT).startsWith(letter)) {
                diskNumber = disk.intValue();
                break;
            }
        }
        if (diskNumber == null) {
            return null;
        }
        for (StorageDeviceInfo disk : readDisks(data)) {
            if (("\\\\.\\PhysicalDrive" + diskNumber).equals(disk.deviceName)) {
                return disk;
            }
        }
        return null;
    }

    // ----------------------------------------------------------------- system

    private SystemInfo readSystem(Json.Obj data, String hypervisor) {
        Json.Obj bios = obj(data, "bios");
        Json.Obj os = obj(data, "os");
        String build = text(os, "build");
        Integer buildNumber = build == null ? null : parseInt(build);
        String productName = text(os, "product");
        if (productName != null && buildNumber != null && buildNumber >= 22000) {
            productName = productName.replace("Windows 10", "Windows 11"); // ProductName was never updated for Windows 11
        }
        Double major = number(os, "major");
        Double minor = number(os, "minor");
        String version = (major != null ? major.intValue() : 10) + "." + (minor != null ? minor.intValue() : 0) + "." + (build != null ? build : "0")
                + ".0";
        String display = text(os, "display");
        Double ubr = number(os, "ubr");
        String manufacturer = meaningful(text(bios, "manufacturer"));
        String model = meaningful(text(bios, "product"));
        String text = ((manufacturer == null ? "" : manufacturer) + " " + (model == null ? "" : model)).toLowerCase(Locale.ROOT);
        boolean virtualModel = text.contains("virtual machine") || text.contains("vmware") || text.contains("virtualbox") || text.contains("qemu")
                || text.contains("kvm") || text.contains("parallels");
        boolean guest = virtualModel || (hypervisor != null && !hypervisor.contains("host partition"));

        SystemInfo system = new SystemInfo();
        system.osName = productName != null ? productName : "Windows";
        system.osVersion = display == null ? version : display + " (build " + (build != null ? build : "?") + (ubr == null ? "" : "." + ubr.intValue()) + ")";
        system.kernelVersion = version;
        system.osArchitecture = runtime.osArchitecture;
        system.processArchitecture = runtime.processArchitecture;
        system.deviceManufacturer = manufacturer;
        system.deviceModel = model;
        system.motherboardVendor = meaningful(text(bios, "boardVendor"));
        system.motherboardModel = meaningful(text(bios, "boardProduct"));
        system.firmwareType = firmwareType();
        system.firmwareVendor = meaningful(text(bios, "vendor"));
        system.firmwareVersion = meaningful(text(bios, "version"));
        system.firmwareDate = meaningful(text(bios, "date"));
        system.uptimeTicks = uptimeTicks();
        system.runtimeVersion = runtime.frameworkDescription;
        system.runtimeIdentifier = runtime.runtimeIdentifier;
        system.isVirtualMachine = guest;
        system.hostName = null; // never collected
        return system;
    }

    private static String firmwareType() {
        try (MemoryStack stack = MemoryStack.stackPush()) {
            long function = kernel32("GetFirmwareType");
            if (function == 0) {
                return null;
            }
            IntBuffer type = stack.callocInt(1);
            if (JNI.invokePI(MemoryUtil.memAddress(type), function) == 0) {
                return null;
            }
            return type.get(0) == 1 ? "BIOS (legacy)" : type.get(0) == 2 ? "UEFI" : null;
        } catch (RuntimeException | LinkageError e) {
            return null;
        }
    }

    private static Long uptimeTicks() {
        try {
            long function = kernel32("GetTickCount64");
            if (function == 0) {
                return null;
            }
            long millis = JNI.invokeJ(function);
            return millis * 10_000L; // TimeSpan ticks
        } catch (RuntimeException | LinkageError e) {
            return null;
        }
    }

    // --------------------------------------------------------------- displays

    private static List<DisplayInfo> readDisplays() {
        List<DisplayInfo> displays = new ArrayList<>();
        DISPLAY_DEVICE device = null;
        DISPLAY_DEVICE monitor = null;
        DEVMODE mode = null;
        try {
            device = DISPLAY_DEVICE.calloc();
            monitor = DISPLAY_DEVICE.calloc();
            mode = DEVMODE.calloc();
            for (int index = 0; index < 64; index++) {
                MemoryUtil.memSet(device.address(), 0, DISPLAY_DEVICE.SIZEOF);
                device.cb(DISPLAY_DEVICE.SIZEOF);
                if (!User32.EnumDisplayDevices((CharSequence) null, index, device, 0)) {
                    break;
                }
                int flags = device.StateFlags();
                if ((flags & 0x1) == 0) { // DISPLAY_DEVICE_ATTACHED_TO_DESKTOP
                    continue;
                }
                String deviceName = device.DeviceNameString();
                MemoryUtil.memSet(mode.address(), 0, DEVMODE.SIZEOF);
                mode.dmSize((short) DEVMODE.SIZEOF);
                if (!User32.EnumDisplaySettingsEx(deviceName, User32.ENUM_CURRENT_SETTINGS, mode, 0)) {
                    continue;
                }
                String monitorName = null;
                MemoryUtil.memSet(monitor.address(), 0, DISPLAY_DEVICE.SIZEOF);
                monitor.cb(DISPLAY_DEVICE.SIZEOF);
                if (User32.EnumDisplayDevices(deviceName, 0, monitor, 0)) {
                    monitorName = monitor.DeviceStringString().trim();
                }
                int frequency = mode.dmDisplayFrequency();
                String shortName = deviceName.replaceFirst("^[\\\\.]+", "");
                displays.add(new DisplayInfo(monitorName == null || monitorName.isEmpty() ? deviceName : monitorName + " (" + shortName + ")",
                        mode.dmPelsWidth(), mode.dmPelsHeight(), frequency > 1 ? (double) frequency : null, null, (flags & 0x4) != 0));
            }
        } catch (RuntimeException | LinkageError e) {
            // No display information.
        } finally {
            if (device != null) {
                device.free();
            }
            if (monitor != null) {
                monitor.free();
            }
            if (mode != null) {
                mode.free();
            }
        }
        return displays;
    }

    // ------------------------------------------------------------------ power

    /** GetSystemPowerStatus: SYSTEM_POWER_STATUS {ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag, ...}. */
    private static int[] powerStatus() {
        try (MemoryStack stack = MemoryStack.stackPush()) {
            long function = kernel32("GetSystemPowerStatus");
            if (function == 0) {
                return null;
            }
            ByteBuffer status = stack.calloc(12);
            if (JNI.invokePI(MemoryUtil.memAddress(status), function) == 0) {
                return null;
            }
            return new int[] {status.get(0) & 0xFF, status.get(1) & 0xFF, status.get(2) & 0xFF, status.get(3) & 0xFF};
        } catch (RuntimeException | LinkageError e) {
            return null;
        }
    }

    @Override
    public PowerInfo readPowerState() {
        int[] status = powerStatus();
        PowerInfo power = new PowerInfo();
        power.source = status == null ? PowerSource.Unknown : status[0] == 1 ? PowerSource.Ac : status[0] == 0 ? PowerSource.Battery : PowerSource.Unknown;
        power.powerMode = powerMode();
        power.lowPowerMode = status == null ? null : status[3] == 1;
        power.thermalState = OsThermalState.Unknown;
        return power;
    }

    private BatteryInfo readBattery() {
        int[] status = powerStatus();
        if (status == null || (status[1] & 128) != 0 || status[1] == 255) {
            return null; // no system battery (desktop) or unknown
        }
        BatteryInfo battery = new BatteryInfo();
        battery.state = (status[1] & 8) != 0 ? BatteryState.Charging
                : status[0] == 0 ? BatteryState.Discharging : status[2] == 100 ? BatteryState.Full : BatteryState.NotCharging;
        battery.chargePercent = status[2] <= 100 ? (double) status[2] : null;
        return battery;
    }

    /** "Power plan: Balanced; Power mode: Best performance", as the .NET app describes it. */
    private String powerMode() {
        List<String> parts = new ArrayList<>();
        Json.Obj data;
        synchronized (gate) {
            data = queried ? query : null;
        }
        String plan = data == null ? null : text(data, "plan");
        if (plan != null && !plan.trim().isEmpty()) {
            parts.add("Power plan: " + plan.trim());
        }
        String overlay = overlayScheme();
        if (overlay != null) {
            parts.add("Power mode: " + overlay);
        }
        return parts.isEmpty() ? null : String.join("; ", parts);
    }

    private static String overlayScheme() {
        try (MemoryStack stack = MemoryStack.stackPush()) {
            long library = WinBase.LoadLibrary(null, "powrprof.dll");
            if (library == 0) {
                return null;
            }
            long function = WinBase.GetProcAddress(null, library, "PowerGetEffectiveOverlayScheme");
            if (function == 0) {
                return null; // Windows versions without the power slider
            }
            ByteBuffer guid = stack.calloc(16);
            if (JNI.invokePI(MemoryUtil.memAddress(guid), function) != 0) {
                return null;
            }
            guid.order(ByteOrder.LITTLE_ENDIAN);
            String text = String.format(Locale.ROOT, "%08X-%04X-%04X-%02X%02X-%02X%02X%02X%02X%02X%02X", guid.getInt(0), guid.getShort(4) & 0xFFFF,
                    guid.getShort(6) & 0xFFFF, guid.get(8), guid.get(9), guid.get(10), guid.get(11), guid.get(12), guid.get(13), guid.get(14),
                    guid.get(15));
            switch (text) {
                case "00000000-0000-0000-0000-000000000000":
                    return "Balanced";
                case "DED574B5-45A0-4F42-8737-46345C09C238":
                    return "Best performance";
                case "961CC777-2547-4F9D-8174-7D86181B8A7A":
                    return "Best power efficiency";
                default:
                    return "overlay " + text;
            }
        } catch (RuntimeException | LinkageError e) {
            return null;
        }
    }

    @Override
    public long pageSize() {
        return 4096;
    }

    // ---------------------------------------------------------------- helpers

    private static long kernel32(String name) {
        long module = WinBase.GetModuleHandle(null, "kernel32.dll");
        return module == 0 ? 0 : WinBase.GetProcAddress(null, module, name);
    }

    static String meaningful(String value) {
        if (value == null) {
            return null;
        }
        String trimmed = value.trim();
        if (trimmed.isEmpty()) {
            return null;
        }
        for (String placeholder : PLACEHOLDER_VALUES) {
            if (placeholder.equalsIgnoreCase(trimmed)) {
                return null;
            }
        }
        return trimmed;
    }

    private static String collapse(String value) {
        if (value == null) {
            return null;
        }
        String collapsed = value.trim().replaceAll("\\s{2,}", " ");
        return collapsed.isEmpty() ? null : collapsed;
    }

    private static Json.Obj obj(Json.Obj data, String key) {
        Json.Obj value = data == null ? null : data.getObj(key);
        return value != null ? value : new Json.Obj();
    }

    /** A JSON array of objects (ConvertTo-Json writes a single element as an object). */
    private static List<Json.Obj> objects(Json.Obj data, String key) {
        List<Json.Obj> result = new ArrayList<>();
        Object value = data == null ? null : data.get(key);
        if (value instanceof Json.Obj) {
            result.add((Json.Obj) value);
        } else if (value instanceof List) {
            for (Object item : (List<?>) value) {
                if (item instanceof Json.Obj) {
                    result.add((Json.Obj) item);
                }
            }
        }
        return result;
    }

    private static String text(Json.Obj data, String key) {
        Object value = data == null ? null : data.get(key);
        if (value instanceof String) {
            return (String) value;
        }
        if (value instanceof Double) {
            double number = (Double) value;
            return number == Math.rint(number) ? Long.toString((long) number) : Double.toString(number);
        }
        return null;
    }

    private static Double number(Json.Obj data, String key) {
        Object value = data == null ? null : data.get(key);
        if (value instanceof Double) {
            return (Double) value;
        }
        return value instanceof String ? parseDouble((String) value) : null;
    }

    private static Double parseDouble(String text) {
        try {
            return Double.parseDouble(text.trim());
        } catch (NumberFormatException e) {
            return null;
        }
    }

    private static Integer parseInt(String text) {
        try {
            return Integer.parseInt(text.trim());
        } catch (NumberFormatException e) {
            return null;
        }
    }
}
