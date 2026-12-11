using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Application.Devices;

/// <summary>
/// Builds the privacy preserving identity of a device: a SHA-256 fingerprint of stable hardware characteristics
/// (no serial numbers, MAC addresses or host names are collected or hashed). The fingerprint groups runs of the same
/// machine in the history; it survives OS and driver updates but changes when the CPU, board or memory size change.
/// </summary>
public static class DeviceIdentityFactory
{
    public static DeviceIdentity Create(HardwareSnapshot hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        var cpu = hardware.Cpu;
        var system = hardware.System;
        var memoryGiB = hardware.Memory.TotalBytes is { } total ? Math.Round(total / (double)(1L << 30)).ToString(CultureInfo.InvariantCulture) : "?";
        var canonical = string.Join('\n',
            "hb-device/1",
            cpu.Vendor ?? "?",
            cpu.Model ?? "?",
            cpu.Identification ?? "?",
            cpu.Architecture,
            cpu.LogicalProcessors.ToString(CultureInfo.InvariantCulture),
            cpu.PhysicalCores?.ToString(CultureInfo.InvariantCulture) ?? "?",
            system.DeviceManufacturer ?? "?",
            system.DeviceModel ?? "?",
            system.MotherboardVendor ?? "?",
            system.MotherboardModel ?? "?",
            memoryGiB,
            string.Join('|', hardware.Gpus.Select(g => g.Name ?? "?").Order(StringComparer.Ordinal)),
            system.OsArchitecture);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return new DeviceIdentity
        {
            Fingerprint = Convert.ToHexStringLower(hash.AsSpan(0, 16)),
            Name = DefaultName(hardware),
            Platform = system.OsName ?? "Unknown",
            Architecture = cpu.Architecture,
        };
    }

    /// <summary>"Manufacturer Model" when the firmware reports a real model, otherwise the CPU model. Never the host name.</summary>
    public static string DefaultName(HardwareSnapshot hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        var manufacturer = hardware.System.DeviceManufacturer?.Trim();
        var model = hardware.System.DeviceModel?.Trim();
        if (!string.IsNullOrEmpty(model))
        {
            return !string.IsNullOrEmpty(manufacturer) && !model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase)
                ? $"{manufacturer} {model}"
                : model;
        }

        return hardware.Cpu.Model?.Trim() is { Length: > 0 } cpu ? cpu : "Unknown device";
    }
}
