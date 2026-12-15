package io.github.hardwarebenchmark.java.device;

/** PCI vendor names of display adapters (the .NET PciIds), for the platform readers outside this package. */
public final class PciIds {
    private PciIds() {
    }

    /** "NVIDIA", "AMD", "Intel"... or null for a vendor the table does not know. */
    public static String vendorName(int vendorId) {
        return LinuxGpus.vendorName(vendorId);
    }

    /** True for vendors whose display adapters are emulated by a hypervisor. */
    public static boolean isVirtualVendor(int vendorId) {
        return LinuxGpus.isVirtualVendor(vendorId);
    }
}
