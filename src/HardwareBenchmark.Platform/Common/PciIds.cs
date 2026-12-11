using System.Globalization;

namespace HardwareBenchmark.Platform.Common;

/// <summary>PCI vendor names, and device names from the system pci.ids database when it is installed.</summary>
internal static class PciIds
{
    private static readonly Dictionary<int, string> GraphicsVendors = new()
    {
        [0x10de] = "NVIDIA",
        [0x1002] = "AMD",
        [0x1022] = "AMD",
        [0x8086] = "Intel",
        [0x1af4] = "Red Hat (virtio)",
        [0x1b36] = "Red Hat (QEMU)",
        [0x1234] = "QEMU",
        [0x15ad] = "VMware",
        [0x1414] = "Microsoft",
        [0x80ee] = "Oracle VirtualBox",
        [0x5143] = "Qualcomm",
        [0x1a03] = "ASPEED",
        [0x102b] = "Matrox",
        [0x106b] = "Apple",
        [0x13b5] = "ARM",
        [0x14e4] = "Broadcom",
        [0x1013] = "Cirrus Logic",
        [0x1ed5] = "Moore Threads",
        [0x1d17] = "Zhaoxin",
    };

    private static readonly string[] DatabasePaths =
    [
        "/usr/share/hwdata/pci.ids",
        "/usr/share/misc/pci.ids",
        "/usr/share/pci.ids",
    ];

    public static string? VendorName(int vendorId) => GraphicsVendors.GetValueOrDefault(vendorId);

    /// <summary>True for vendors whose display adapters are emulated by a hypervisor.</summary>
    public static bool IsVirtualVendor(int vendorId) => vendorId is 0x1af4 or 0x1b36 or 0x1234 or 0x15ad or 0x1414 or 0x80ee or 0x1013;

    /// <summary>Device name from pci.ids (for example "AD102 [GeForce RTX 4090]"), or null when unknown.</summary>
    public static string? DeviceName(int vendorId, int deviceId)
    {
        foreach (var path in DatabasePaths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var vendorPrefix = vendorId.ToString("x4", CultureInfo.InvariantCulture);
                var devicePrefix = "\t" + deviceId.ToString("x4", CultureInfo.InvariantCulture);
                var inVendor = false;
                foreach (var line in File.ReadLines(path))
                {
                    if (line.Length == 0 || line[0] == '#')
                    {
                        continue;
                    }

                    if (line[0] != '\t')
                    {
                        if (inVendor)
                        {
                            return null;
                        }

                        inVendor = line.StartsWith(vendorPrefix, StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (inVendor && line.StartsWith(devicePrefix, StringComparison.OrdinalIgnoreCase) && line.Length > 7 && line[1] != '\t')
                    {
                        return line[6..].Trim();
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return null;
    }
}
