package io.github.hardwarebenchmark.java.desktop.platform;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Locale;

/**
 * The hypervisor's name on Linux, as the .NET app reads it from CPUID leaf 0x40000000 (Java cannot execute CPUID):
 * systemd-detect-virt, which reads the same leaf, then the firmware (DMI) strings of the virtual machine.
 */
public final class Hypervisors {
    private Hypervisors() {
    }

    public static String detectLinux() {
        String virt = Commands.run(5000, "systemd-detect-virt", "--vm");
        if (virt != null) {
            String name = fromSystemd(virt.trim());
            if (name != null) {
                return name;
            }
        }
        String xen = read("/sys/hypervisor/type");
        if ("xen".equals(xen)) {
            return "Xen";
        }
        return fromFirmware(read("/sys/class/dmi/id/sys_vendor"), read("/sys/class/dmi/id/product_name"));
    }

    /** systemd's identifiers on the .NET names (amazon and google are KVM-based clouds). */
    static String fromSystemd(String id) {
        switch (id.toLowerCase(Locale.ROOT)) {
            case "kvm":
            case "amazon":
            case "google":
                return "KVM";
            case "qemu":
                return "QEMU (TCG)";
            case "microsoft":
                return "Microsoft Hyper-V";
            case "vmware":
                return "VMware";
            case "xen":
                return "Xen";
            case "oracle":
                return "VirtualBox";
            case "parallels":
                return "Parallels";
            case "bhyve":
                return "bhyve";
            case "acrn":
                return "ACRN";
            default:
                return null;
        }
    }

    static String fromFirmware(String vendor, String product) {
        String text = ((vendor == null ? "" : vendor) + " " + (product == null ? "" : product)).toLowerCase(Locale.ROOT);
        if (text.contains("vmware")) {
            return "VMware";
        }
        if (text.contains("innotek") || text.contains("virtualbox")) {
            return "VirtualBox";
        }
        if (text.contains("microsoft") && text.contains("virtual machine")) {
            return "Microsoft Hyper-V";
        }
        if (text.contains("parallels")) {
            return "Parallels";
        }
        if (text.contains("xen")) {
            return "Xen";
        }
        if (text.contains("bhyve")) {
            return "bhyve";
        }
        if (text.contains("qemu") || text.contains("kvm") || text.contains("amazon ec2") || text.contains("google compute")) {
            return "KVM"; // QEMU's firmware with KVM acceleration, by far the common case
        }
        return null;
    }

    private static String read(String path) {
        try {
            Path file = Paths.get(path);
            if (!Files.isReadable(file)) {
                return null;
            }
            String value = new String(Files.readAllBytes(file), StandardCharsets.UTF_8).trim();
            return value.isEmpty() ? null : value;
        } catch (IOException | RuntimeException e) {
            return null;
        }
    }
}
