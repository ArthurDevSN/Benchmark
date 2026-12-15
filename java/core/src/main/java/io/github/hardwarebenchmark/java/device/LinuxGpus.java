package io.github.hardwarebenchmark.java.device;

import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuType;

import java.io.File;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** GPUs registered with the kernel DRM subsystem (/sys/class/drm/cardN), and PCI vendor names. */
final class LinuxGpus {
    private static final List<String> FIRMWARE_FRAMEBUFFERS = Arrays.asList("simpledrm", "simplefb", "efifb", "vesafb", "ofdrm");
    private static final Map<Integer, String> GRAPHICS_VENDORS = new HashMap<>();
    private static final String[] PCI_DATABASES = {"/usr/share/hwdata/pci.ids", "/usr/share/misc/pci.ids", "/usr/share/pci.ids"};

    static {
        GRAPHICS_VENDORS.put(0x10de, "NVIDIA");
        GRAPHICS_VENDORS.put(0x1002, "AMD");
        GRAPHICS_VENDORS.put(0x1022, "AMD");
        GRAPHICS_VENDORS.put(0x8086, "Intel");
        GRAPHICS_VENDORS.put(0x1af4, "Red Hat (virtio)");
        GRAPHICS_VENDORS.put(0x1b36, "Red Hat (QEMU)");
        GRAPHICS_VENDORS.put(0x1234, "QEMU");
        GRAPHICS_VENDORS.put(0x15ad, "VMware");
        GRAPHICS_VENDORS.put(0x1414, "Microsoft");
        GRAPHICS_VENDORS.put(0x80ee, "Oracle VirtualBox");
        GRAPHICS_VENDORS.put(0x5143, "Qualcomm");
        GRAPHICS_VENDORS.put(0x1a03, "ASPEED");
        GRAPHICS_VENDORS.put(0x102b, "Matrox");
        GRAPHICS_VENDORS.put(0x106b, "Apple");
        GRAPHICS_VENDORS.put(0x13b5, "ARM");
        GRAPHICS_VENDORS.put(0x14e4, "Broadcom");
        GRAPHICS_VENDORS.put(0x1013, "Cirrus Logic");
        GRAPHICS_VENDORS.put(0x1ed5, "Moore Threads");
        GRAPHICS_VENDORS.put(0x1d17, "Zhaoxin");
    }

    private LinuxGpus() {
    }

    static final class Device {
        final String card;
        final File deviceDirectory;
        final String driver;
        final Integer vendorId;
        final Integer deviceId;
        final String pciSlot;
        final Boolean bootVga;

        Device(String card, File deviceDirectory, String driver, Integer vendorId, Integer deviceId, String pciSlot, Boolean bootVga) {
            this.card = card;
            this.deviceDirectory = deviceDirectory;
            this.driver = driver;
            this.vendorId = vendorId;
            this.deviceId = deviceId;
            this.pciSlot = pciSlot;
            this.bootVga = bootVga;
        }
    }

    static List<Device> enumerate(LinuxPaths paths) {
        List<Device> devices = new ArrayList<>();
        for (File card : paths.directories("/sys/class/drm", "card*")) {
            String name = card.getName();
            if (name.contains("-")) {
                continue; // connector (card0-HDMI-A-1), not a device
            }
            File device = new File(card, "device");
            String resolvedDriver = LinuxPaths.resolveMapped(new File(device, "driver"));
            String driver = resolvedDriver == null ? null : LinuxPaths.fileName(resolvedDriver);
            Integer vendorId = TextFile.parseHex(TextFile.read(new File(device, "vendor")));
            if (vendorId == null && driver != null && FIRMWARE_FRAMEBUFFERS.contains(driver)) {
                continue; // boot framebuffer handed over by the firmware, not a GPU
            }
            String resolved = LinuxPaths.resolveMapped(device);
            String slot = resolved == null ? null : LinuxPaths.fileName(resolved);
            Long bootVga = TextFile.readLong(new File(device, "boot_vga"));
            devices.add(new Device(name, device, driver, vendorId, TextFile.parseHex(TextFile.read(new File(device, "device"))),
                    slot != null && isPciSlot(slot) ? slot : null, bootVga == null ? null : bootVga == 1));
        }
        return devices;
    }

    /** Display name from pci.ids, or the vendor and PCI ids, or the driver. */
    static String name(Device device) {
        if (device.vendorId != null && device.deviceId != null) {
            String vendorName = vendorName(device.vendorId);
            String dbName = pciDeviceName(device.vendorId, device.deviceId);
            return dbName != null
                    ? TextFile.trim((vendorName == null ? "" : vendorName) + " " + dbName)
                    : (vendorName == null ? "Unknown vendor" : vendorName) + " GPU [" + hex4(device.vendorId) + ":" + hex4(device.deviceId) + "]";
        }
        if (device.driver == null) {
            return null;
        }
        switch (device.driver) {
            case "msm":
                return "Qualcomm Adreno (msm)";
            case "panfrost":
            case "panthor":
                return "Arm Mali";
            case "lima":
                return "Arm Mali (Utgard)";
            case "v3d":
            case "vc4":
                return "Broadcom VideoCore";
            case "etnaviv":
                return "Vivante GPU";
            case "asahi":
                return "Apple GPU (Asahi)";
            case "virtio_gpu":
                return "virtio GPU";
            case "vmwgfx":
                return "VMware SVGA";
            default:
                return device.driver;
        }
    }

    static String vendor(Device device) {
        if (device.vendorId != null) {
            return vendorName(device.vendorId);
        }
        if (device.driver == null) {
            return null;
        }
        switch (device.driver) {
            case "msm":
                return "Qualcomm";
            case "panfrost":
            case "panthor":
            case "lima":
                return "ARM";
            case "v3d":
            case "vc4":
                return "Broadcom";
            case "asahi":
                return "Apple";
            default:
                return null;
        }
    }

    /** Integrated / discrete / virtual classification with the reason (heuristics are labelled as such). */
    static Object[] classify(Device device, Long vramBytes) {
        String driver = device.driver == null ? "" : device.driver;
        if ((device.vendorId != null && isVirtualVendor(device.vendorId))
                || Arrays.asList("virtio_gpu", "virtio-pci", "vmwgfx", "qxl", "bochs-drm", "cirrus", "cirrus-qemu", "hyperv_drm").contains(driver)) {
            return new Object[] {GpuType.Virtual, "PCI vendor / driver"};
        }
        if (device.vendorId != null) {
            switch (device.vendorId) {
                case 0x10de:
                    return new Object[] {GpuType.Discrete, "heuristic: NVIDIA PCI device"};
                case 0x8086:
                    int id = device.deviceId == null ? -1 : device.deviceId;
                    return (id >= 0x5690 && id <= 0x56ff) || (id >= 0xe200 && id <= 0xe2ff)
                            ? new Object[] {GpuType.Discrete, "heuristic: Intel Arc device id"}
                            : new Object[] {GpuType.Integrated, "heuristic: Intel graphics device id"};
                case 0x1002:
                    return vramBytes != null && vramBytes >= 3L << 30
                            ? new Object[] {GpuType.Discrete, "heuristic: AMD device with ≥ 3 GiB VRAM"}
                            : new Object[] {GpuType.Integrated, "heuristic: AMD device with a small VRAM carve-out (APU)"};
                default:
                    break;
            }
        }
        if (Arrays.asList("msm", "panfrost", "panthor", "lima", "v3d", "vc4", "etnaviv", "asahi", "mali", "pvrsrvkm", "powervr").contains(driver)) {
            return new Object[] {GpuType.Integrated, "SoC GPU driver"};
        }
        return new Object[] {GpuType.Unknown, Boolean.TRUE.equals(device.bootVga) ? "unknown (boot display device)" : "unknown"};
    }

    static String vendorName(int vendorId) {
        return GRAPHICS_VENDORS.get(vendorId);
    }

    static boolean isVirtualVendor(int vendorId) {
        return vendorId == 0x1af4 || vendorId == 0x1b36 || vendorId == 0x1234 || vendorId == 0x15ad || vendorId == 0x1414
                || vendorId == 0x80ee || vendorId == 0x1013;
    }

    static String hex4(int value) {
        return String.format(Locale.ROOT, "%04x", value);
    }

    /** "DDDD:BB:dd.f". */
    static boolean isPciSlot(String slot) {
        String[] parts = slot.split(":", -1);
        if (parts.length != 3) {
            return false;
        }
        String[] deviceAndFunction = parts[2].split("\\.", -1);
        return deviceAndFunction.length == 2 && isHex(parts[0]) && isHex(parts[1]) && isHex(deviceAndFunction[0]);
    }

    private static boolean isHex(String text) {
        if (text.isEmpty() || text.length() > 8) {
            return false;
        }
        for (int i = 0; i < text.length(); i++) {
            if (Character.digit(text.charAt(i), 16) < 0) {
                return false;
            }
        }
        return true;
    }

    /** Device name from the system pci.ids database when it is installed (never on Android). */
    private static String pciDeviceName(int vendorId, int deviceId) {
        String vendorPrefix = hex4(vendorId);
        String devicePrefix = "\t" + hex4(deviceId);
        for (String path : PCI_DATABASES) {
            File file = new File(path);
            if (!file.isFile()) {
                continue;
            }
            boolean inVendor = false;
            for (String line : TextFile.readLines(file)) {
                if (line.isEmpty() || line.charAt(0) == '#') {
                    continue;
                }
                if (line.charAt(0) != '\t') {
                    if (inVendor) {
                        return null;
                    }
                    inVendor = line.toLowerCase(Locale.ROOT).startsWith(vendorPrefix);
                    continue;
                }
                if (inVendor && line.toLowerCase(Locale.ROOT).startsWith(devicePrefix) && line.length() > 7 && line.charAt(1) != '\t') {
                    return TextFile.trim(line.substring(6));
                }
            }
        }
        return null;
    }
}
