using System.Globalization;
using System.Runtime.Versioning;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Platform.Common;

namespace HardwareBenchmark.Platform.Linux;

/// <summary>GPUs registered with the kernel DRM subsystem (/sys/class/drm/cardN).</summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("android")]
internal static class LinuxGpus
{
    private static readonly string[] FirmwareFramebuffers = ["simpledrm", "simplefb", "efifb", "vesafb", "ofdrm"];

    /// <param name="Card">"card0".</param>
    /// <param name="DeviceDirectory">Mapped path of cardN/device.</param>
    /// <param name="PciSlot">"0000:03:00.0" for PCI devices.</param>
    public sealed record Device(string Card, string DeviceDirectory, string? Driver, int? VendorId, int? DeviceId, string? PciSlot, bool? BootVga);

    public static IReadOnlyList<Device> Enumerate(LinuxPaths paths)
    {
        var devices = new List<Device>();
        foreach (var card in paths.Directories("/sys/class/drm", "card*"))
        {
            var name = Path.GetFileName(card);
            if (name.Contains('-', StringComparison.Ordinal))
            {
                continue; // connector (card0-HDMI-A-1), not a device
            }

            var device = Path.Combine(card, "device");
            var driver = LinuxPaths.ResolveMapped(Path.Combine(device, "driver")) is { } d ? Path.GetFileName(d) : null;
            var vendorId = TextFile.ParseHex(TextFile.Read(Path.Combine(device, "vendor")));
            if (vendorId is null && driver is not null && FirmwareFramebuffers.Contains(driver))
            {
                continue; // boot framebuffer handed over by the firmware, not a GPU
            }

            var slot = LinuxPaths.ResolveMapped(device) is { } resolved ? Path.GetFileName(resolved) : null;
            devices.Add(new Device(
                name,
                device,
                driver,
                vendorId,
                TextFile.ParseHex(TextFile.Read(Path.Combine(device, "device"))),
                slot is not null && TryParsePciSlot(slot, out _) ? slot : null,
                TextFile.ReadLong(Path.Combine(device, "boot_vga")) is { } bootVga ? bootVga == 1 : null));
        }

        return devices;
    }

    /// <summary>Display name from pci.ids, or the vendor and PCI ids, or the driver.</summary>
    public static string? Name(Device device)
    {
        if (device.VendorId is { } vendor && device.DeviceId is { } id)
        {
            var vendorName = PciIds.VendorName(vendor);
            return PciIds.DeviceName(vendor, id) is { } dbName
                ? $"{vendorName} {dbName}".Trim()
                : string.Create(CultureInfo.InvariantCulture, $"{vendorName ?? "Unknown vendor"} GPU [{vendor:x4}:{id:x4}]");
        }

        return device.Driver switch
        {
            "msm" => "Qualcomm Adreno (msm)",
            "panfrost" or "panthor" => "Arm Mali",
            "lima" => "Arm Mali (Utgard)",
            "v3d" or "vc4" => "Broadcom VideoCore",
            "etnaviv" => "Vivante GPU",
            "asahi" => "Apple GPU (Asahi)",
            "virtio_gpu" => "virtio GPU",
            "vmwgfx" => "VMware SVGA",
            _ => device.Driver,
        };
    }

    public static string? Vendor(Device device) =>
        device.VendorId is { } vendor
            ? PciIds.VendorName(vendor)
            : device.Driver switch
            {
                "msm" => "Qualcomm",
                "panfrost" or "panthor" or "lima" => "ARM",
                "v3d" or "vc4" => "Broadcom",
                "asahi" => "Apple",
                _ => null,
            };

    /// <summary>Integrated / discrete / virtual classification with the reason (heuristics are labeled as such).</summary>
    public static (GpuType Type, string Source) Classify(Device device, long? vramBytes)
    {
        if ((device.VendorId is { } vendor && PciIds.IsVirtualVendor(vendor))
            || device.Driver is "virtio_gpu" or "virtio-pci" or "vmwgfx" or "qxl" or "bochs-drm" or "cirrus" or "cirrus-qemu" or "hyperv_drm")
        {
            return (GpuType.Virtual, "PCI vendor / driver");
        }

        switch (device.VendorId)
        {
            case 0x10de:
                return (GpuType.Discrete, "heuristic: NVIDIA PCI device");
            case 0x8086:
                // Intel Arc discrete GPUs: Alchemist (0x56xx) and Battlemage (0xe20x) device ids.
                return device.DeviceId is >= 0x5690 and <= 0x56ff or >= 0xe200 and <= 0xe2ff
                    ? (GpuType.Discrete, "heuristic: Intel Arc device id")
                    : (GpuType.Integrated, "heuristic: Intel graphics device id");
            case 0x1002:
                return vramBytes is >= 3L << 30
                    ? (GpuType.Discrete, "heuristic: AMD device with ≥ 3 GiB VRAM")
                    : (GpuType.Integrated, "heuristic: AMD device with a small VRAM carve-out (APU)");
        }

        if (device.Driver is "msm" or "panfrost" or "panthor" or "lima" or "v3d" or "vc4" or "etnaviv" or "asahi" or "mali" or "pvrsrvkm" or "powervr")
        {
            return (GpuType.Integrated, "SoC GPU driver");
        }

        return (GpuType.Unknown, device.BootVga == true ? "unknown (boot display device)" : "unknown");
    }

    /// <summary>Parses "DDDD:BB:dd.f".</summary>
    public static bool TryParsePciSlot(string slot, out (uint Domain, uint Bus, uint Device) location)
    {
        location = default;
        var parts = slot.Split(':');
        if (parts.Length != 3)
        {
            return false;
        }

        var deviceAndFunction = parts[2].Split('.');
        if (deviceAndFunction.Length != 2
            || !uint.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var domain)
            || !uint.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bus)
            || !uint.TryParse(deviceAndFunction[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var dev))
        {
            return false;
        }

        location = (domain, bus, dev);
        return true;
    }
}
